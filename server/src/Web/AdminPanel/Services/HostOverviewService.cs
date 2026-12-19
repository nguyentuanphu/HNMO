// <copyright file="HostOverviewService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.Extensions.Logging;

/// <summary>The addresses the Host page shows.</summary>
/// <param name="PlayUrl">Where players open the game.</param>
/// <param name="ControlUrl">The control page (this computer only).</param>
/// <param name="AdminUrl">The admin panel on this computer.</param>
/// <param name="PublicAddress">The address players use to reach this computer.</param>
/// <param name="AdminPathUrl">The admin panel behind the web port (the Website plug-in's admin path), or <c>null</c> when it is off.</param>
/// <param name="AdminPathIsLocalOnly">Whether the public address is this computer, so the path is not reachable from outside yet.</param>
/// <param name="GameAddress">Configured ConnectServer/GameServer gateway host setting (empty, <c>public</c>, hostname, or IPv4).</param>
/// <param name="GameAddressRefreshSeconds">Configured refresh interval in seconds (<c>0</c> = off).</param>
/// <param name="AdvertisedIp">Live advertised IP currently registered by listeners, if available.</param>
public sealed record HostAddresses(
    string PlayUrl,
    string ControlUrl,
    string AdminUrl,
    string PublicAddress,
    string? AdminPathUrl,
    bool AdminPathIsLocalOnly,
    string GameAddress = "",
    int GameAddressRefreshSeconds = 300,
    string? AdvertisedIp = null)
{
    /// <summary>
    /// Builds the addresses from the host settings. Nothing is guessed: an empty admin path means the path is off.
    /// </summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="adminPath">The Website plug-in's admin path (empty: off).</param>
    /// <param name="advertisedIp">Optional live advertised IP from registered listeners.</param>
    /// <returns>The addresses.</returns>
    public static HostAddresses From(HostSettings settings, string? adminPath, string? advertisedIp = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var address = string.IsNullOrWhiteSpace(settings.PublicAddress) ? "localhost" : settings.PublicAddress.Trim();
        var local = address.Equals("localhost", StringComparison.OrdinalIgnoreCase) || address.StartsWith("127.", StringComparison.Ordinal) || address == "::1";
        var path = adminPath?.Trim().Trim('/') ?? string.Empty;
        return new HostAddresses(
            $"http://{address}:{settings.WebPort}/",
            $"http://localhost:{settings.WebPort}/control",
            $"http://127.0.0.1:{settings.GetPrimaryAdminPort()}/",
            address,
            path.Length == 0 ? null : $"http://{address}:{settings.WebPort}/{path}/",
            local,
            settings.GameAddress?.Trim() ?? string.Empty,
            settings.GameAddressRefreshSeconds,
            string.IsNullOrWhiteSpace(advertisedIp) ? null : advertisedIp.Trim());
    }
}

/// <summary>One season program's state.</summary>
/// <param name="Season">The season (<see cref="HnmoSeasonInstance"/>).</param>
/// <param name="Enabled">Whether it is turned on.</param>
/// <param name="Running">Whether it answers.</param>
/// <param name="AdvertisedIp">Live advertised IP/host reported by this realm's endpoints, when running.</param>
public sealed record HostSeasonState(string Season, bool Enabled, bool Running, string? AdvertisedIp = null);

/// <summary>A problem the Host page lists.</summary>
/// <param name="TextEn">The text in English.</param>
/// <param name="TextVi">The text in Vietnamese.</param>
/// <param name="Link">The admin panel page with more.</param>
public sealed record HostProblem(string TextEn, string TextVi, string Link);

/// <summary>The newest release from the hub, or why it is not known.</summary>
/// <param name="Known">Whether the answer is here.</param>
/// <param name="Latest">What the hub published.</param>
public sealed record HostLatestVersion(bool Known, UpdateCheckResult? Latest);

