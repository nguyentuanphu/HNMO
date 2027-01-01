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
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;
using Pipelines.Sockets.Unofficial;

// Set UTF-8 console output without a byte-order mark before writing any line so Vietnamese text renders cleanly
// in the Windows console. Ignore failures when there is no console or stdout is redirected to a file/pipe.
try
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
{
    // Keep the host's default encoding if changing console output encoding is not supported.
}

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
HNMO.Web.StartFailure.Watch(hnmoFolder);
var isToolCommand = HostAccountCliArguments.IsHostAccountCommand(args) || WorldDataMoveBackCli.IsCommand(args) || RescueCli.IsRescueCommand(args) || (args.Length > 0 && args[0].StartsWith("--pack", StringComparison.Ordinal));

// An update installed but never seen running, whose installer is gone (killed, or the computer restarted while it waited
// for the new version): an installer copy puts the old version back once this process has ended (Updater.cs, SF1). The
// version started by a running installer is left alone: the installer decides. One start at a time looks (S3).
if (!isToolCommand && Directory.Exists(Path.Combine(hnmoFolder, "save", "updates")))
{
    using var startLock = UpdateApplier.HoldStartLock(hnmoFolder, TimeSpan.FromSeconds(30), out var startLockFailure);
    if (startLock is null)
    {
        // N1: another start still looks at the update (or starts its way back): this one ends instead of looking too.
        // If the lock file itself cannot be written (e.g., permission or disk error), report that instead of blaming another start.
        Console.WriteLine(UpdateApplier.FormatStartLockFailureMessage(hnmoFolder, startLockFailure));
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
                + $"The game server waits: restore {UpdateApplier.IsSaveRestorePending(hnmoFolder) ?? "the backup from before the update"} (save/backups) {RescueText.RestoreEn()}.";
            UpdateApplier.ReportStartStopped(hnmoFolder, restoreNeeded);
            Console.Error.WriteLine(restoreNeeded);
            break;
        case UpdateApplier.PendingKind.RollBack when UpdateApplier.TryStartRollBack(hnmoFolder, pendingFolder!):
            Console.WriteLine("An update was never confirmed running: HNMO goes back to the version from before it and starts again.");
            return;
        case UpdateApplier.PendingKind.RollBack:
        case UpdateApplier.PendingKind.GaveUp:
            // M2: no loop. The tray shows its message for this exit code; the logs say what to do.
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

// Gets the game data back on a computer without the HNMO window (start-hnmo.sh --rescue).
if (RescueCli.IsRescueCommand(args))
{
    Environment.ExitCode = await RescueCli.RunAsync(args, Console.In, Console.Out).ConfigureAwait(false);
    return;
}

// The host account commands for a computer without a browser (start-hnmo.sh --create-admin / --reset-admin-password).
if (HostAccountCliArguments.IsHostAccountCommand(args))
{
    Environment.ExitCode = await HostAccountCli.RunAsync(args, Console.In, Console.Out, HostAccountCli.ReadHidden).ConfigureAwait(false);
    return;
}

if (WorldDataMoveBackCli.IsCommand(args))
{
    Environment.ExitCode = await WorldDataMoveBackCli.RunAsync(args, Console.In, Console.Out).ConfigureAwait(false);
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

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxConcurrentConnections = 2000;
    kestrel.Limits.MaxConcurrentUpgradedConnections = 1000;
    kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
    kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(60);
    kestrel.Limits.MinRequestBodyDataRate = new Microsoft.AspNetCore.Server.Kestrel.Core.MinDataRate(240, TimeSpan.FromSeconds(5));
    kestrel.Limits.MaxRequestBodySize = 1_100_000;
});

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
if (launcherOptions.Enabled && Directory.Exists(Path.GetDirectoryName(configuredSaveDir)))
{
    var saveWriteCheck = HNMO.Web.StalePortAndSaveWriteRecovery.CheckAndRepairSaveWriteAccess(configuredSaveDir);
    if (!saveWriteCheck.Writable)
    {
        Console.Error.WriteLine($"{saveWriteCheck.MessageEn} / {saveWriteCheck.MessageVi}");
    }
}

if (launcherOptions.Enabled || File.Exists(settingsPath))
{
    var legacyAppSettings = Path.Combine(bridgeRoot, "appsettings.json");
    var legacyConnectionXml = Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.ServerPath, "ConnectionSettings.xml"));
    var isNewSettingsFile = !File.Exists(settingsPath);
    try
    {
        hostSettings = HostSettingsStore.LoadOrMigrate(settingsPath, legacyAppSettings, legacyConnectionXml, HostSettingsStore.StartBusyWait);
    }
    catch (HostSettingsUnreadableException ex)
    {
        // Ports, seasons and limits would all be wrong with default settings: the host's file stays as it is, and HNMO
        // says in the console, in the log and (by its exit code) in the tray what to do.
        try
        {
            var logs = Directory.CreateDirectory(Path.Combine(configuredSaveDir, "logs")).FullName;
            File.AppendAllText(Path.Combine(logs, "launcher.log"), $"{ControlOperations.FormatSydneyTime(DateTimeOffset.UtcNow)} {ex.Message}{Environment.NewLine}");
        }
        catch (Exception log) when (log is IOException or UnauthorizedAccessException)
        {
            // The console shows it.
        }

        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = HostSettingsStore.UnreadableSettingsExitCode;
        return;
    }

    Console.WriteLine("HNMO: settings read / đã đọc cài đặt"); // start-hnmo.sh waits for it
    if (OldWelcomeCoins.TakeOver(settingsPath, hostSettings, isNewSettingsFile, builder.Configuration.GetSection("Portal")) is { } welcomeCoins)
    {
        Console.WriteLine(welcomeCoins);
    }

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
    launcherOptions.StandaloneSharedHostMode = hostSettings.StandaloneSharedHostMode;
    launcherOptions.MovesWorldData = true;
    launcherOptions.SeasonSixEnabled = hostSettings.SeasonSixEnabled;
    launcherOptions.SeasonNineEnabled = hostSettings.SeasonNineEnabled;
    launcherOptions.ArenaEnabled = hostSettings.ArenaEnabled;
    launcherOptions.ClassicEnabled = hostSettings.ClassicEnabled;
    launcherOptions.GameAddress = hostSettings.GameAddress;
    launcherOptions.GameAddressRefreshSeconds = hostSettings.GameAddressRefreshSeconds;
    launcherOptions.OpenBrowserUrl = hostSettings.OpenBrowserUrl;
    HostSettingsStore.HubLinkReader = saveDir => new HNMO.Integrity.SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked;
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

    var folderOffset = DeveloperFolderPortPlanner.ResolveRuntimePortOffset();
    var baseAdminPort = Uri.TryCreate(launcherOptions.AdminUrl, UriKind.Absolute, out var aUri) ? aUri.Port : 8095;
    if (folderOffset == 0 && launcherOptions.Enabled && !HasArg("--Launcher:WebPort") && !hasCliUrls && !hasEnvUrls)
    {
        var hubPolicyPath = Path.Combine(configuredSaveDir, HubFolderLimits.StateFileName);
        var devPolicy = HNMO.Integrity.BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
            hubPolicyPath,
            DateTime.UtcNow,
            HostMachineIdentity.MachineId,
            HostMachineIdentity.LegacyMachineId);
        if (devPolicy.IsVerified && devPolicy.DeveloperMachine == true && devPolicy.FolderLimitEnforced == false)
        {
            var savedOffset = DeveloperFolderPortPlanner.ReadSavedOffset(configuredSaveDir);
            if (savedOffset > 0 && DeveloperFolderPortPlanner.IsBlockInRange(
                savedOffset,
                launcherOptions.WebPort,
                baseAdminPort,
                launcherOptions.ConnectServerPort,
                baseDatabasePort: launcherOptions.DatabasePort))
            {
                folderOffset = savedOffset;
            }
            else if (DeveloperFolderPortPlanner.TryFindFreeOffset(
                DeveloperFolderPortPlanner.CollectBoundTcpPorts(),
                out var freeOffset,
                launcherOptions.WebPort,
                baseAdminPort,
                launcherOptions.ConnectServerPort,
                baseDatabasePort: launcherOptions.DatabasePort))
            {
                folderOffset = freeOffset;
                DeveloperFolderPortPlanner.SaveOffset(configuredSaveDir, freeOffset);
            }
            else
            {
                Console.Error.WriteLine($"[HNMO] No collision-free port block found in 0..{DeveloperFolderPortPlanner.MaxOffset}; using base ports (offset 0).");
            }
        }
    }

    if (folderOffset > 0 && !DeveloperFolderPortPlanner.IsBlockInRange(
        folderOffset,
        launcherOptions.WebPort,
        baseAdminPort,
        launcherOptions.ConnectServerPort,
        baseDatabasePort: launcherOptions.DatabasePort))
    {
        Console.Error.WriteLine($"[HNMO] Refused {DeveloperFolderPortPlanner.EnvironmentVariableName}={folderOffset}: shifted ports exceed {DeveloperFolderPortPlanner.MaxAllowedPort}; using base ports (offset 0).");
        folderOffset = 0;
    }

    if (folderOffset > 0)
    {
        launcherOptions.FolderPortOffset = folderOffset;
        if (!HasArg("--Launcher:WebPort") && !hasCliUrls && !hasEnvUrls)
        {
            launcherOptions.WebPort = DeveloperFolderPortPlanner.ApplyOffset(launcherOptions.WebPort, folderOffset);
            launcherOptions.OpenBrowserUrl = $"http://localhost:{launcherOptions.WebPort}/";
            builder.WebHost.UseUrls($"http://localhost:{launcherOptions.WebPort}");
        }

        if (!HasArg("--Launcher:AdminUrl"))
        {
            launcherOptions.AdminUrl = $"http://127.0.0.1:{DeveloperFolderPortPlanner.ApplyOffset(baseAdminPort, folderOffset)}";
        }

        if (!HasArg("--Launcher:ConnectServerPort"))
        {
            launcherOptions.ConnectServerPort = DeveloperFolderPortPlanner.ApplyOffset(launcherOptions.ConnectServerPort, folderOffset);
        }

        if (!HasArg("--Launcher:DatabasePort"))
        {
            launcherOptions.DatabasePort = DeveloperFolderPortPlanner.ApplyOffset(launcherOptions.DatabasePort, folderOffset);
        }

        portalOptions.ApiBaseUrl = launcherOptions.PrimaryAdminUrl;
        portalOptions.ConnectServerPort = launcherOptions.PrimaryConnectServerPort;
    }
}

