// <copyright file="DeveloperHubWeeklyService.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends the server's weekly report to the HNMO developer's hub (owner's choice, 2026-11-20): once a week, with the
/// bug reports the server's owner forwarded, the licence, version, system, uptime, players (the most at once against the
/// limit, accounts and characters), crashes, the file check and the features on. Never player accounts, e-mails or IPs.
/// It also fetches a licence the developer issued for this server's request or gave its linked account, and goes back to the free limit when the
/// developer withdrew the licence. Once, at the first setup, it sends the first-setup report (<see cref="HostSetupReport"/>).
/// </summary>
internal sealed class DeveloperHubWeeklyService : BackgroundService
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);

    private readonly IServerProvider _servers;
    private readonly IHostLicenseProvider _licences;
    private readonly ILogger<DeveloperHubWeeklyService> _logger;
    private readonly Func<bool> _isPrimaryHub;
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private string? _heartbeatFailure;

    /// <summary>Initializes a new instance of the <see cref="DeveloperHubWeeklyService"/> class.</summary>
    /// <param name="servers">The servers of this program.</param>
    /// <param name="licences">The licence provider.</param>
    /// <param name="logger">The logger.</param>
    public DeveloperHubWeeklyService(IServerProvider servers, IHostLicenseProvider licences, ILogger<DeveloperHubWeeklyService> logger)
        : this(servers, licences, logger, isPrimaryHub: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DeveloperHubWeeklyService"/> class for tests.</summary>
    /// <param name="servers">The servers of this program.</param>
    /// <param name="licences">The licence provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="isPrimaryHub">Optional override determining whether this instance owns folder-wide hub tasks.</param>
    internal DeveloperHubWeeklyService(IServerProvider servers, IHostLicenseProvider licences, ILogger<DeveloperHubWeeklyService> logger, Func<bool>? isPrimaryHub)
    {
        this._servers = servers;
        this._licences = licences;
        this._logger = logger;
        this._isPrimaryHub = isPrimaryHub ?? IsPrimaryHubInstance;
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
            await Task.Delay(FirstWait, stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                await this.RunHourlyTickAsync().ConfigureAwait(false);
                await Task.Delay(Every, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    /// <summary>Runs one hourly tick: primary-hub reporting only when primary, plus Custom Modules refresh for every season.</summary>
    internal async Task<bool> RunHourlyTickAsync(
        HNMO.GameLogic.CustomModules.CustomModulesPackStore? packStore = null,
        HttpClient? customModulesHttp = null,
        IReadOnlyList<byte[]>? customModulesPublicKeysPem = null,
        DateTimeOffset? nowUtc = null,
        IReadOnlyDictionary<string, bool>? overridePolicySwitches = null,
        string? realmKeyOverride = null)
    {
        var ranPrimary = await this.RunOnceIfPrimaryAsync().ConfigureAwait(false);
        await this.RefreshCustomModulesForCurrentSeasonAsync(
            packStore,
            customModulesHttp,
            customModulesPublicKeysPem,
            nowUtc,
            overridePolicySwitches,
            realmKeyOverride).ConfigureAwait(false);
        return ranPrimary;
    }

    /// <summary>Evaluates folder-wide primary ownership for this tick and runs reports only when active primary.</summary>
    internal async Task<bool> RunOnceIfPrimaryAsync()
    {
        if (!this._isPrimaryHub() || DeveloperHub.Url.Length == 0)
        {
            return false;
        }

        await this.RunOnceAsync().ConfigureAwait(false);
        return true;
    }

    private static bool IsPrimaryHubInstance()
        => HnmoSeasonInstance.IsPrimaryHubInstance(
            HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)));

    private static DateTime? TryStartTime()
    {
        try
        {
            return Process.GetCurrentProcess().StartTime.ToUniversalTime();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Refreshes Custom Modules pack for the current season process regardless of primary-hub ownership.</summary>
    internal async Task RefreshCustomModulesForCurrentSeasonAsync(
        HNMO.GameLogic.CustomModules.CustomModulesPackStore? packStore = null,
        HttpClient? httpClient = null,
        IReadOnlyList<byte[]>? publicKeysPem = null,
        DateTimeOffset? nowUtc = null,
        IReadOnlyDictionary<string, bool>? overridePolicySwitches = null,
        string? realmKeyOverride = null)
    {
        if (DeveloperHub.Url.Length == 0)
        {
            return;
        }

        try
        {
            if (Path.GetDirectoryName(DeveloperHub.StateFile) is { Length: > 0 } saveDir)
            {
                var realmKey = string.IsNullOrWhiteSpace(realmKeyOverride) ? HnmoSeasonInstance.Current : HnmoSeasonInstance.Parse(realmKeyOverride);
                var store = packStore ?? HNMO.GameLogic.CustomModules.CustomModulesPackStore.SharedDefault;
                await store
                    .InitializeForSeasonAsync(saveDir, realmKey, realmKey, httpClient, overrideTrustedKeys: publicKeysPem, nowUtc: nowUtc, overridePolicySwitches: overridePolicySwitches)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // Nothing of an optional pack may end this service: an error which leaves it would stop the whole season.
            this._logger.LogWarning(ex, "Custom modules refresh skipped.");
        }
    }

    private async Task RunOnceAsync()
    {
        // Re-evaluate primary hub dynamically on every tick so disabling S6 at runtime promotes S9 without restart (N5).
        if (!this._isPrimaryHub() || DeveloperHub.Url.Length == 0)
        {
            return;
        }

        try
        {
            var now = DateTime.UtcNow;

            if (DeveloperHub.IsRequestCheckDue(now))
            {
                await this.FetchLicenceAsync().ConfigureAwait(false);
            }

            if (DeveloperHub.IsHeartbeatDue(now))
            {
                try
                {
                    await this.SendLicenceHeartbeatAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // The reports below don't depend on it; it is tried again in an hour.
                    this._logger.LogWarning(ex, "HNMO developer hub: the server plan couldn't be confirmed this time.");
                }
            }

            if (DeveloperHub.IsHostAgreementDue(now))
            {
                await DeveloperHub.SendHostAgreementsAsync(now).ConfigureAwait(false);
            }

            var state = DeveloperHub.ReadState();
            if (state.SetupReportedUtc is null && (state.SetupTriedUtc is not { } setupTried || now - setupTried >= TimeSpan.FromHours(6)))
            {
                await this.SendSetupAsync().ConfigureAwait(false);
                state = DeveloperHub.ReadState();
            }

            if (IsBugsDue(state, now))
            {
                var maxBugs = Math.Max(1, state.Reports?.BugsPerDay ?? DeveloperHub.DefaultBugsPerDay);
                await this.SendBugsAsync(maxBugs).ConfigureAwait(false);
                state = DeveloperHub.ReadState();
            }

            if (IsWeeklyDue(state, now))
            {
                await this.SendWeeklyAsync(state.LastWeeklyUtc).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "HNMO developer hub: the weekly report wasn't sent.");
        }
    }

    private async Task FetchLicenceAsync()
    {
        // An answered request is asked about again for a renewal; its older licence never replaces a better one in use.
        var isAnswered = DeveloperHub.ReadState().Request is { Status: "issued" };
        var (status, licence) = await DeveloperHub.FetchLicenceAsync().ConfigureAwait(false);
        if (status == "issued" && licence is not null)
        {
            HubLicenceInstaller.Install(licence, this._licences, this._logger, keepBetter: isAnswered);
        }
    }

    internal async Task<DeveloperHub.LicenceHeartbeatResult> SendLicenceHeartbeatAsync(HttpClient? client = null, bool? hasRealMachineIdOverride = null)
    {
        var result = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride).ConfigureAwait(false);
        this.LogHeartbeatFailure(result);
        if (result.Verified && !string.IsNullOrWhiteSpace(result.MigratedLicence))
        {
            await this.InstallMigratedLicenceAsync(result).ConfigureAwait(false);
        }

        if (result.Verified)
        {
            LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
            if (result.WithdrawnExtras)
            {
                this._logger.LogWarning("HNMO developer hub: paid extras on this server's licence were withdrawn; running with the Community plan's {Players}-player limit and all features.", LicensedPlayerLimit.DefaultMaximum);
            }
            else if (result.ConcurrentFlag)
            {
                this._logger.LogWarning("HNMO developer hub: this licence appears to be running in more than one place at the same time ({Observed}/{Allowed}). Nothing has been stopped.", result.ObservedConcurrentBoots, result.AllowedConcurrentBoots);
            }
        }

        return result;
    }

    /// <summary>One line when the plan can't be confirmed, another only when the reason changes. Never an address or the hub's own text.</summary>
    private void LogHeartbeatFailure(DeveloperHub.LicenceHeartbeatResult result)
    {
        var reason = result switch
        {
            { Verified: true } or { Error: "free-or-hub-off" } => null,
            { Sent: false, Error: "missing-licence-id-or-machine" or "proof-key-unavailable" } => result.Error,
            { Sent: false } => "no connection",
            { Status: { } status } => status,
            _ when result.Error.Length <= 40 && result.Error.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') => result.Error,
            _ => "refused",
        };
        if (reason == this._heartbeatFailure)
        {
            return;
        }

        this._heartbeatFailure = reason;
        if (reason is not null)
        {
            this._logger.LogWarning("HNMO developer hub: the server plan couldn't be confirmed ({Reason}); it is tried again every hour.", reason);
        }
        else if (result.Verified)
        {
            this._logger.LogInformation("HNMO developer hub: the server plan can be confirmed again.");
        }
    }

    /// <summary>Installs the replacement of a licence bound to the old computer-name id; only then the old binding ends.</summary>
    private async Task InstallMigratedLicenceAsync(DeveloperHub.LicenceHeartbeatResult result)
    {
        var migrated = result.MigratedLicence!;
        try
        {
            var installed = HubLicenceInstaller.Install(migrated, this._licences, this._logger);
            if (installed is { IsValid: true } || !DeveloperHub.MayReplace(DeveloperHub.LicenceFile, migrated))
            {
                DeveloperHub.ConfirmLegacyMove(result);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "HNMO developer hub: the replacement licence couldn't be saved; the current one stays in use.");
        }
    }

    private async Task SendSetupAsync()
    {
        var contexts = this._servers.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).ToList();
        var settings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var saveDir = Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? AppContext.BaseDirectory;
        var (ok, error) = await DeveloperHub.SendSetupAsync(HostSetupReport.Build(contexts, settings, saveDir)).ConfigureAwait(false);
        if (ok)
        {
            this._logger.LogInformation("HNMO developer hub: the first-setup report was sent.");
        }
        else
        {
            this._logger.LogInformation("HNMO developer hub: the first-setup report wasn't taken ({Error}); it is tried again later.", error);
        }
    }

    internal static bool IsBugsDue(DeveloperHubState state, DateTime now)
    {
        if (state.BugsNextUtc is { } next && now < next)
        {
            return false;
        }

        var bugHours = Math.Max(1, state.Reports?.BugHours ?? DeveloperHub.DefaultBugHours);
        var due = state.LastBugsUtc is not { } last || now - last >= TimeSpan.FromHours(bugHours);
        var triedLately = state.BugsNextUtc is null && state.LastBugsTryUtc is { } tried && now - tried < TimeSpan.FromHours(Math.Min(6, bugHours));
        return due && !triedLately;
    }

    internal static bool IsWeeklyDue(DeveloperHubState state, DateTime now)
    {
        if (state.WeeklyNextUtc is { } next && now < next)
        {
            return false;
        }

        var minDays = Math.Max(1, state.Reports?.WeeklyMinDays ?? DeveloperHub.WeeklyDays);
        var due = state.LastWeeklyUtc is not { } last || now - last >= TimeSpan.FromDays(minDays);
        var triedLately = state.WeeklyNextUtc is null && state.LastWeeklyTryUtc is { } tried && now - tried < TimeSpan.FromHours(6);
        return due && !triedLately;
    }

    internal async Task SendBugsAsync(int maxBugs, HttpClient? client = null)
    {
        var first = this._servers.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).FirstOrDefault();
        var bugReports = first is null ? null : BugReportsPlugIn.Get(first);
        var queued = bugReports?.QueuedForDeveloper(maxBugs) ?? [];
        if (queued.Count == 0)
        {
            return;
        }

        var bugs = new JsonArray();
        foreach (var (_, message) in queued)
        {
            bugs.Add(message);
        }

        var payload = new JsonObject { ["bugs"] = bugs };
        var (ok, acceptedCount, error) = await DeveloperHub.SendBugsAsync(payload, client).ConfigureAwait(false);
        if (ok)
        {
            if (acceptedCount > 0)
            {
                bugReports?.MarkSentToDeveloper(queued.Take(acceptedCount).Select(q => q.Id).ToList());
            }

            this._logger.LogInformation("HNMO developer hub: {Accepted}/{Sent} forwarded bug reports taken.", acceptedCount, queued.Count);
        }
        else
        {
            this._logger.LogInformation("HNMO developer hub: forwarded bug reports weren't taken ({Error}); queued reports stay for later.", error);
        }
    }

    internal async Task SendWeeklyAsync(DateTime? since, HttpClient? client = null)
    {
        var enforcedLimit = LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
        var contexts = this._servers.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).ToList();
        var first = contexts.FirstOrDefault();
        var settings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var saveDir = Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? AppContext.BaseDirectory;

        int accounts = 0, characters = 0;
        if (first is not null)
        {
            try
            {
                using var context = first.PersistenceContextProvider.CreateNewPlayerContext(first.Configuration);
                var statistics = await context.GetAccountStatisticsAsync(DateTime.UtcNow.AddDays(-7)).ConfigureAwait(false);
                (accounts, characters) = (statistics.AccountCount, statistics.CharacterCount);
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "HNMO developer hub: the account numbers couldn't be read.");
            }
        }

        var crashes = CrashWatchStore.ListIncidents(saveDir).Count(i => since is null || i.OccurredAtUtc.UtcDateTime > since);
        var online = LicensedPlayerLimit.TotalCount;
        var plugins = new JsonArray();
        if (first is not null)
        {
            var known = first.PlugInManager.KnownPlugInTypes.ToDictionary(t => t.GUID, t => t.Name);
            foreach (var name in first.Configuration.PlugInConfigurations.Where(c => c.IsActive).Select(c => known.GetValueOrDefault(c.TypeId)).OfType<string>().Order())
            {
                plugins.Add(name);
            }
        }

        var bugReports = first is null ? null : BugReportsPlugIn.Get(first);
        var queued = bugReports?.QueuedForDeveloper() ?? [];
        var autoErrors = AutoErrorOutbox.ReadPending();
        var bugs = new JsonArray();
        foreach (var (_, message) in queued)
        {
            bugs.Add(message);
        }

        var weekly = new JsonObject
        {
            ["buildStamp"] = HnmoBuildStamp.Resolve(),
            ["os"] = RuntimeInformation.OSDescription,
            ["uptimeHours"] = (int)(DateTime.UtcNow - (TryStartTime() ?? this._startedUtc)).TotalHours,
            ["players"] = new JsonObject
            {
                ["peak"] = DeveloperHub.TakePeak(online),
                ["limit"] = enforcedLimit,
                ["online"] = online,
                ["accounts"] = accounts,
                ["characters"] = characters,
                ["graceStarted"] = DeveloperHub.ReadState().GraceStartedUtc?.ToString("O"),
            },
            ["health"] = new JsonObject { ["crashes"] = crashes, ["errors"] = DeveloperHub.TakeErrors(), ["integrity"] = DeveloperHub.Integrity },
            ["features"] = new JsonObject
            {
                ["season6"] = settings?.SeasonSixEnabled ?? true,
                ["season9"] = settings?.SeasonNineEnabled == true,
                ["arena"] = settings?.ArenaEnabled == true,
                ["classic"] = settings?.ClassicEnabled == true,
                ["expRate"] = settings?.SeasonSixEnabled == false || first is null ? 0 : (int)Math.Round(first.Configuration.ExperienceRate),
                ["dropRate"] = 0,
                ["plugins"] = plugins,
            },
            ["bugs"] = bugs,
            ["autoErrors"] = new JsonArray(autoErrors.Select(report => (JsonNode?)report.Message).ToArray()),
        };

        // The MU's name and its host (owner, 2026-11-21: the console shows every server by them).
        var hubState = DeveloperHub.ReadState();
        weekly["game"] = new JsonObject { ["name"] = first is null ? string.Empty : HostSetupReport.GameName(first) };
        weekly["host"] = new JsonObject { ["name"] = hubState.HostName, ["contact"] = hubState.HostContact };
        var (ok, withdrawn, error) = await DeveloperHub.SendWeeklyAsync(weekly, client, accepted => AutoErrorOutbox.MarkAccepted(autoErrors, accepted)).ConfigureAwait(false);
        LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
        if (!ok)
        {
            this._logger.LogInformation("HNMO developer hub: the weekly report wasn't taken ({Error}); it is tried again later.", error);
            return;
        }

        bugReports?.MarkSentToDeveloper(queued.Select(q => q.Id).ToList());
        this._logger.LogInformation("HNMO developer hub: the weekly report was sent ({Bugs} bug reports).", queued.Count);
        if (withdrawn)
        {
            this._logger.LogWarning("HNMO developer hub: the developer withdrew this server's licence; up to {Players} players at once now.", LicensedPlayerLimit.DefaultMaximum);
        }
    }
}
