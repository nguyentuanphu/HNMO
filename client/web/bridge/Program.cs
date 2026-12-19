// HNMO.Web: everything the browser needs from one address.
//  - the web client (WebRoot) and the game's data files (/data, see GameFiles.cs);
//  - /relay, the relay between the browser and the game servers, described below.
//
// Relays game connections between a browser and the game server.
// Browsers can only open WebSockets, while the game servers speak MU's own packet
// protocol over TCP. The browser opens /relay?host=..&port=..&encrypted=0|1, and
// this program connects to that server like the desktop client's ClientLibrary does:
// it encrypts what the browser sends (SimpleModulus + Xor32 for game servers) and
// decrypts what the server sends. Every WebSocket message holds one whole packet.
//
// Only hosts in "AllowedHosts" (appsettings.json) can be reached, so the relay can't
// be used to connect anywhere else.

using System.Buffers;
using System.Net;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;
using Pipelines.Sockets.Unofficial;

// The installer of an update (Updater.cs): a copy of this program in save/updates/runner, started by the launcher
// before it stops HNMO; it swaps the files, starts HNMO again and goes back to the old version if that fails. It holds
// save/updates/runner/.in-use for its whole life: the system lets go of it however the installer ends (S1, M1).
if (args.Length >= 2 && args[0] == "--apply-update")
{
    using var inUse = UpdateApplier.HoldRunnerLock(AppContext.BaseDirectory);
    var waitPid = args.Length >= 4 && args[2] == "--wait-pid" && int.TryParse(args[3], out var pid) ? pid : 0;

    // S-C: another installer holds the lock: nothing is installed (two installers never swap files at once).
    Environment.ExitCode = inUse is null
        ? await UpdateApplier.AbandonUpdateAsync(args[1], waitPid).ConfigureAwait(false)
        : await UpdateApplier.RunAsync(args[1], waitPid).ConfigureAwait(false);
    return;
}

// The installer that puts back the version from before an update never confirmed running (started below, SF1).
if (args.Length >= 2 && args[0] == "--roll-back")
{
    using var inUse = UpdateApplier.HoldRunnerLock(AppContext.BaseDirectory);
    var waitPid = args.Length >= 4 && args[2] == "--wait-pid" && int.TryParse(args[3], out var pid) ? pid : 0;
    Environment.ExitCode = inUse is null ? 1 : await UpdateApplier.RollBackUnconfirmedAsync(args[1], waitPid).ConfigureAwait(false);
    return;
}

var hnmoFolder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
var isToolCommand = HostAccountCliArguments.IsHostAccountCommand(args) || (args.Length > 0 && args[0].StartsWith("--pack", StringComparison.Ordinal));

// An update installed but never seen running, whose installer is gone (killed, or the computer restarted while it waited
// for the new version): an installer copy puts the old version back once this process has ended (Updater.cs, SF1). The
// version started by a running installer is left alone: the installer decides. One start at a time looks (S3).
if (!isToolCommand && Directory.Exists(Path.Combine(hnmoFolder, "save", "updates")))
{
    using var startLock = UpdateApplier.HoldStartLock(hnmoFolder, TimeSpan.FromSeconds(30));
    if (startLock is null)
    {
        // N1: another start still looks at the update (or starts its way back): this one ends instead of looking too.
        Console.WriteLine("Another start of HNMO is checking an update right now; this start ends. / Một lần mở HNMO khác đang kiểm tra bản cập nhật; lần mở này dừng.");
        return;
    }

    var (pendingKind, pendingFolder, pendingMarker) = UpdateApplier.CheckPending(hnmoFolder);
    switch (pendingKind)
    {
        case UpdateApplier.PendingKind.RollingBack:
            Console.WriteLine("HNMO is going back to the version from before an update; it starts again by itself.");
            return;
        case UpdateApplier.PendingKind.Installing:
            // N6: an installer is swapping the files; it starts HNMO when done.
            Console.WriteLine("HNMO is installing an update; it starts again by itself.");
            return;
        case UpdateApplier.PendingKind.NewVersionRunning:
            // S1: nothing goes back under a version that still runs (it may still be starting). Said in update.log too (the
            // tray has no console), naming what runs (nit d).
            Console.WriteLine(UpdateApplier.ReportStillRunning(hnmoFolder, pendingFolder!, pendingMarker));
            return;
        case UpdateApplier.PendingKind.RestoreNeeded:
            // S-D: the old files are back; HNMO starts with its game server held until the save game from before is restored.
            var restoreNeeded = $"HNMO {pendingMarker!.FromVersion} is back from the update to {pendingMarker.ToVersion}, but the save game from before the update couldn't be restored by itself. "
                + $"The game server waits: restore {UpdateApplier.IsSaveRestorePending(hnmoFolder) ?? "the backup from before the update"} (save/backups) on the control page, then press Start.";
            UpdateApplier.ReportStartStopped(hnmoFolder, restoreNeeded);
            Console.Error.WriteLine(restoreNeeded);
            break;
        case UpdateApplier.PendingKind.RollBack when UpdateApplier.TryStartRollBack(hnmoFolder, pendingFolder!):
            Console.WriteLine("An update was never confirmed running: HNMO goes back to the version from before it and starts again.");
            return;
        case UpdateApplier.PendingKind.RollBack:
        case UpdateApplier.PendingKind.GaveUp:
            // M2: no loop. The tray shows its message for this exit code; the logs and the control page say what to do.
            var gaveUp = pendingKind == UpdateApplier.PendingKind.GaveUp
                ? UpdateApplier.GaveUpMessage(hnmoFolder, pendingFolder!, pendingMarker)
                : "An update was never confirmed running and the installer that goes back couldn't be started; start HNMO again to retry.";
            UpdateApplier.ReportStartStopped(hnmoFolder, gaveUp);
            Console.Error.WriteLine(gaveUp);
            Environment.ExitCode = UpdateApplier.RollBackStoppedExitCode;
            return;
    }
}

// An update whose installer stopped half-way (killed, power cut): its journal puts the old files back before anything
// starts (Updater.cs). Nothing happens in a folder without save/updates.
UpdateApplier.RecoverInterrupted(hnmoFolder);
if (!isToolCommand)
{
    // The installer's copy of the runtime goes once no update is in flight, or once the installer that started this ends (SF5).
    if (!UpdateApplier.CleanUpRunnerRuntime(hnmoFolder))
    {
        _ = Task.Run(() => UpdateApplier.CleanUpRunnerRuntimeAfterInstallerAsync(hnmoFolder));
    }
}

// The host account commands for a computer without a browser (start-hnmo.sh --create-admin / --reset-admin-password).
if (HostAccountCliArguments.IsHostAccountCommand(args))
{
    Environment.ExitCode = await HostAccountCli.RunAsync(args, Console.In, Console.Out, HostAccountCli.ReadHidden).ConfigureAwait(false);
    return;
}

if (args.Length >= 3 && args[0] == "--pack-icons")
{
    DataPackArchive.BuildItemIconsZip(args[1], args[2]);
    return;
}