var managementControlPort = HNMO.Web.ControlAccessPolicy.ResolveManagementControlPort(hostSettings);
var managementWildcardConflictWarning = false;
if (managementControlPort > 0 && managementControlPort != launcherOptions.WebPort)
{
    var baseUrlsSource = builder.Configuration["Urls"]
        ?? Environment.GetEnvironmentVariable("ASPNETCORE_URLS")
        ?? hostSettings?.WebUrls
        ?? $"http://127.0.0.1:{launcherOptions.WebPort}";
    var (resolvedUrls, addedListener, wildcardWarning) = HNMO.Web.ControlAccessPolicy.ResolveManagementListenerUrls(
        baseUrlsSource,
        managementControlPort,
        launcherOptions.WebPort,
        hostSettings);
    managementWildcardConflictWarning = wildcardWarning;
    if (addedListener)
    {
        builder.WebHost.UseUrls(resolvedUrls.ToArray());
    }
}

portalOptions.SettingsFilePath = launcherOptions.SettingsFilePath;
portalOptions.ConnectServerPort = launcherOptions.PrimaryConnectServerPort;

HostSettings? LoadLiveSettings() => File.Exists(settingsPath) ? HostSettingsStore.TryLoad(settingsPath) : null;

string AdminAt(int offset, int? overridePort = null)
{
    var adminPort = overridePort ?? (Uri.TryCreate(launcherOptions.AdminUrl, UriKind.Absolute, out var adminAddress) ? adminAddress.Port : 8095);
    return new UriBuilder(launcherOptions.AdminUrl) { Port = adminPort + offset }.Uri.ToString().TrimEnd('/');
}

// The launcher knows which season it left off; without it, the settings tell which one may run.
GameLauncher? launcherOfAddresses = null;
string ResolvePrimarySeason(HostSettings? live) => launcherOfAddresses?.PrimarySeason ?? launcherOptions.PrimarySeason(live);

string ResolvePrimaryAdminUrl()
{
    if (HasArg("--Launcher:AdminUrl") || HasArg("--Portal:ApiBaseUrl"))
    {
        return portalOptions.ApiBaseUrl;
    }

    return GameLauncher.ResolveHostAdminUrl(launcherOptions, LoadLiveSettings(), launcherOfAddresses?.PrimarySeason);
}

int ResolvePrimaryConnectPort() =>
    GameLauncher.ResolveHostConnectPort(launcherOptions, LoadLiveSettings(), launcherOfAddresses?.PrimarySeason);

portalOptions.ResolveApiBaseUrl = ResolvePrimaryAdminUrl;
portalOptions.ResolveSecondaryApiBaseUrl = BuildSecondaryApiBaseUrlResolver(LoadLiveSettings, launcherOptions, AdminAt);
portalOptions.ResolveSecondaryApiKey = season =>
    Portal.ResolveSecondaryApiKeyFile(season, portalOptions, builder.Environment.ContentRootPath);
portalOptions.ResolveConnectServerPort = ResolvePrimaryConnectPort;

var headlessNoBrowser = GameLauncher.ShouldSuppressBrowserHeadless(args, Environment.GetEnvironmentVariable("HNMO_NO_BROWSER"));
var noBrowser = args.Any(arg => string.Equals(arg, "--no-browser", StringComparison.OrdinalIgnoreCase));
var resolvedSaveDir = Path.GetFullPath(Path.Combine(bridgeRoot, launcherOptions.SavePath));
var hostAccountReady = File.Exists(Path.Combine(resolvedSaveDir, HostAccountEndpoints.HostAccountReadyFileName));
launcherOptions.HeadlessNoBrowser = headlessNoBrowser;
launcherOptions.NoBrowser = noBrowser;
if (headlessNoBrowser || noBrowser)
{
    launcherOptions.OpenBrowserUrl = null;
}

