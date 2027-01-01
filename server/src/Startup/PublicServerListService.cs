// <copyright file="PublicServerListService.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Net.Http;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Keeps this host's entry in the public server list (when the host opted in) at the seasons which run and take players
/// now, not at those which are switched on.
/// </summary>
/// <remarks>
/// Every program of the folder (Season 6.3, Season 9, Arena, Classic 0.97d) has this service; the first season which runs
/// reports for all, so any of them takes over when Season 6.3 is off or doesn't run. When none runs, the entry is hidden and
/// keeps the host's short code; only the host's opt-out deletes it. Nothing is sent while the state, the settings or the
/// host's choice isn't known: the entry is neither renewed nor changed, and the list lets it go by itself.
/// </remarks>
internal sealed class PublicServerListService : BackgroundService
{
    /// <summary>The hub takes 12 reports an hour from a computer. These leave some for the stops.</summary>
    internal const int MaximumReportsPerHour = 8;

    /// <summary>All reports in an hour, with those which hide the entry at a stop.</summary>
    internal const int MaximumReportsPerHourWithStops = 10;

    /// <summary>The time between two looks at the state. A change counts when two looks in a row see the same.</summary>
    internal static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(15);

    /// <summary>The pause between two reports.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromMinutes(2);

    /// <summary>An unchanged entry is renewed after this time (the list keeps it for 90 minutes).</summary>
    internal static readonly TimeSpan RenewEvery = TimeSpan.FromHours(1);

    /// <summary>A hidden entry is renewed after this time (another host may take its short code after 30 days).</summary>
    internal static readonly TimeSpan RenewHiddenEvery = TimeSpan.FromDays(1);

    /// <summary>How long no season runs before the entry is hidden: a season which restarts gets this time.</summary>
    internal static readonly TimeSpan NothingRunsWait = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan FirstRetry = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(3);

    private readonly IServerProvider _servers;
    private readonly ILogger<PublicServerListService> _logger;
    private readonly string _season;
    private readonly Func<HostSettings, CancellationToken, Task<IReadOnlySet<string>?>> _readRunning;
    private readonly Func<DateTime> _utcNow;
    private readonly IHubFeatureGate? _featureGate;
    private readonly HttpClient? _client;
    private readonly string _statePath;

    private IReadOnlyList<string>? _seen;
    private DateTime _seenSince;
    private string? _sentDetails;
    private bool _failedDeletion;
    private int _failures;
    private DateTime _retryAt;

    /// <summary>Initializes a new instance of the <see cref="PublicServerListService"/> class.</summary>
    /// <param name="servers">The servers of this program.</param>
    /// <param name="logger">The logger.</param>
    public PublicServerListService(IServerProvider servers, ILogger<PublicServerListService> logger)
        : this(servers, logger, ReporterKey(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(), HnmoSeasonInstance.Current), (settings, token) => RunningSeasons.ReadAsync(settings, null, token), () => DateTime.UtcNow)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PublicServerListService"/> class for tests.</summary>
    /// <param name="servers">The servers of this program.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="season">The season of this program.</param>
    /// <param name="readRunning">Reads the seasons which run; <c>null</c>: not known.</param>
    /// <param name="utcNow">The time now (UTC).</param>
    /// <param name="featureGate">The feature gate.</param>
    /// <param name="client">The client for the hub.</param>
    /// <param name="statePath">The path of <c>hnmo-state.json</c>.</param>
    internal PublicServerListService(
        IServerProvider servers,
        ILogger<PublicServerListService> logger,
        string season,
        Func<HostSettings, CancellationToken, Task<IReadOnlySet<string>?>> readRunning,
        Func<DateTime> utcNow,
        IHubFeatureGate? featureGate = null,
        HttpClient? client = null,
        string? statePath = null)
    {
        this._servers = servers;
        this._logger = logger;
        this._season = season;
        this._readRunning = readRunning;
        this._utcNow = utcNow;
        this._featureGate = featureGate;
        this._client = client;
        this._statePath = statePath ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
    }