if (args.Length >= 3 && args[0] == "--pack")
{
    string? allowlist = null;
    string? basePacks = null;
    uint formatVersion = HNMO.Packaging.HpkCodec.FormatVersion2;
    int zstdLevel = HNMO.Packaging.HpkCodec.DefaultZstdLevel;
    bool stripKtx2Sources = false;
    bool deduplicateCrossPack = true;

    for (var i = 3; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--allowlist" when i + 1 < args.Length:
                allowlist = args[++i];
                break;
            case "--base-packs" when i + 1 < args.Length:
                basePacks = args[++i];
                break;
            case "--format" when i + 1 < args.Length:
                if (!uint.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out formatVersion))
                {
                    Console.Error.WriteLine($"Invalid --format value: '{args[i]}'");
                    Environment.Exit(2);
                }

                break;
            case "--zstd-level" when i + 1 < args.Length:
                if (!int.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out zstdLevel))
                {
                    Console.Error.WriteLine($"Invalid --zstd-level value: '{args[i]}'");
                    Environment.Exit(2);
                }

                break;
            case "--strip-ktx2-sources":
                stripKtx2Sources = true;
                break;
            case "--no-cross-pack-cas":
                deduplicateCrossPack = false;
                break;
            default:
                Console.Error.WriteLine($"Unknown or incomplete --pack option: '{args[i]}'");
                Environment.Exit(2);
                break;
        }
    }

    var packOptions = new HNMO.Packaging.HpkPackOptions
    {
        FormatVersion = formatVersion,
        ZstdLevel = zstdLevel,
        BasePacksDirectory = basePacks,
        StripKtx2Sources = stripKtx2Sources,
        DeduplicateCrossPack = deduplicateCrossPack,
    };
    DataPackArchive.BuildPacks(args[1], args[2], allowlist, packOptions);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var launcherOptions = builder.Configuration.GetSection("Launcher").Get<LauncherOptions>() ?? new LauncherOptions();
if (launcherOptions.WebPort == 8080 && builder.Configuration["Urls"] is { } urlsCfg)
{
    var firstUrl = urlsCfg.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
    if (firstUrl is not null && Uri.TryCreate(firstUrl.Replace("://*:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var webUri))
    {
        launcherOptions.WebPort = webUri.Port;
    }
}
var portalOptions = builder.Configuration.GetSection("Portal").Get<PortalOptions>() ?? new PortalOptions();

bool HasArg(string prefix) => args.Any(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

static async Task<bool> AlreadyRunningHnmoAsync(int webPort)
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        return (await client.GetStringAsync($"http://127.0.0.1:{webPort}/health").ConfigureAwait(false)).Trim() == "ok";
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        return false;
    }
}

var bridgeRoot = builder.Environment.ContentRootPath;
var configuredSaveDir = Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.SavePath));
var settingsFileEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
var settingsPath = !string.IsNullOrWhiteSpace(settingsFileEnv)
    ? Path.GetFullPath(settingsFileEnv)
    : Path.Combine(configuredSaveDir, HostSettingsStore.FileName);