// Started again while this HNMO (or another) already runs: its web port is taken. An HNMO there answers /health:
// open its control page instead of failing on the port (owner's report, 2026-11-21: a second start only failed).
if (launcherOptions.Enabled && await GameLauncher.IsPortOpenAsync(launcherOptions.WebPort, CancellationToken.None).ConfigureAwait(false))
{
    var adminControl = $"{ResolvePrimaryAdminUrl().TrimEnd('/')}/server-control";
    if (await AlreadyRunningHnmoAsync(launcherOptions.WebPort).ConfigureAwait(false))
    {
        var adminBase = ResolvePrimaryAdminUrl().TrimEnd('/');
        var targetUrl = !hostAccountReady
            ? $"{adminBase}/create-host-account"
            : adminControl;
        Console.WriteLine($"HNMO is already running: {targetUrl} / HNMO đang chạy rồi: {targetUrl}");
        if (!headlessNoBrowser && !noBrowser && !Console.IsOutputRedirected)
        {
            var token = !hostAccountReady ? HostSetupSecret.TryRead(resolvedSaveDir) : null;
            var openUrl = GameLauncher.BuildConsoleAdminUrl(adminBase, !hostAccountReady, token);
            GameLauncher.OpenBrowser(openUrl);
        }
        else if (!hostAccountReady && !OperatingSystem.IsWindows())
        {
            Console.WriteLine("Run ./start-hnmo.sh to print the sign-up URL with the host token on your terminal.");
        }

        Console.WriteLine($"Open {targetUrl}");
        return;
    }

    var owner = PortOwner.Describe(launcherOptions.WebPort);
    Console.Error.WriteLine($"Another program uses port {launcherOptions.WebPort}{(owner is null ? string.Empty : $": {owner}")}. Close it and start HNMO again. / "
        + $"Một chương trình khác đang dùng cổng {launcherOptions.WebPort}{(owner is null ? string.Empty : $": {owner}")}. Hãy tắt nó rồi mở lại HNMO.");
    Environment.ExitCode = 1;
    return;
}
// Before HNMO opens its first own connection: none of them may take the port of a season.
using var portReservation = launcherOptions.Enabled ? PortReservation.Start(LoadLiveSettings()?.ConnectServerPort ?? launcherOptions.ConnectServerPort, launcherOptions.DatabasePort, Path.Combine(resolvedSaveDir, "player-ports.json")) : null;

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
if (OperatingSystem.IsWindows() && Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
{
    builder.Host.ConfigureServices((_, services) =>
    {
        if (OperatingSystem.IsWindows())
        {
            HNMO.Web.HnmoWindowsServiceLifetime.ReplaceHostLifetime(services);
        }
    });
}

// Covers up to 60s save-players + 60s shutdown-and-save + 45s clean host exit + DB stop buffer (matches systemd TimeoutStopSec=200).
builder.Host.ConfigureHostOptions(host => host.ShutdownTimeout = TimeSpan.FromSeconds(200));
builder.Services.AddHttpClient();
// Update downloads (Updater.cs) follow no redirect: the hub's download token is never sent to another address.
builder.Services.AddHttpClient(HnmoUpdater.DownloadClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient(HubLinkService.HttpClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddHttpForwarder();
// Request rates per visitor address / account for the website, relay upgrade, read and payment endpoints (VisitorLimits.cs covers active game connections).
builder.Services.AddRateLimiter(BridgeRateLimiter.Configure);
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.TypeInfoResolverChain.Insert(0, BridgeJsonContext.Default);
});
if (launcherOptions.Enabled)
{
    // One left by a crash names the season of that run; start-hnmo.sh reads it as soon as the secret below is new.
    if (!isToolCommand && Path.GetDirectoryName(Path.GetFullPath(settingsPath)) is { } oldSeasonFolder)
    {
        PrimarySeasonFile.Delete(oldSeasonFolder);
    }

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
var realmCatalog = new RealmEndpointCatalog(RealmSources, new HttpClient { Timeout = TimeSpan.FromSeconds(5) }, () => launcherOptions.HostSetupToken, SharedHostSource)
{
    SnapshotRead = snapshot => portReservation?.SetSeason(snapshot.Realm, snapshot.Endpoints.Select(e => e.PrimaryPort)),
};
builder.Services.AddSingleton(services => new RealmReadiness(
    new WebSocketRelayChannelFactory(() => relayBase),
    realmCatalog,
    services.GetRequiredService<ILoggerFactory>().CreateLogger("WebReadiness"),
    relayOffset));
builder.Services.AddHostedService<RealmReadinessService>();
builder.Services.AddSingleton(services =>
{
    var upnpLogger = services.GetRequiredService<ILoggerFactory>().CreateLogger("UpnpPortForwarding");
    var transport = new DefaultUpnpGatewayTransport(upnpLogger);
    return new UpnpPortForwardingEngine(
        () => HostSettingsStore.LoadOrCreateStrict(settingsPath),
        updated =>
        {
            var latest = HostSettingsStore.LoadOrCreateStrict(settingsPath);
            latest.UpnpEnabled = updated.UpnpEnabled;
            latest.UpnpIncludeWebPort = updated.UpnpIncludeWebPort;
            latest.UpnpIncludeGamePorts = updated.UpnpIncludeGamePorts;
            latest.UpnpLeaseDurationSeconds = updated.UpnpLeaseDurationSeconds;
            HostSettingsStore.Save(settingsPath, latest);
            hostSettings = latest;
        },
        () => launcherOptions.WebPort,
        () => realmCatalog.CurrentSnapshots(),
        transport,
        upnpLogger,
        ownsTransport: true,
        isAllowed: () => HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.OpenPorts, Path.GetDirectoryName(settingsPath)!));
});
builder.Services.AddHostedService(services => new UpnpPortForwardingHostedService(
    services.GetRequiredService<UpnpPortForwardingEngine>(),
    services.GetRequiredService<ILogger<UpnpPortForwardingHostedService>>()));

IReadOnlyList<RealmSource> RealmSources() => BuildRealmSources(LoadLiveSettings(), launcherOptions, AdminAt, launcherOfAddresses);

RealmSource? SharedHostSource() => BuildSharedHostSource(LoadLiveSettings(), launcherOptions, AdminAt);

bool IsRefusedRelayPort(int port) =>
    RelayPorts.IsRefused(port, launcherOptions.DatabasePort, Uri.TryCreate(launcherOptions.AdminUrl, UriKind.Absolute, out var admin) ? admin.Port : 8095, launcherOptions.WebPort);

var app = builder.Build();
launcherOfAddresses = launcherOptions.Enabled ? app.Services.GetService<GameLauncher>() : null;
var realmReadiness = app.Services.GetRequiredService<RealmReadiness>();
var domainTunnel = new CloudflaredTunnelService(
    app.Environment.ContentRootPath,
    app.Services.GetRequiredService<ILogger<CloudflaredTunnelService>>(),
    saveDir: resolvedSaveDir,
    settingsProvider: LoadLiveSettings);
app.Lifetime.ApplicationStopping.Register(domainTunnel.Dispose);
if (!isToolCommand)
{
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
    {
        try
        {
            var bootSettings = LoadLiveSettings() ?? hostSettings;
            if (bootSettings is { CloudflaredAutoStart: true } && CloudflaredTokenStore.HasToken(resolvedSaveDir))
            {
                var bootWebPort = bootSettings.WebPort is >= 1 and <= 65535 ? bootSettings.WebPort : launcherOptions.WebPort;
                await domainTunnel.StartConfiguredAsync(bootWebPort, bootSettings, app.Lifetime.ApplicationStopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning("Cloudflare tunnel auto-start failed: {Message}", ex.Message);
        }
    }));
}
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
    int ConfirmAdminPort() => Uri.TryCreate(ResolvePrimaryAdminUrl(), UriKind.Absolute, out var confirmAdmin) ? confirmAdmin.Port : 8095;
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => UpdateApplier.ConfirmWhenHealthyAsync(hnmoFolder, launcherOptions.WebPort, ConfirmAdminPort, app.Lifetime.ApplicationStopping, launcherOfAddresses is { } seasons ? seasons.AdminPortsOfSeasonsWhichShouldRun : null)));

    // What a finished update left in save/updates goes, also what an earlier version left there (UpdateLeftovers.cs).
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => UpdateLeftovers.KeepCleanAsync(
        hnmoFolder,
        async () => (await UpdateApplier.CheckHealthAsync(launcherOptions.WebPort, ConfirmAdminPort(), null, null).ConfigureAwait(false)).Healthy,
        app.Lifetime.ApplicationStopping)));

    // The programs which only read files (the tray icon, start-hnmo.sh, the server programs) learn the primary season here.
    if (launcherOptions.Enabled && Path.GetDirectoryName(Path.GetFullPath(settingsPath)) is { } saveFolder)
    {
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => PrimarySeasonWriter.RunAsync(
            saveFolder,
            () => ResolvePrimarySeason(LoadLiveSettings()),
            ConfirmAdminPort,
            app.Logger,
            app.Lifetime.ApplicationStopping)));
    }

    if (launcherOptions.Enabled && !headlessNoBrowser && !noBrowser && !Console.IsInputRedirected)
    {
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => RunConsoleOpenKeyLoopAsync(
            ResolvePrimaryAdminUrl,
            resolvedSaveDir,
            launcherOptions.HostSetupToken,
            app.Logger,
            app.Lifetime.ApplicationStopping)));
    }
}
var contentRoot = app.Environment.ContentRootPath;
var webRoot = Path.GetFullPath(Path.Combine(contentRoot, (HasArg("--HNMO:WebRoot") ? app.Configuration["HNMO:WebRoot"] : hostSettings?.WebRoot) ?? app.Configuration["HNMO:WebRoot"] ?? "../public"));
var dataPath = Path.Combine(contentRoot, (HasArg("--HNMO:DataPath") ? app.Configuration["HNMO:DataPath"] : hostSettings?.DataPath) ?? app.Configuration["HNMO:DataPath"] ?? "../../src/bin/Data");
var fullDataPath = Path.GetFullPath(dataPath);
var configuredS9Data = app.Configuration["HNMO:S9DataPath"];
if (!isToolCommand
    && string.IsNullOrWhiteSpace(configuredS9Data)
    && string.Equals(fullDataPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Path.Combine(hnmoFolder, "Data"), StringComparison.OrdinalIgnoreCase))
{
    // Acquires UpdateApplier.HoldStartLock internally so migration cannot race another start or update confirmation.
    // On the first unconfirmed boot after a 1.0.7 -> 1.0.8 self-update, journal.jsonl/verify.json defer migration until the next start;
    // once confirmed, packs move to Data/packs/s9 and custom loose files move to Data/s9 (preserving Data_S9 on PartialConflict).
    try
    {
        DataLayoutMigration.TryMigrate(hnmoFolder, app.Logger);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Data_S9 migration failed unexpectedly during startup; continuing with existing layout.");
    }
}
// Each season has its own data root: /data/... is the base game (Season 6.3) for everyone, /data/s9/... is
// the Season 9 pack (Data/packs/s9/*.hpk, plus any migrated loose files in Data/s9) first — falling back to
// sibling Data_S9 only when neither new-layout folder has files (such as a source checkout) — and the base game
// for whatever the pack doesn't have. The web game asks under the root of the world the player picked, so a
// Season 9 pack never changes what a Season 6 world shows.
var gameFiles = new GameFiles(fullDataPath, app.Logger);
app.Lifetime.ApplicationStopping.Register(gameFiles.Dispose);
var s9Files = DataLayoutMigration.OpenSeasonNineFiles(fullDataPath, configuredS9Data, contentRoot, gameFiles, app.Logger);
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
        var trimmed = entry.Trim();
        if (trimmed.Contains('/') && System.Net.IPNetwork.TryParse(trimmed, out var network))
        {
            forwardedHeaders.KnownIPNetworks.Add(network);
        }
        else if (IPAddress.TryParse(trimmed, out var proxyIp))
        {
            forwardedHeaders.KnownProxies.Add(proxyIp);
        }
    }
}