    /// <summary>What a look at the state did.</summary>
    internal enum LookResult
    {
        /// <summary>There is no entry, and none is due: not opted in, no season runs, or the hub is off.</summary>
        NoEntry,

        /// <summary>The state, the settings or the host's choice isn't known: nothing is sent.</summary>
        Unknown,

        /// <summary>The state changed just now, or no season runs since a moment: the next looks decide.</summary>
        Settling,

        /// <summary>Another program of the folder reports.</summary>
        OtherReports,

        /// <summary>The entry is right and not due for a renewal.</summary>
        UpToDate,

        /// <summary>A report is due, but the last one was a moment ago or failed, or there were many in this hour.</summary>
        Waiting,

        /// <summary>The entry was sent.</summary>
        Sent,

        /// <summary>The entry was hidden.</summary>
        Hidden,

        /// <summary>The entry was deleted.</summary>
        Deleted,

        /// <summary>The hub didn't take it.</summary>
        Failed,
    }

    /// <summary>
    /// Gets the key under which a program reports. The Shared Host carries the key of Season 6.3, but isn't that season:
    /// the season's own program reports, and the Shared Host only hides the entry when no season runs.
    /// </summary>
    /// <param name="isSharedHost">Whether the program is the Shared Host.</param>
    /// <param name="season">The season key of the program.</param>
    /// <returns>The key.</returns>
    internal static string ReporterKey(bool isSharedHost, string season)
        => isSharedHost ? HNMO.Persistence.SharedCoinRealm.SharedHostRealmId : season;

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.LeaveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The list must never hold up or break a stop.
            this._logger.LogDebug(ex, "The public server list wasn't told about the stop.");
        }
    }

    /// <summary>Looks at the state once and reports when it is due.</summary>
    /// <param name="cancellationToken">The program is stopping.</param>
    /// <returns>What was done.</returns>
    internal async Task<LookResult> LookAsync(CancellationToken cancellationToken)
    {
        if (DeveloperHub.Url.Length == 0)
        {
            return LookResult.NoEntry;
        }

        var state = DeveloperHub.ReadState();
        if (!HasEntry(state) && !DeveloperHub.ReadDirectoryOptIn(this._statePath).OptIn)
        {
            this._seen = null;
            return LookResult.NoEntry;
        }

        if (!DeveloperHub.TryReadDirectoryOptIn(this._statePath, out var choice))
        {
            return this.NotKnown();
        }

        if (!choice.OptIn)
        {
            this._seen = null;
            return await this.DeleteAsync(cancellationToken).ConfigureAwait(false);
        }

        // Missing or damaged settings say nothing about the seasons.
        if (HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) is not { IsOldCopy: false, IsFromMissingFile: false } settings)
        {
            return this.NotKnown();
        }

        var enabled = HnmoSeasonInstance.AllSeasons.Select(s => s.Key).Where(key => HnmoSeasonInstance.IsEnabled(settings, key)).ToList();
        IReadOnlyList<string> running = [];
        if (enabled.Count > 0)
        {
            if (await this._readRunning(settings, cancellationToken).ConfigureAwait(false) is not { } answer)
            {
                return this.NotKnown();
            }

            running = enabled.Where(answer.Contains).ToList();
        }

        var now = this._utcNow();
        if (this._seen is null || !this._seen.SequenceEqual(running))
        {
            this._seen = running;
            this._seenSince = now;
            return LookResult.Settling;
        }

        if (running.Count == 0)
        {
            if (!HasEntry(state))
            {
                return LookResult.NoEntry;
            }

            if (enabled.Count > 0 && now - this._seenSince < NothingRunsWait)
            {
                return LookResult.Settling;
            }
        }

        return running.Count == 0 || running[0] == this._season
            ? await this.ReportAsync(state, choice, settings, running, cancellationToken).ConfigureAwait(false)
            : LookResult.OtherReports;
    }

    /// <summary>
    /// This program stops: takes its season out of what is listed. The last one hides the entry; otherwise a program which
    /// still runs reports the rest.
    /// </summary>
    /// <param name="cancellationToken">The stop has to end now.</param>
    /// <returns>The task.</returns>
    internal async Task LeaveAsync(CancellationToken cancellationToken)
    {
        if (DeveloperHub.Url.Length == 0 || !DeveloperHub.ReadState().DirectoryListed)
        {
            return;
        }

        var isLast = false;
        DeveloperHub.ChangeState(s =>
        {
            if (s.DirectorySeasons.Remove(this._season))
            {
                isLast = s.DirectorySeasons.Count == 0;
                s.DirectorySyncedUtc = null;
            }
        });
        if (!isLast
            || !DeveloperHub.TryReadDirectoryOptIn(this._statePath, out var choice)
            || HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) is not { IsOldCopy: false, IsFromMissingFile: false } settings
            || !this.MayReport(DeveloperHub.ReadState(), MaximumReportsPerHourWithStops))
        {
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(StopLimit);
        await DeveloperHub.SyncDirectoryAsync(this.CreateEntry(choice, settings, []), this._featureGate, this._client, limit.Token, this._utcNow()).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (DeveloperHub.Url.Length == 0)
        {
            return;
        }

        try
        {
            while (true)
            {
                await Task.Delay(LookEvery, stoppingToken).ConfigureAwait(false);
                try
                {
                    await this.LookAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    this._logger.LogDebug(ex, "The public server list wasn't checked.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    private static bool HasEntry(DeveloperHubState state) => state.DirectoryListed || state.DirectoryHidden;

    private LookResult NotKnown()
    {
        this._seen = null;
        return LookResult.Unknown;
    }

    private async Task<LookResult> ReportAsync(
        DeveloperHubState state,
        (bool OptIn, string TunnelUrl, string Label) choice,
        HostSettings settings,
        IReadOnlyList<string> running,
        CancellationToken cancellationToken)
    {
        var now = this._utcNow();
        var entry = this.CreateEntry(choice, settings, running);
        var details = string.Join('\n', entry.ConnectUrl, entry.Name, entry.Code);
        var isHidden = running.Count == 0;
        var sinceLast = state.DirectorySyncedUtc is { } last && now >= last ? now - last : TimeSpan.MaxValue;
        if (isHidden
                ? !state.DirectoryListed && sinceLast < RenewHiddenEvery
                : HasEntry(state) && state.DirectorySeasons.SequenceEqual(running) && details == this._sentDetails && sinceLast < RenewEvery)
        {
            return LookResult.UpToDate;
        }

        if (sinceLast < Pause || this.IsRetryLater(isDeletion: false) || !this.MayReport(state, MaximumReportsPerHour))
        {
            return LookResult.Waiting;
        }

        entry = entry with
        {
            OnlinePlayers = LicensedPlayerLimit.TotalCount,
            MaxPlayers = LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow),
        };
        var result = await DeveloperHub.SyncDirectoryAsync(entry, this._featureGate, this._client, cancellationToken, now).ConfigureAwait(false);
        if (result.Ok)
        {
            this._failures = 0;
            this._sentDetails = details;
            return isHidden ? LookResult.Hidden : LookResult.Sent;
        }

        if (cancellationToken.IsCancellationRequested && !isHidden)
        {
            // The hub may have taken it although the program stopped waiting: the stop hides it (LeaveAsync).
            DeveloperHub.ChangeState(s =>
            {
                s.DirectoryListed = true;
                s.DirectorySeasons = [.. running];
            });
        }

        return this.Failed(result, isDeletion: false);
    }

    private async Task<LookResult> DeleteAsync(CancellationToken cancellationToken)
    {
        // Not limited like the reports: the host's choice counts at once, and the hub doesn't count it.
        if (this.IsRetryLater(isDeletion: true))
        {
            return LookResult.Waiting;
        }

        var result = await DeveloperHub.SyncDirectoryAsync(new DeveloperHub.DirectorySyncInput(false, string.Empty, string.Empty), this._featureGate, this._client, cancellationToken, this._utcNow()).ConfigureAwait(false);
        if (!result.Ok)
        {
            return this.Failed(result, isDeletion: true);
        }

        this._failures = 0;
        this._sentDetails = null;
        return LookResult.Deleted;
    }

    private DeveloperHub.DirectorySyncInput CreateEntry((bool OptIn, string TunnelUrl, string Label) choice, HostSettings settings, IReadOnlyList<string> running)
    {
        var connectUrl = !string.IsNullOrWhiteSpace(choice.TunnelUrl)
            ? choice.TunnelUrl
            : (!string.IsNullOrWhiteSpace(settings.PublicAddress) ? $"https://{settings.PublicAddress.Trim()}" : string.Empty);
        if (!TryResolvePublicServerName(settings, out var name) || !IsPublicDirectoryUrl(connectUrl))
        {
            return new DeveloperHub.DirectorySyncInput(
                OptIn: false,
                Name: string.Empty,
                ConnectUrl: string.Empty,
                Code: null,
                Seasons: []);
        }

        return new DeveloperHub.DirectorySyncInput(
            OptIn: choice.OptIn,
            Name: name,
            ConnectUrl: connectUrl,
            Code: string.IsNullOrWhiteSpace(choice.Label) ? null : choice.Label,
            Seasons: running);
    }

    /// <summary>
    /// Validates a host's server name for the public directory: must pass <see cref="HostSettingsValidator.ValidateBrand"/>,
    /// must not be the default name, and must not be the computer's hostname.
    /// </summary>
    internal static bool TryResolvePublicServerName(HostSettings settings, out string name)
    {
        name = HostBrandSettings.SanitizeName(settings.Brand?.Name);
        if (name.Length == 0
            || string.Equals(name, GameNameConfiguration.DefaultName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            || HostSettingsValidator.ValidateBrand(settings.Brand, requireName: true).Count > 0)
        {
            name = string.Empty;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Returns <c>true</c> only for a public <c>https://</c> URL (rejecting HTTP, credentials, localhost,
    /// private/loopback IPs, Tailscale CGNAT <c>100.64.0.0/10</c>, and GitHub hosts).
    /// </summary>
    internal static bool IsPublicDirectoryUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var host = uri.Host.Trim().ToLowerInvariant();
        if (host.Length == 0
            || host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
            || host.Contains("github.com", StringComparison.Ordinal))
        {
            return false;
        }

        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            return !HostSettingsValidator.IsPrivateOrLoopbackAddress(ip)
                && !HostSettingsValidator.IsTailscaleIpv4(ip);
        }

        return true;
    }

    private bool MayReport(DeveloperHubState state, int maximumPerHour)
    {
        var now = this._utcNow();
        return (state.DirectoryNextUtc is not { } next || now >= next || next - now > TimeSpan.FromDays(1))
            && state.DirectoryCallsUtc.Count(t => t <= now && now - t < TimeSpan.FromHours(1)) < maximumPerHour;
    }

    private bool IsRetryLater(bool isDeletion) => this._failures > 0 && this._failedDeletion == isDeletion && this._utcNow() < this._retryAt;

    private LookResult Failed(DeveloperHub.DirectorySyncResult result, bool isDeletion)
    {
        if (this._failedDeletion != isDeletion)
        {
            this._failures = 0;
        }

        this._failedDeletion = isDeletion;
        this._failures++;

        // Nothing was sent without an address or a request: the host may complete it at any time.
        var wait = result.Status is "no-request" or "invalid-url" or "off"
            ? Pause
            : TimeSpan.FromTicks(Math.Min(FirstRetry.Ticks << Math.Min(this._failures - 1, 10), RenewEvery.Ticks));
        this._retryAt = this._utcNow() + wait;
        this._logger.LogDebug("The public server list wasn't updated ({Status}); the next try is in {Wait}.", result.Status, wait);
        return LookResult.Failed;
    }
}