/// <summary>What the Host page shows.</summary>
/// <param name="DatabaseUp">Whether the database port answers.</param>
/// <param name="ConnectServerUp">Whether the connect server answers.</param>
/// <param name="Seasons">The season programs.</param>
/// <param name="PlayersOnline">The players in the game now (this season program).</param>
/// <param name="Uptime">How long the server program runs.</param>
/// <param name="Addresses">The addresses.</param>
/// <param name="Licence">The licence in use.</param>
/// <param name="FolderSeat">The folder seats (used and allowed), when the hub enforces them.</param>
/// <param name="Version">This version.</param>
/// <param name="LastBackup">The newest backup file, if any.</param>
/// <param name="Problems">The problems.</param>
/// <param name="ArenaDisabledByRuleNotice">Whether a legacy settings file had Arena enabled without both S6 and S9.</param>
/// <param name="SharedAccountOutage">Active shared-account DB outage observed on fail-closed logins/writes, if any.</param>
/// <param name="AccountLoginCaseConflicts">Pre-existing case-duplicate accounts delaying the lowercase unique index, if any.</param>
/// <param name="NameDuplicates">Optional case-insensitive duplicate name issues blocking unique index creation.</param>
public sealed record HostOverview(
    bool DatabaseUp,
    bool ConnectServerUp,
    IReadOnlyList<HostSeasonState> Seasons,
    int PlayersOnline,
    TimeSpan Uptime,
    HostAddresses Addresses,
    LicenseStatusInfo Licence,
    FolderSeatStatus FolderSeat,
    string Version,
    BackupInfo? LastBackup,
    IReadOnlyList<HostProblem> Problems,
    bool ArenaDisabledByRuleNotice = false,
    SharedAccountOutage? SharedAccountOutage = null,
    LoginCaseConflictReport? AccountLoginCaseConflicts = null,
    IReadOnlyList<CaseInsensitiveNameDuplicateIssue>? NameDuplicates = null);

/// <summary>
/// Gathers what the Host page shows from this computer: ports, files and the licence. The only call outside is the
/// newest release, asked through the control page's own endpoint on this computer (which asks the hub the one way the
/// update check always does: a plain GET, nothing about players), and kept for an hour.
/// </summary>
public sealed class HostOverviewService
{
    /// <summary>How long a known newest release is kept.</summary>
    public static readonly TimeSpan LatestFresh = TimeSpan.FromHours(1);

    /// <summary>How long a failed check is not repeated.</summary>
    public static readonly TimeSpan LatestAfterFailure = TimeSpan.FromMinutes(5);

    private readonly IHostSettingsService _settings;
    private readonly IHttpClientFactory _http;
    private readonly Func<DateTime> _clock;
    private readonly ILogger<HostOverviewService>? _logger;
    private readonly Func<IReadOnlyList<CaseInsensitiveNameDuplicateIssue>> _readNameDuplicates;
    private readonly Func<string, int, CancellationToken, Task<(bool Running, string? AdvertisedIp)>>? _inspectRemoteRealm;
    private readonly SemaphoreSlim _latestGate = new(1, 1);
    private HostLatestVersion _latest = new(false, null);
    private DateTime _latestUntil = DateTime.MinValue;
    private DateTime _latestAt = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="HostOverviewService"/> class.
    /// </summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="http">The HTTP client factory.</param>
    /// <param name="clock">The clock (tests).</param>
    /// <param name="logger">The optional logger.</param>
    /// <param name="readNameDuplicates">Optional seam returning bootstrap duplicate-name diagnostics.</param>
    /// <param name="inspectRemoteRealm">Optional seam inspecting sibling realm health and advertised IP.</param>
    public HostOverviewService(
        IHostSettingsService settings,
        IHttpClientFactory http,
        Func<DateTime>? clock = null,
        ILogger<HostOverviewService>? logger = null,
        Func<IReadOnlyList<CaseInsensitiveNameDuplicateIssue>>? readNameDuplicates = null,
        Func<string, int, CancellationToken, Task<(bool Running, string? AdvertisedIp)>>? inspectRemoteRealm = null)
    {
        this._settings = settings;
        this._http = http;
        this._clock = clock ?? (() => DateTime.UtcNow);
        this._logger = logger;
        this._readNameDuplicates = readNameDuplicates ?? NameDuplicateReportStore.GetCurrentIssues;
        this._inspectRemoteRealm = inspectRemoteRealm;
    }