var trustCloudflare = string.Equals(
    Environment.GetEnvironmentVariable("HNMO_TRUST_CLOUDFLARE") ?? app.Configuration["HNMO:TrustCloudflare"],
    "1",
    StringComparison.OrdinalIgnoreCase)
    || string.Equals(Environment.GetEnvironmentVariable("HNMO_TRUST_CLOUDFLARE") ?? app.Configuration["HNMO:TrustCloudflare"], "true", StringComparison.OrdinalIgnoreCase);
if (trustCloudflare)
{
    string[] cloudflareCidrs =
    [
        "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22",
        "141.101.64.0/18", "108.162.192.0/18", "190.93.240.0/20", "188.114.96.0/20",
        "197.234.240.0/22", "198.41.128.0/17", "162.158.0.0/15", "104.16.0.0/13",
        "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
        "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32",
        "2405:8100::/32", "2a06:98c0::/29", "2c0f:f248::/32",
    ];
    foreach (var cidr in cloudflareCidrs)
    {
        if (System.Net.IPNetwork.TryParse(cidr, out var cfNet))
        {
            forwardedHeaders.KnownIPNetworks.Add(cfNet);
        }
    }
}

HNMO.Web.ControlAccessPolicy.ApplyTrustedControlProxies(forwardedHeaders, hostSettings?.TrustedControlProxies);

// Capture the direct socket peer IP before UseForwardedHeaders rewrites Connection.RemoteIpAddress.
app.Use((context, next) =>
{
    if (context.Connection.RemoteIpAddress is { } rawRemoteIp)
    {
        context.Items[HNMO.Web.ControlAccessPolicy.RawRemoteIpItemKey] = rawRemoteIp;
    }

    return next(context);
});
app.UseForwardedHeaders(forwardedHeaders);
if (managementControlPort < 0)
{
    app.Logger.LogWarning("The management port (ManagementControlPort or HNMO_MANAGEMENT_PORT) is not valid or already used by HNMO; paired devices are refused until it is changed and HNMO is started again.");
}

if (managementWildcardConflictWarning)
{
    app.Logger.LogWarning("ManagementControlPort {Port} is already bound on a wildcard address in WebUrls without a valid private ManagementAllowedPeers/TrustedControlProxies allowlist; runtime control access remains fail-closed.", managementControlPort);
}

app.Use((context, next) =>
{
    var liveMgmtPort = HNMO.Web.LiveHostSettings.ReadManagementPort(settingsPath);
    if (!HNMO.Web.ControlAccessPolicy.IsPathAllowedOnManagementListener(context, managementControlPort, liveMgmtPort, launcherOptions.WebPort))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return context.Response.WriteAsJsonAsync(
            HNMO.Web.ControlV2Endpoints.BuildErrorResponse(
                "not_found",
                "Not found on the management listener.",
                "Không tìm thấy trên cổng quản lý."));
    }

    return next(context);
});
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

// Password guessing on the website, per account (audit 2.8) + strict 64 KB bounded JSON guard before buffering/parsing:
// any /portal/* or /website/* POST exceeding its route cap fails closed with 413 regardless of X-HNMO-Session or chunked encoding.
// Runs before UseRateLimiter so auth-strict can partition by parsed loginName under shared NAT IPs.
app.Use((context, next) => AccountGuessGuard.InvokeWithBodyLimitAsync(context, next, app.Logger));
app.UseRateLimiter();
TunnelEndpoints.UseCloudflareAdminGate(
    app,
    LoadLiveSettings,
    ct => AdminGateway.Current?.PathAsync(ct) ?? Task.FromResult("/adminpanel"),
    isOwnTunnelActive: () => domainTunnel.IsRunning);
var visitorLimits = new VisitorLimits(app.Configuration.GetSection("Limits").Get<VisitorLimitOptions>() ?? new VisitorLimitOptions());

string? LiveSeasonAdminUrl(int offset, Func<HostSettings?, bool> enabledSelector, bool fallbackEnabled, string fallbackUrl)
{
    var live = File.Exists(settingsPath) ? HostSettingsStore.TryLoad(settingsPath) : null;
    if (!(live is not null ? enabledSelector(live) : fallbackEnabled))
    {
        return null;
    }

    if (live is { AdminPort: > 0 })
    {
        return new UriBuilder(launcherOptions.AdminUrl) { Port = live.AdminPort + offset }.Uri.ToString().TrimEnd('/');
    }

    return fallbackUrl;
}

string? LiveSeasonNineAdminUrl() => launcherOptions.SeasonNineDataAvailable
    ? LiveSeasonAdminUrl(1, s => s!.SeasonNineEnabled, launcherOptions.SeasonNineEnabled, launcherOptions.SeasonNineAdminUrl)
    : null;
string? LiveArenaAdminUrl() => Program.ResolveArenaAdminUrl(LoadLiveSettings, launcherOptions);
string? LiveClassicAdminUrl() => LiveSeasonAdminUrl(3, s => s!.ClassicEnabled, launcherOptions.ClassicEnabled, launcherOptions.ClassicAdminUrl);
portalOptions.SeasonNineApiBaseUrl = LiveSeasonNineAdminUrl;
portalOptions.ArenaApiBaseUrl = LiveArenaAdminUrl;
portalOptions.ClassicApiBaseUrl = LiveClassicAdminUrl;

// The admin panel at the website's secret admin path (AdminGateway.cs); before everything else.
AdminGateway.Use(app, new AdminGateway(
    portalOptions,
    app.Services.GetRequiredService<Yarp.ReverseProxy.Forwarder.IHttpForwarder>(),
    app.Services.GetRequiredService<IHttpClientFactory>(),
    app.Services.GetRequiredService<ILogger<AdminGateway>>(),
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.SeasonNine),
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.Arena),
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.Classic),
    ResolvePrimaryAdminUrl,
    () => AdminGateway.ResolveSeasonSixAdminUrl(LoadLiveSettings(), launcherOptions.AdminUrl, launcherOptions.SeasonSixEnabled, launcherOptions.StandaloneSharedHostMode),
    () => app.Services.GetService<GameLauncher>()?.DescribeWorldDataMove(),
    () => HNMO.Integrity.SavedHostRules.IsAllowed(HNMO.Integrity.HostFeatureKeys.RemoteAdminPanel, Path.GetDirectoryName(settingsPath)!)));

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
        clientMacos = status.ClientMacos,
        clientMacosComingSoon = status.ClientMacosComingSoon,
        clientMacosMessage = status.ClientMacosMessage,
        clientMacosTag = status.ClientMacosTag,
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
}).RequireRateLimiting("website-read");
var startingLauncher = app.Services.GetRequiredService<GameLauncher>();
startingLauncher.WebReadiness = realmReadiness;
// The game's name players see: set in the admin panel (the "Game name" plug-in), asked from its public
// endpoint and kept for 30 seconds; falls back to setup-complete.json or the default while the admin panel doesn't answer.
const string DefaultGameName = "HenryN Mu Online";
var configuredGameNameAdmin = app.Configuration["GameName:AdminUrl"];
string ResolveGameNameBaseUrl() =>
    (configuredGameNameAdmin
        ?? (HasArg("--Launcher:AdminUrl") ? app.Configuration["Launcher:AdminUrl"] : null)
        ?? ResolvePrimaryAdminUrl()).TrimEnd('/');