HostSettings? hostSettings = null;
if (launcherOptions.Enabled || File.Exists(settingsPath))
{
    var legacyAppSettings = Path.Combine(bridgeRoot, "appsettings.json");
    var legacyConnectionXml = Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.ServerPath, "ConnectionSettings.xml"));
    hostSettings = HostSettingsStore.LoadOrMigrate(settingsPath, legacyAppSettings, legacyConnectionXml);

    launcherOptions.SettingsFilePath = settingsPath;
    if (!HasArg("--Launcher:Enabled"))
    {
        launcherOptions.Enabled = hostSettings.LauncherEnabled;
    }

    launcherOptions.PostgresPath = hostSettings.PostgresPath;
    if (!HasArg("--Launcher:SavePath"))
    {
        launcherOptions.SavePath = hostSettings.SavePath;
    }

    launcherOptions.DatabasePort = hostSettings.DatabasePort;
    launcherOptions.DatabasePassword = hostSettings.DatabasePassword;
    launcherOptions.ServerPath = hostSettings.ServerPath;
    launcherOptions.ServerProgram = hostSettings.ServerProgram;
    launcherOptions.AdminUrl = $"http://127.0.0.1:{hostSettings.AdminPort}";
    launcherOptions.ConnectServerPort = hostSettings.ConnectServerPort;
    launcherOptions.SeasonSixEnabled = hostSettings.SeasonSixEnabled;
    launcherOptions.SeasonNineEnabled = hostSettings.SeasonNineEnabled;
    launcherOptions.ArenaEnabled = hostSettings.ArenaEnabled;
    launcherOptions.ClassicEnabled = hostSettings.ClassicEnabled;
    launcherOptions.GameAddress = hostSettings.GameAddress;
    launcherOptions.GameAddressRefreshSeconds = hostSettings.GameAddressRefreshSeconds;
    launcherOptions.OpenBrowserUrl = hostSettings.OpenBrowserUrl;
    portalOptions.ApiBaseUrl = launcherOptions.PrimaryAdminUrl;
    portalOptions.ConnectServerPort = launcherOptions.PrimaryConnectServerPort;

    var hasCliUrls = HasArg("--urls");
    var hasEnvUrls = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"));
    if (!hasCliUrls && !hasEnvUrls && !string.IsNullOrWhiteSpace(hostSettings.WebUrls))
    {
        builder.WebHost.UseUrls(hostSettings.WebUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    if (!HasArg("--Launcher:WebPort") && !hasCliUrls && !hasEnvUrls)
    {
        var firstHostUrl = hostSettings.WebUrls?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (firstHostUrl is not null && Uri.TryCreate(firstHostUrl.Replace("://*:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var hostWebUri))
        {
            launcherOptions.WebPort = hostWebUri.Port;
        }
    }
}

portalOptions.ConnectServerPort = launcherOptions.PrimaryConnectServerPort;

HostSettings? LoadLiveSettings() => File.Exists(settingsPath) ? HostSettingsStore.TryLoad(settingsPath) : null;

string AdminAt(int offset, int? overridePort = null)
{
    var adminPort = overridePort ?? (Uri.TryCreate(launcherOptions.AdminUrl, UriKind.Absolute, out var adminAddress) ? adminAddress.Port : 8095);
    return new UriBuilder(launcherOptions.AdminUrl) { Port = adminPort + offset }.Uri.ToString().TrimEnd('/');
}

string ResolvePrimaryAdminUrl()
{
    if (HasArg("--Launcher:AdminUrl") || HasArg("--Portal:ApiBaseUrl"))
    {
        return portalOptions.ApiBaseUrl;
    }

    var live = LoadLiveSettings();
    var s6 = live?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
    var s9 = live?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
    var classic = live?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
    var primary = HnmoSeasonInstance.GetPrimarySeason(s6, s9, classic);
    return AdminAt(HnmoSeasonInstance.AdminPortOffsetFor(primary), live?.AdminPort);
}

int ResolvePrimaryConnectPort()
{
    var live = LoadLiveSettings();
    var s6 = live?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
    var s9 = live?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
    var classic = live?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
    var connectPort = live?.ConnectServerPort ?? launcherOptions.ConnectServerPort;
    var primary = HnmoSeasonInstance.GetPrimarySeason(s6, s9, classic);
    return connectPort + HnmoSeasonInstance.PortOffsetFor(primary);
}

portalOptions.ResolveApiBaseUrl = ResolvePrimaryAdminUrl;
portalOptions.ResolveSecondaryApiBaseUrl = BuildSecondaryApiBaseUrlResolver(LoadLiveSettings, launcherOptions, AdminAt);
portalOptions.ResolveConnectServerPort = ResolvePrimaryConnectPort;

// Started again while this HNMO (or another) already runs: its web port is taken. An HNMO there answers /health:
// open its control page instead of failing on the port (owner's report, 2026-11-21: a second start only failed).
if (launcherOptions.Enabled && await GameLauncher.IsPortOpenAsync(launcherOptions.WebPort, CancellationToken.None).ConfigureAwait(false))
{
    var control = $"http://localhost:{launcherOptions.WebPort}/control";
    if (await AlreadyRunningHnmoAsync(launcherOptions.WebPort).ConfigureAwait(false))
    {
        Console.WriteLine($"HNMO is already running: {control} / HNMO đang chạy rồi: {control}");
        GameLauncher.OpenBrowser(control);
        Console.WriteLine($"Open {control}");
        return;
    }

    var owner = PortOwner.Describe(launcherOptions.WebPort);
    Console.Error.WriteLine($"Another program uses port {launcherOptions.WebPort}{(owner is null ? string.Empty : $": {owner}")}. Close it and start HNMO again. / "
        + $"Một chương trình khác đang dùng cổng {launcherOptions.WebPort}{(owner is null ? string.Empty : $": {owner}")}. Hãy tắt nó rồi mở lại HNMO.");
    Environment.ExitCode = 1;
    return;
}
if (HasArg("--Launcher:AdminUrl") && !HasArg("--Portal:ApiBaseUrl"))
{
    portalOptions.ApiBaseUrl = launcherOptions.AdminUrl;
}

// The admin panel (127.0.0.1:8095) only listens once the game server has built its database (minutes at the first start): the
// website's and the portal's quiet calls to it fail with 'connection refused' until then. HttpClient logs each failure with
// its stack trace; the callers handle the failure themselves (and say it in their own words), so only real errors are shown.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Error);

// The launcher's own lines in the console: plain lines, or around the progress bar on a console (LauncherConsole.cs).
if (launcherOptions.Enabled)
{
    builder.Logging.AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>("GameLauncher", LogLevel.None);
    if (GameLauncher.InteractiveConsole)
    {
        builder.Logging.AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>(_ => false);
    }

    builder.Logging.AddProvider(new LauncherConsoleLoggerProvider(() => GameLauncher.ActiveProgress, GameLauncher.InteractiveConsole, Console.Out));
}

// What the console window used to show also goes to save/logs/launcher.log (the admin panel's "Server log").
try
{
    builder.Logging.AddProvider(new LauncherFileLoggerProvider(Path.Combine(Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.SavePath)), "logs")));
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    // A read-only folder: the console (where there is one) still shows it.
}

builder.Services.AddSingleton(services => new GameLauncher(
    launcherOptions,
    builder.Environment.ContentRootPath,
    services.GetRequiredService<IHostApplicationLifetime>(),
    services.GetRequiredService<ILogger<GameLauncher>>()));
builder.Services.AddHostedService(services => services.GetRequiredService<GameLauncher>());
builder.Services.AddSingleton(services => new ControlMaintenanceService(services.GetRequiredService<GameLauncher>(), launcherOptions, builder.Environment.ContentRootPath, services.GetRequiredService<ILogger<ControlMaintenanceService>>()));
builder.Services.AddHostedService(services => services.GetRequiredService<ControlMaintenanceService>());
builder.Host.UseWindowsService();
if (args.Contains("--service", StringComparer.OrdinalIgnoreCase)
    || args.Contains("--no-browser", StringComparer.OrdinalIgnoreCase))
{
    launcherOptions.OpenBrowserUrl = null;
}

builder.Host.ConfigureHostOptions(host => host.ShutdownTimeout = TimeSpan.FromSeconds(5));
builder.Services.AddHttpClient();
// Update downloads (Updater.cs) follow no redirect: the hub's download token is never sent to another address.
builder.Services.AddHttpClient(HnmoUpdater.DownloadClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddHttpForwarder();
// Request rates per visitor address for the account and payment endpoints (VisitorLimits.cs covers the game connections).
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy("per-visitor", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress is { } address && !IPAddress.IsLoopback(address) ? address.ToString() : "local",
        key => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
        {
            PermitLimit = key == "local" ? 1000 : 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});
if (launcherOptions.Enabled)
{
    // The secret between this program and the admin panel it starts; the host's reset command reads it from the save folder.
    launcherOptions.HostSetupToken = HostSetupSecret.Create(Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.SavePath)));

    // The website's key setup (Portal) checks the same secret through this process's environment (i072); without it, that
    // check had nothing to compare and let every request that looks local in, including ones through a reverse proxy.
    Environment.SetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName, launcherOptions.HostSetupToken);
}
else if (Environment.GetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName) is { Length: > 0 } sharedToken)
{
    // An admin panel started by hand (not by this program) with the same secret in its environment.
    launcherOptions.HostSetupToken = sharedToken;
}
else
{
    // Even without the full launcher (dev or E2E bridge), control endpoints fail closed without a secret.
    launcherOptions.HostSetupToken = HostSetupSecret.Create(Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.SavePath)));
    Environment.SetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName, launcherOptions.HostSetupToken);
}

// Web readiness per Realm (RealmReadiness.cs) and the Realms' endpoint snapshots (RealmEndpointCatalog.cs). The relay's
// bridge offset is read here once, with its error when the value is invalid (no silent default).
var relayOffset = ProxyHeader.ParseOffset(Environment.GetEnvironmentVariable(ProxyHeader.BridgePortOffsetVariable));
if (relayOffset.Error is { } relayOffsetError)
{
    Console.Error.WriteLine(relayOffsetError);
}

var relayBase = new Uri($"ws://127.0.0.1:{launcherOptions.WebPort}/");
var realmCatalog = new RealmEndpointCatalog(RealmSources, new HttpClient { Timeout = TimeSpan.FromSeconds(5) }, () => launcherOptions.HostSetupToken);
builder.Services.AddSingleton(services => new RealmReadiness(
    new WebSocketRelayChannelFactory(() => relayBase),
    realmCatalog,
    services.GetRequiredService<ILoggerFactory>().CreateLogger("WebReadiness"),
    relayOffset));
builder.Services.AddHostedService<RealmReadinessService>();

IReadOnlyList<RealmSource> RealmSources()
{
    var live = LoadLiveSettings();
    var connectPort = live?.ConnectServerPort ?? launcherOptions.ConnectServerPort;
    var adminPort = live?.AdminPort;
    var s6Enabled = live?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
    var s9Enabled = live?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
    var arenaEnabled = (live?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && s6Enabled && s9Enabled;
    var classicEnabled = live?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
    return
    [
        new RealmSource(HnmoSeasonInstance.SeasonSix, AdminAt(0, adminPort), s6Enabled, connectPort),
        new RealmSource(HnmoSeasonInstance.SeasonNine, AdminAt(1, adminPort), s9Enabled, connectPort + HnmoSeasonInstance.SeasonNinePortOffset),
        new RealmSource(HnmoSeasonInstance.Arena, AdminAt(2, adminPort), arenaEnabled, connectPort + HnmoSeasonInstance.ArenaPortOffset),
        new RealmSource(HnmoSeasonInstance.Classic, AdminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), adminPort), classicEnabled, connectPort + HnmoSeasonInstance.ClassicPortOffset),
    ];
}

bool IsRefusedRelayPort(int port) =>
    RelayPorts.IsRefused(port, launcherOptions.DatabasePort, Uri.TryCreate(launcherOptions.AdminUrl, UriKind.Absolute, out var admin) ? admin.Port : 8095, launcherOptions.WebPort);

