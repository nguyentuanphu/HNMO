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
        var path = adminPath?.Trim().Trim('/') ?? string.Empty;
        var normalizedDomain = HostSettings.NormalizePublicDomainUrl(settings.PublicDomainUrl);
        if (normalizedDomain.Length > 0 && Uri.TryCreate(normalizedDomain, UriKind.Absolute, out var domainUri))
        {
            return new HostAddresses(
                normalizedDomain + "/",
                $"http://localhost:{settings.WebPort}/control",
                $"http://127.0.0.1:{settings.GetPrimaryAdminPort()}/",
                domainUri.Host,
                path.Length == 0 ? null : $"{normalizedDomain}/{path}/",
                false,
                settings.GameAddress?.Trim() ?? string.Empty,
                settings.GameAddressRefreshSeconds,
                string.IsNullOrWhiteSpace(advertisedIp) ? null : advertisedIp.Trim());
        }

        var address = string.IsNullOrWhiteSpace(settings.PublicAddress) ? "localhost" : settings.PublicAddress.Trim();
        if ((address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && Uri.TryCreate(address, UriKind.Absolute, out var explicitUri))
        {
            var origin = explicitUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
            var localUrl = explicitUri.IsLoopback || string.Equals(explicitUri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
            return new HostAddresses(
                origin + "/",
                $"http://localhost:{settings.WebPort}/control",
                $"http://127.0.0.1:{settings.GetPrimaryAdminPort()}/",
                explicitUri.Host,
                path.Length == 0 ? null : $"{origin}/{path}/",
                localUrl,
                settings.GameAddress?.Trim() ?? string.Empty,
                settings.GameAddressRefreshSeconds,
                string.IsNullOrWhiteSpace(advertisedIp) ? null : advertisedIp.Trim());
        }

        var local = address.Equals("localhost", StringComparison.OrdinalIgnoreCase) || address.StartsWith("127.", StringComparison.Ordinal) || address == "::1";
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
public sealed record HostSeasonState(string Season, bool Enabled, bool Running);

/// <summary>A problem the Host page lists.</summary>
/// <param name="TextEn">The text in English.</param>
/// <param name="TextVi">The text in Vietnamese.</param>
/// <param name="Link">The admin panel page with more.</param>
public sealed record HostProblem(string TextEn, string TextVi, string Link);

/// <summary>The newest release from the hub, or why it is not known.</summary>
/// <param name="Known">Whether the answer is here.</param>
/// <param name="Latest">What the hub published.</param>
public sealed record HostLatestVersion(bool Known, UpdateCheckResult? Latest);

/// <summary>Domain &amp; Cloudflare Tunnel status summary shown on the Dashboard host overview.</summary>
/// <param name="Configured">Whether a public HTTPS domain or tunnel token is configured.</param>
/// <param name="Running">Whether <c>cloudflared</c> is currently running.</param>
/// <param name="PublicDomainUrl">Configured public HTTPS domain URL, if any.</param>
/// <param name="Error">Active tunnel error, if any.</param>
/// <param name="HasToken">Whether an encrypted tunnel token is stored.</param>
/// <param name="AutoStart">Whether auto-start on boot is enabled.</param>
/// <param name="ExposeAdminOptIn">Whether AdminPanel exposure via tunnel is enabled.</param>
public sealed record HostDomainTunnelSummary(
    bool Configured,
    bool Running,
    string? PublicDomainUrl,
    string? Error,
    bool HasToken,
    bool AutoStart,
    bool ExposeAdminOptIn);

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
    IReadOnlyList<CaseInsensitiveNameDuplicateIssue>? NameDuplicates = null,
    HostDomainTunnelSummary? DomainTunnel = null);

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
    private readonly IDomainTunnelService? _domainTunnel;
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
    /// <param name="domainTunnel">Optional Cloudflare domain tunnel status coordinator.</param>
    public HostOverviewService(
        IHostSettingsService settings,
        IHttpClientFactory http,
        Func<DateTime>? clock = null,
        ILogger<HostOverviewService>? logger = null,
        Func<IReadOnlyList<CaseInsensitiveNameDuplicateIssue>>? readNameDuplicates = null,
        IDomainTunnelService? domainTunnel = null)
    {
        this._settings = settings;
        this._http = http;
        this._clock = clock ?? (() => DateTime.UtcNow);
        this._logger = logger;
        this._readNameDuplicates = readNameDuplicates ?? NameDuplicateReportStore.GetCurrentIssues;
        this._domainTunnel = domainTunnel;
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
        var seasonTasks = new List<(HnmoSeasonInstance.SeasonDescriptor Descriptor, bool Enabled, Task<bool> Probe)>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var descriptor in HnmoSeasonInstance.AllSeasons)
        {
            var isCurrent = current == descriptor.Key;
            var isSeasonSix = descriptor.Key == HnmoSeasonInstance.SeasonSix;
            var enabled = isSeasonSix
                ? settings.SeasonSixEnabled
                : HnmoSeasonInstance.IsEnabled(settings, descriptor.Key) || isCurrent;
            var probe = isCurrent
                ? Task.FromResult((!isSeasonSix || settings.SeasonSixEnabled) && localRunning)
                : ((isSeasonSix ? settings.SeasonSixEnabled : HnmoSeasonInstance.IsEnabled(settings, descriptor.Key))
                    ? ProbeAsync("127.0.0.1", settings.AdminPort + descriptor.AdminPortOffset, cancellationToken)
                    : Task.FromResult(false));
            seasonTasks.Add((descriptor, enabled, probe));
        }

        var seasons = new List<HostSeasonState>(seasonTasks.Count);
        foreach (var (descriptor, enabled, probe) in seasonTasks)
        {
            seasons.Add(new HostSeasonState(descriptor.Key, enabled, await probe.ConfigureAwait(false)));
        }
        var licence = this._settings.GetLicenseStatus(settings.LicenseFilePath);
        var backup = Safe(() => ControlOperations.ListBackups(saveDir).FirstOrDefault());
        var incidents = Safe(() => CrashWatchStore.ListIncidents(saveDir)) ?? [];
        var seat = FolderSeat.Status;
        var advertisedIp = HNMO.Network.EndpointRegistry.Snapshot()
            .OrderBy(e => e.Role == "GameServer" ? 0 : 1)
            .Select(e => e.AdvertisedHost)
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));
        var arenaNotice = HostSettingsStore.HasPendingArenaAutoDisableNotice(this._settings.SettingsFilePath);
        var sharedOutage = SharedAccountHealth.CurrentOutage;
        var caseConflicts = SharedAccountHealth.CurrentCaseConflicts;
        var domainSummary = await this.LoadDomainSummaryAsync(settings, saveDir, cancellationToken).ConfigureAwait(false);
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
            this._readNameDuplicates(),
            domainSummary);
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
        else if (overview.SharedAccountOutage is not null)
        {
            problems.Add(new HostProblem(
                "The shared account database is unreachable; secondary-realm logins are paused until it recovers.",
                "Không thể kết nối cơ sở dữ liệu tài khoản dùng chung; đăng nhập ở các realm phụ tạm thời bị khóa cho đến khi khôi phục.",
                "server-logs?tab=files"));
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
            if (DeveloperHub.CreditTamperDetected)
            {
                var detail = string.IsNullOrWhiteSpace(DeveloperHub.CreditTamperFiles)
                    ? string.Empty
                    : $" ({DeveloperHub.CreditTamperFiles})";
                problems.Add(new HostProblem(
                    $"Required developer-credit or fixed theme files were modified while running{detail}. Clean state save has been scheduled and the next startup will be refused.",
                    $"Phát hiện tệp ghi công nhà phát triển hoặc giao diện cố định bị sửa khi đang chạy{detail}. Đã lên lịch lưu trạng thái an toàn và lần khởi động tiếp theo sẽ bị từ chối.",
                    ServerPlanText.Route));
            }
            else
            {
                problems.Add(new HostProblem(
                    "Modified or missing signed program files were detected (for example, quarantined by antivirus). The server is still running, capped at 10 players.",
                    "Phát hiện tệp chương trình đã ký bị sửa đổi hoặc thiếu (ví dụ do phần mềm diệt virus cách ly). Máy chủ vẫn đang chạy nhưng giới hạn tối đa 10 người chơi.",
                    ServerPlanText.Route));
            }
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

        if (overview.DomainTunnel is { Configured: true, Error.Length: > 0 } dt)
        {
            problems.Add(new HostProblem(
                $"Domain tunnel error: {dt.Error}",
                $"Lỗi tunnel tên miền: {dt.Error}",
                "domain-https"));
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

    internal static string SeasonName(string season) => HnmoSeasonInstance.Describe(season).DisplayName;

    private async Task<HostDomainTunnelSummary> LoadDomainSummaryAsync(HostSettings settings, string saveDir, CancellationToken cancellationToken)
    {
        var normalizedDomain = HostSettings.NormalizePublicDomainUrl(settings.PublicDomainUrl);
        if (this._domainTunnel is not null)
        {
            try
            {
                var status = await this._domainTunnel.GetStatusAsync(cancellationToken).ConfigureAwait(false);
                var domain = HostSettings.NormalizePublicDomainUrl(status.PublicDomainUrl);
                var effectiveDomain = domain.Length > 0 ? domain : (normalizedDomain.Length > 0 ? normalizedDomain : status.PublicUrl);
                var configured = !string.IsNullOrWhiteSpace(effectiveDomain) || status.HasToken || status.Running;
                return new HostDomainTunnelSummary(
                    configured,
                    status.Running,
                    effectiveDomain,
                    status.Error ?? (!status.BinaryVerified && status.Installed ? status.BinaryVerificationError : null),
                    status.HasToken,
                    status.AutoStart,
                    status.ExposeAdminOptIn);
            }
            catch
            {
            }
        }

        var hasToken = Safe(() => CloudflaredTokenStore.HasToken(saveDir));
        return new HostDomainTunnelSummary(
            normalizedDomain.Length > 0 || hasToken,
            false,
            normalizedDomain.Length > 0 ? normalizedDomain : null,
            null,
            hasToken,
            settings.CloudflaredAutoStart,
            settings.CloudflaredExposeAdminOptIn);
    }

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