string CurrentGameNameSource() => ResolveGameNameBaseUrl() + "/api/game-name";
var gameNameClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
var gameInfoLock = new SemaphoreSlim(1, 1);
var gameInfo = Tuple.Create(GameLauncher.TryReadSetupGameName(startingLauncher.SaveFullPath) ?? DefaultGameName, new Dictionary<string, string>(), DateTime.MinValue); // swapped whole
app.MapGet("/", (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return Results.Redirect("/home.html");
});
TunnelEndpoints.MapRealmEntryRoutes(app, LoadLiveSettings, launcherOptions, startingLauncher);
var gameLogoUrl = string.Empty;
async Task RefreshGameInfoAsync(HttpContext context)
{
    var whiteLabelAllowed = HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", Path.GetDirectoryName(settingsPath));
    if (whiteLabelAllowed && DateTime.UtcNow < gameInfo.Item3)
    {
        return;
    }

    await gameInfoLock.WaitAsync(context.RequestAborted).ConfigureAwait(false);
    try
    {
        whiteLabelAllowed = HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", Path.GetDirectoryName(settingsPath));
        if (!whiteLabelAllowed)
        {
            gameLogoUrl = string.Empty;
            gameInfo = Tuple.Create(HostBrandSettings.DefaultName, new Dictionary<string, string>(), DateTime.MinValue);
            return;
        }

        if (DateTime.UtcNow < gameInfo.Item3)
        {
            return;
        }

        var localBrand = HostSettingsStore.TryLoad(settingsPath)?.Brand;
        if (localBrand is not null && !string.IsNullOrWhiteSpace(localBrand.Name))
        {
            var localLinks = new Dictionary<string, string>();
            void AddLink(string key, string raw)
            {
                var safe = HostBrandSettings.SanitizeHttpsLink(raw);
                if (safe.Length > 0)
                {
                    localLinks[key] = safe;
                }
            }

            AddLink("website", localBrand.WebsiteLink);
            AddLink("zalo", localBrand.ZaloLink);
            AddLink("discord", localBrand.DiscordLink);
            AddLink("facebook", localBrand.FacebookLink);
            gameLogoUrl = localBrand.EffectiveWebsiteLogoUrl;
            gameInfo = Tuple.Create(localBrand.EffectiveName, localLinks, DateTime.UtcNow.AddSeconds(5));
            return;
        }

        var (name, links, logoUrl) = (gameInfo.Item1, gameInfo.Item2, gameLogoUrl);
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(await gameNameClient.GetStringAsync(CurrentGameNameSource(), context.RequestAborted).ConfigureAwait(false));
            var root = document.RootElement;
            if (root.TryGetProperty("name", out var value) && HostBrandSettings.SanitizeName(value.GetString()) is { Length: > 0 } fetched)
            {
                name = fetched;
            }

            if (root.TryGetProperty("logoUrl", out var logoEl) && logoEl.GetString() is { } fetchedLogo)
            {
                logoUrl = fetchedLogo.Trim();
            }

            links = new Dictionary<string, string>();
            if (root.TryGetProperty("links", out var linkList) && linkList.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var link in linkList.EnumerateObject())
                {
                    var safeUrl = HostBrandSettings.SanitizeHttpsLink(link.Value.GetString());
                    if (safeUrl.Length > 0)
                    {
                        links[link.Name] = safeUrl;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // The admin panel is still starting or not reachable: keep what's known.
        }

        gameLogoUrl = logoUrl;
        gameInfo = Tuple.Create(name, links, DateTime.UtcNow.AddSeconds(30));
    }
    finally
    {
        gameInfoLock.Release();
    }
}

app.MapGet("/game-name.json", async (HttpContext context) =>
{
    await RefreshGameInfoAsync(context).ConfigureAwait(false);
    context.Response.Headers.CacheControl = "no-cache";
    return Results.Json(new { name = gameInfo.Item1, links = gameInfo.Item2, logoUrl = gameLogoUrl });
}).RequireRateLimiting("website-read");
IReadOnlyList<ClientDownloadSeason> BuildDownloadSeasons(ClientDownloadMetadata metadata, int basePort)
{
    var liveDownloadSettings = LoadLiveSettings();
    var s6On = liveDownloadSettings?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
    var s9On = (liveDownloadSettings?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled) && launcherOptions.SeasonNineDataAvailable;
    var classicOn = liveDownloadSettings?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
    var arenaOn = (liveDownloadSettings?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && HnmoSeasonInstance.HasArenaDependencies(s6On, s9On, classicOn);
    var baseConnectPort = liveDownloadSettings?.ConnectServerPort ?? launcherOptions.ConnectServerPort;
    var filteredMetadata = metadata with
    {
        Seasons = metadata.Seasons.Where(s =>
            (string.Equals(s.Id, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase) && s6On)
            || (string.Equals(s.Id, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase) && s9On)
            || (string.Equals(s.Id, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase) && arenaOn)
            || (string.Equals(s.Id, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase) && classicOn)
            || (!HnmoSeasonInstance.IsKnown(s.Id))).ToList(),
    };
    return ClientDownloadPage.BuildDownloadSeasons(
        filteredMetadata,
        baseConnectPort,
        s6Enabled: s6On,
        s6Online: realmReadiness.Get(HnmoSeasonInstance.SeasonSix).WebReady,
        s9Enabled: s9On,
        s9Port: ClientDownloadPage.FallbackSeasonPort(HnmoSeasonInstance.SeasonNine, baseConnectPort),
        s9Online: realmReadiness.Get(HnmoSeasonInstance.SeasonNine).WebReady,
        arenaEnabled: arenaOn,
        arenaPort: ClientDownloadPage.FallbackSeasonPort(HnmoSeasonInstance.Arena, baseConnectPort),
        arenaOnline: realmReadiness.Get(HnmoSeasonInstance.Arena).WebReady,
        classicEnabled: classicOn,
        classicPort: ClientDownloadPage.FallbackSeasonPort(HnmoSeasonInstance.Classic, baseConnectPort),
        classicOnline: realmReadiness.Get(HnmoSeasonInstance.Classic).WebReady);
}

app.MapGet("/download/hnmo-server.json", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    await RefreshGameInfoAsync(ctx).ConfigureAwait(false);
    var http = clients.CreateClient();
    var metadata = await ClientDownloadPage.FetchMetadataAsync(http, portalOptions.EffectiveApiBaseUrl, ctx.RequestAborted).ConfigureAwait(false);
    var basePort = metadata.ConnectPort ?? ResolvePrimaryConnectPort();
    var seasons = BuildDownloadSeasons(metadata, basePort);
    var displayName = !string.IsNullOrWhiteSpace(metadata.GameName) ? metadata.GameName : gameInfo.Item1;
    var liveDownload = LoadLiveSettings();
    var (webUrl, gameHost) = ClientDownloadPage.ResolveSplitEndpoint(
        ctx.Request.Host.Host,
        liveDownload?.PublicDomainUrl,
        liveDownload?.GameAddress ?? launcherOptions.GameAddress);
    var season = ctx.Request.Query["season"].ToString();
    var json = ClientDownloadPage.BuildServerProfileJson(displayName, gameHost, basePort, season, seasons, webUrl);
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers.ContentDisposition = "attachment; filename=\"hnmo-server.json\"";
    return Results.Text(json, "application/json; charset=utf-8");
}).RequireRateLimiting("website-read");

app.MapGet("/download/host-start.exe", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    var season = ctx.Request.Query["season"].ToString();
    if (!HNMO.Web.HostStartFileBuilder.IsValidOptionalSeason(season))
    {
        return Results.BadRequest(new { error = "invalid_season", message = "Season must be one of: s6, s9, arena, classic." });
    }

    await RefreshGameInfoAsync(ctx).ConfigureAwait(false);
    var stubPath = HNMO.Web.HostStartFileBuilder.ResolveBaseStubPath(AppContext.BaseDirectory);
    if (stubPath is null)
    {
        return Results.NotFound(new { error = "host_start_stub_unavailable" });
    }

    var http = clients.CreateClient();
    var metadata = await ClientDownloadPage.FetchMetadataAsync(http, portalOptions.EffectiveApiBaseUrl, ctx.RequestAborted).ConfigureAwait(false);
    var basePort = metadata.ConnectPort ?? ResolvePrimaryConnectPort();
    var displayName = !string.IsNullOrWhiteSpace(metadata.GameName) ? metadata.GameName : gameInfo.Item1;
    var liveDownload = LoadLiveSettings();
    var (_, gameHost) = ClientDownloadPage.ResolveSplitEndpoint(
        ctx.Request.Host.Host,
        liveDownload?.PublicDomainUrl,
        liveDownload?.GameAddress ?? launcherOptions.GameAddress);
    var stubBytes = await File.ReadAllBytesAsync(stubPath, ctx.RequestAborted).ConfigureAwait(false);

    // Prefer validated 16/32/48/256 host-logo-icon.ico (supports PNG/JPEG/WebP logos converted at upload).
    byte[]? iconBytes = null;
    string? iconRelPath = null;
    const int maxLogoDownloadBytes = HNMO.Interfaces.HostBrandAssetValidator.MaxIconBytes;
    var brandIconEndpoint = portalOptions.EffectiveApiBaseUrl.TrimEnd('/') + "/api/website/brand-icon";
    if (Uri.TryCreate(brandIconEndpoint, UriKind.Absolute, out var brandIconUri))
    {
        try
        {
            using var noRedirectHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var iconHttp = new HttpClient(noRedirectHandler) { Timeout = TimeSpan.FromSeconds(5) };
            using var iconResp = await iconHttp.GetAsync(brandIconUri, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted).ConfigureAwait(false);
            if (iconResp.IsSuccessStatusCode
                && (iconResp.Content.Headers.ContentLength is null || iconResp.Content.Headers.ContentLength <= maxLogoDownloadBytes))
            {
                await using var iconStream = await iconResp.Content.ReadAsStreamAsync(ctx.RequestAborted).ConfigureAwait(false);
                using var iconMs = new MemoryStream();
                var iconBuf = new byte[16 * 1024];
                var iconTotal = 0;
                var iconExceeded = false;
                while (true)
                {
                    var n = await iconStream.ReadAsync(iconBuf.AsMemory(0, iconBuf.Length), ctx.RequestAborted).ConfigureAwait(false);
                    if (n == 0)
                    {
                        break;
                    }

                    iconTotal += n;
                    if (iconTotal > maxLogoDownloadBytes)
                    {
                        iconExceeded = true;
                        break;
                    }

                    await iconMs.WriteAsync(iconBuf.AsMemory(0, n), ctx.RequestAborted).ConfigureAwait(false);
                }

                if (!iconExceeded && iconTotal > 0)
                {
                    var candidate = iconMs.ToArray();
                    if (HNMO.Interfaces.PeIconResourceWriter.ValidateMultiSizeIcoFrames(candidate, out _))
                    {
                        iconBytes = candidate;
                        iconRelPath = HNMO.Interfaces.HostBrandLogoProcessor.IconFileName;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Fall back to direct brand-logo fetch below.
        }
    }

    // Fallback: fetch saved brand logo bytes directly (supports PNG uploaded before multi-size icon generation).
    var effectiveLogoUrl = !string.IsNullOrWhiteSpace(metadata.LogoUrl) ? metadata.LogoUrl : gameLogoUrl;
    Uri? logoUri = null;
    if (iconBytes is null && !string.IsNullOrWhiteSpace(effectiveLogoUrl))
    {
        if (Uri.TryCreate(effectiveLogoUrl, UriKind.Absolute, out var absUri)
            && (absUri.Scheme == Uri.UriSchemeHttps
                || (absUri.Scheme == Uri.UriSchemeHttp && absUri.IsLoopback)))
        {
            logoUri = absUri;
        }
        else if (effectiveLogoUrl.StartsWith("/", StringComparison.Ordinal)
            && Uri.TryCreate(portalOptions.EffectiveApiBaseUrl.TrimEnd('/') + effectiveLogoUrl, UriKind.Absolute, out var relUri))
        {
            logoUri = relUri;
        }
    }

    if (logoUri is not null)
    {
        try
        {
            using var noRedirectHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var logoHttp = new HttpClient(noRedirectHandler) { Timeout = TimeSpan.FromSeconds(5) };
            using var resp = await logoHttp.GetAsync(logoUri, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode
                && (resp.Content.Headers.ContentLength is null || resp.Content.Headers.ContentLength <= maxLogoDownloadBytes))
            {
                await using var stream = await resp.Content.ReadAsStreamAsync(ctx.RequestAborted).ConfigureAwait(false);
                using var ms = new MemoryStream();
                var buffer = new byte[16 * 1024];
                var total = 0;
                var exceeded = false;
                while (true)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ctx.RequestAborted).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    total += read;
                    if (total > maxLogoDownloadBytes)
                    {
                        exceeded = true;
                        break;
                    }

                    await ms.WriteAsync(buffer.AsMemory(0, read), ctx.RequestAborted).ConfigureAwait(false);
                }

                if (!exceeded && total > 0)
                {
                    iconBytes = ms.ToArray();
                    var ext = Path.GetExtension(logoUri.AbsolutePath);
                    iconRelPath = string.IsNullOrWhiteSpace(ext) ? "logo.png" : "logo" + ext.ToLowerInvariant();
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Logo fetch failed transiently: fall back to base stub icon.
        }
    }

    var (exeBytes, fileName, etag) = HNMO.Web.HostStartFileBuilder.GetOrBuildCached(
        stubBytes,
        displayName,
        gameHost,
        basePort,
        string.IsNullOrWhiteSpace(season) ? null : season,
        iconRelPath,
        iconBytes);

    ctx.Response.Headers.ETag = etag;
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    var encodedName = Uri.EscapeDataString(fileName);
    ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"HNMO.exe\"; filename*=UTF-8''{encodedName}";
    return Results.File(exeBytes, "application/octet-stream");
}).RequireRateLimiting("website-read");
app.MapGet("/download/client", async (HttpContext ctx, IHttpClientFactory clients) =>
{
    await RefreshGameInfoAsync(ctx).ConfigureAwait(false);
    var http = clients.CreateClient();
    var statusTask = GetHubDownloadStatusAsync(clients);
    var metadataTask = ClientDownloadPage.FetchMetadataAsync(http, portalOptions.EffectiveApiBaseUrl, ctx.RequestAborted);
    await Task.WhenAll(statusTask, metadataTask).ConfigureAwait(false);
    var status = await statusTask.ConfigureAwait(false);
    var metadata = await metadataTask.ConfigureAwait(false);
    var clientUrl = status.ClientUrl ?? ClientDownloadPage.FallbackClientUrl(HNMO.Interfaces.DeveloperHubAddress.Url);
    var basePort = metadata.ConnectPort ?? ResolvePrimaryConnectPort();
    var seasons = BuildDownloadSeasons(metadata, basePort);
    var displayName = !string.IsNullOrWhiteSpace(metadata.GameName) ? metadata.GameName : gameInfo.Item1;
    var liveDownload = LoadLiveSettings();
    var (webUrl, gameHost) = ClientDownloadPage.ResolveSplitEndpoint(
        ctx.Request.Host.Host,
        liveDownload?.PublicDomainUrl,
        liveDownload?.GameAddress ?? launcherOptions.GameAddress);
    var season = ctx.Request.Query["season"].ToString();
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Content(
        ClientDownloadPage.RenderHtml(
            displayName,
            gameHost,
            basePort,
            clientUrl,
            season,
            seasons,
            metadata.LogoUrl,
            metadata.Theme,
            status,
            webUrl,
            hostStartAvailable: HNMO.Web.HostStartFileBuilder.ResolveBaseStubPath(AppContext.BaseDirectory) is not null),
        "text/html; charset=utf-8");
}).RequireRateLimiting("website-read");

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
string CurrentTopUpBase() => ResolveGameNameBaseUrl() + "/api/topup/";
var topUpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
var topUpReports = new TopUpReportKeeper(
    Path.Combine(startingLauncher.SaveFullPath, TopUpReportKeeper.FolderName),
    topUpClient,
    ResolveGameNameBaseUrl,
    app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TopUpReports"));
app.Lifetime.ApplicationStarted.Register(() => _ = topUpReports.StartAsync(app.Lifetime.ApplicationStopping));
MapTopUpRoutes(
    app,
    portalOptions,
    topUpClient,
    ResolveGameNameBaseUrl,
    () => LoadLiveSettings()?.StandaloneSharedHostMode ?? launcherOptions.StandaloneSharedHostMode,
    topUpReports);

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
contentTypes.Mappings[".opus"] = "audio/ogg";
contentTypes.Mappings[".ogg"] = "audio/ogg";
contentTypes.Mappings[".m4a"] = "audio/mp4";
async Task<bool> TryServeWebDataAsync(HttpContext context, string path)
{
    var local = Path.GetFullPath(Path.Combine(webData, path));
    if (local.StartsWith(webData + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(local))
    {
        var type = contentTypes.TryGetContentType(local, out var foundType) ? foundType : "application/octet-stream";
        await GameFiles.ServeLocalFileAsync(context, local, type).ConfigureAwait(false);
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
    context.Response.Headers.CacheControl = "no-store";
    return Results.Json(ControlEndpoints.BuildSeasonsPayload(launcherOptions, app.Services.GetService<GameLauncher>(), realmReadiness, s9Files is not null));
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
// The website's own requests need a world (accounts with their characters, market, guides): with a Shared Host they go to
// the first season which is on, as without one. The web pages leave the season out for that one.
portalOptions.PlayableApiBaseUrlResolver = HasArg("--Portal:ApiBaseUrl")
    ? ResolvePrimaryAdminUrl
    : BuildPlayableApiBaseUrlResolver(LoadLiveSettings, launcherOptions, ResolvePrimaryAdminUrl, portalOptions.ResolveSecondaryApiBaseUrl!);
string? LiveSeasonSixUrl() => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.SeasonSix);
Website.Map(
    app,
    portalOptions,
    app.Services.GetRequiredService<IHttpClientFactory>(),
    LiveSeasonNineAdminUrl,
    LiveArenaAdminUrl,
    () => portalOptions.ResolveSecondaryApiBaseUrl!(HnmoSeasonInstance.Classic),
    LiveSeasonSixUrl,
    readPolicy: "website-read",
    resolveSecondaryApiBaseUrl: portalOptions.ResolveSecondaryApiBaseUrl);
Portal.Map(app, new Portal(
    portalOptions,
    contentRoot,
    app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(),
    app.Services.GetRequiredService<ILogger<Portal>>(),
    readiness: realmReadiness,
    resolveSecondaryApiBaseUrl: portalOptions.ResolveSecondaryApiBaseUrl) { WebReadiness = realmReadiness }, authPolicy: "auth-strict");
ControlEndpoints.Map(
    app,
    app.Services.GetRequiredService<GameLauncher>(),
    app.Services.GetRequiredService<ControlMaintenanceService>(),
    launcherOptions,
    contentRoot,
    webRoot,
    app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(),
    app.Logger,
    portalOptions,
    realmReadiness,
    new HubLinkService(
        Path.GetFullPath(Path.Combine(contentRoot, launcherOptions.SavePath)),
        () => app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(HubLinkService.HttpClientName),
        app.Logger,
        loopbackPortProvider: () => launcherOptions.WebPort),
    app.Services.GetRequiredService<UpnpPortForwardingEngine>());
TunnelEndpoints.Map(app, launcherOptions, domainTunnel, LoadLiveSettings, resolvedSaveDir);
HostAccountEndpoints.Map(app, launcherOptions, app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(), Path.GetFullPath(Path.Combine(contentRoot, portalOptions.ApiKeyFile)), Path.GetFullPath(Path.Combine(contentRoot, launcherOptions.SavePath)), ResolvePrimaryAdminUrl);
app.Logger.LogInformation(
    "Web client: {WebRoot}. Game data: {DataRoot} ({Mode}).",
    webRoot,
    gameFiles.Root,
    gameFiles.UsingPacks ? $"{gameFiles.PackCount} packs, {gameFiles.PackedEntryCount} entries" : "loose files");

var relayRefusals = new RepeatedWarning(TimeProvider.System, TimeSpan.FromHours(1));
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
        if (relayRefusals.ShouldLog(port, $"host {host[..Math.Min(host.Length, 253)]}"))
        {
            app.Logger.LogWarning("Refused relay to {Host}:{Port}, it isn't an allowed host.", host, port);
        }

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
        if (relayRefusals.ShouldLog(port, decision.Refusal))
        {
            app.Logger.LogWarning("Refused relay to {Host}:{Port}: {Reason}.", host, port, decision.Refusal);
        }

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

    var browser = HostOnly.RelayedBrowser(context, launcherOptions.HostSetupToken);
    using var socket = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
    {
        // A browser whose network is gone closes nothing: without an answer to the relay's ping its game session ends, so
        // that the player who comes back isn't refused as still signed in.
        KeepAliveInterval = TimeSpan.FromSeconds(20),
        KeepAliveTimeout = TimeSpan.FromSeconds(30),
    }).ConfigureAwait(false);
    await RelayAsync(socket, decision, encrypted, context.Request.Query["beat"] == "1", browser, context.RequestAborted).ConfigureAwait(false);
}).RequireRateLimiting("relay-upgrade");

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

async Task RelayAsync(WebSocket socket, RelayDecision decision, bool encrypted, bool beats, IPEndPoint? browser, CancellationToken cancellationToken)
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
        if (SelfConnection.Reset(pipe.Socket))
        {
            pipe.Dispose();
            throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused);
        }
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

    using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    var encryptor = encrypted ? new PipelinedXor32Encryptor(new PipelinedSimpleModulusEncryptor(pipe.Output, PipelinedSimpleModulusEncryptor.DefaultClientKey).Writer) : null;
    var decryptor = encrypted ? new PipelinedSimpleModulusDecryptor(pipe.Input, PipelinedSimpleModulusDecryptor.DefaultClientKey) : null;
    var connection = new Connection(pipe, decryptor, encryptor, NullLogger<Connection>.Instance, remoteEndPoint: null, idleTimeout: TimeSpan.FromMinutes(3));
    var sendLock = new SemaphoreSlim(1, 1);

    connection.PacketReceived += packet => SendToBrowserAsync(packet.ToArray(), WebSocketMessageType.Binary);
    connection.Disconnected += () => CloseQuietlyAsync(socket, WebSocketCloseStatus.NormalClosure, "server closed");

    async ValueTask SendToBrowserAsync(byte[] bytes, WebSocketMessageType type)
    {
        try
        {
            await sendLock.WaitAsync(sessionCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (socket.State == WebSocketState.Open && !sessionCts.IsCancellationRequested)
            {
                using var sendTimeout = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
                sendTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                await socket.SendAsync(bytes, type, true, sendTimeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            sessionCts.Cancel();
        }
        finally
        {
            try
            {
                sendLock.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    // The page can't see the ping of the WebSocket itself: a short text frame tells it that the link is there
    // (client: net/linkWatch.ts). Only for a page that asks: an older one would take it for a packet.
    async Task BeatAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(sessionCts.Token).ConfigureAwait(false))
            {
                await SendToBrowserAsync("beat"u8.ToArray(), WebSocketMessageType.Text).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The session ended.
        }
    }

    var receiving = connection.BeginReceiveAsync();
    var beating = beats ? BeatAsync() : Task.CompletedTask;
    try
    {
        await ForwardBrowserPacketsAsync(socket, connection, sessionCts.Token).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
    {
        app.Logger.LogDebug("Relay to {EndPoint} ended: {Message}", endPoint, ex.Message);
    }
    finally
    {
        sessionCts.Cancel();
        await connection.DisconnectAsync().ConfigureAwait(false);
        await receiving.ConfigureAwait(false);
        await beating.ConfigureAwait(false);
        await CloseQuietlyAsync(socket, WebSocketCloseStatus.NormalClosure, "relay closed").ConfigureAwait(false);
        pipe.Dispose();
        sendLock.Dispose();
    }
}

async Task ForwardBrowserPacketsAsync(WebSocket socket, Connection connection, CancellationToken cancellationToken)
{
    const int MaxFramesPerMessage = 64;
    var buffer = ArrayPool<byte>.Shared.Rent(MaximumPacketSize);
    var budget = visitorLimits.NewBucket();
    try
    {
        while (socket.State == WebSocketState.Open && connection.Connected && !cancellationToken.IsCancellationRequested)
        {
            var length = 0;
            var frames = 0;
            ValueWebSocketReceiveResult result;
            using var assemblyTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            do
            {
                if (length >= MaximumPacketSize)
                {
                    throw new InvalidOperationException("Packet too large.");
                }

                if (++frames > MaxFramesPerMessage)
                {
                    throw new InvalidOperationException("Too many WebSocket fragments in one packet.");
                }

                // Charge rate budget per WebSocket frame to block 1-byte/0-byte frame floods.
                if (!budget.TryTake())
                {
                    app.Logger.LogWarning("Closed a game connection: it sent frames/packets too fast (more than {Rate} a second).", visitorLimits.Options.PacketsPerSecond);
                    throw new InvalidOperationException("The browser sent packets too fast.");
                }

                result = await socket.ReceiveAsync(buffer.AsMemory(length, MaximumPacketSize - length), assemblyTimeout.Token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                if (result.Count == 0 && !result.EndOfMessage)
                {
                    throw new InvalidOperationException("Zero-byte non-terminating WebSocket frame.");
                }

                length += result.Count;
                if (frames == 1 && !result.EndOfMessage)
                {
                    // The rest of a started packet has to come; a player who sends nothing (the character choice) may wait.
                    assemblyTimeout.CancelAfter(TimeSpan.FromSeconds(30));
                }
            }
            while (!result.EndOfMessage);

            if (!IsWholePacket(buffer.AsSpan(0, length)))
            {
                throw new InvalidOperationException("The browser sent a malformed packet.");
            }

            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                buffer.AsSpan(0, length).CopyTo(connection.Output.GetSpan(length));
                connection.Output.Advance(length);
                await connection.Output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }
    finally
    {
        ArrayPool<byte>.Shared.Return(buffer);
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
    catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
    {
        // The browser is already gone.
    }
}

internal partial class Program
{
    /// <summary>The Realms the endpoint catalog and the web readiness ask, each at its own admin panel.</summary>
    /// <param name="live">The saved host settings, if there are any.</param>
    /// <param name="launcherOptions">The launcher options, used without saved settings.</param>
    /// <param name="adminAt">Builds an admin panel address from its port offset and the saved admin port.</param>
    /// <param name="launcher">The launcher, which knows the seasons its start left off (no Hub link).</param>
    /// <returns>All Realms, with the ones marked which are off or were left off.</returns>
    internal static IReadOnlyList<RealmSource> BuildRealmSources(HostSettings? live, LauncherOptions launcherOptions, Func<int, int?, string> adminAt, GameLauncher? launcher = null)
    {
        var standalone = live?.StandaloneSharedHostMode ?? launcherOptions.StandaloneSharedHostMode;
        var connectPort = live?.ConnectServerPort ?? launcherOptions.ConnectServerPort;
        var (s6, s9, arena, classic) = ControlEndpoints.SeasonsWhichShouldRun(launcherOptions, live, launcher, launcherOptions.SeasonNineDataAvailable);
        RealmSource Source(string season, bool enabled) => new(
            season,
            adminAt(HnmoSeasonInstance.AdminPortOffsetFor(season, standalone), live?.AdminPort),
            enabled,
            connectPort + HnmoSeasonInstance.PortOffsetFor(season));
        return
        [
            Source(HnmoSeasonInstance.SeasonSix, s6),
            Source(HnmoSeasonInstance.SeasonNine, s9),
            Source(HnmoSeasonInstance.Arena, arena),
            Source(HnmoSeasonInstance.Classic, classic),
        ];
    }

    /// <summary>The Shared Host, which holds every Realm's connect server in the standalone layout.</summary>
    /// <param name="live">The saved host settings, if there are any.</param>
    /// <param name="launcherOptions">The launcher options, used without saved settings.</param>
    /// <param name="adminAt">Builds an admin panel address from its port offset and the saved admin port.</param>
    /// <returns>The Shared Host, or <c>null</c> when each Realm runs its own connect server.</returns>
    internal static RealmSource? BuildSharedHostSource(HostSettings? live, LauncherOptions launcherOptions, Func<int, int?, string> adminAt) =>
        live?.StandaloneSharedHostMode ?? launcherOptions.StandaloneSharedHostMode
            ? new RealmSource(RealmEndpointCatalog.SharedHostKey, adminAt(0, live?.AdminPort), true, live?.ConnectServerPort ?? launcherOptions.ConnectServerPort)
            : null;

    internal static string? ResolveArenaAdminUrl(
        Func<HostSettings?> loadLiveSettings,
        LauncherOptions launcherOptions)
    {
        var live = loadLiveSettings();
        var s6 = live?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
        var s9 = (live?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled) && launcherOptions.SeasonNineDataAvailable;
        var classic = live?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
        var arena = live?.ArenaEnabled ?? launcherOptions.ArenaEnabled;
        if (!arena || !HnmoSeasonInstance.HasArenaDependencies(s6, s9, classic))
        {
            return null;
        }

        if (live is { AdminPort: > 0 })
        {
            return new UriBuilder(launcherOptions.AdminUrl)
            {
                Port = live.AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Arena),
            }.Uri.ToString().TrimEnd('/');
        }

        return launcherOptions.ArenaAdminUrl;
    }

    internal static Func<string, string?> BuildSecondaryApiBaseUrlResolver(
        Func<HostSettings?> loadLiveSettings,
        LauncherOptions launcherOptions,
        Func<int, int?, string> adminAt)
        => season =>
        {
            var l = loadLiveSettings();
            var s6 = l?.SeasonSixEnabled ?? launcherOptions.SeasonSixEnabled;
            var s9 = (l?.SeasonNineEnabled ?? launcherOptions.SeasonNineEnabled) && launcherOptions.SeasonNineDataAvailable;
            var classic = l?.ClassicEnabled ?? launcherOptions.ClassicEnabled;
            var arena = (l?.ArenaEnabled ?? launcherOptions.ArenaEnabled) && HnmoSeasonInstance.HasArenaDependencies(s6, s9, classic);
            return season switch
            {
                HnmoSeasonInstance.SeasonSix => s6 ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, l?.StandaloneSharedHostMode ?? launcherOptions.StandaloneSharedHostMode), l?.AdminPort) : null,
                HnmoSeasonInstance.SeasonNine => s9 ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonNine), l?.AdminPort) : null,
                HnmoSeasonInstance.Arena => arena ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Arena), l?.AdminPort) : null,
                HnmoSeasonInstance.Classic => classic ? adminAt(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), l?.AdminPort) : null,
                _ => null,
            };
        };

    /// <summary>
    /// Builds the resolver of the panel which answers the website's requests without a season. The Shared Host has no
    /// world, so there it is the panel of the first season which is on; the host's own panel only when no season is on.
    /// </summary>
    internal static Func<string> BuildPlayableApiBaseUrlResolver(
        Func<HostSettings?> loadLiveSettings,
        LauncherOptions launcherOptions,
        Func<string> resolveHostUrl,
        Func<string, string?> resolveSeasonUrl)
        => () =>
        {
            if (!(loadLiveSettings()?.StandaloneSharedHostMode ?? launcherOptions.StandaloneSharedHostMode))
            {
                return resolveHostUrl();
            }

            return resolveSeasonUrl(HnmoSeasonInstance.SeasonSix)
                ?? resolveSeasonUrl(HnmoSeasonInstance.SeasonNine)
                ?? resolveSeasonUrl(HnmoSeasonInstance.Classic)
                ?? resolveHostUrl();
        };

    internal static void HandleConsoleOpenShortcut(
        string primaryAdminUrl,
        string saveDir,
        string? hostSetupToken,
        Func<string?, ILogger?, bool> openBrowser,
        ILogger? logger)
    {
        var firstRun = !File.Exists(Path.Combine(saveDir, HostAccountEndpoints.HostAccountReadyFileName));
        var token = firstRun
            ? (string.IsNullOrWhiteSpace(hostSetupToken) ? HostSetupSecret.TryRead(saveDir) : hostSetupToken)
            : null;
        var url = GameLauncher.BuildConsoleAdminUrl(primaryAdminUrl, firstRun, token);
        openBrowser(url, logger);
    }

    private static async Task RunConsoleOpenKeyLoopAsync(
        Func<string> resolvePrimaryAdminUrl,
        string saveDir,
        string? hostSetupToken,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (Console.KeyAvailable)
                {
                    var key = Console.ReadKey(intercept: true);
                    if (key.Key == ConsoleKey.O)
                    {
                        HandleConsoleOpenShortcut(resolvePrimaryAdminUrl(), saveDir, hostSetupToken, GameLauncher.OpenBrowser, logger);
                    }
                }

                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or IOException)
        {
            // Redirected/closed console or shutdown.
        }
    }

    internal static void MapTopUpRoutes(
        WebApplication app,
        PortalOptions portalOptions,
        HttpClient topUpClient,
        Func<string> resolveDefaultBaseUrl,
        Func<bool>? isSharedHostMode = null,
        TopUpReportKeeper? reports = null)
    {
        async Task<IResult> ForwardTopUpAsync(HttpContext context, string action, bool allowSeason)
        {
            var resolvedBase = resolveDefaultBaseUrl();

            // The Shared Host keeps the top-ups of all seasons, also of one which is off.
            var keepsSeason = isSharedHostMode?.Invoke() == true;
            if (allowSeason
                && context.Request.Query.TryGetValue("season", out var seasonRaw)
                && seasonRaw.Count > 0
                && !string.IsNullOrWhiteSpace(seasonRaw[0]))
            {
                var (seasonUrl, error) = Website.ResolveSeasonApiBaseUrl(
                    context,
                    portalOptions,
                    keepsSeason ? _ => resolvedBase : portalOptions.ResolveSecondaryApiBaseUrl ?? (_ => null));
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
                    if (!keepsSeason && string.Equals(pair.Key, "season", StringComparison.OrdinalIgnoreCase))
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
            var body = string.Empty;
            if (HttpMethods.IsPost(context.Request.Method))
            {
                using var reader = new StreamReader(context.Request.Body);
                body = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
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
                if (TopUpReportKeeper.IsUndelivered((int)response.StatusCode))
                {
                    reports?.Keep(action, body, context.Request.Headers);
                }

                context.Response.Headers.CacheControl = "no-cache";
                var payload = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
                return Results.Content(payload, "application/json", statusCode: (int)response.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // The admin panel isn't up: the report waits here, and the services send it again later.
                reports?.Keep(action, body, context.Request.Headers);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }

        app.MapGet("/topup/info", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "info", allowSeason: true))).RequireRateLimiting("website-read");
        app.MapPost("/topup/pending", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "pending", allowSeason: true))).RequireRateLimiting("topup-pending");
        app.MapGet("/topup/status", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "status", allowSeason: true))).RequireRateLimiting("topup-status");
        app.MapPost("/topup/casso", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "casso", allowSeason: false))).RequireRateLimiting("per-visitor");
        app.MapPost("/topup/sepay", (Func<HttpContext, Task<IResult>>)(context => ForwardTopUpAsync(context, "sepay", allowSeason: false))).RequireRateLimiting("per-visitor");
    }
}