var app = builder.Build();
var realmReadiness = app.Services.GetRequiredService<RealmReadiness>();
app.Lifetime.ApplicationStarted.Register(() =>
{
    // The probes go through this web server's own /relay, at the address it really listens on.
    var addresses = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
        .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses;
    var http = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
    if (http is not null && Uri.TryCreate(http.Replace("://*:", "://127.0.0.1:").Replace("://+:", "://127.0.0.1:").Replace("://0.0.0.0:", "://127.0.0.1:").Replace("://[::]:", "://127.0.0.1:"), UriKind.Absolute, out var listening))
    {
        relayBase = new Uri($"ws://{(listening.IsLoopback ? "127.0.0.1" : listening.Host)}:{listening.Port}/");
    }
});

// S-E: an update whose installer stopped while it waited for this version: once this version answers on both ports and no
// installer runs, it confirms the update itself, so a later start never goes back from a good update (and its save game).
if (!isToolCommand)
{
    var primary = ResolvePrimaryAdminUrl();
    var confirmAdminPort = Uri.TryCreate(primary, UriKind.Absolute, out var confirmAdmin) ? confirmAdmin.Port : 8095;
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => UpdateApplier.ConfirmWhenHealthyAsync(hnmoFolder, launcherOptions.WebPort, confirmAdminPort, app.Lifetime.ApplicationStopping)));
}
var contentRoot = app.Environment.ContentRootPath;
var webRoot = Path.GetFullPath(Path.Combine(contentRoot, (HasArg("--HNMO:WebRoot") ? app.Configuration["HNMO:WebRoot"] : hostSettings?.WebRoot) ?? app.Configuration["HNMO:WebRoot"] ?? "../public"));
var dataPath = Path.Combine(contentRoot, (HasArg("--HNMO:DataPath") ? app.Configuration["HNMO:DataPath"] : hostSettings?.DataPath) ?? app.Configuration["HNMO:DataPath"] ?? "../../src/bin/Data");
var configuredS9Data = app.Configuration["HNMO:S9DataPath"];
var siblingS9Data = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataPath)) ?? contentRoot, "Data_S9");
var s9DataPath = !string.IsNullOrWhiteSpace(configuredS9Data)
    ? Path.Combine(contentRoot, configuredS9Data)
    : siblingS9Data;
// Each season has its own data root: /data/... is the base game (Season 6.3) for everyone, /data/s9/... is
// the Season 9 pack first and the base game for whatever the pack doesn't have. The web game asks under
// the root of the world the player picked, so a Season 9 pack never changes what a Season 6 world shows.
var gameFiles = new GameFiles(dataPath, app.Logger);
app.Lifetime.ApplicationStopping.Register(gameFiles.Dispose);
var s9Root = Path.GetFullPath(s9DataPath);
var s9Files = !string.Equals(s9Root, gameFiles.Root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(s9Root)
    ? new GameFiles(s9Root, app.Logger, gameFiles)
    : null;
launcherOptions.SeasonNineDataAvailable = s9Files is not null;
if (s9Files is not null)
{
    app.Lifetime.ApplicationStopping.Register(s9Files.Dispose);
}
var vendorRoot = Path.GetFullPath(Path.Combine(contentRoot, (HasArg("--HNMO:VendorPath") ? app.Configuration["HNMO:VendorPath"] : hostSettings?.VendorPath) ?? app.Configuration["HNMO:VendorPath"] ?? "../node_modules"));
var allowedHosts = hostSettings?.RelayAllowedHosts ?? app.Configuration.GetSection("Relay:AllowedHosts").Get<string[]>() ?? ["127.0.0.1", "localhost"];
var allowLoopback = hostSettings?.RelayAllowLoopback ?? app.Configuration.GetValue("Relay:AllowLoopback", true);
var connectTimeout = TimeSpan.FromSeconds(hostSettings?.RelayConnectTimeoutSeconds ?? app.Configuration.GetValue("Relay:ConnectTimeoutSeconds", 10));
// Tells a game server on this computer the browser's address first (a "PROXY" line), for the login history.
var sendClientAddress = app.Configuration.GetValue("Relay:SendClientAddress", true);
const int MaximumPacketSize = 0xFFFF;

var forwardedHeaders = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost,
};
var knownProxiesRaw = Environment.GetEnvironmentVariable("HNMO_KNOWN_PROXIES") ?? app.Configuration["HNMO:KnownProxies"];
if (!string.IsNullOrWhiteSpace(knownProxiesRaw))
{
    foreach (var entry in knownProxiesRaw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
    {
        if (IPAddress.TryParse(entry.Trim(), out var proxyIp))
        {
            forwardedHeaders.KnownProxies.Add(proxyIp);
        }
    }
}

app.UseForwardedHeaders(forwardedHeaders);
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseRateLimiter();

// Password guessing on the website, per account (audit 2.8): a website request names its account (loginName); after
// ten refused passwords in 15 minutes the account's requests are refused for 15 minutes, from every address.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? string.Empty;
    if (!HttpMethods.IsPost(context.Request.Method)
        || !(path.StartsWith("/portal/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/website/", StringComparison.OrdinalIgnoreCase))
        || context.Request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true
        || context.Request.ContentLength is > 65_536)
    {
        await next(context).ConfigureAwait(false);
        return;
    }

    context.Request.EnableBuffering();
    string? login = null;
    try
    {
        using var document = await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
            && document.RootElement.TryGetProperty("loginName", out var name) && name.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            login = name.GetString();
        }
    }
    catch (System.Text.Json.JsonException)
    {
        // Not ours to judge: the endpoint answers it.
    }

    context.Request.Body.Position = 0;
    if (string.IsNullOrWhiteSpace(login))
    {
        await next(context).ConfigureAwait(false);
        return;
    }

    if (AccountGuessGuard.Shared.IsLocked(login))
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.Response.WriteAsJsonAsync(new { error = "locked", message = "Too many wrong passwords for this account. Try again in 15 minutes.", messageVi = "Nhập sai mật khẩu quá nhiều lần. Hãy thử lại sau 15 phút." }).ConfigureAwait(false);
        return;
    }

    await next(context).ConfigureAwait(false);
    if (context.Response.StatusCode == StatusCodes.Status401Unauthorized)
    {
        if (AccountGuessGuard.Shared.RecordFailure(login))
        {
            app.Logger.LogWarning("Website requests for an account are locked for 15 minutes after too many wrong passwords.");
        }
    }
    else if (context.Response.StatusCode is >= 200 and < 300)
    {
        AccountGuessGuard.Shared.RecordSuccess(login);
    }
});
var visitorLimits = new VisitorLimits(app.Configuration.GetSection("Limits").Get<VisitorLimitOptions>() ?? new VisitorLimitOptions());

// The admin panel at the website's secret admin path (AdminGateway.cs); before everything else.
AdminGateway.Use(app, new AdminGateway(
    portalOptions,
    app.Services.GetRequiredService<Yarp.ReverseProxy.Forwarder.IHttpForwarder>(),
    app.Services.GetRequiredService<IHttpClientFactory>(),
    app.Services.GetRequiredService<ILogger<AdminGateway>>(),
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.SeasonNine),
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.Arena),
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.Classic),
    ResolvePrimaryAdminUrl));

app.MapGet("/health", () => "ok");