    /// <summary>
    /// Gets what the page shows now.
    /// </summary>
    /// <param name="servers">The game servers of this season program.</param>
    /// <param name="adminPath">The Website plug-in's admin path (empty: off).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The overview.</returns>
    public async Task<HostOverview> LoadAsync(IReadOnlyList<IManageableServer> servers, string? adminPath, CancellationToken cancellationToken = default)
    {
        var settings = this._settings.Load();
        var saveDir = Path.GetDirectoryName(Path.GetFullPath(this._settings.SettingsFilePath)) ?? ".";
        var database = ProbeAsync(settings.DatabaseHost, settings.DatabasePort, cancellationToken);
        var connect = ProbeAsync("127.0.0.1", settings.GetPrimaryConnectServerPort(), cancellationToken);
        var current = HnmoSeasonInstance.Current;
        var localRunning = servers.Any(s => s.ServerState == ServerState.Started);
        var localAdvertisedIp = SelectAdvertisedHost(
            HNMO.Network.EndpointRegistry.Snapshot().Select(e => (e.Role, e.AdvertisedHost)));
        Task<(bool Running, string? AdvertisedIp)> InspectAsync(string realm, int adminPort, bool enabled, bool runningLocally)
        {
            if (current == realm)
            {
                var running = realm == HnmoSeasonInstance.SeasonSix
                    ? enabled && runningLocally
                    : runningLocally;
                return Task.FromResult((running, running ? localAdvertisedIp : null));
            }

            if (!enabled)
            {
                return Task.FromResult<(bool, string?)>((false, null));
            }

            return this._inspectRemoteRealm is not null
                ? this._inspectRemoteRealm(realm, adminPort, cancellationToken)
                : this.InspectRemoteRealmAsync(adminPort, cancellationToken);
        }

        var sixTask = InspectAsync(HnmoSeasonInstance.SeasonSix, settings.AdminPort, settings.SeasonSixEnabled, localRunning);
        var nineTask = InspectAsync(HnmoSeasonInstance.SeasonNine, settings.AdminPort + 1, settings.SeasonNineEnabled, localRunning);
        var arenaTask = InspectAsync(HnmoSeasonInstance.Arena, settings.AdminPort + 2, settings.ArenaEnabled, localRunning);
        var classicTask = InspectAsync(HnmoSeasonInstance.Classic, settings.AdminPort + 3, settings.ClassicEnabled, localRunning);
        var licence = this._settings.GetLicenseStatus(settings.LicenseFilePath);
        var backup = Safe(() => ControlOperations.ListBackups(saveDir).FirstOrDefault());
        var incidents = Safe(() => CrashWatchStore.ListIncidents(saveDir)) ?? [];
        var seat = FolderSeat.Status;
        var (sixRunning, sixIp) = await sixTask.ConfigureAwait(false);
        var (nineRunning, nineIp) = await nineTask.ConfigureAwait(false);
        var (arenaRunning, arenaIp) = await arenaTask.ConfigureAwait(false);
        var (classicRunning, classicIp) = await classicTask.ConfigureAwait(false);
        HostSeasonState[] seasons =
        [
            new(HnmoSeasonInstance.SeasonSix, settings.SeasonSixEnabled, sixRunning, sixIp),
            new(HnmoSeasonInstance.SeasonNine, settings.SeasonNineEnabled || current == HnmoSeasonInstance.SeasonNine, nineRunning, nineIp),
            new(HnmoSeasonInstance.Arena, settings.ArenaEnabled || current == HnmoSeasonInstance.Arena, arenaRunning, arenaIp),
            new(HnmoSeasonInstance.Classic, settings.ClassicEnabled || current == HnmoSeasonInstance.Classic, classicRunning, classicIp),
        ];
        var advertisedIp = localAdvertisedIp
            ?? seasons.Where(s => s.Enabled && s.Running)
                .Select(s => s.AdvertisedIp)
                .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));
        var arenaNotice = HostSettingsStore.HasPendingArenaAutoDisableNotice(this._settings.SettingsFilePath);
        var sharedOutage = SharedAccountHealth.CurrentOutage;
        var caseConflicts = SharedAccountHealth.CurrentCaseConflicts;
        var result = new HostOverview(
            await database.ConfigureAwait(false),
            await connect.ConfigureAwait(false),
            seasons,
            ServerStatistics.GetOnlinePlayerCount(servers),
            Uptime(),
            HostAddresses.From(settings, adminPath, advertisedIp),
            licence,
            seat,
            DeveloperHub.Version,
            backup,
            [],
            arenaNotice,
            sharedOutage,
            caseConflicts,
            this._readNameDuplicates());
        return result with { Problems = Problems(result, incidents) };
    }

    /// <summary>
    /// Lists what needs the host's attention, most important first. Pure, so it can be tested.
    /// </summary>
    /// <param name="overview">The overview (its problems are ignored).</param>
    /// <param name="incidents">The recent crashes.</param>
    /// <returns>The problems.</returns>
    public static IReadOnlyList<HostProblem> Problems(HostOverview overview, IReadOnlyList<CrashIncident> incidents)
    {
        ArgumentNullException.ThrowIfNull(overview);
        ArgumentNullException.ThrowIfNull(incidents);
        var problems = new List<HostProblem>();
        if (!overview.DatabaseUp)
        {
            problems.Add(new HostProblem("The database doesn't answer.", "Cơ sở dữ liệu không trả lời.", "server-logs?tab=files"));
        }

        if (!overview.ConnectServerUp)
        {
            problems.Add(new HostProblem("The connect server doesn't answer, so nobody can log in.", "Connect server không trả lời nên không ai đăng nhập được.", "servers"));
        }

        if (overview.Seasons.FirstOrDefault(s => s.Season == HnmoSeasonInstance.SeasonSix) is { Enabled: true, Running: false })
        {
            problems.Add(new HostProblem("No Season 6.3 game server is running.", "Không có game server Season 6.3 nào đang chạy.", "servers"));
        }

        foreach (var season in overview.Seasons.Where(s => s.Enabled && !s.Running && s.Season != HnmoSeasonInstance.SeasonSix))
        {
            problems.Add(new HostProblem($"{SeasonName(season.Season)} is turned on but doesn't answer.", $"{SeasonName(season.Season)} đã bật nhưng không trả lời.", "seasons"));
        }

        if (overview.FolderSeat.IsBlocked)
        {
            problems.Add(new HostProblem("This folder has no place in the server plan: the plan allows fewer folders than are in use.", "Thư mục này không có chỗ trong gói máy chủ: gói cho ít thư mục hơn số đang dùng.", ServerPlanText.Route));
        }

        if (string.Equals(DeveloperHub.Integrity, "modified", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add(new HostProblem(
                "Modified or missing signed program files were detected (for example, quarantined by antivirus). The server is still running, capped at 10 players.",
                "Phát hiện tệp chương trình đã ký bị sửa đổi hoặc thiếu (ví dụ do phần mềm diệt virus cách ly). Máy chủ vẫn đang chạy nhưng giới hạn tối đa 10 người chơi.",
                ServerPlanText.Route));
        }

        if (overview.AccountLoginCaseConflicts is { ClashingLogins.Count: > 0 } conflicts)
        {
            problems.Add(new HostProblem(
                $"{conflicts.ClashingLogins.Count} accounts have duplicate login names ignoring case ({conflicts.GroupCount} group(s)); rename them manually.",
                $"{conflicts.ClashingLogins.Count} tài khoản trùng tên đăng nhập khi bỏ phân biệt hoa/thường ({conflicts.GroupCount} nhóm); cần đổi tên thủ công.",
                "accounts"));
        }

        if (overview.Licence is { IsValid: false, Exists: true, Message.Length: > 0 } bad)
        {
            var (problemEn, problemVi) = ServerPlanText.Problem(bad);
            problems.Add(new HostProblem(problemEn, problemVi, ServerPlanText.Route));
        }

        foreach (var crash in incidents.Where(i => !i.Acknowledged).OrderByDescending(i => i.OccurredAtUtc).Take(3))
        {
            problems.Add(new HostProblem(
                $"Server stopped unexpectedly ({crash.OccurredAtSydney} Sydney): {(crash.SummaryEn.Length > 0 ? crash.SummaryEn : "exit code " + crash.ExitCode)}",
                $"Server dừng bất thường ({crash.OccurredAtSydney} giờ Sydney): {(crash.SummaryVi.Length > 0 ? crash.SummaryVi : "mã thoát " + crash.ExitCode)}",
                "crash-watch"));
        }

        if (overview.NameDuplicates is { Count: > 0 } duplicateIssues)
        {
            var summary = string.Join(", ", duplicateIssues.Select(d => $"{d.Scope}: {d.DuplicateGroupCount}"));
            problems.Add(new HostProblem(
                $"Case-insensitive duplicate names block unique index creation ({summary}). Resolve duplicates and restart.",
                $"Tên trùng lặp không phân biệt hoa thường đang chặn tạo chỉ mục duy nhất ({summary}). Hãy xử lý bản ghi trùng và khởi động lại.",
                "#host-name-duplicates"));
        }

        return problems;
    }

    /// <summary>
    /// Gets the newest release. Asked at most once an hour (five minutes after a failure); never more than one call at a time.
    /// </summary>
    /// <param name="forceRefresh">Whether the host pressed "check now" (still not more than once a minute).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The newest release, or "not known".</returns>
    public async Task<HostLatestVersion> GetLatestAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        if (DeveloperHubAddress.LatestRelease.Length == 0)
        {
            return new HostLatestVersion(false, null);
        }

        var now = this._clock();
        if (this.IsFresh(now, forceRefresh))
        {
            return this._latest;
        }

        await this._latestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = this._clock();
            if (this.IsFresh(now, forceRefresh))
            {
                return this._latest;
            }

            this._latest = await this.AskAsync(cancellationToken).ConfigureAwait(false);
            this._latestAt = now;
            this._latestUntil = now + (this._latest.Known ? LatestFresh : LatestAfterFailure);
            return this._latest;
        }
        finally
        {
            this._latestGate.Release();
        }
    }

    internal static string SeasonName(string season) => season switch
    {
        HnmoSeasonInstance.SeasonNine => "Season 9",
        HnmoSeasonInstance.Arena => "Arena",
        HnmoSeasonInstance.Classic => "Classic 0.97d",
        _ => "Season 6.3",
    };

    // A pressed "check now" asks again, but never more than once a minute.
    private bool IsFresh(DateTime now, bool forceRefresh)
        => now < this._latestUntil && !(forceRefresh && now - this._latestAt > TimeSpan.FromMinutes(1));

    private static TimeSpan Uptime()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return DateTime.Now - process.StartTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return TimeSpan.Zero;
        }
    }

    private static T? Safe<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return default;
        }
    }

    internal static string? SelectAdvertisedHost(IEnumerable<(string? Role, string? AdvertisedHost)> endpoints) =>
        endpoints
            .OrderBy(e => e.Role == "GameServer" ? 0 : e.Role == "ChatServer" ? 1 : 2)
            .Select(e => e.AdvertisedHost?.Trim())
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

    private async Task<(bool Running, string? AdvertisedIp)> InspectRemoteRealmAsync(int adminPort, CancellationToken cancellationToken)
    {
        if (!await ProbeAsync("127.0.0.1", adminPort, cancellationToken).ConfigureAwait(false))
        {
            return (false, null);
        }

        var advertisedIp = await this.FetchRealmAdvertisedIpAsync(adminPort, cancellationToken).ConfigureAwait(false);
        return (true, advertisedIp);
    }

    internal async Task<string?> FetchRealmAdvertisedIpAsync(int adminPort, CancellationToken cancellationToken)
    {
        try
        {
            using var client = this._http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(2);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"http://127.0.0.1:{adminPort}{HostSetupEndpoints.EndpointsPath}"));
            if (Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName) is { Length: > 0 } hostToken)
            {
                request.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, hostToken);
            }

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (!doc.RootElement.TryGetProperty("endpoints", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var pairs = new List<(string? Role, string? AdvertisedHost)>();
            foreach (var item in list.EnumerateArray())
            {
                var role = item.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
                var host = item.TryGetProperty("advertisedHost", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
                pairs.Add((role, host));
            }

            return SelectAdvertisedHost(pairs);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    internal static async Task<bool> ProbeAsync(string host, int port, CancellationToken cancellationToken)
    {
        // "localhost" can resolve to ::1 first while the database listens on 127.0.0.1 only (the packaged one does):
        // try both addresses of this computer, so a running database is not reported as not answering.
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return await ProbeOneAsync("127.0.0.1", port, cancellationToken).ConfigureAwait(false)
                || await ProbeOneAsync("::1", port, cancellationToken).ConfigureAwait(false);
        }

        return await ProbeOneAsync(host, port, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> ProbeOneAsync(string host, int port, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(1.5));
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    // The control page's own endpoint on this computer asks the hub (a plain GET, nothing about players).
    private async Task<HostLatestVersion> AskAsync(CancellationToken cancellationToken)
    {
        try
        {
            var settings = this._settings.Load();
            using var client = this._http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(12);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"http://127.0.0.1:{settings.WebPort}/api/control/updates"));
            if (Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName) is { Length: > 0 } hostToken)
            {
                request.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, hostToken);
            }

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.Forbidden)
                {
                    this._logger?.LogWarning(
                        "Checking the newest version at the local launcher (/api/control/updates on port {WebPort}) returned HTTP {StatusCode} (missing or rejected X-HNMO-Host-Token).",
                        settings.WebPort,
                        (int)response.StatusCode);
                }
                else
                {
                    this._logger?.LogWarning(
                        "Checking the newest version at the local launcher (/api/control/updates on port {WebPort}) returned HTTP {StatusCode}.",
                        settings.WebPort,
                        (int)response.StatusCode);
                }

                return new HostLatestVersion(false, null);
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            var root = document.RootElement;
            var tag = root.TryGetProperty("latestTag", out var t) ? t.GetString() : null;
            if (string.IsNullOrEmpty(tag))
            {
                this._logger?.LogWarning("The local launcher (/api/control/updates) answered HTTP 200 without a latestTag.");
                return new HostLatestVersion(false, null);
            }

            return new HostLatestVersion(
                true,
                new UpdateCheckResult(
                    tag,
                    root.TryGetProperty("publishedAtSydney", out var p) ? p.GetString() ?? string.Empty : string.Empty,
                    string.Empty,
                    root.TryGetProperty("downloadUrl", out var d) ? d.GetString() ?? string.Empty : string.Empty,
                    root.TryGetProperty("isUpdateAvailable", out var u) && u.ValueKind == JsonValueKind.True));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            if (ex is not TaskCanceledException || !cancellationToken.IsCancellationRequested)
            {
                this._logger?.LogWarning(ex, "Checking the newest version at the local launcher (/api/control/updates) failed.");
            }

            return new HostLatestVersion(false, null);
        }
    }
}
