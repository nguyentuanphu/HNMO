// Wires the host update flow (HostUpdateService.cs) into the launcher: its settings, its trust, its clock and its
// control endpoints. The test switches (a shifted clock, an extra signing key, a short step) exist only in a Debug build:
// a Release launcher (every package) never reads them.
using HNMO.Interfaces;

/// <summary>Builds and maps the host update flow.</summary>
internal static class HostUpdateWiring
{
    /// <summary>Debug only: the instant (ISO 8601) the flow's clock starts at.</summary>
    public const string TestClockVariable = "HNMO_TEST_HOST_UPDATE_CLOCK";

    /// <summary>Debug only: how many times faster than real time the flow's clock runs.</summary>
    public const string TestSpeedVariable = "HNMO_TEST_HOST_UPDATE_SPEED";

    /// <summary>Debug only: the seconds between two steps.</summary>
    public const string TestStepVariable = "HNMO_TEST_HOST_UPDATE_STEP_SECONDS";

    /// <summary>Debug only: a PEM file with one more key trusted for the latest file (a throwaway test key).</summary>
    public const string TestKeyVariable = "HNMO_TEST_LATEST_KEY_FILE";

    /// <summary>
    /// Debug only: the address of a stub that stands for the updater (the end-to-end test): the preparation POSTs
    /// &lt;address&gt;/prepare, the install &lt;address&gt;/install; 200 is ok, 403 a refusal, 204 no offer yet.
    /// </summary>
    public const string TestUpdaterVariable = "HNMO_TEST_HOST_UPDATE_UPDATER";

    /// <summary>The host's quiet time and timezone from the live host settings.</summary>
    /// <param name="settingsPath">The settings file.</param>
    /// <returns>The quiet time and the zone.</returns>
    public static (TimeOnly Quiet, TimeZoneInfo Zone) ReadSettings(string settingsPath)
    {
        var settings = HostSettingsStore.TryLoad(settingsPath);
        return (HostUpdatePlanner.QuietTimeOrDefault(settings?.HostUpdateQuietTime), HostSettings.ResolveTimeZone(settings?.TimeZoneId));
    }

    /// <summary>
    /// Resolves all AdminPanel URLs for host update operations, putting the pinned Shared Host (or floating primary) first
    /// followed by enabled playable realms (split s6 at +4, s9 at +1, arena at +2, classic at +3 in Shared Host mode).
    /// </summary>
    internal static IReadOnlyList<string> ResolveAdminUrls(
        LauncherOptions options,
        HostSettings? live,
        bool? standaloneSharedHostOverride = null,
        string? primarySeason = null)
    {
        var topology = ResolveTopology(options, live, standaloneSharedHostOverride, primarySeason);
        string AtPort(int port) => new UriBuilder(options.AdminUrl) { Port = port }.Uri.ToString().TrimEnd('/');

        var urls = new List<string>(5);
        if (topology.StandaloneSharedHostMode)
        {
            urls.Add(AtPort(topology.PrimaryAdminPort));
            foreach (var realm in topology.Realms)
            {
                urls.Add(AtPort(realm.AdminPort));
            }
        }
        else
        {
            if (topology.Realms.Count > 0)
            {
                var ordered = topology.Realms
                    .OrderBy(r => r.AdminPort == topology.PrimaryAdminPort ? 0 : 1)
                    .ToArray();
                foreach (var realm in ordered)
                {
                    urls.Add(AtPort(realm.AdminPort));
                }
            }
        }

        return urls;
    }

    /// <summary>
    /// Resolves playable realm AdminPanel URLs in safe player-save/notice order (Arena first, then Classic, S9, S6).
    /// Returns empty in 0-season Shared Host mode.
    /// </summary>
    internal static IReadOnlyList<string> ResolveRealmNoticeUrls(
        LauncherOptions options,
        HostSettings? live,
        bool? standaloneSharedHostOverride = null)
    {
        var topology = ResolveTopology(options, live, standaloneSharedHostOverride);
        string AtPort(int port) => new UriBuilder(options.AdminUrl) { Port = port }.Uri.ToString().TrimEnd('/');
        return UpdateApplier.OrderRealmsForStop(topology.Realms)
            .Select(r => AtPort(r.AdminPort))
            .ToArray();
    }

    /// <summary>
    /// Resolves the primary/Shared Host AdminPanel URL for host update activity log recording.
    /// </summary>
    internal static string ResolvePrimaryLogAdminUrl(
        LauncherOptions options,
        HostSettings? live,
        bool? standaloneSharedHostOverride = null,
        string? primarySeason = null)
    {
        var topology = ResolveTopology(options, live, standaloneSharedHostOverride, primarySeason);
        return new UriBuilder(options.AdminUrl) { Port = topology.PrimaryAdminPort }.Uri.ToString().TrimEnd('/');
    }