// The website's "Download HNMO": the newest release's link as the HNMO developer published it on the hub (owner,
// 2026-11-21: no HNMO folder points at where HNMO is built); the home page while none is published.
var latestRelease = new LatestReleaseCache();
var downloadStatusCache = new HubDownloadStatusCache();
Task<HubDownloadStatus> GetHubDownloadStatusAsync(IHttpClientFactory clients) =>
    downloadStatusCache.GetAsync(
        () => ClientDownloadPage.ResolveDownloadStatusAsync(
            clients.CreateClient(),
            HNMO.Interfaces.DeveloperHubAddress.Url,
            HNMO.Interfaces.DeveloperHubAddress.DownloadStatus,
            HNMO.Interfaces.DeveloperHubAddress.LatestRelease,
            CancellationToken.None),
        DateTime.UtcNow);
app.MapGet("/api/download-status", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    var status = await GetHubDownloadStatusAsync(clients).ConfigureAwait(false);
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Json(new
    {
        client = status.Client,
        server = status.Server,
        windows = status.Windows,
        macos = status.Macos,
        macosComingSoon = status.MacosComingSoon,
        macosMessage = status.MacosMessage,
        macosTag = status.MacosTag,
        linux = status.Linux,
        autoUpdates = status.AutoUpdates,
    });
});
app.MapGet("/download", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    if (HNMO.Interfaces.DeveloperHubAddress.LatestRelease is { Length: > 0 } latestUrl)
    {
        var link = await latestRelease.GetAsync(
            async () =>
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    using var response = await clients.CreateClient().GetAsync(latestUrl, timeout.Token).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
                        if (document.RootElement.TryGetProperty("html_url", out var found) && found.GetString() is { } url
                            && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                        {
                            return uri.ToString();
                        }
                    }
                }
                catch (Exception error) when (error is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
                {
                    // The hub can't be reached now: the home page, and the hub is asked again in 5 minutes.
                }

                return null;
            },
            DateTime.UtcNow).ConfigureAwait(false);
        if (link is not null)
        {
            return Results.Redirect(link);
        }
    }

    return Results.Redirect("/home.html");
});
var startingLauncher = app.Services.GetRequiredService<GameLauncher>();
startingLauncher.WebReadiness = realmReadiness;
StartingPage.Map(app, startingLauncher, webRoot, () => launcherOptions.HostSetupToken);
app.MapGet("/", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Redirect(StartingPage.ShouldRedirect(startingLauncher.Stage) ? StartingPage.PagePath : "/home.html");
});

// The game's name players see: set in the admin panel (the "Game name" plug-in), asked from its public
// endpoint and kept for 30 seconds; the default while the admin panel doesn't answer.
const string DefaultGameName = "HenryN Mu Online";
string ResolveGameNameBaseUrl() =>
    (app.Configuration["GameName:AdminUrl"]
        ?? (HasArg("--Launcher:AdminUrl") ? app.Configuration["Launcher:AdminUrl"] : null)
        ?? ResolvePrimaryAdminUrl()).TrimEnd('/');
var gameNameClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
var gameInfo = Tuple.Create(DefaultGameName, new Dictionary<string, string>(), DateTime.MinValue); // swapped whole
async Task RefreshGameInfoAsync(HttpContext context)
{
    if (DateTime.UtcNow >= gameInfo.Item3)
    {
        var (name, links) = (gameInfo.Item1, gameInfo.Item2);
        try
        {
            var gameNameSource = ResolveGameNameBaseUrl() + "/api/game-name";
            using var document = System.Text.Json.JsonDocument.Parse(await gameNameClient.GetStringAsync(gameNameSource, context.RequestAborted));
            var root = document.RootElement;
            if (root.TryGetProperty("name", out var value) && value.GetString() is { Length: > 0 } fetched) name = fetched.Trim();
            links = new Dictionary<string, string>();
            if (root.TryGetProperty("links", out var linkList) && linkList.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var link in linkList.EnumerateObject())
                {
                    // Only https links (the admin panel already checks; this keeps the page safe either way).
                    if (link.Value.GetString() is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps) links[link.Name] = uri.AbsoluteUri;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // The admin panel is still starting or not reachable: keep what's known.
        }

        gameInfo = Tuple.Create(name, links, DateTime.UtcNow.AddSeconds(30));
    }
}

app.MapGet("/game-name.json", async (HttpContext context) =>
{
    await RefreshGameInfoAsync(context).ConfigureAwait(false);
    context.Response.Headers.CacheControl = "no-cache";
    return Results.Json(new { name = gameInfo.Item1, links = gameInfo.Item2 });
});
IReadOnlyList<ClientDownloadSeason> BuildDownloadSeasons(ClientDownloadMetadata metadata, int basePort)
{
    var liveDownloadSettings = LoadLiveSettings();
    var s6On = liveDownloadSettings?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
    var s9On = liveDownloadSettings?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
    var arenaOn = (liveDownloadSettings?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && s6On && s9On;
    var classicOn = liveDownloadSettings?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
    return ClientDownloadPage.BuildDownloadSeasons(
        metadata,
        basePort,
        s6Enabled: s6On,
        s6Online: realmReadiness.Get(HnmoSeasonInstance.SeasonSix).WebReady,
        s9Enabled: s9On,
        s9Port: ClientDownloadPage.FallbackSeasonPort(HnmoSeasonInstance.SeasonNine, basePort),
        s9Online: realmReadiness.Get(HnmoSeasonInstance.SeasonNine).WebReady,
        arenaEnabled: arenaOn,
        arenaPort: ClientDownloadPage.FallbackSeasonPort(HnmoSeasonInstance.Arena, basePort),
        arenaOnline: realmReadiness.Get(HnmoSeasonInstance.Arena).WebReady,
        classicEnabled: classicOn,
        classicPort: ClientDownloadPage.FallbackSeasonPort(HnmoSeasonInstance.Classic, basePort),
        classicOnline: realmReadiness.Get(HnmoSeasonInstance.Classic).WebReady);
}

app.MapGet("/download/hnmo-server.json", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    await RefreshGameInfoAsync(ctx).ConfigureAwait(false);
    var http = clients.CreateClient();
    var metadata = await ClientDownloadPage.FetchMetadataAsync(http, ResolvePrimaryAdminUrl(), ctx.RequestAborted).ConfigureAwait(false);
    var basePort = metadata.ConnectPort ?? launcherOptions.ConnectServerPort;
    var seasons = BuildDownloadSeasons(metadata, basePort);
    var displayName = !string.IsNullOrWhiteSpace(metadata.GameName) ? metadata.GameName : gameInfo.Item1;
    var safeHost = ClientDownloadPage.SanitizeHost(ctx.Request.Host.Host);
    var season = ctx.Request.Query["season"].ToString();
    var json = ClientDownloadPage.BuildServerProfileJson(displayName, safeHost, basePort, season, seasons);
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers.ContentDisposition = "attachment; filename=\"hnmo-server.json\"";
    return Results.Text(json, "application/json; charset=utf-8");
}).RequireRateLimiting("per-visitor");
app.MapGet("/download/client", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    await RefreshGameInfoAsync(ctx).ConfigureAwait(false);
    var http = clients.CreateClient();
    var statusTask = GetHubDownloadStatusAsync(clients);
    var metadataTask = ClientDownloadPage.FetchMetadataAsync(http, ResolvePrimaryAdminUrl(), ctx.RequestAborted);
    await Task.WhenAll(statusTask, metadataTask).ConfigureAwait(false);
    var status = await statusTask.ConfigureAwait(false);
    var metadata = await metadataTask.ConfigureAwait(false);
    var clientUrl = status.ClientUrl ?? ClientDownloadPage.FallbackClientUrl(HNMO.Interfaces.DeveloperHubAddress.Url);
    var basePort = metadata.ConnectPort ?? launcherOptions.ConnectServerPort;
    var seasons = BuildDownloadSeasons(metadata, basePort);
    var displayName = !string.IsNullOrWhiteSpace(metadata.GameName) ? metadata.GameName : gameInfo.Item1;
    var season = ctx.Request.Query["season"].ToString();
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Content(
        ClientDownloadPage.RenderHtml(
            displayName,
            ClientDownloadPage.SanitizeHost(ctx.Request.Host.Host),
            basePort,
            clientUrl,
            season,
            seasons,
            metadata.LogoUrl,
            metadata.Theme,
            status),
        "text/html; charset=utf-8");
}).RequireRateLimiting("per-visitor");