    internal static UpdateApplier.HostPortTopology ResolveTopology(
        LauncherOptions options,
        HostSettings? live,
        bool? standaloneSharedHostOverride = null,
        string? primarySeason = null)
    {
        var fallbackAdminPort = Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) && u.Port > 0 ? u.Port : 8095;
        var effective = live ?? new HostSettings
        {
            AdminPort = fallbackAdminPort,
            ConnectServerPort = options.ConnectServerPort,
            DatabasePort = options.DatabasePort,
            StandaloneSharedHostMode = options.StandaloneSharedHostMode,
            SeasonSixEnabled = options.SeasonSixEnabled,
            SeasonNineEnabled = options.SeasonNineEnabled,
            ArenaEnabled = options.ArenaEnabled,
            ClassicEnabled = options.ClassicEnabled,
        };
        return UpdateApplier.ResolveHostPortTopology(effective, fallbackAdminPort, standaloneSharedHostOverride, seasonNineDataAvailable: options.SeasonNineDataAvailable, primarySeason: primarySeason);
    }

    /// <summary>Creates the service and maps its endpoints; it starts once the web app runs.</summary>
    /// <param name="app">The web app.</param>
    /// <param name="updater">The updater.</param>
    /// <param name="options">The launcher options.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="hasHostToken">Checks the host secret of a request.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The service.</returns>
    public static HostUpdateService Map(WebApplication app, HnmoUpdater updater, LauncherOptions options, string saveDir, Func<HttpContext, bool> hasHostToken, ILogger logger)
    {
        var settingsPath = string.IsNullOrWhiteSpace(options.SettingsFilePath) ? Path.Combine(saveDir, HostSettingsStore.FileName) : options.SettingsFilePath;
        var clients = app.Services.GetRequiredService<IHttpClientFactory>();
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

        // The launcher knows which season runs; a season can be on and stay off.
        string? PrimarySeason() => app.Services.GetService<GameLauncher>()?.PrimarySeason;
        IReadOnlyList<string> AdminUrls() => ResolveAdminUrls(options, HostSettingsStore.TryLoad(settingsPath), primarySeason: PrimarySeason());
        IReadOnlyList<string> RealmNoticeUrls() => ResolveRealmNoticeUrls(options, HostSettingsStore.TryLoad(settingsPath));
        string PrimaryLogUrl() => ResolvePrimaryLogAdminUrl(options, HostSettingsStore.TryLoad(settingsPath), primarySeason: PrimarySeason());

        var trust = UpdateTrust.Embedded;
        TimeProvider time = TimeProvider.System;
        var step = TimeSpan.FromSeconds(30);
#if DEBUG
        if (Environment.GetEnvironmentVariable(TestKeyVariable) is { Length: > 0 } keyFile && File.Exists(keyFile))
        {
            trust = new UpdateTrust(trust.Keys.Values.Append(File.ReadAllBytes(keyFile)), trust.Revoked);
            logger.LogWarning("Host update: TEST key {File} is trusted for the latest file (Debug build).", keyFile);
        }

        if (Environment.GetEnvironmentVariable(TestClockVariable) is { Length: > 0 } clock && DateTimeOffset.TryParse(clock, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var start))
        {
            var speed = double.TryParse(Environment.GetEnvironmentVariable(TestSpeedVariable), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 1;
            time = new ShiftedTimeProvider(start, speed);
            logger.LogWarning("Host update: TEST clock from {Start} at {Speed}x (Debug build).", start, speed);
        }

        if (int.TryParse(Environment.GetEnvironmentVariable(TestStepVariable), out var seconds) && seconds > 0)
        {
            step = TimeSpan.FromSeconds(seconds);
        }
#endif

        var http = clients.CreateClient();
        IHostUpdateActions actions = new LauncherHostUpdateActions(
            updater,
            saveDir,
            AdminUrls,
            options.HostSetupToken,
            http,
            () => updater.Start(() =>
            {
                logger.LogInformation("Stopping HNMO for the update (host update flow).");
                app.Services.GetService<GameLauncher>()?.MarkStopForUpdate();
                lifetime.StopApplication();
                return Task.CompletedTask;
            }),
            () => ReadSettings(settingsPath).Zone,
            logger,
            RealmNoticeUrls,
            PrimaryLogUrl);
#if DEBUG
        if (Environment.GetEnvironmentVariable(TestUpdaterVariable) is { Length: > 0 } stub && actions is LauncherHostUpdateActions real)
        {
            actions = new StubUpdaterActions(real, stub, http);
            logger.LogWarning("Host update: TEST updater stub at {Stub} (Debug build).", stub);
        }
#endif
        var service = new HostUpdateService(
            saveDir,
            actions,
            token => LatestReleaseFile.Url is { Length: > 0 } url
                ? LatestReleaseFile.FetchAsync(clients.CreateClient(HnmoUpdater.DownloadClientName), url, trust, token)
                : Task.FromResult<(LatestRelease?, string?)>((null, "update checks are off on this server")),
            () => ReadSettings(settingsPath),
            time,
            logger,
            () =>
            {
                var topology = ResolveTopology(options, HostSettingsStore.TryLoad(settingsPath));
                return (topology.StandaloneSharedHostMode, topology.Realms.Count > 0);
            },
            token =>
            {
                var updateCheckUrl = DeveloperHubAddress.UpdateCheck;
                if (string.IsNullOrWhiteSpace(updateCheckUrl))
                {
                    return Task.FromResult<(LatestRelease?, string?, bool)>((null, null, false));
                }

                var hostLink = TunnelEndpoints.ReadSignedHostReceipt(saveDir);
                if (hostLink is null)
                {
                    return Task.FromResult<(LatestRelease?, string?, bool)>((null, null, false));
                }

                var licenceText = updater.ReadLicenceText();
                var hasLicence = !string.IsNullOrWhiteSpace(licenceText);
                var body = HnmoUpdater.BuildUpdateCheckBody(
                    HostMachineIdentity.MachineId,
                    HostMachineIdentity.LegacyMachineId,
                    updater.ReadBuildStamp(),
                    HnmoUpdater.CurrentHostTarget(),
                    hasLicence ? HnmoUpdater.ReadLicenceId(licenceText!) : null,
                    hasLicence ? Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(licenceText!)) : null,
                    hostLink,
                    actions.CurrentVersion);
                return LatestReleaseFile.FetchTrialAsync(http, updateCheckUrl, body, trust, actions.CurrentVersion, token);
            });

        app.MapGet("/api/control/host-update", (HttpContext ctx) => hasHostToken(ctx) ? Results.Ok(service.View()) : Results.StatusCode(StatusCodes.Status403Forbidden));
        app.MapPost("/api/control/host-update/popup-shown", async (HttpContext ctx, HostUpdatePopupRequest request) =>
        {
            if (!hasHostToken(ctx))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return Results.Ok(new { noted = await service.PopupShownAsync(request.Version, ctx.RequestAborted).ConfigureAwait(false) });
        });
        app.MapPost("/api/control/host-update/retry", async (HttpContext ctx) =>
        {
            if (!hasHostToken(ctx))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            await service.RetryAsync(ctx.RequestAborted).ConfigureAwait(false);
            return Results.Ok(service.View());
        });

        lifetime.ApplicationStarted.Register(() => service.Start(step, lifetime.ApplicationStopping));
        return service;
    }
}

#if DEBUG
/// <summary>The real actions with the updater replaced by a stub (Debug build, end-to-end test only).</summary>
internal sealed class StubUpdaterActions(LauncherHostUpdateActions real, string stub, HttpClient http) : IHostUpdateActions
{
    public string CurrentVersion => real.CurrentVersion;

    public bool UpdaterBusy => false;

    public string? LastInstallProblem() => real.LastInstallProblem();

    public Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken) => real.NoticeAsync(minutesLeft, savePlayers, cancellationToken);

    public Task LogAsync(string text, CancellationToken cancellationToken) => real.LogAsync(text, cancellationToken);

    public Task<HostUpdateOutcome> PrepareAsync(CancellationToken cancellationToken) => this.AskAsync("prepare", cancellationToken);

    public async Task<HostUpdateOutcome> InstallAsync(CancellationToken cancellationToken)
    {
        await real.NoticeAsync(0, savePlayers: true, cancellationToken).ConfigureAwait(false);
        return await this.AskAsync("install", cancellationToken).ConfigureAwait(false);
    }

    private async Task<HostUpdateOutcome> AskAsync(string what, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsync($"{stub.TrimEnd('/')}/{what}", null, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return (int)response.StatusCode switch
        {
            200 => HostUpdateOutcome.Ok,
            403 => HostUpdateOutcome.Refused($"HTTP 403 {text}".Trim()),
            204 => HostUpdateOutcome.NotYet("the update check offers no newer version for this server yet"),
            _ => HostUpdateOutcome.Failed($"HTTP {(int)response.StatusCode}"),
        };
    }
}
#endif

/// <summary>The body of POST /api/control/host-update/popup-shown.</summary>
/// <param name="Version">The version the popup showed.</param>
internal sealed record HostUpdatePopupRequest(string? Version);

/// <summary>A clock that starts at a given instant and runs at a given speed (tests of the host update flow).</summary>
internal sealed class ShiftedTimeProvider(DateTimeOffset start, double speed) : TimeProvider
{
    private readonly DateTimeOffset _realStart = DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => start + TimeSpan.FromTicks((long)((DateTimeOffset.UtcNow - this._realStart).Ticks * speed));
}