// The web app manifest: the game can be put on a phone's home screen and opens full screen, landscape,
// with the game's name.
app.MapGet("/manifest.webmanifest", async (HttpContext context) =>
{
    await RefreshGameInfoAsync(context).ConfigureAwait(false);
    context.Response.Headers.CacheControl = "no-cache";
    var name = gameInfo.Item1;
    return Results.Json(
        new
        {
            name,
            short_name = name.Length <= 12 ? name : "HNMO",
            start_url = "/",
            display = "fullscreen",
            display_override = new[] { "fullscreen", "standalone" },
            orientation = "landscape",
            background_color = "#11110e",
            theme_color = "#11110e",
            icons = new[]
            {
                new { src = "/images/icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                new { src = "/images/icon-512.png", sizes = "512x512", type = "image/png", purpose = "any maskable" },
            },
        },
        contentType: "application/manifest+json");
});

// Top-ups by bank transfer: the top-up page's information and the payment services' webhooks (Casso,
// SePay), the player's waiting top-ups and their status go to the admin panel, which only listens on this computer.
// Only these five paths pass, with
// the body and the webhooks' key headers; the admin panel checks the keys.
var topUpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
MapTopUpRoutes(app, portalOptions, topUpClient, ResolveGameNameBaseUrl);

// The game page lets the performance report (Settings, "Performance report") sample the page's own
// scripts with the JS Self-Profiling API, which a page may only do when its response allows it.
app.Use(async (context, next) =>
{
    if (context.Request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["Document-Policy"] = "js-profiling";
            return Task.CompletedTask;
        });
    }

    await next(context).ConfigureAwait(false);
});

// The web client and its libraries, then the game's data files.
// While the server starts, the game page (and the home page) would only show errors: the starting page instead.
StartingPage.UseRedirect(app, startingLauncher);
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(webRoot) });
app.Use(async (context, next) =>
{
    if (context.Request.Path.Value is { } path
        && (path.Equals("/control.html", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/control-recovery.html", StringComparison.OrdinalIgnoreCase)))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});
// The page, the service worker and the module scripts are revalidated on every load (WebShellCache).
app.UseStaticFiles(WebShellCache.Options(webRoot));
if (Directory.Exists(Path.Combine(vendorRoot, "three")))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        RequestPath = "/vendor/three",
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.Combine(vendorRoot, "three")),
    });
}

// The web client's own data (public/data: HNMO's skills list, their sounds) comes before the game's
// files of the same path; a matched endpoint skips the static files above, so it's looked up here.
var webData = Path.Combine(webRoot, "data");
var contentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
async Task<bool> TryServeWebDataAsync(HttpContext context, string path)
{
    var local = Path.GetFullPath(Path.Combine(webData, path));
    if (local.StartsWith(webData + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(local))
    {
        context.Response.ContentType = contentTypes.TryGetContentType(local, out var type) ? type : "application/octet-stream";
        await context.Response.SendFileAsync(local, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    return false;
}

// Which seasons' data this folder has: the website and the server list show a Season 9 world as playable
// only with its pack (without one it would show the base game's looks).
var dataManifestJson = new Lazy<string>(() =>
{
    var list = new List<string>(gameFiles.ListRelativePaths());
    if (s9Files is not null)
    {
        foreach (var entry in s9Files.ListRelativePaths())
        {
            list.Add("s9/" + entry);
        }
    }

    return System.Text.Json.JsonSerializer.Serialize(new { files = list });
});
app.MapGet("/data/manifest.json", (HttpContext context) =>
{
    context.Response.ContentType = "application/json; charset=utf-8";
    context.Response.Headers.CacheControl = "public, max-age=300";
    return Results.Text(dataManifestJson.Value, "application/json; charset=utf-8");
});
app.MapGet("/data/seasons.json", (HttpContext context) =>
{
    // Never kept: the page asks again while the server choice or the Arena window is open, and a kept answer would send
    // a player to a realm that has stopped (or hide one that started).
    context.Response.Headers.CacheControl = "no-store";
    var liveSettings = LoadLiveSettings();
    var s6Enabled = liveSettings?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
    var s9Enabled = liveSettings?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
    var arenaEnabled = (liveSettings?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && s6Enabled && s9Enabled;
    var classicEnabled = liveSettings?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
    var connectPort = liveSettings?.ConnectServerPort ?? launcherOptions.ConnectServerPort;
    // Each season's connect server: Season 9's program (when it runs) answers 100 ports above Season 6.3's, the Arena's 200, Classic 0.97d's 300.
    // A secondary Realm's connect port is only given once that Realm is web ready (RealmReadiness: its server list, its
    // game servers' greetings through /relay): not while it starts, fails or stops. "s9" stays the asset pack's flag.
    var s9 = realmReadiness.Get(HnmoSeasonInstance.SeasonNine);
    var arena = realmReadiness.Get(HnmoSeasonInstance.Arena);
    var classic = realmReadiness.Get(HnmoSeasonInstance.Classic);
    var s6 = realmReadiness.Get(HnmoSeasonInstance.SeasonSix);
    return Results.Json(new
    {
        s6 = s6Enabled,
        s9 = s9Files is not null,
        arena = arenaEnabled,
        classic = classicEnabled,
        connect = new
        {
            s6 = s6Enabled ? connectPort : (int?)null,
            s9 = s9Enabled && s9.WebReady ? connectPort + HnmoSeasonInstance.SeasonNinePortOffset : (int?)null,
            arena = arenaEnabled && arena.WebReady ? connectPort + HnmoSeasonInstance.ArenaPortOffset : (int?)null,
            classic = classicEnabled && classic.WebReady ? connectPort + HnmoSeasonInstance.ClassicPortOffset : (int?)null,
        },
        realms = new
        {
            s6 = new { state = s6Enabled ? s6.State : ReadinessStates.Off, ready = s6Enabled && s6.WebReady },
            s9 = new { state = s9Enabled ? s9.State : ReadinessStates.Off, ready = s9Enabled && s9.WebReady },
            arena = new { state = arenaEnabled ? arena.State : ReadinessStates.Off, ready = arenaEnabled && arena.WebReady },
            classic = new { state = classicEnabled ? classic.State : ReadinessStates.Off, ready = classicEnabled && classic.WebReady },
        },
    });
});
app.MapGet("/data/s9/Interface/GFx/{fileName}", (HttpContext context, string fileName) =>
    S9InterfaceAssetEndpoint.HandleAsync(context, s9Files, fileName));
app.MapGet("/data/s9/{**path}", async (HttpContext context, string path) =>
{
    // The season's own file first; then HNMO's own web data and the base game, as for every world.
    if (s9Files is not null && SeasonData.IsSeasonFolder(path))
    {
        if (await s9Files.TryServeAsync(context, path).ConfigureAwait(false))
        {
            return;
        }

        // Never serve Season 6's .ktx2 when Season 9 has its own source texture for this path.
        if (s9Files.HasSourceTextureForKtx2(path))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
    }

    if (s9Files is not null && SeasonData.ItemTextureSubfolderFor(path) is { } s9ItemTexture
        && await s9Files.TryServeAsync(context, s9ItemTexture).ConfigureAwait(false))
    {
        return;
    }

    if (await TryServeWebDataAsync(context, path).ConfigureAwait(false) || await gameFiles.TryServeAsync(context, path).ConfigureAwait(false))
    {
        return;
    }

    // A Season 9 object's texture found nowhere in its own folder: Season 9 objects that are items on display use the
    // item's texture from Item/ (SeasonData.ItemFolderTextureFor).
    if (SeasonData.ItemFolderTextureFor(path) is { } itemTexture)
    {
        if (s9Files is not null)
        {
            if (await s9Files.TryServeAsync(context, itemTexture).ConfigureAwait(false))
            {
                return;
            }

            if (s9Files.HasSourceTextureForKtx2(itemTexture))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
        }

        if (await gameFiles.TryServeAsync(context, itemTexture).ConfigureAwait(false))
        {
            return;
        }
    }

    await gameFiles.ServeAsync(context, path).ConfigureAwait(false);
});
app.MapGet("/data/{**path}", async (HttpContext context, string path) =>
{
    if (await TryServeWebDataAsync(context, path).ConfigureAwait(false) || await gameFiles.TryServeAsync(context, path).ConfigureAwait(false))
    {
        return;
    }

    // A map only Season 9 has, played by a Season 6.3 world: its files come from the Season 9 pack. Every file the
    // base game has was answered above, so Season 6.3 keeps its own looks.
    if (s9Files is not null && SeasonData.IsSeasonNineOnlyMapFile(path) && await s9Files.TryServeAsync(context, path).ConfigureAwait(false))
    {
        return;
    }

    await gameFiles.ServeAsync(context, path).ConfigureAwait(false);
});
Website.Map(
    app,
    portalOptions,
    app.Services.GetRequiredService<IHttpClientFactory>(),
    resolveSecondaryApiBaseUrl: portalOptions.ResolveSecondaryApiBaseUrl);
Portal.Map(app, new Portal(
    portalOptions,
    contentRoot,
    app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(),
    app.Services.GetRequiredService<ILogger<Portal>>(),
    resolveSecondaryApiBaseUrl: portalOptions.ResolveSecondaryApiBaseUrl));
ControlEndpoints.Map(app, app.Services.GetRequiredService<GameLauncher>(), app.Services.GetRequiredService<ControlMaintenanceService>(), launcherOptions, contentRoot, webRoot, app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(), app.Logger, portalOptions, realmReadiness);
HostAccountEndpoints.Map(app, launcherOptions, app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(), Path.GetFullPath(Path.Combine(contentRoot, portalOptions.ApiKeyFile)), Path.GetFullPath(Path.Combine(contentRoot, launcherOptions.SavePath)), ResolvePrimaryAdminUrl);
app.Logger.LogInformation(
    "Web client: {WebRoot}. Game data: {DataRoot} ({Mode}).",
    webRoot,
    gameFiles.Root,
    gameFiles.UsingPacks ? $"{gameFiles.PackCount} packs, {gameFiles.PackedEntryCount} entries" : "loose files");

app.Map("/relay", async context =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    if (!HNMO.Web.TailscaleHelper.IsRelayOriginAllowed(context))
    {
        app.Logger.LogWarning("Refused relay WebSocket from disallowed Origin {Origin}.", context.Request.Headers.Origin.ToString());
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    var host = context.Request.Query["host"].ToString();
    var encrypted = context.Request.Query["encrypted"] == "1";
    if (!int.TryParse(context.Request.Query["port"], out var port) || port is <= 0 or > 65535)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    var address = await ResolveAllowedAsync(host).ConfigureAwait(false);
    if (address is null)
    {
        app.Logger.LogWarning("Refused relay to {Host}:{Port}, it isn't an allowed host.", host, port);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    // Game servers only: never the database or the admin panels (audit 2.8), checked for the requested port and again
    // for the port really dialled (after the bridge mapping); a known Realm's game endpoints only (RelayRouting).
    var decision = RelayRouting.Decide(
        address,
        port,
        context.Connection.RemoteIpAddress is not null,
        sendClientAddress,
        relayOffset,
        realmCatalog,
        IsRefusedRelayPort);
    if (decision.Target is null)
    {
        app.Logger.LogWarning("Refused relay to {Host}:{Port}: {Reason}.", host, port, decision.Refusal);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    using var place = visitorLimits.TryOpen(context.Connection.RemoteIpAddress);
    if (place is null)
    {
        app.Logger.LogWarning("Refused a game connection from {Address}: too many connections from it.", context.Connection.RemoteIpAddress);
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    var browser = context.Connection.RemoteIpAddress is { } remoteAddress ? new IPEndPoint(remoteAddress, context.Connection.RemotePort) : null;
    await RelayAsync(socket, decision, encrypted, browser, context.RequestAborted).ConfigureAwait(false);
});

// Liveness (/health) only says this web server runs. Readiness: per Realm, whether a browser's way through /relay works
// now (RealmReadiness). 200 when every enabled Realm is web ready, 503 otherwise; ?probe=1 checks now. This computer only.
app.MapGet("/api/readiness", async (HttpContext ctx) =>
{
    if (!HostOnly.IsHostRequest(ctx))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    if (ctx.Request.Query["probe"] == "1")
    {
        await realmReadiness.ProbeAllAsync(ctx.RequestAborted).ConfigureAwait(false);
    }

    ctx.Response.Headers.CacheControl = "no-store";
    var realms = realmReadiness.All();
    var ready = realms.Where(r => r.Enabled).All(r => r.WebReady);
    return Results.Json(
        new
        {
            ready,
            relayBridgePortOffset = relayOffset.Offset,
            relayBridgePortOffsetError = relayOffset.Error,
            lastRoundUtc = realmReadiness.LastRoundUtc,
            realms,
        },
        statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
});

app.Run();

async Task<IPAddress?> ResolveAllowedAsync(string host)
{
    if (string.IsNullOrWhiteSpace(host))
    {
        return null;
    }

    IPAddress[] addresses;
    try
    {
        addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
    }
    catch (System.Net.Sockets.SocketException)
    {
        return null;
    }

    return RelayRouting.PickAddress(host, addresses, allowedHosts, allowLoopback);
}

async Task RelayAsync(WebSocket socket, RelayDecision decision, bool encrypted, IPEndPoint? browser, CancellationToken cancellationToken)
{
    // A game server on this computer has a listener for this bridge next to each of its ports (the port its server
    // bound plus HNMO_BRIDGE_PORT_OFFSET, on 127.0.0.1), which requires the browser's address first, as a "PROXY" line.
    // RelayRouting decided where to dial (the Realm's bridge port, or the players' port when the offset is 0 on purpose).
    var endPoint = decision.Advertised!;
    var target = decision.Target!;
    var sendsAddress = decision.SendsAddress && browser is not null;
    SocketConnection pipe;
    try
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(connectTimeout);
        pipe = await SocketConnection.ConnectAsync(target).WaitAsync(timeout.Token).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        app.Logger.LogInformation("Couldn't connect to {EndPoint} (asked {Advertised}, realm {Realm}, bridge {Bridge}): {Message}", target, endPoint, decision.Realm ?? "?", sendsAddress, ex.Message);
        await CloseQuietlyAsync(socket, WebSocketCloseStatus.EndpointUnavailable, "connect failed").ConfigureAwait(false);
        return;
    }

    if (sendsAddress)
    {
        try
        {
            await pipe.Output.WriteAsync(ProxyHeader.Line(browser!, endPoint), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    var encryptor = encrypted ? new PipelinedXor32Encryptor(new PipelinedSimpleModulusEncryptor(pipe.Output, PipelinedSimpleModulusEncryptor.DefaultClientKey).Writer) : null;
    var decryptor = encrypted ? new PipelinedSimpleModulusDecryptor(pipe.Input, PipelinedSimpleModulusDecryptor.DefaultClientKey) : null;
    var connection = new Connection(pipe, decryptor, encryptor, NullLogger<Connection>.Instance);
    var sendLock = new SemaphoreSlim(1, 1);

    connection.PacketReceived += packet => SendToBrowserAsync(packet.ToArray());
    connection.Disconnected += () => CloseQuietlyAsync(socket, WebSocketCloseStatus.NormalClosure, "server closed");

    async ValueTask SendToBrowserAsync(byte[] bytes)
    {
        await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(bytes, WebSocketMessageType.Binary, true, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            sendLock.Release();
        }
    }

    var receiving = connection.BeginReceiveAsync();
    try
    {
        await ForwardBrowserPacketsAsync(socket, connection, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
    {
        app.Logger.LogDebug("Relay to {EndPoint} ended: {Message}", endPoint, ex.Message);
    }
    finally
    {
        await connection.DisconnectAsync().ConfigureAwait(false);
        await receiving.ConfigureAwait(false);
        await CloseQuietlyAsync(socket, WebSocketCloseStatus.NormalClosure, "relay closed").ConfigureAwait(false);
    }
}

async Task ForwardBrowserPacketsAsync(WebSocket socket, Connection connection, CancellationToken cancellationToken)
{
    var buffer = new byte[MaximumPacketSize];
    var budget = visitorLimits.NewBucket();
    while (socket.State == WebSocketState.Open && connection.Connected)
    {
        var length = 0;
        ValueWebSocketReceiveResult result;
        do
        {
            if (length >= buffer.Length)
            {
                throw new InvalidOperationException("Packet too large.");
            }

            result = await socket.ReceiveAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            length += result.Count;
        }
        while (!result.EndOfMessage);

        if (!IsWholePacket(buffer.AsSpan(0, length)))
        {
            throw new InvalidOperationException("The browser sent a malformed packet.");
        }

        // A flood of packets (far more than playing sends) ends the connection.
        if (!budget.TryTake())
        {
            app.Logger.LogWarning("Closed a game connection: it sent packets too fast (more than {Rate} a second).", visitorLimits.Options.PacketsPerSecond);
            throw new InvalidOperationException("The browser sent packets too fast.");
        }

        using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
        {
            buffer.AsSpan(0, length).CopyTo(connection.Output.GetSpan(length));
            connection.Output.Advance(length);
            await connection.Output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

static bool IsWholePacket(ReadOnlySpan<byte> packet)
{
    if (packet.Length < 3)
    {
        return false;
    }

    return packet[0] switch
    {
        0xC1 or 0xC3 => packet[1] == packet.Length,
        0xC2 or 0xC4 => packet.Length >= 4 && ((packet[1] << 8) | packet[2]) == packet.Length,
        _ => false,
    };
}

static async ValueTask CloseQuietlyAsync(WebSocket socket, WebSocketCloseStatus status, string reason)
{
    try
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            await socket.CloseAsync(status, reason, CancellationToken.None).ConfigureAwait(false);
        }
    }
    catch (WebSocketException)
    {
        // The browser is already gone.
    }
}

internal partial class Program
{
    internal static Func<string, string?> BuildSecondaryApiBaseUrlResolver(
        Func<HostSettings?> loadLiveSettings,
        LauncherOptions launcherOptions,
        Func<int, int?, string> adminAt)
        => season =>
        {
            var l = loadLiveSettings();
            var s6 = l?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
            var s9 = l?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled;
            var arena = (l?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && s6 && s9;
            var classic = l?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
            return season switch
            {
                HnmoSeasonInstance.SeasonSix => s6 ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix), l?.AdminPort) : null,
                HnmoSeasonInstance.SeasonNine => s9 ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonNine), l?.AdminPort) : null,
                HnmoSeasonInstance.Arena => arena ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Arena), l?.AdminPort) : null,
                HnmoSeasonInstance.Classic => classic ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), l?.AdminPort) : null,
                _ => null,
            };
        };

    internal static void MapTopUpRoutes(
        WebApplication app,
        PortalOptions portalOptions,
        HttpClient topUpClient,
        Func<string> resolveDefaultBaseUrl)
    {
        async Task<IResult> ForwardTopUpAsync(HttpContext context, string action, bool allowSeason)
        {
            var resolvedBase = resolveDefaultBaseUrl();
            if (allowSeason
                && context.Request.Query.TryGetValue("season", out var seasonRaw)
                && seasonRaw.Count > 0
                && !string.IsNullOrWhiteSpace(seasonRaw[0]))
            {
                var (seasonUrl, error) = Website.ResolveSeasonApiBaseUrl(
                    context,
                    portalOptions,
                    portalOptions.ResolveSecondaryApiBaseUrl ?? (_ => null));
                if (error is not null)
                {
                    return error;
                }

                resolvedBase = seasonUrl ?? resolvedBase;
            }

            var forwardedAction = action;
            if (allowSeason && context.Request.Query.Count > 0)
            {
                var extraQuery = QueryString.Empty;
                foreach (var pair in context.Request.Query)
                {
                    if (string.Equals(pair.Key, "season", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var value in pair.Value)
                    {
                        if (value is not null)
                        {
                            extraQuery = extraQuery.Add(pair.Key, value);
                        }
                    }
                }

                forwardedAction += extraQuery.Value;
            }

            var topUpBase = resolvedBase.TrimEnd('/') + "/api/topup/";
            using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), topUpBase + forwardedAction);
            if (HttpMethods.IsPost(context.Request.Method))
            {
                using var reader = new StreamReader(context.Request.Body);
                var body = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
                if (body.Length > 64 * 1024)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                foreach (var header in new[] { "secure-token", "Authorization" })
                {
                    if (context.Request.Headers.TryGetValue(header, out var value))
                    {
                        request.Headers.TryAddWithoutValidation(header, value.ToString());
                    }
                }
            }

            try
            {
                using var response = await topUpClient.SendAsync(request, context.RequestAborted).ConfigureAwait(false);
                context.Response.Headers.CacheControl = "no-cache";
                var payload = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
                return Results.Content(payload, "application/json", statusCode: (int)response.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // The admin panel isn't up: the services send the webhook again later.
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }

        app.MapGet("/topup/info", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "info", allowSeason: true)));
        app.MapPost("/topup/pending", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "pending", allowSeason: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/topup/status", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "status", allowSeason: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/topup/casso", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "casso", allowSeason: false))).RequireRateLimiting("per-visitor");
        app.MapPost("/topup/sepay", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "sepay", allowSeason: false))).RequireRateLimiting("per-visitor");
    }
}
