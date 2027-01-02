// Starts the whole game from one program: a portable PostgreSQL that keeps the save
// game in the HNMO folder, then the game server (with its admin panel), then opens the
// browser. Stopping HNMO (closing its window or Ctrl+C) stops both again.
//
// Only active when "Launcher:Enabled" is true, which the HNMO folder sets; in
// development the server and database are started separately.

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Security.Core;
using HNMO.Web;
using Npgsql;

internal sealed class LauncherOptions
{
    public bool Enabled { get; set; }

    public string PostgresPath { get; set; } = "../postgres/bin";

    public string SavePath { get; set; } = "../save";

    public int DatabasePort { get; set; } = 55432;

    public string DatabasePassword { get; set; } = "admin";

    public string ServerPath { get; set; } = "../server";

    public string ServerProgram { get; set; } = "HNMO.Startup";

    public string AdminUrl { get; set; } = "http://127.0.0.1:8095";

    // The secret between this program and the admin panel it starts (host account setup); new at each start.
    public string HostSetupToken { get; set; } = string.Empty;

    public int ConnectServerPort { get; set; } = 44406;

    public string? OpenBrowserUrl { get; set; } = "http://localhost:8080/";

    public bool NoBrowser { get; set; }

    public bool HeadlessNoBrowser { get; set; }

    public string? SettingsFilePath { get; set; }

    public int WebPort { get; set; } = 8080;

    /// <summary>Gets or sets the runtime port offset applied to all servers in this folder on a developer computer.</summary>
    public int FolderPortOffset { get; set; }

    /// <summary>Gets or sets the address advertised for public hosting behind a router or NAT (HostSettings.GameAddress); empty: local default.</summary>
    public string GameAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets how often a looked up GameAddress is looked up again (HostSettings.GameAddressRefreshSeconds).</summary>
    public int GameAddressRefreshSeconds { get; set; } = 300;

    /// <summary>Gets or sets a value indicating whether the Season 9 data pack is present in this package.</summary>
    public bool SeasonNineDataAvailable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether pinned standalone Shared Host mode is enabled (no floating primary promotion).</summary>
    public bool StandaloneSharedHostMode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a start of HNMO changes to <see cref="StandaloneSharedHostMode"/> by itself and
    /// moves the Season 6.3 data for it.
    /// </summary>
    public bool MovesWorldData { get; set; }

    /// <summary>Gets or sets a value indicating whether the Season 6.3 game server program runs (when false, S6 runs background AdminPanel &amp; services only).</summary>
    public bool SeasonSixEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a Season 9 game server program runs too (HostSettings.SeasonNineEnabled).</summary>
    public bool SeasonNineEnabled { get; set; }

    /// <summary>Gets the Season 9 program's connect server port: Season 6.3's plus 100 (HnmoSeasonInstance).</summary>
    public int SeasonNineConnectServerPort => this.ConnectServerPort + HnmoSeasonInstance.SeasonNinePortOffset;

    /// <summary>Gets the Season 9 program's admin panel: the next port after Season 6.3's.</summary>
    public string SeasonNineAdminUrl => new UriBuilder(this.AdminUrl) { Port = new Uri(this.AdminUrl).Port + 1 }.Uri.ToString().TrimEnd('/');

    /// <summary>Gets or sets a value indicating whether the HNMO Arena program runs too (HostSettings.ArenaEnabled).</summary>
    public bool ArenaEnabled { get; set; }

    /// <summary>Gets the Arena program's connect server port: Season 6.3's plus 200 (HnmoSeasonInstance).</summary>
    public int ArenaConnectServerPort => this.ConnectServerPort + HnmoSeasonInstance.ArenaPortOffset;

    /// <summary>Gets the Arena program's admin panel: two ports after Season 6.3's.</summary>
    public string ArenaAdminUrl => new UriBuilder(this.AdminUrl) { Port = new Uri(this.AdminUrl).Port + 2 }.Uri.ToString().TrimEnd('/');

    /// <summary>Gets or sets a value indicating whether the Classic 0.97d independent realm runs too (HostSettings.ClassicEnabled).</summary>
    public bool ClassicEnabled { get; set; }

    /// <summary>Gets the Classic 0.97d program's connect server port: Season 6.3's plus 300 (HnmoSeasonInstance).</summary>
    public int ClassicConnectServerPort => this.ConnectServerPort + HnmoSeasonInstance.ClassicPortOffset;

    /// <summary>Gets the Classic 0.97d program's admin panel: three ports after Season 6.3's.</summary>
    public string ClassicAdminUrl => new UriBuilder(this.AdminUrl) { Port = new Uri(this.AdminUrl).Port + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic) }.Uri.ToString().TrimEnd('/');

    /// <summary>Gets the AdminPanel URL of the primary season (<see cref="PrimarySeason"/>), or the Shared Host's in <see cref="StandaloneSharedHostMode"/>.</summary>
    public string PrimaryAdminUrl => this.StandaloneSharedHostMode ? this.AdminUrl : this.PrimarySeason() switch
    {
        HnmoSeasonInstance.SeasonNine => this.SeasonNineAdminUrl,
        HnmoSeasonInstance.Classic => this.ClassicAdminUrl,
        _ => this.AdminUrl,
    };

    /// <summary>Gets the ConnectServer port of the primary season (<see cref="PrimarySeason"/>), or the Shared Host's in <see cref="StandaloneSharedHostMode"/>.</summary>
    public int PrimaryConnectServerPort => this.StandaloneSharedHostMode
        ? this.ConnectServerPort
        : this.ConnectServerPort + HnmoSeasonInstance.PortOffsetFor(this.PrimarySeason());

    /// <summary>The primary season: the first one which is on and may run (<see cref="HostSettings.GetPrimarySeason"/>).</summary>
    /// <param name="settings">The host's settings, if the caller has read them already.</param>
    /// <returns>The season key.</returns>
    internal string PrimarySeason(HostSettings? settings = null)
    {
        settings ??= string.IsNullOrWhiteSpace(this.SettingsFilePath) ? null : HostSettingsStore.TryLoad(this.SettingsFilePath);
        settings ??= new HostSettings
        {
            SeasonSixEnabled = this.SeasonSixEnabled,
            SeasonNineEnabled = this.SeasonNineEnabled,
            ArenaEnabled = this.ArenaEnabled,
            ClassicEnabled = this.ClassicEnabled,
        };
        settings.IsSeasonNineDataMissing = !this.SeasonNineDataAvailable;
        return settings.GetPrimarySeason();
    }
}

internal sealed record RealmActionOutcome(
    bool Accepted,
    int StatusCode,
    string MessageKey,
    string MessageEn,
    string MessageVi,
    bool AlreadyRunning = false,
    int Started = 0,
    int Stopped = 0);

internal enum RealmOperationState
{
    Accepted = 0,
    Done = 1,
    Failed = 2,
}

internal sealed record RealmOperationOutcome(
    RealmOperationState State,
    string Season,
    string OperationId,
    int HttpStatusCode,
    string? MessageKey = null,
    string? MessageEn = null,
    string? MessageVi = null);

internal sealed partial class GameLauncher(LauncherOptions options, string contentRoot, IHostApplicationLifetime lifetime, ILogger<GameLauncher> logger) : IHostedService
{
    // Season 6.3's database in the launcher's save game database (Season 9 and the Arena add _s9 / _arena).
    private const string MainDatabaseName = "hnmo";
    internal const string LastShutdownFileName = "last-shutdown.json";

    // Allow up to 10 minutes for cold/crash-recovery PG startup under 3- or 4-realm host CPU contention.
    internal static TimeSpan DatabaseStartTimeout { get; set; } = TimeSpan.FromMinutes(10);
    internal static TimeSpan DatabaseStopTimeout { get; set; } = TimeSpan.FromMinutes(5);

    // How long a start or a shutdown of PostgreSQL is waited for.
    internal static TimeSpan DatabaseAnswerTimeout { get; set; } = TimeSpan.FromMinutes(1);

    // HNMO makes its database with --locale=C, so PostgreSQL prints FATAL: in English; any FATAL line
    // other than starting, stopping, recovery, or not-yet-accepting proves PostgreSQL is up and answering.
    private static readonly string[] DatabaseNotReadyFatalMessages = ["is shutting down", "is starting up", "in recovery mode", "not yet accepting connections"];
    internal static TimeSpan ServerStartTimeout { get; set; } = TimeSpan.FromMinutes(10);
    private static readonly HttpClient GracefulShutdownClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly TimeSpan DefaultGracefulSaveTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultGracefulStopTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DefaultGracefulShutdownTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DefaultProcessKillWaitTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultEndpointWaitWindow = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultControlSyncWaitTimeout = TimeSpan.FromSeconds(15);

    internal static TimeSpan GracefulSaveTimeout { get; set; } = DefaultGracefulSaveTimeout;
    internal static TimeSpan GracefulStopTimeout { get; set; } = DefaultGracefulStopTimeout;
    internal static TimeSpan GracefulShutdownTimeout { get; set; } = DefaultGracefulShutdownTimeout;
    internal static TimeSpan ProcessKillWaitTimeout { get; set; } = DefaultProcessKillWaitTimeout;
    internal static TimeSpan SecondaryStartTimeout { get; set; } = TimeSpan.FromMinutes(10);
    internal static TimeSpan EndpointWaitWindow { get; set; } = DefaultEndpointWaitWindow;
    internal static TimeSpan ControlSyncWaitTimeout { get; set; } = DefaultControlSyncWaitTimeout;
    internal Func<Process, bool>? KillProcessForTests { get; set; }

    private static TimeSpan ResolveEffectiveGracefulStopTimeout() =>
        GracefulStopTimeout != DefaultGracefulStopTimeout
            ? GracefulStopTimeout
            : (GracefulShutdownTimeout != DefaultGracefulShutdownTimeout ? GracefulShutdownTimeout : DefaultGracefulStopTimeout);

    private static TimeSpan ResolveEffectiveEndpointWaitWindow() =>
        EndpointWaitWindow != DefaultEndpointWaitWindow
            ? EndpointWaitWindow
            : (ControlSyncWaitTimeout != DefaultControlSyncWaitTimeout ? ControlSyncWaitTimeout : DefaultEndpointWaitWindow);

    private static int ResolveProcessKillWaitMs() =>
        Math.Clamp((int)ProcessKillWaitTimeout.TotalMilliseconds, 100, 60_000);

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    /// <summary>The log of Season 6.3 when it has its own program; <c>server.log</c> is then the one of the Shared Host.</summary>
    internal const string StandaloneSeasonSixLogFileName = "server-s6.log";

    private readonly HostLock _hostLock = new(Path.Combine(Path.GetFullPath(Path.Combine(contentRoot, options.SavePath)), ControlOperations.HostLockFileName));
    private readonly SemaphoreSlim _databaseStartLock = new(1, 1);
    private readonly object _cancelGate = new();
    private readonly object _operationSync = new();
    private readonly HashSet<string> _inFlightRealms = new(StringComparer.OrdinalIgnoreCase);
    private int _seasonSyncs;
    private long _operationSeq;
    private readonly ConcurrentDictionary<string, ControlOperationState> _operations = new(StringComparer.Ordinal);
    private static int _globalRestoreInProgressCount;
    private int _restoreInProgressCount;
    private string? _activeRestoreRunId;
    private Process? _server;
    private long _serverGeneration;
    private string? _serverShutdownToken;
    private string? _lastPrimaryError;
    private static HostSettings? LoadLiveHostSettings(LauncherOptions options) =>
        string.IsNullOrWhiteSpace(options.SettingsFilePath) ? null : HostSettingsStore.TryLoad(options.SettingsFilePath);

    internal bool IsSeasonSixEnabled() => LoadLiveHostSettings(options)?.SeasonSixEnabled ?? options.SeasonSixEnabled;

    internal bool IsSeasonNineEnabled() => LoadLiveHostSettings(options)?.SeasonNineEnabled ?? options.SeasonNineEnabled;

    internal bool IsArenaEnabled() => (LoadLiveHostSettings(options)?.ArenaEnabled ?? options.ArenaEnabled)
        && HnmoSeasonInstance.HasArenaDependencies(
            this.IsSeasonSixEnabled(),
            this.IsSeasonNineEnabled() && options.SeasonNineDataAvailable,
            this.IsClassicEnabled());

    internal bool IsClassicEnabled() => LoadLiveHostSettings(options)?.ClassicEnabled ?? options.ClassicEnabled;

    internal bool IsStandaloneSharedHostMode() => LoadLiveHostSettings(options)?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode;

    /// <summary>
    /// Decides whether <c>--init-world</c> must be passed when launching a realm process.
    /// Only returns <see langword="true"/> in standalone Shared Host mode when the launcher just created a fresh
    /// empty realm database, or when an earlier first start ended before the world was finished (never on a database with a
    /// world or players, and never for split <c>s6</c> when a legacy <c>hnmo</c> world exists to be migrated by
    /// <c>SplitSeasonSixMigrator</c>).
    /// </summary>
    internal static bool ShouldPassInitWorld(
        string season,
        bool databaseCreated,
        bool standaloneSharedHost,
        bool sourceHasLegacyWorld,
        bool worldIsUnfinished = false)
    {
        if (!standaloneSharedHost || !(databaseCreated || worldIsUnfinished))
        {
            return false;
        }

        if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return !sourceHasLegacyWorld;
        }

        return true;
    }

    internal sealed record PlannedRealmSlot(
        string Season,
        string DatabaseName,
        string AdminUrl,
        int ConnectPort,
        IReadOnlyDictionary<string, string> Environment);

    internal sealed record LaunchProcessPlan(
        bool StartsSharedHostFirst,
        string? SharedHostAdminUrl,
        int? SharedHostConnectPort,
        IReadOnlyDictionary<string, string>? SharedHostEnvironment,
        IReadOnlyList<PlannedRealmSlot> Realms);

    /// <summary>
    /// Builds the ordered process launch plan for standalone Shared Host mode (Shared Host first on offset 0 even
    /// when <see cref="HostSettings.SeasonSixEnabled"/> is false, followed by enabled realm child slots including
    /// standalone split <c>s6</c> on <c>AdminPort + 4</c> / <c>hnmo_s6</c>) or legacy <c>AllInOne</c> mode.
    /// </summary>
    internal LaunchProcessPlan BuildLaunchProcessPlan(HostSettings? settingsOverride = null)
    {
        var live = settingsOverride ?? this.EffectiveHostSettings();
        var standalone = live.StandaloneSharedHostMode;
        var s6 = live.SeasonSixEnabled;
        var s9 = live.SeasonNineEnabled && options.SeasonNineDataAvailable;
        var classic = live.ClassicEnabled;
        var arena = live.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(s6, s9, classic);
        var baseDb = string.IsNullOrWhiteSpace(live.DatabaseName) ? MainDatabaseName : live.DatabaseName.Trim();
        var baseConnectPort = live.ConnectServerPort > 0 ? live.ConnectServerPort : options.ConnectServerPort;

        if (!standalone)
        {
            var legacyRealms = new List<PlannedRealmSlot>();
            if (s6)
            {
                legacyRealms.Add(new(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.ResolveRealmDatabaseName(HnmoSeasonInstance.SeasonSix, baseDb, false), SecondaryAdminUrl(options, 0, live), baseConnectPort, new Dictionary<string, string>()));
            }

            if (s9)
            {
                legacyRealms.Add(new(HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.ResolveRealmDatabaseName(HnmoSeasonInstance.SeasonNine, baseDb, false), SecondaryAdminUrl(options, 1, live), baseConnectPort + HnmoSeasonInstance.SeasonNinePortOffset, new Dictionary<string, string>()));
            }

            if (arena)
            {
                legacyRealms.Add(new(HnmoSeasonInstance.Arena, HnmoSeasonInstance.ResolveRealmDatabaseName(HnmoSeasonInstance.Arena, baseDb, false), SecondaryAdminUrl(options, 2, live), baseConnectPort + HnmoSeasonInstance.ArenaPortOffset, new Dictionary<string, string>()));
            }

            if (classic)
            {
                legacyRealms.Add(new(HnmoSeasonInstance.Classic, HnmoSeasonInstance.ResolveRealmDatabaseName(HnmoSeasonInstance.Classic, baseDb, false), SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), live), baseConnectPort + HnmoSeasonInstance.ClassicPortOffset, new Dictionary<string, string>()));
            }

            return new LaunchProcessPlan(false, null, null, null, legacyRealms);
        }

        var sharedAdminUrl = ResolveHostAdminUrl(options, live);
        var sharedConnectPort = ResolveHostConnectPort(options, live);
        var sharedDb = ResolveSharedDatabaseName(live);
        var sharedEnv = BuildSharedHostEnvironment(options.HostSetupToken, sharedDb);
        var realms = new List<PlannedRealmSlot>();

        void AddRealm(string season, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            realms.Add(new(
                season,
                HnmoSeasonInstance.ResolveRealmDatabaseName(season, sharedDb, standaloneSharedHost: true),
                SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(season, standaloneSharedHost: true), live),
                baseConnectPort + HnmoSeasonInstance.PortOffsetFor(season),
                BuildRealmProcessEnvironment(season, sharedAdminUrl, options.HostSetupToken, splitSeasonSixDatabase: true, sharedHostDatabaseName: sharedDb)));
        }

        AddRealm(HnmoSeasonInstance.SeasonSix, s6);
        AddRealm(HnmoSeasonInstance.SeasonNine, s9);
        AddRealm(HnmoSeasonInstance.Arena, arena);
        AddRealm(HnmoSeasonInstance.Classic, classic);

        return new LaunchProcessPlan(true, sharedAdminUrl, sharedConnectPort, sharedEnv, realms);
    }

    internal int ActiveProgramCount() =>
        (this.IsSeasonSixEnabled() ? 1 : 0)
        + (this.IsSeasonNineEnabled() && options.SeasonNineDataAvailable ? 1 : 0)
        + (this.IsArenaEnabled() ? 1 : 0)
        + (this.IsClassicEnabled() ? 1 : 0);

    internal static int ActiveProgramCount(LauncherOptions options) =>
        (options.SeasonSixEnabled ? 1 : 0)
        + (options.SeasonNineEnabled && options.SeasonNineDataAvailable ? 1 : 0)
        + (options.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(options.SeasonSixEnabled, options.SeasonNineEnabled && options.SeasonNineDataAvailable, options.ClassicEnabled) ? 1 : 0)
        + (options.ClassicEnabled ? 1 : 0);

    internal string PrimaryAdminUrl => ResolveHostAdminUrl(options, LoadLiveHostSettings(options), this.IsStandaloneSharedHostMode() ? null : this.PrimarySeason);

    internal int PrimaryConnectServerPort => ResolveHostConnectPort(options, LoadLiveHostSettings(options), this.IsStandaloneSharedHostMode() ? null : this.PrimarySeason);

    /// <summary>
    /// Resolves the AdminPanel base URL for host-wide operations. In standalone Shared Host mode, the pinned
    /// <see cref="HostSettings.AdminPort"/> is always returned (never promoting Season 9 or Classic).
    /// </summary>
    internal static string ResolveHostAdminUrl(LauncherOptions options, HostSettings? live, string? primarySeason = null)
    {
        var standalone = live?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode;
        if (standalone)
        {
            return SecondaryAdminUrl(options, 0, live);
        }

        var primary = primarySeason ?? options.PrimarySeason(live);
        return SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(primary), live);
    }

    /// <summary>
    /// Resolves the ConnectServer TCP port for host-wide discovery. In standalone Shared Host mode, the pinned
    /// <see cref="HostSettings.ConnectServerPort"/> is always returned (never promoting Season 9 or Classic).
    /// </summary>
    internal static int ResolveHostConnectPort(LauncherOptions options, HostSettings? live, string? primarySeason = null)
    {
        var connectPort = live?.ConnectServerPort ?? options.ConnectServerPort;
        var standalone = live?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode;
        if (standalone)
        {
            return connectPort;
        }

        var primary = primarySeason ?? options.PrimarySeason(live);
        return connectPort + HnmoSeasonInstance.PortOffsetFor(primary);
    }

    /// <summary>
    /// Gets the season whose admin panel and game port HNMO shows: the first one which is on and may run. A season which
    /// the start left off (no Hub link, or its old characters couldn't be checked) isn't it while another one runs, also
    /// when the host has linked the Hub since then, until that season's program runs.
    /// </summary>
    internal string PrimarySeason
    {
        get
        {
            var settings = this.EffectiveHostSettings();
            settings.HubLinkCheck = () => this.CreateAdmissionService().GetLinkStatus().IsLinked;
            var primary = options.PrimarySeason(settings);
            if (this.IsRealmRunningUnlocked(primary))
            {
                this._leftOffSeasons.TryRemove(primary, out _);
                return primary;
            }

            if (this.IsLeftOff(primary))
            {
                this._leftOffSeasons[primary] = true;
            }

            return this._leftOffSeasons.ContainsKey(primary)
                ? HnmoSeasonInstance.EnabledPlayableSeasons(settings)
                    .FirstOrDefault(s => s != HnmoSeasonInstance.Arena && this.IsRealmRunningUnlocked(s)) ?? primary
                : primary;
        }
    }

    /// <summary>Gets a value indicating whether Season 6.3's program runs.</summary>
    internal bool IsSeasonSixRunning => this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix);

    // The seasons the start left off which haven't run since.
    private readonly ConcurrentDictionary<string, bool> _leftOffSeasons = new(StringComparer.OrdinalIgnoreCase);

    private string? DownReasonOf(string season) =>
        this.FindSecondary(season) is { } slot
            ? slot.DownReason
            : season == HnmoSeasonInstance.SeasonSix ? this._downReason : null;

    /// <summary>Whether the season doesn't run because the start left it off although the host has it on (no Hub link).</summary>
    internal bool IsLeftOffAndDown(string season) => this.IsLeftOff(season) && !this.IsRealmRunningUnlocked(season);

    private bool IsLeftOff(string season) =>
        this.DownReasonOf(season) is SeasonAdmissionRules.HubLinkRequiredDownReason
            or SeasonAdmissionRules.GrandfatherProbeFailedDownReason
            or SeasonAdmissionRules.SeveralSeasonsDisabledDownReason;

    // The host, the Hub's switch or another program keeps the season off: the version before the update couldn't run it either.
    private bool IsKeptFromRunning(string season) =>
        this.IsLeftOff(season)
        || this.DownReasonOf(season) is "stopped" or "port-in-use" or "missing-data" or "arena-requires-running-realms"
        || this.CheckSeasonSwitchStartBlocked(season).Blocked;

    /// <summary>
    /// Gets the admin panel ports of all seasons which should run now: they are on, the start permits them, and nothing
    /// outside this version keeps them from running. An update counts as good only when all of them answer. While the start
    /// holds the seasons back until the update is confirmed, that's only the Shared Host.
    /// </summary>
    /// <returns>The ports.</returns>
    internal IReadOnlyList<int> AdminPortsOfSeasonsWhichShouldRun()
    {
        var settings = this.EffectiveHostSettings();
        var permitted = this.EvaluateBootAdmission(settings).PermittedSeasons;
        var standalone = this.IsStandaloneSharedHostMode();
        var ports = HnmoSeasonInstance.EnabledPlayableSeasons(settings)
            .Where(s => permitted.Contains(s) && !this.IsKeptFromRunning(s))
            .Select(s => new Uri(SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(s, standalone))).Port);
        if (standalone && this._waitsForConfirmedUpdate)
        {
            return [new Uri(this.SharedHostAdminUrl()).Port];
        }

        return standalone ? [new Uri(this.SharedHostAdminUrl()).Port, .. ports] : [.. ports];
    }

    /// <summary>Builds environment variables for the pinned standalone Shared Host process (0 playable seasons).</summary>
    internal static IReadOnlyDictionary<string, string> BuildSharedHostEnvironment(string hostSetupToken, string? sharedHostDatabaseName = null)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [HnmoHostModeParser.EnvironmentVariableName] = "shared",
            [HnmoSeasonInstance.EnvironmentVariableName] = HnmoSeasonInstance.SeasonSix,
            ["HNMO_HOST_SETUP_TOKEN"] = hostSetupToken,
        };
        if (!string.IsNullOrWhiteSpace(sharedHostDatabaseName))
        {
            env[SharedDatabaseEnvVar] = sharedHostDatabaseName.Trim();
        }

        return env;
    }

    private const string SharedDatabaseEnvVar = "HNMO_SHARED_DB_NAME";

    /// <summary>Builds environment variables for a standalone realm process registering with the pinned Shared Host.</summary>
    internal static IReadOnlyDictionary<string, string> BuildRealmProcessEnvironment(
        string seasonKey,
        string sharedHostUrl,
        string hostSetupToken,
        bool splitSeasonSixDatabase = true,
        string? sharedHostDatabaseName = null)
    {
        var canonical = HnmoSeasonInstance.Parse(seasonKey);
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [HnmoHostModeParser.EnvironmentVariableName] = "realm",
            [HnmoSeasonInstance.EnvironmentVariableName] = canonical,
            ["HNMO_SHARED_HOST_URL"] = sharedHostUrl.TrimEnd('/'),
            ["HNMO_HOST_SETUP_TOKEN"] = hostSetupToken,
        };
        if (splitSeasonSixDatabase)
        {
            env[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar] = "1";
        }

        if (!string.IsNullOrWhiteSpace(sharedHostDatabaseName))
        {
            env[SharedDatabaseEnvVar] = sharedHostDatabaseName.Trim();
        }

        return env;
    }

    private string SeasonSixAdminUrl() => SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, this.IsStandaloneSharedHostMode()));

    private string SharedHostAdminUrl() => SecondaryAdminUrl(options, 0);

    private static string SecondaryAdminUrl(LauncherOptions options, int offset)
        => SecondaryAdminUrl(options, offset, LoadLiveHostSettings(options));

    /// <summary>
    /// Resolves this start's effective admin port: <paramref name="live"/> holds the unshifted saved port
    /// (so <see cref="DeveloperFolderPortPlanner.ApplyOffset"/> applies), whereas <paramref name="options"/>.<see cref="LauncherOptions.AdminUrl"/>
    /// is already shifted by <see cref="LauncherOptions.FolderPortOffset"/> when loaded.
    /// </summary>
    internal static int ResolveAdminPort(HostSettings? live, LauncherOptions options)
        => live is { AdminPort: > 0 }
            ? DeveloperFolderPortPlanner.ApplyOffset(live.AdminPort, options.FolderPortOffset)
            : (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : DeveloperFolderPortPlanner.ApplyOffset(8095, options.FolderPortOffset));

    private static string SecondaryAdminUrl(LauncherOptions options, int offset, HostSettings? live)
    {
        var adminPort = ResolveAdminPort(live, options);
        return new UriBuilder(options.AdminUrl) { Port = adminPort + offset }.Uri.ToString().TrimEnd('/');
    }

    // Standalone split Season 6.3 realm child slot (used only when StandaloneSharedHostMode is true, so _server holds the Shared Host on offset 0).
    private readonly SecondaryProgram _standaloneSeasonSix = new(
        HnmoSeasonInstance.SeasonSix,
        "Season 6.3",
        StandaloneSeasonSixLogFileName,
        () => (LoadLiveHostSettings(options)?.StandaloneSharedHostMode ?? options.StandaloneSharedHostMode)
            && (LoadLiveHostSettings(options)?.SeasonSixEnabled ?? options.SeasonSixEnabled),
        () => ResolveConnectServerPort(LoadLiveHostSettings(options), options),
        () => SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true)));

    // The programs next to Season 6.3's: Season 9, the Arena, and Classic 0.97d.
    private readonly SecondaryProgram[] _secondary =
    [
        new(
            HnmoSeasonInstance.SeasonNine,
            "Season 9",
            "server-s9.log",
            () => LoadLiveHostSettings(options)?.SeasonNineEnabled ?? options.SeasonNineEnabled,
            () => (LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort) + HnmoSeasonInstance.SeasonNinePortOffset,
            () => SecondaryAdminUrl(options, 1)),
        new(
            HnmoSeasonInstance.Arena,
            "Arena",
            "server-arena.log",
            () =>
            {
                var live = LoadLiveHostSettings(options);
                return (live?.ArenaEnabled ?? options.ArenaEnabled)
                    && HnmoSeasonInstance.HasArenaDependencies(
                        live?.SeasonSixEnabled ?? options.SeasonSixEnabled,
                        (live?.SeasonNineEnabled ?? options.SeasonNineEnabled) && options.SeasonNineDataAvailable,
                        live?.ClassicEnabled ?? options.ClassicEnabled);
            },
            () => (LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort) + HnmoSeasonInstance.ArenaPortOffset,
            () => SecondaryAdminUrl(options, 2)),
        new(
            HnmoSeasonInstance.Classic,
            "Classic 0.97d",
            "server-classic.log",
            () => LoadLiveHostSettings(options)?.ClassicEnabled ?? options.ClassicEnabled,
            () => (LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort) + HnmoSeasonInstance.ClassicPortOffset,
            () => SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic))),
    ];
    private readonly ConcurrentDictionary<string, bool> _testRunningRealms = new(StringComparer.OrdinalIgnoreCase);
    private bool _wasSeasonSixEnabled = options.SeasonSixEnabled;
    private int _primaryLaunchedProgramCount;

    // With a Shared Host: the program count each season of the last planned start gets, so its pools (SeasonSwitchRestarts.PlanStarts).
    private IReadOnlyDictionary<string, int>? _poolPlan;
    private RollingLogWriter? _serverLogWriter;
    private bool _databaseStarted;

    /// <summary>The <c>max_connections</c> the database runs with, given to the server programs; <c>null</c> if not known.</summary>
    private int? _databaseMaxConnections;

    /// <summary>Gets the <c>max_connections</c> the database runs with, as given to the server programs; <c>null</c> if not known.</summary>
    internal int? DatabaseMaxConnections => this._databaseMaxConnections;
    private volatile LaunchProgressReporter? _progress;
    private volatile int _stage = options.Enabled ? (int)StartupStage.Starting : (int)StartupStage.Idle;
    private long _launchStartedTicks = DateTime.UtcNow.Ticks;
    private int _lastPercent;
    private int _stopped;
    private volatile bool _intentionalStop;

    /// <summary>Whether HNMO starts again after the current stop, although it isn't a restart (a restore, an update).</summary>
    private volatile bool _startsAgainAfterStop;

    private volatile bool _primaryIntentionalStop;
    private volatile string? _downReason;

    private string SecondaryPidFile(string season) => Path.Combine(this.Full(options.SavePath), $"server-{season}.pid");
    private volatile bool _serverRestarting;
    private long _serverStartedAtTicks;
    private int _serverZeroExitCount;
    private PosixSignalRegistration? _closeWindow;
    private CancellationTokenSource _shutdownCts = new();
    private CancellationTokenSource _primaryStartCts = new();
    private int _primaryCancelWaiters;
    private int _allCancelWaiters;
    private readonly object _shutdownSyncGate = new();
    private volatile ShutdownOutcome? _lastShutdown;
    private Task<ShutdownOutcome>? _activeShutdownTask;
    private long _lifecycleEpoch;
    private long _lastShutdownEpoch = -1;

    /// <summary>Gets the progress bar of the start that is running now (null otherwise); the console logger writes around it.</summary>
    internal static LaunchProgressReporter? ActiveProgress { get; private set; }

    /// <summary>Gets a value indicating whether the output is a console (the bar is redrawn in place) and not a file or pipe.</summary>
    internal static bool InteractiveConsole => !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("HNMO_PLAIN_PROGRESS") is null;

    public bool IsLaunching { get; private set; }

    /// <summary>How long a start waits for Season 6.3's web readiness before it says the web game can't connect.</summary>
    internal static TimeSpan WebReadyTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a start waits for closed ports and for the other seasons: longer than the minute for which Linux keeps the port of a closed connection.</summary>
    internal static TimeSpan AllSeasonsReadyTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>Gets or sets the web readiness of the Realms (set by Program.cs; none in tests).</summary>
    internal RealmReadiness? WebReadiness { get; set; }

    /// <summary>Gets why the web game couldn't connect at the end of the last start; <c>null</c> when it could.</summary>
    internal string? WebIssue { get; private set; }

    /// <summary>Gets where the start is (used by the host window and console progress).</summary>
    internal StartupStage Stage => (StartupStage)this._stage;

    internal static string PhaseKey(LaunchPhase phase) => phase switch
    {
        LaunchPhase.Preparing => "preparing",
        LaunchPhase.CreatingDatabase => "creatingDatabase",
        LaunchPhase.StartingDatabase => "startingDatabase",
        LaunchPhase.StartingServer => "startingServer",
        LaunchPhase.MovingData => "movingData",
        LaunchPhase.WaitingPorts => "waitingPorts",
        _ => "ready",
    };

    internal static string? TryReadSetupGameName(string? saveDir)
    {
        if (string.IsNullOrWhiteSpace(saveDir))
        {
            return null;
        }

        var path = Path.Combine(saveDir, "setup-complete.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("gameName", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String)
                {
                    return NormalizeRealmName(prop.Value.GetString());
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Ignore malformed or concurrently rotated setup marker and fall back to generic HNMO heading.
        }

        return null;
    }

    internal static string? NormalizeRealmName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return null;
        }

        var clean = rawName.Trim();
        if (clean.Equals("HNMO", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("HenryN Mu Online", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return clean;
    }

    private bool HasHostAccountReady() => File.Exists(Path.Combine(this.SaveFullPath, HostAccountEndpoints.HostAccountReadyFileName));

    /// <summary>Reads the start's progress for the starting page.</summary>
    /// <returns>The stage, the percentage, the step and the time spent (read together).</returns>
    internal StartupSnapshot GetStartupSnapshot()
    {
        var stage = this.Stage;
        var (percent, phase, text) = this._progress?.Snapshot() ?? (stage == StartupStage.Failed ? this._lastPercent : 0, LaunchPhase.Preparing, "Preparing");
        if (this._progress is not null)
        {
            this._lastPercent = percent; // a failed start keeps the bar where it stopped
        }

        var elapsed = DateTime.UtcNow - new DateTime(Interlocked.Read(ref this._launchStartedTicks), DateTimeKind.Utc);
        var firstRun = options.Enabled && !this.HasHostAccountReady();
        return new StartupSnapshot(stage, percent, phase, text, elapsed, firstRun, stage == StartupStage.Failed ? this.LastError : null);
    }

    public string? LastError { get; private set; }

    public string? DownReason => this._downReason;

    internal ShutdownOutcome? LastShutdown => this._lastShutdown ?? TryReadLastShutdown(this.SaveFullPath);

    /// <summary>The last line of a start: "ready" only when every season is open, else the seasons and ports which are closed.</summary>
    /// <param name="closed">The seasons which didn't start or have a closed port.</param>
    /// <returns>The text in English and Vietnamese.</returns>
    internal static (string En, string Vi) CompletionText(IReadOnlyList<ClosedSeason> closed)
    {
        if (closed.Count == 0)
        {
            return ("HNMO is ready", "HNMO đã sẵn sàng");
        }

        string List(string one, string many) => string.Join(", ", closed.Select(c => c.Ports.Count == 0 ? c.Name : $"{c.Name} ({(c.Ports.Count == 1 ? one : many)} {string.Join(", ", c.Ports)})"));
        return ($"HNMO is running, but not everything is open yet: {List("port", "ports")}.", $"HNMO đang chạy, nhưng chưa mở hết: {List("cổng", "cổng")}.");
    }

    /// <summary>What happens next with the seasons which aren't open: a running one goes on trying, one which didn't start doesn't.</summary>
    /// <param name="closed">The seasons which didn't start or have a closed port.</param>
    /// <returns>The text in English and Vietnamese.</returns>
    internal static (string En, string Vi) NextStepText(IReadOnlyList<ClosedSeason> closed)
    {
        var en = new List<string>();
        var vi = new List<string>();
        if (closed.Any(c => c.Running && c.Ports.Count > 0))
        {
            en.Add("HNMO keeps trying to open the closed ports.");
            vi.Add("HNMO tiếp tục thử mở các cổng đang đóng.");
        }

        var opening = string.Join(", ", closed.Where(c => c.Running && c.Ports.Count == 0).Select(c => c.Name));
        if (opening.Length > 0)
        {
            en.Add($"Still opening: {opening}. The Server control page of the admin panel shows when web players can enter.");
            vi.Add($"Đang mở tiếp: {opening}. Trang Điều khiển server của trang quản trị cho biết khi nào người chơi web vào được.");
        }

        var notStarted = string.Join(", ", closed.Where(c => !c.Running).Select(c => c.Name));
        if (notStarted.Length > 0)
        {
            en.Add($"Not started: {notStarted}. The Server control page of the admin panel shows why; start it there again afterwards.");
            vi.Add($"Chưa khởi động: {notStarted}. Trang Điều khiển server của trang quản trị cho biết lý do; sau đó hãy bật lại tại đó.");
        }

        return (string.Join(" ", en), string.Join(" ", vi));
    }

    // A season which is off on purpose: the host stopped it, or it isn't allowed to run.
    private static bool IsOffOnPurpose(string? downReason) =>
        downReason is "stopped"
            or "stop-failed"
            or SeasonAdmissionRules.HubLinkRequiredDownReason
            or SeasonAdmissionRules.SeveralSeasonsDisabledDownReason
            or SeasonSwitchEvaluator.SwitchedOffReasonKey
            or SeasonSwitchEvaluator.ArenaDependencyReasonKey;

    // It is on and should run, but its program doesn't.
    internal static bool HasNotStarted(bool enabled, bool restarting, bool running, string? downReason) =>
        enabled && !restarting && !running && !IsOffOnPurpose(downReason);

    private static bool HasNotStarted(SecondaryProgram secondary) =>
        HasNotStarted(secondary.Enabled(), secondary.Restarting, secondary.Process is { HasExited: false }, secondary.DownReason);

    private static (string En, string Vi) DescribeTakenPort(int port) =>
        ($"Not started: another program uses port {port}. Close that program, then start this season again.",
            $"Chưa khởi động: chương trình khác đang dùng cổng {port}. Hãy đóng chương trình đó rồi bật lại season này.");

    internal async Task<IReadOnlyList<ClosedSeason>> FindClosedSeasonsAsync(CancellationToken cancellationToken)
    {
        // A season which is on but didn't start: there is nothing to wait for.
        var notStarted = this._secondary.Where(HasNotStarted)
            .Select(s => new ClosedSeason(s.Name, s.DownReason == "port-in-use" && s.TakenPort > 0 ? [s.TakenPort] : [], false))
            .ToList();
        if (HasNotStarted(this.IsSeasonSixEnabled(), this._serverRestarting, this._server is { HasExited: false }, this._downReason))
        {
            notStarted.Insert(0, new ClosedSeason("Season 6.3", [], false));
        }

        if (this.WebReadiness is not { } readiness)
        {
            return notStarted;
        }

        // The first season had its own, longer wait: when it still isn't open, waiting on doesn't help.
        var running = this._secondary.Select(s => s.Season).Prepend(HnmoSeasonInstance.SeasonSix).Where(this.IsRealmRunningUnlocked).ToList();
        var states = await WithProgressAsync(
            logger,
            "Still checking that all seasons are open",
            () => readiness.WaitAllAsync(running, this.WebIssue is null ? AllSeasonsReadyTimeout : TimeSpan.Zero, cancellationToken)).ConfigureAwait(false);
        return states.Where(s => !s.WebReady || s.ClosedPorts.Count > 0)
            .Select(s => new ClosedSeason(this._secondary.FirstOrDefault(x => string.Equals(x.Season, s.Realm, StringComparison.OrdinalIgnoreCase))?.Name ?? "Season 6.3", s.ClosedPorts, true))
            .Concat(notStarted)
            .ToList();
    }

    internal IReadOnlyList<object> SecondaryStatusSnapshots() =>
        this.AllRealmSlots().Select(s => (object)new
        {
            season = s.Season,
            name = s.Name,
            enabled = s.Enabled(),
            running = s.Process is { HasExited: false },
            webReady = this.WebReadiness?.Get(s.Season).WebReady,
            webState = this.WebReadiness?.Get(s.Season).State,
            webReason = this.WebReadiness?.Get(s.Season).Reason,
            downReason = s.Process is { HasExited: false } ? null : s.DownReason,
            connectServerPort = s.ConnectPort(),
            adminUrl = s.AdminUrl(),
        }).ToList();

    internal Func<ISeasonAdmissionService>? OverrideAdmissionServiceForTest { get; set; }

    internal Func<HostHubLinkStatus>? OverrideHubLinkReaderForTest { get; set; }

    internal Func<EffectiveFeaturePolicyState>? OverrideFeaturePolicyForTest { get; set; }

    internal Func<DateTimeOffset>? UtcNowForTest { get; set; }

    internal Func<string>? MachineIdForTest { get; set; }

    internal Func<string?>? LegacyMachineIdForTest { get; set; }

    internal Func<byte[]?>? OverridePolicyPublicKeyPemForTest { get; set; }

    internal static TimeSpan EmergencyStopRetryBackoff { get; set; } = TimeSpan.FromSeconds(15);

    private readonly object _emergencyStopGate = new();
    internal TimeSpan HostBlockGracePeriodForTests { get; set; } = TimeSpan.FromMinutes(10);
    private readonly HashSet<string> _handledEmergencyStops = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _inFlightEmergencyStops = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _notifiedEmergencyStops = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _emergencyStopNextRetryUtc = new(StringComparer.OrdinalIgnoreCase);

    internal void MarkRealmRunningForTest(string season, bool running)
    {
        if (running)
        {
            this._testRunningRealms[season] = true;
        }
        else
        {
            this._testRunningRealms.TryRemove(season, out _);
        }
    }

    internal bool IsRealmRunningForTest(string season) => this.IsRealmRunningUnlocked(season);

    internal async Task EnsureSeasonDatabaseExistsForTestAsync(string season, CancellationToken cancellationToken)
    {
        await this.EnsureDatabaseExistsAsync(this.HostSeasonDatabaseName(season), cancellationToken).ConfigureAwait(false);
    }

    private HostSettings EffectiveHostSettings()
    {
        if (LoadLiveHostSettings(options) is { } live)
        {
            return live;
        }

        return new HostSettings
        {
            LauncherEnabled = options.Enabled,
            AdminPort = Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : 8095,
            ConnectServerPort = options.ConnectServerPort,
            DatabasePort = options.DatabasePort,
            DatabasePassword = options.DatabasePassword,
            SeasonSixEnabled = options.SeasonSixEnabled,
            SeasonNineEnabled = options.SeasonNineEnabled,
            ArenaEnabled = options.ArenaEnabled,
            ClassicEnabled = options.ClassicEnabled,
            StandaloneSharedHostMode = options.StandaloneSharedHostMode,
            WebPort = options.WebPort,
        };
    }

    private string? _lastObservedFileDatabasePassword = LoadLiveHostSettings(options)?.DatabasePassword;

    internal string CurrentDatabasePassword()
    {
        var livePassword = LoadLiveHostSettings(options)?.DatabasePassword;
        if (!string.IsNullOrWhiteSpace(livePassword)
            && !string.Equals(livePassword, this._lastObservedFileDatabasePassword, StringComparison.Ordinal))
        {
            this._lastObservedFileDatabasePassword = livePassword;
            options.DatabasePassword = livePassword;
            return livePassword;
        }

        return options.DatabasePassword;
    }

    internal void ApplyChildDatabaseEnvironment(IDictionary<string, string?> environment)
    {
        var currentPassword = this.CurrentDatabasePassword();
        var externalEnvPassword = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
        var liveSettings = LoadLiveHostSettings(options);
        var hasLiveSettingsFile = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            && File.Exists(options.SettingsFilePath)
            && liveSettings is not null
            && string.Equals(liveSettings.DatabasePassword, currentPassword, StringComparison.Ordinal);

        // HandOverSettingsFile already passes HNMO_SETTINGS_FILE so the child HNMO.Startup process reads
        // DatabasePassword from HostSettings. Passing DB_ADMIN_PW unconditionally would stick to the old value
        // if the host later changes the database password in AdminPanel without restarting the launcher.
        if (!string.IsNullOrWhiteSpace(externalEnvPassword) || !hasLiveSettingsFile)
        {
            environment["DB_ADMIN_PW"] = !string.IsNullOrWhiteSpace(externalEnvPassword)
                ? externalEnvPassword
                : currentPassword;
        }
        else
        {
            environment.Remove("DB_ADMIN_PW");
        }
    }

    internal async Task PrepareAndApplySeasonDatabaseLoginAsync(
        ProcessStartInfo start,
        string targetDatabase,
        string? seasonKey,
        bool isSharedHost,
        bool passInitWorld,
        string? gameAddress,
        CancellationToken cancellationToken)
    {
        var live = this.EffectiveHostSettings();
        var configuredHost = live.DatabaseHost?.Trim() ?? string.Empty;
        if (!this._databaseStarted && (string.IsNullOrWhiteSpace(configuredHost) || IsLoopbackDatabaseHost(configuredHost)))
        {
            return;
        }

        var sharedDbName = string.IsNullOrWhiteSpace(live.DatabaseName) ? MainDatabaseName : live.DatabaseName.Trim();
        var ownerConnString = this.BuildOwnerConnectionString(live);
        try
        {
            await using var probe = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(ownerConnString) { Database = "postgres", Pooling = false, Timeout = 2 }.ConnectionString);
            await probe.OpenAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException or TimeoutException)
        {
            return;
        }

        var fallbackScope = isSharedHost ? "shared" : (string.IsNullOrWhiteSpace(seasonKey) ? "_global" : seasonKey.Trim().ToLowerInvariant());
        var seasonLabel = SeasonDatabaseLogins.DisplaySeasonName(fallbackScope);
        try
        {
            if (!await PostgresSeasonLogins.CanCreateRolesAsync(ownerConnString, cancellationToken).ConfigureAwait(false))
            {
                const string NoRoleEn = "The configured PostgreSQL user cannot create roles on this server, so all seasons are starting with the host login as before.";
                const string NoRoleVi = "Tài khoản PostgreSQL hiện tại không có quyền tạo vai trò trên server này, nên các season đang khởi động bằng tài khoản server như trước đây.";
                SeasonDatabaseLoginStore.RecordFallbackNotice(this.SaveFullPath, fallbackScope, NoRoleEn, NoRoleVi);
                this.ApplyHostLoginFallback(start, live);
                return;
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            var checkEn = $"{seasonLabel}: per-season database login check fell back to the host login ({ex.GetType().Name}); check the logs.";
            var checkVi = $"{seasonLabel}: kiểm tra đăng nhập cơ sở dữ liệu riêng theo season tạm quay về tài khoản server ({ex.GetType().Name}); hãy xem nhật ký.";
            SeasonDatabaseLoginStore.RecordFallbackNotice(this.SaveFullPath, fallbackScope, checkEn, checkVi);
            this.ApplyHostLoginFallback(start, live);
            return;
        }

        var splitSeasonSix = this.IsStandaloneSharedHostMode();
        if (!IsFakeServerBinary(options.ServerProgram))
        {
            var stamp = this.ResolveServerBinaryStamp();
            var needsPrepare = passInitWorld
                || !SeasonDatabaseLoginStore.IsDatabasePrepared(this.SaveFullPath, targetDatabase, stamp)
                || !await AreCoreTablesPresentAsync(ownerConnString, targetDatabase, isSharedHost, cancellationToken).ConfigureAwait(false);
            if (needsPrepare)
            {
                var prepared = await this.RunOwnerPrepareDatabaseStepAsync(
                    seasonKey,
                    isSharedHost,
                    passInitWorld,
                    splitSeasonSix,
                    gameAddress,
                    cancellationToken).ConfigureAwait(false);
                if (!prepared)
                {
                    var prepEn = $"{seasonLabel}: owner database preparation did not finish cleanly; running with the host login for this start.";
                    var prepVi = $"{seasonLabel}: bước chuẩn bị cơ sở dữ liệu bằng tài khoản chủ chưa hoàn tất; tạm dùng tài khoản server ở lần khởi động này.";
                    SeasonDatabaseLoginStore.RecordFallbackNotice(this.SaveFullPath, fallbackScope, prepEn, prepVi);
                    this.ApplyHostLoginFallback(start, live);
                    return;
                }

                SeasonDatabaseLoginStore.MarkDatabasePrepared(this.SaveFullPath, targetDatabase, stamp);
            }
        }

        await this.SettleOpenCoinChangesBeforeLaunchAsync(cancellationToken).ConfigureAwait(false);

        var targetRole = SeasonDatabaseLogins.RoleFor(seasonKey, isSharedHost, this.SaveFullPath);
        var outcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
            ownerConnString,
            sharedDbName,
            this.SaveFullPath,
            targetRole,
            targetDatabase,
            splitSeasonSix,
            logger,
            cancellationToken).ConfigureAwait(false);

        if (outcome.UseScopedLogin)
        {
            start.Environment[SeasonDatabaseLogins.SeasonUserVariableName] = outcome.RoleName!;
            start.Environment[SeasonDatabaseLogins.SeasonPasswordVariableName] = outcome.Password!;
            start.Environment.Remove("DB_ADMIN_USER");
            start.Environment.Remove("DB_ADMIN_PW");
            start.Environment.Remove(SeasonDatabaseLogins.FallbackNoticeVariableName);
            SeasonDatabaseLoginStore.ClearFallbackNotice(this.SaveFullPath, fallbackScope);
            logger.LogInformation("Configured scoped database login '{Role}' for {Target} ({Database}).", outcome.RoleName, isSharedHost ? "SharedHost" : seasonKey, targetDatabase);
            return;
        }

        if (outcome.SkippedNoCreateRole)
        {
            var noRoleEn = outcome.FallbackReasonEn ?? "The configured PostgreSQL user cannot create roles on this server, so all seasons are starting with the host login as before.";
            var noRoleVi = outcome.FallbackReasonVi ?? "Tài khoản PostgreSQL hiện tại không có quyền tạo vai trò trên server này, nên các season đang khởi động bằng tài khoản server như trước đây.";
            SeasonDatabaseLoginStore.RecordFallbackNotice(this.SaveFullPath, fallbackScope, noRoleEn, noRoleVi);
            this.ApplyHostLoginFallback(start, live);
            return;
        }

        var en = outcome.FallbackReasonEn ?? $"{seasonLabel}: per-season database login verification failed for '{targetRole}'; running with the host login for this start.";
        var vi = outcome.FallbackReasonVi ?? $"{seasonLabel}: xác minh đăng nhập cơ sở dữ liệu riêng cho '{targetRole}' thất bại; tạm dùng tài khoản server ở lần khởi động này.";
        SeasonDatabaseLoginStore.RecordFallbackNotice(this.SaveFullPath, fallbackScope, en, vi);
        this.ApplyHostLoginFallback(start, live);
    }

    private void ApplyHostLoginFallback(ProcessStartInfo start, HostSettings live)
    {
        var ownerUser = string.IsNullOrWhiteSpace(live.DatabaseUser) ? "postgres" : live.DatabaseUser.Trim();
        start.Environment[SeasonDatabaseLogins.FallbackNoticeVariableName] = "1";
        start.Environment[SeasonDatabaseLogins.SeasonUserVariableName] = ownerUser;
        start.Environment[SeasonDatabaseLogins.SeasonPasswordVariableName] = this.CurrentDatabasePassword();
    }

    private static bool IsFakeServerBinary(string? serverProgram)
        => string.Equals(Path.GetFileNameWithoutExtension(serverProgram ?? string.Empty), "FakeRealmHost", StringComparison.OrdinalIgnoreCase);

    private string ResolveServerBinaryStamp()
    {
        var dir = this.Full(options.ServerPath);
        var dll = Path.Combine(dir, options.ServerProgram + ".dll");
        var exe = Path.Combine(dir, OperatingSystem.IsWindows() ? options.ServerProgram + ".exe" : options.ServerProgram);
        var path = File.Exists(dll) ? dll : exe;
        try
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                return $"{info.LastWriteTimeUtc.Ticks}|{info.Length}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return options.ServerProgram;
    }

    private static async Task<bool> AreCoreTablesPresentAsync(string ownerConnString, string database, bool isSharedHost, CancellationToken cancellationToken)
    {
        try
        {
            var connStr = new NpgsqlConnectionStringBuilder(ownerConnString) { Database = database, Pooling = false, Timeout = 3 }.ConnectionString;
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = isSharedHost
                ? "SELECT to_regclass('data.\"Account\"') IS NOT NULL AND to_regclass('hnmo.player_feature_state') IS NOT NULL AND to_regclass('admin.\"AdminUser\"') IS NOT NULL AND to_regclass('admin.\"Role\"') IS NOT NULL;"
                : "SELECT to_regclass('data.\"Account\"') IS NOT NULL AND to_regclass('config.\"GameConfiguration\"') IS NOT NULL AND to_regclass('hnmo.player_feature_state') IS NOT NULL AND to_regclass('admin.\"AdminUser\"') IS NOT NULL;";
            return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            return false;
        }
    }

    internal async Task<bool> RunOwnerPrepareDatabaseStepAsync(
        string? seasonKey,
        bool isSharedHost,
        bool passInitWorld,
        bool splitSeasonSix,
        string? gameAddress,
        CancellationToken cancellationToken,
        TimeSpan? timeoutOverride = null)
    {
        Process? proc = null;
        try
        {
            var serverDirectory = this.Full(options.ServerPath);
            var (program, arguments, bundledRuntimeDir) = ResolveServerInvocation(serverDirectory, options.ServerProgram, gameAddress, initWorld: passInitWorld);
            var prepArgs = new List<string>(arguments) { SeasonDatabaseLogins.PrepareDatabaseArgument };
            var start = new ProcessStartInfo(program)
            {
                WorkingDirectory = serverDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var arg in prepArgs)
            {
                start.ArgumentList.Add(arg);
            }

            if (bundledRuntimeDir is not null)
            {
                start.Environment["DOTNET_ROOT"] = bundledRuntimeDir;
            }

            ApplyBundleExtractDirectory(start.Environment, this.SaveFullPath);
            this.ApplyChildDatabaseEnvironment(start.Environment);
            start.Environment.Remove(SeasonDatabaseLogins.SeasonUserVariableName);
            start.Environment.Remove(SeasonDatabaseLogins.SeasonPasswordVariableName);
            start.Environment.Remove(SeasonDatabaseLogins.FallbackNoticeVariableName);
            start.Environment["HNMO_S9_DATA_AVAILABLE"] = options.SeasonNineDataAvailable ? "1" : "0";
            HandOverSettingsFile(start.Environment, options.SettingsFilePath, logger);

            if (isSharedHost)
            {
                var liveForShared = LoadLiveHostSettings(options);
                foreach (var pair in BuildSharedHostEnvironment(options.HostSetupToken, ResolveSharedDatabaseName(liveForShared)))
                {
                    start.Environment[pair.Key] = pair.Value;
                }
            }
            else if (!string.IsNullOrWhiteSpace(seasonKey))
            {
                start.Environment[HnmoSeasonInstance.EnvironmentVariableName] = seasonKey;
                if (splitSeasonSix)
                {
                    start.Environment[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar] = "1";
                }
            }

            proc = Process.Start(start);
            if (proc is null)
            {
                return false;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeoutOverride ?? TimeSpan.FromMinutes(3));
            var stdOutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stdErrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stderr = await stdErrTask.ConfigureAwait(false);
            _ = await stdOutTask.ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                logger.LogWarning("Owner database preparation step exited with code {ExitCode} ({Stderr}).", proc.ExitCode, stderr.Trim());
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            if (proc is not null)
            {
                TerminateProcessBestEffort(proc);
            }

            logger.LogWarning(ex, "Owner database preparation step failed.");
            return false;
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static void TerminateProcessBestEffort(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(2_000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private IEnumerable<SecondaryProgram> AllRealmSlots()
        => this.IsStandaloneSharedHostMode()
            ? [this._standaloneSeasonSix, .. this._secondary]
            : this._secondary;

    private IEnumerable<SecondaryProgram> AllTrackedSecondarySlots()
        => [this._standaloneSeasonSix, .. this._secondary];

    internal HashSet<string> RunningRealmsSnapshot()
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix))
        {
            running.Add(HnmoSeasonInstance.SeasonSix);
        }

        foreach (var sec in this._secondary)
        {
            if (sec.Process is { HasExited: false })
            {
                running.Add(sec.Season);
            }
        }

        foreach (var kv in this._testRunningRealms)
        {
            if (kv.Value)
            {
                running.Add(kv.Key);
            }
            else
            {
                running.Remove(kv.Key);
            }
        }

        return running;
    }

    internal SecondaryProgram? FindSecondary(string season)
    {
        if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return this.IsStandaloneSharedHostMode() ? this._standaloneSeasonSix : null;
        }

        return this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
    }

    private bool AreArenaDependenciesRunningUnlocked() =>
        HnmoSeasonInstance.HasArenaDependencies(
            this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix),
            this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonNine),
            this.IsRealmRunningUnlocked(HnmoSeasonInstance.Classic));

    private static int ResolveAdmissionFailureStatusCode(string reasonKey) =>
        reasonKey is "arenaRequiresBothRealms" or "atLeastOneSeasonRequired" or "unknownSeason" or "arenaRequiresBoth" or "unknownRealm" or "s9DataMissing"
            ? StatusCodes.Status400BadRequest
            : StatusCodes.Status409Conflict;

    private static string ResolveAdmissionDownReason(string reasonKey) => reasonKey switch
    {
        SeasonAdmissionRules.HubLinkRequiredErrorKey => SeasonAdmissionRules.HubLinkRequiredDownReason,
        SeasonAdmissionRules.GrandfatherProbeFailedErrorKey => SeasonAdmissionRules.GrandfatherProbeFailedDownReason,
        SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey => SeasonAdmissionRules.SeveralSeasonsDisabledDownReason,
        "s9DataMissing" => "missing-data",
        _ => reasonKey,
    };

    private static SeasonAdmissionDecision CreateSeasonNineDataMissingDecision(SeasonAdmissionDecision baseline) =>
        new(
            false,
            "s9DataMissing",
            "The Season 9 data pack (Data/packs/s9) is missing from this build.",
            "Thiếu gói dữ liệu Season 9 (Data/packs/s9) trong bản cài đặt này.",
            IsGrandfathered: false,
            EnabledCount: baseline.EnabledCount,
            MaxAllowed: baseline.MaxAllowed,
            LinkStatus: baseline.LinkStatus);

    private HostSettings BuildEffectiveAdmissionSettings(HostSettings settings, bool stripDependentArena)
    {
        if (options.SeasonNineDataAvailable || !settings.SeasonNineEnabled)
        {
            return settings;
        }

        // Preserve all 5 grandfather fields via CloneAdmissionSnapshot while evaluating against effective S9 availability.
        var effective = settings.CloneAdmissionSnapshot();
        effective.SeasonNineEnabled = false;
        if (stripDependentArena && effective.ArenaEnabled && !HnmoSeasonInstance.HasArenaDependencies(effective))
        {
            effective.ArenaEnabled = false;
        }

        return effective;
    }

    private SeasonAdmissionDecision EvaluateStartAdmission(
        HostSettings settings,
        string? targetSeason,
        IReadOnlySet<string>? runningRealms)
    {
        var normalizedTarget = targetSeason?.Trim();
        var missingS9Data = settings.SeasonNineEnabled && !options.SeasonNineDataAvailable;
        var targetsNullOrS9 = string.IsNullOrWhiteSpace(normalizedTarget)
            || string.Equals(normalizedTarget, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase);
        var effectiveSettings = missingS9Data
            ? this.BuildEffectiveAdmissionSettings(
                settings,
                stripDependentArena: !string.Equals(normalizedTarget, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
            : settings;
        var decision = this.CreateAdmissionService().EvaluateStart(effectiveSettings, normalizedTarget, runningRealms);
        if (missingS9Data && targetsNullOrS9)
        {
            return CreateSeasonNineDataMissingDecision(decision);
        }

        if (!decision.Allowed && !string.IsNullOrWhiteSpace(normalizedTarget) && runningRealms is not null)
        {
            var fallback = this.EvaluateRealmStartOrBoot(settings, normalizedTarget, runningRealms);
            if (fallback.Allowed)
            {
                return fallback;
            }
        }

        return decision;
    }

    internal SeasonAdmissionBootPlan EvaluateBootAdmission(HostSettings settings)
    {
        var effectiveSettings = this.BuildEffectiveAdmissionSettings(settings, stripDependentArena: true);
        var bootPlan = this.CreateAdmissionService().EvaluateBoot(effectiveSettings);
        if (options.SeasonNineDataAvailable || !settings.SeasonNineEnabled)
        {
            return bootPlan;
        }

        var remaining = new HashSet<string>(bootPlan.PermittedSeasons, StringComparer.OrdinalIgnoreCase);
        remaining.Remove(HnmoSeasonInstance.SeasonNine);
        if (!HnmoSeasonInstance.HasArenaDependencies(
                remaining.Contains(HnmoSeasonInstance.SeasonSix),
                remaining.Contains(HnmoSeasonInstance.SeasonNine),
                remaining.Contains(HnmoSeasonInstance.Classic)))
        {
            remaining.Remove(HnmoSeasonInstance.Arena);
        }

        return remaining.Count == 0
            ? new SeasonAdmissionBootPlan(CreateSeasonNineDataMissingDecision(bootPlan.Decision), remaining)
            : new SeasonAdmissionBootPlan(bootPlan.Decision, remaining);
    }

    private DetailedLifecycleOutcome BuildAdmissionFailureOutcome(
        SeasonAdmissionDecision decision,
        IEnumerable<string>? blockedSeasons = null,
        IReadOnlySet<string>? unknownProbeSeasons = null)
    {
        this.LastError = decision.ReasonEn;
        if (blockedSeasons is not null)
        {
            foreach (var season in blockedSeasons)
            {
                if (this.IsRealmRunningUnlocked(season))
                {
                    continue;
                }

                var downReason = unknownProbeSeasons is not null && unknownProbeSeasons.Contains(season)
                    ? SeasonAdmissionRules.GrandfatherProbeFailedDownReason
                    : ResolveAdmissionDownReason(decision.ReasonKey);
                if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase) && !this.IsStandaloneSharedHostMode())
                {
                    if (decision.ReasonKey is SeasonAdmissionRules.HubLinkRequiredErrorKey
                        or SeasonAdmissionRules.GrandfatherProbeFailedErrorKey
                        or SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey)
                    {
                        this._downReason = downReason;
                    }
                }
                else if (this.FindSecondary(season) is { } sec)
                {
                    if (string.Equals(sec.Season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase) && !options.SeasonNineDataAvailable)
                    {
                        sec.DownReason = "missing-data";
                    }
                    else if (decision.ReasonKey is SeasonAdmissionRules.HubLinkRequiredErrorKey
                        or SeasonAdmissionRules.GrandfatherProbeFailedErrorKey
                        or SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey)
                    {
                        sec.DownReason = downReason;
                    }
                }
            }
        }

        return DetailedLifecycleOutcome.Failure(
            ResolveAdmissionFailureStatusCode(decision.ReasonKey),
            decision.ReasonKey,
            decision.ReasonEn,
            decision.ReasonVi);
    }

    /// <summary>No enabled season may start: the start has failed, and the window and the log give the reason in both languages.</summary>
    private DetailedLifecycleOutcome BuildRefusedBootOutcome(SeasonAdmissionBootPlan bootPlan, HostSettings settings)
    {
        var decision = bootPlan.Decision;
        if (decision.Allowed || string.IsNullOrWhiteSpace(decision.ReasonEn))
        {
            // Nothing was refused, but there is nothing to start: only the Arena is on, or no season at all.
            var errors = HostSettingsValidator.ValidateRealmCombination(settings);
            if ((errors.FirstOrDefault(e => e.Key == "arenaRequiresBoth") ?? errors.FirstOrDefault()) is { } error)
            {
                decision = decision with { Allowed = false, ReasonKey = error.Key, ReasonEn = error.MessageEn, ReasonVi = error.MessageVi };
            }
        }

        var outcome = this.BuildAdmissionFailureOutcome(
            decision,
            [HnmoSeasonInstance.SeasonSix, .. this._secondary.Where(s => s.Enabled()).Select(s => s.Season)],
            bootPlan.UnknownProbeSeasons);
        this.LastError = $"{decision.ReasonEn} / {decision.ReasonVi}";
        this._stage = (int)StartupStage.Failed;
        logger.LogError("HNMO started no season: {Reason}", decision.ReasonEn);
        return outcome;
    }

    private DetailedLifecycleOutcome? CheckStartBlockedLifecycleFailure(bool finishesLoginRenames = false)
    {
        if (this.CheckStartBlockedErrorLocalizedInternal(finishesLoginRenames) is not { } blocked)
        {
            return null;
        }

        var combined = $"{blocked.En} / {blocked.Vi}";
        return DetailedLifecycleOutcome.Failure(
            StatusCodes.Status409Conflict,
            blocked.Key,
            blocked.En,
            blocked.Vi,
            combined);
    }

    private async Task<int> CascadeStopArenaIfRunningUnlockedAsync(bool forRestart, CancellationToken cancellationToken)
    {
        var (_, outcome) = await this.CascadeStopArenaDetailedIfRunningUnlockedAsync(forRestart, cancellationToken).ConfigureAwait(false);
        return outcome is { ProcessExited: true } ? 1 : 0;
    }

    private async Task<(SecondaryProgram? Arena, StopOutcome? Outcome)> CascadeStopArenaDetailedIfRunningUnlockedAsync(bool forRestart, CancellationToken cancellationToken)
    {
        var arena = this.FindSecondary(HnmoSeasonInstance.Arena);
        if (arena is null || arena.Process is not { HasExited: false })
        {
            return (null, null);
        }

        logger.LogWarning("Stopping Arena cleanly because no other season (Season 6.3, Season 9 or Classic) is running.");
        var stopOutcome = await this.StopSecondaryUnlockedAsync(arena, forRestart, cancellationToken).ConfigureAwait(false);
        return (arena, stopOutcome);
    }

    private async Task<bool> CascadeStopArenaAfterUnexpectedExitAsync()
    {
        try
        {
            await this._lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                if (!this.AreArenaDependenciesRunningUnlocked())
                {
                    return await this.CascadeStopArenaIfRunningUnlockedAsync(forRestart: false, CancellationToken.None).ConfigureAwait(false) > 0;
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed cascade-stopping Arena after required realm unexpected exit.");
        }

        return false;
    }

    private static bool IsLoopbackDatabaseHost(string host) =>
        string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);

    // Read host/database/user from live host settings when customized (so a 1.0.7 host with a custom
    // DatabaseName in hnmo-settings.json cannot be sealed empty), while keeping DatabasePort and
    // DatabasePassword aligned with the PostgreSQL instance started by EnsureDatabaseRunningUnlockedAsync.
    // Normalize loopback hosts ("localhost" / "::1") to "127.0.0.1" because StartDatabaseAsync binds
    // PostgreSQL strictly to IPv4 listen_addresses=127.0.0.1, avoiding IPv6 fallback delays on Windows.
    private string BuildOwnerConnectionString(HostSettings? settings = null)
    {
        var live = settings ?? this.EffectiveHostSettings();
        var configuredHost = live.DatabaseHost?.Trim();
        var host = string.IsNullOrWhiteSpace(configuredHost) || IsLoopbackDatabaseHost(configuredHost)
            ? "127.0.0.1"
            : configuredHost;
        var database = !string.IsNullOrWhiteSpace(live.DatabaseName) ? live.DatabaseName.Trim() : MainDatabaseName;
        var username = !string.IsNullOrWhiteSpace(live.DatabaseUser) ? live.DatabaseUser.Trim() : "postgres";
        return new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = options.DatabasePort,
            Database = database,
            Username = username,
            Password = this.CurrentDatabasePassword(),
        }.ConnectionString;
    }

    internal (HostSettings Settings, SeasonAdmissionBootPlan BootPlan) ProbePre108GrandfatherAndReevaluateBoot()
    {
        try
        {
            var currentSettings = this.EffectiveHostSettings();
            var host = !string.IsNullOrWhiteSpace(currentSettings.DatabaseHost) ? currentSettings.DatabaseHost.Trim() : "127.0.0.1";
            if (!IsLoopbackDatabaseHost(host))
            {
                logger.LogWarning(
                    "Skipping pre-1.0.8 grandfather database probe because configured DatabaseHost '{DatabaseHost}' is not loopback; the check will be retried on a future start.",
                    host);
                return (currentSettings, this.EvaluateBootAdmission(currentSettings));
            }

            Pre108RealmDatabaseProbe.Register(this.BuildOwnerConnectionString(currentSettings));
            var evalResult = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this.SaveFullPath);
            if (!evalResult.SealWritten)
            {
                logger.LogWarning(
                    "Could not record the pre-1.0.8 grandfather seal for '{SaveDir}' (unknown realms: {UnknownRealms}); the probe will retry on the next start.",
                    this.SaveFullPath,
                    evalResult.UnknownSeasons.Length > 0 ? string.Join(", ", evalResult.UnknownSeasons) : "none");
            }

            var liveSettings = this.EffectiveHostSettings();
            var bootPlan = this.EvaluateBootAdmission(liveSettings);
            return (liveSettings, bootPlan);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Pre-1.0.8 grandfather database probe failed during boot; continuing with standard admission evaluation.");
            var fallbackSettings = this.EffectiveHostSettings();
            return (fallbackSettings, this.EvaluateBootAdmission(fallbackSettings));
        }
    }

    /// <summary>
    /// Resolves this start's effective ConnectServer port: <paramref name="live"/> holds the unshifted saved port
    /// (so <see cref="DeveloperFolderPortPlanner.ApplyOffset"/> applies), whereas <paramref name="options"/>.<see cref="LauncherOptions.ConnectServerPort"/>
    /// is already shifted by <see cref="LauncherOptions.FolderPortOffset"/> when loaded.
    /// </summary>
    internal static int ResolveConnectServerPort(HostSettings? live, LauncherOptions options)
        => live is { ConnectServerPort: > 0 }
            ? DeveloperFolderPortPlanner.ApplyOffset(live.ConnectServerPort, options.FolderPortOffset)
            : options.ConnectServerPort;

    private DetailedLifecycleOutcome BuildPortInUseOutcome(int connectPort)
    {
        var owner = PortOwner.Describe(connectPort);
        var portMsgEn =
            $"Another program uses port {connectPort}"
            + (owner is null ? " (another HNMO folder, or a game server started by hand)" : $": {owner}")
            + ". Close it (Task Manager: \".NET Host\" / \"dotnet\" / \"HNMO\"), or restart the computer, then start HNMO again.";
        var portMsgVi =
            $"Một chương trình khác đang dùng cổng {connectPort}"
            + (owner is null ? string.Empty : $": {owner}")
            + ". Hãy tắt nó (Task Manager) hoặc khởi động lại máy, rồi bật lại HNMO.";
        var portMsg = $"{portMsgEn} / {portMsgVi}";
        this.LastError = portMsg;
        this._lastPrimaryError = portMsg;
        this._stage = (int)StartupStage.Failed;
        logger.LogError("{PortInUseMessage}", portMsg);
        return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", portMsgEn, portMsgVi, portMsg);
    }

    internal void ApplyUnpermittedBootDownReasons(SeasonAdmissionBootPlan bootPlan)
    {
        var unknown = bootPlan.UnknownProbeSeasons;
        var bootDownReason = !bootPlan.Decision.Allowed
            && bootPlan.Decision.ReasonKey is SeasonAdmissionRules.HubLinkRequiredErrorKey or SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey
            ? ResolveAdmissionDownReason(bootPlan.Decision.ReasonKey)
            : null;

        if (!this.IsStandaloneSharedHostMode()
            && this.IsSeasonSixEnabled()
            && !bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix)
            && this._server is not { HasExited: false })
        {
            if (unknown is not null && unknown.Contains(HnmoSeasonInstance.SeasonSix))
            {
                this._downReason = SeasonAdmissionRules.GrandfatherProbeFailedDownReason;
                this._lastPrimaryError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
                this.LastError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
            }
            else if (bootDownReason is not null)
            {
                this._downReason = bootDownReason;
            }
        }

        foreach (var sec in this.AllRealmSlots())
        {
            if (!sec.Enabled() || this.IsRealmRunningUnlocked(sec.Season))
            {
                continue;
            }

            if (sec.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
            {
                sec.DownReason = "missing-data";
                continue;
            }

            if (!bootPlan.PermittedSeasons.Contains(sec.Season))
            {
                if (unknown is not null && unknown.Contains(sec.Season))
                {
                    sec.DownReason = SeasonAdmissionRules.GrandfatherProbeFailedDownReason;
                    sec.LastError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
                    continue;
                }

                if (bootDownReason is not null)
                {
                    sec.DownReason = bootDownReason;
                    continue;
                }

                if (string.Equals(sec.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                    && !HnmoSeasonInstance.HasArenaDependencies(
                        bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix),
                        bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonNine),
                        bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.Classic)))
                {
                    sec.DownReason = "arena-requires-running-realms";
                    continue;
                }
            }
        }
    }

    private bool IsRealmRunningUnlocked(string season)
    {
        if (this._testRunningRealms.TryGetValue(season, out var forced))
        {
            return forced;
        }

        if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return this.IsStandaloneSharedHostMode()
                ? this._standaloneSeasonSix.Process is { HasExited: false }
                : this._server is { HasExited: false };
        }

        return this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase))?.Process is { HasExited: false };
    }

    private ISeasonAdmissionService CreateAdmissionService() =>
        this.OverrideAdmissionServiceForTest?.Invoke()
        ?? new SeasonAdmissionService(
            this.SaveFullPath,
            linkStatusReader: this.OverrideHubLinkReaderForTest);

    internal bool IsHubAccountLinked() => this.CreateAdmissionService().GetLinkStatus().IsLinked;

    private DateTimeOffset CurrentUtcNow() => this.UtcNowForTest?.Invoke() ?? DateTimeOffset.UtcNow;

    private string CurrentMachineId() => this.MachineIdForTest?.Invoke() ?? HostMachineIdentity.MachineId;

    private string CurrentLegacyMachineId() => this.LegacyMachineIdForTest?.Invoke() ?? HostMachineIdentity.LegacyMachineId;

    private EffectiveFeaturePolicyState EvaluateSeasonSwitchPolicy()
    {
        if (this.OverrideFeaturePolicyForTest is { } overridePolicy)
        {
            return overridePolicy();
        }

        return BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
            Path.Combine(this.SaveFullPath, HubFolderLimits.StateFileName),
            this.CurrentUtcNow(),
            this.CurrentMachineId(),
            this.CurrentLegacyMachineId(),
            this.OverridePolicyPublicKeyPemForTest?.Invoke());
    }

    internal SeasonSwitchBlockDecision CheckSeasonSwitchStartBlocked(string season)
    {
        var policy = this.EvaluateSeasonSwitchPolicy();
        var live = this.EffectiveHostSettings();
        return SeasonSwitchEvaluator.EvaluateStartBlock(
            policy,
            season,
            live.SeasonSixEnabled,
            live.SeasonNineEnabled,
            live.ClassicEnabled,
            this.CurrentUtcNow(),
            this.CurrentMachineId(),
            this.CurrentLegacyMachineId());
    }

    /// <summary>Whether a Hub season switch keeps the main program from starting. It is Season 6.3's only on a host without a Shared Host: the Shared Host itself belongs to no season.</summary>
    private SeasonSwitchBlockDecision CheckPrimarySwitchStartBlocked()
        => this.IsStandaloneSharedHostMode()
            ? SeasonSwitchBlockDecision.Allow
            : this.CheckSeasonSwitchStartBlocked(HnmoSeasonInstance.SeasonSix);

    internal IReadOnlyList<SeasonSwitchBanner> GetSeasonSwitchBanners()
    {
        var policy = this.EvaluateSeasonSwitchPolicy();
        return SeasonSwitchEvaluator.BuildBanners(
            policy,
            this.RunningRealmsSnapshot(),
            this.CurrentUtcNow(),
            this.CurrentMachineId(),
            this.CurrentLegacyMachineId());
    }

    private sealed record PersistedHostBlockState(
        DateTimeOffset StartedUtc,
        string[] RunningRealms,
        Dictionary<string, int>? Failures = null);

    private sealed record PersistedHostBlockRestartState(
        string[] RunningRealms,
        Dictionary<string, int>? Failures = null);

    private readonly SemaphoreSlim _hostBlockUnblockGate = new(1, 1);

    internal Func<string, CancellationToken, Task<bool>>? HostBlockStartRealmOverrideForTests { get; set; }

    internal Func<string, bool>? HostBlockIsRealmRunningOverrideForTests { get; set; }

    private string HostBlockStateFilePath() => Path.Combine(Path.GetDirectoryName(options.SettingsFilePath) ?? AppContext.BaseDirectory, "host-block-state.json");

    private string HostBlockRestartFilePath() => Path.Combine(Path.GetDirectoryName(options.SettingsFilePath) ?? AppContext.BaseDirectory, "host-block-restart.json");

    private void WriteJsonAtomic<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(value));
        File.Move(tempPath, path, overwrite: true);
    }

    private void SavePersistedRestartState(PersistedHostBlockRestartState state)
    {
        if (state.RunningRealms.Length == 0)
        {
            this.DeletePersistedRestartState();
            return;
        }

        var path = this.HostBlockRestartFilePath();
        try
        {
            this.WriteJsonAtomic(path, state);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to write persisted host block restart state to {Path}.", path);
        }
    }

    private PersistedHostBlockRestartState? PeekPersistedRestartState()
    {
        var path = this.HostBlockRestartFilePath();
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PersistedHostBlockRestartState>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read persisted host block restart state from {Path}.", path);
            return null;
        }
    }

    private void DeletePersistedRestartState()
    {
        var path = this.HostBlockRestartFilePath();
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete persisted host block restart state at {Path}.", path);
        }
    }

    private PersistedHostBlockState GetOrCreatePersistedHostBlockState(DateTimeOffset nowUtc)
    {
        var path = this.HostBlockStateFilePath();
        try
        {
            if (File.Exists(path))
            {
                var existing = JsonSerializer.Deserialize<PersistedHostBlockState>(File.ReadAllText(path));
                if (existing is not null && existing.StartedUtc <= nowUtc)
                {
                    return existing;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read persisted host block state from {Path}.", path);
        }

        var created = new PersistedHostBlockState(nowUtc, this.RunningRealmsSnapshot().ToArray());
        try
        {
            this.WriteJsonAtomic(path, created);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to create persisted host block state at {Path}.", path);
        }

        return created;
    }

    private PersistedHostBlockState? PeekPersistedHostBlockState()
    {
        var path = this.HostBlockStateFilePath();
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PersistedHostBlockState>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read persisted host block state from {Path}.", path);
            return null;
        }
    }

    private void DeletePersistedHostBlockState()
    {
        var path = this.HostBlockStateFilePath();
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete persisted host block state at {Path}.", path);
        }
    }

    internal async Task<IReadOnlyList<string>> ApplyActiveSeasonSwitchesAsync(CancellationToken cancellationToken = default)
    {
        var policy = this.EvaluateSeasonSwitchPolicy();
        var nowUtc = this.CurrentUtcNow();
        var machineId = this.CurrentMachineId();
        var legacyMachineId = this.CurrentLegacyMachineId();
        var isFullHostBlock = SeasonSwitchEvaluator.IsAllSeasonsEmergencyStop(policy, nowUtc, machineId, legacyMachineId, out _);
        if (isFullHostBlock)
        {
            PersistedHostBlockState blockState;
            await this._hostBlockUnblockGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                this.DeletePersistedRestartState();
                blockState = this.GetOrCreatePersistedHostBlockState(nowUtc);
            }
            finally
            {
                this._hostBlockUnblockGate.Release();
            }

            if (nowUtc - blockState.StartedUtc < this.HostBlockGracePeriodForTests)
            {
                return [];
            }
        }
        else if (policy is { Status: FeaturePolicyStatus.Valid, IsVerified: true }
            && (this.PeekPersistedHostBlockState() is not null || this.PeekPersistedRestartState() is not null))
        {
            await this._hostBlockUnblockGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this.PeekPersistedHostBlockState() is { } priorBlock)
                {
                    if (priorBlock.RunningRealms.Length > 0)
                    {
                        this.SavePersistedRestartState(new PersistedHostBlockRestartState(priorBlock.RunningRealms, priorBlock.Failures));
                    }

                    this.DeletePersistedHostBlockState();
                }

                if (this.PeekPersistedRestartState() is { } restartState)
                {
                    var orderedRealms = restartState.RunningRealms
                        .OrderBy(r => string.Equals(r, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                        .ToList();
                    var remaining = new List<string>(restartState.RunningRealms);
                    var failures = restartState.Failures is null
                        ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, int>(restartState.Failures, StringComparer.OrdinalIgnoreCase);

                    foreach (var realm in orderedRealms)
                    {
                        var isPrimary = string.Equals(realm, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)
                            && !this.IsStandaloneSharedHostMode();
                        var alreadyRunning = this.HostBlockIsRealmRunningOverrideForTests?.Invoke(realm)
                            ?? (isPrimary
                                ? this._server is { HasExited: false }
                                : this.FindSecondary(realm)?.Process is { HasExited: false });

                        if (alreadyRunning)
                        {
                            remaining.RemoveAll(r => string.Equals(r, realm, StringComparison.OrdinalIgnoreCase));
                            failures.Remove(realm);
                            this.SavePersistedRestartState(restartState with { RunningRealms = [.. remaining], Failures = failures });
                            continue;
                        }

                        bool startedOk;
                        if (this.HostBlockStartRealmOverrideForTests is { } startOverride)
                        {
                            startedOk = await startOverride(realm, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            startedOk = (await this.UnlockAndStartRealmAsync(realm, cancellationToken).ConfigureAwait(false)).Ok;
                        }

                        if (startedOk)
                        {
                            remaining.RemoveAll(r => string.Equals(r, realm, StringComparison.OrdinalIgnoreCase));
                            failures.Remove(realm);
                            this.SavePersistedRestartState(restartState with { RunningRealms = [.. remaining], Failures = failures });
                        }
                        else
                        {
                            failures.TryGetValue(realm, out var count);
                            count++;
                            if (count >= 3)
                            {
                                logger.LogWarning("Hub block unblock: giving up restarting {Realm} after 3 failed attempts.", realm);
                                HostRecentEvents.Record($"Hub block: stopped retrying {realm} after 3 failed starts. / Ngừng thử khởi động lại {realm} sau 3 lần thất bại.", options.SettingsFilePath);
                                remaining.RemoveAll(r => string.Equals(r, realm, StringComparison.OrdinalIgnoreCase));
                                failures.Remove(realm);
                            }
                            else
                            {
                                failures[realm] = count;
                            }

                            this.SavePersistedRestartState(restartState with { RunningRealms = [.. remaining], Failures = failures });
                        }
                    }
                }
            }
            finally
            {
                this._hostBlockUnblockGate.Release();
            }
        }

        var activeSwitches = policy.GetEffectiveSeasonSwitches(nowUtc, machineId, legacyMachineId);
        var activeEmergencyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stoppedRealms = new List<string>();

        foreach (var entry in activeSwitches)
        {
            if (!entry.EmergencyStop)
            {
                // "turn-off" MUST keep running realms alive: no notice, no stop, no kick.
                continue;
            }

            var dedupKey = $"{entry.Season}|{entry.UpdatedAt:O}|{entry.Mode}";
            activeEmergencyKeys.Add(dedupKey);

            bool sendEmergencyNotice;
            lock (this._emergencyStopGate)
            {
                if (this._handledEmergencyStops.Contains(dedupKey)
                    || (this._emergencyStopNextRetryUtc.TryGetValue(dedupKey, out var nextRetryUtc) && nowUtc < nextRetryUtc)
                    || !this._inFlightEmergencyStops.Add(dedupKey))
                {
                    continue;
                }

                sendEmergencyNotice = !this._notifiedEmergencyStops.Contains(dedupKey);
            }

            var acquired = false;
            try
            {
                await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                acquired = true;

                // Next to a Shared Host, Season 6.3 has a program of its own; the main program carries the other seasons too.
                var isPrimary = !this.IsStandaloneSharedHostMode()
                    && string.Equals(entry.Season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase);
                var secondary = isPrimary ? null : this.FindSecondary(entry.Season);
                var isRunning = isPrimary
                    ? this._server is { HasExited: false }
                    : secondary?.Process is { HasExited: false };

                if (!isRunning)
                {
                    lock (this._emergencyStopGate)
                    {
                        this._handledEmergencyStops.Add(dedupKey);
                        this._notifiedEmergencyStops.Remove(dedupKey);
                        this._emergencyStopNextRetryUtc.Remove(dedupKey);
                    }

                    continue;
                }

                var (msgEn, _) = SeasonSwitchEvaluator.FormatMessage(entry, stillRunning: false);
                logger.LogWarning("Applying Hub emergency stop for {Season} (updatedAt {UpdatedAt:O}): {Reason}", entry.Season, entry.UpdatedAt, entry.ReasonEn);

                var gracefulCompleted = false;
                if (isPrimary && isFullHostBlock)
                {
                    // Keep the primary Season 6.3 process alive so AdminPanel stays up showing the block reason, contact, and backup UI;
                    // its own HostBlockCoordinator shuts down its game/connect/chat servers.
                    gracefulCompleted = true;
                }
                else if (isPrimary)
                {
                    var stopOutcome = await this.StopPrimaryUnlockedAsync(forRestart: false, cancellationToken, allowForceKill: false, emergencySwitch: entry, sendEmergencyNotice: sendEmergencyNotice).ConfigureAwait(false);
                    if (stopOutcome.ProcessExited && stopOutcome.GracefulSaveCommitted)
                    {
                        gracefulCompleted = true;
                        this._downReason = SeasonSwitchEvaluator.SwitchedOffReasonKey;
                        this._lastPrimaryError = msgEn;
                        this.LastError = msgEn;
                        stoppedRealms.Add(HnmoSeasonInstance.SeasonSix);
                        HostRecentEvents.Record($"Emergency stop completed for Season 6.3 (Hub): {entry.ReasonEn}", options.SettingsFilePath);
                    }
                    else
                    {
                        logger.LogWarning("Emergency stop for Season 6.3 did not force-kill running process to prevent player data loss: {Reason}", stopOutcome.FailureReason);
                        this._lastPrimaryError = stopOutcome.FailureReason ?? msgEn;
                        this.LastError = this._lastPrimaryError;
                    }
                }
                else if (secondary is not null)
                {
                    var stopOutcome = await this.StopSecondaryUnlockedAsync(secondary, forRestart: false, cancellationToken, allowForceKill: false, emergencySwitch: entry, sendEmergencyNotice: sendEmergencyNotice).ConfigureAwait(false);
                    if (stopOutcome.ProcessExited && stopOutcome.GracefulSaveCommitted)
                    {
                        gracefulCompleted = true;
                        secondary.DownReason = SeasonSwitchEvaluator.SwitchedOffReasonKey;
                        secondary.LastError = msgEn;
                        stoppedRealms.Add(secondary.Season);
                        HostRecentEvents.Record($"Emergency stop completed for {secondary.Name} (Hub): {entry.ReasonEn}", options.SettingsFilePath);
                    }
                    else
                    {
                        logger.LogWarning("Emergency stop for {Name} did not force-kill running process to prevent player data loss: {Reason}", secondary.Name, stopOutcome.FailureReason);
                        secondary.LastError = stopOutcome.FailureReason ?? msgEn;
                    }
                }

                // Mark handled ONLY when graceful stop succeeded; on failure, throttle only the in-game notice and retry after backoff.
                lock (this._emergencyStopGate)
                {
                    if (gracefulCompleted)
                    {
                        this._handledEmergencyStops.Add(dedupKey);
                        this._notifiedEmergencyStops.Remove(dedupKey);
                        this._emergencyStopNextRetryUtc.Remove(dedupKey);
                    }
                    else
                    {
                        this._notifiedEmergencyStops.Add(dedupKey);
                        this._emergencyStopNextRetryUtc[dedupKey] = nowUtc + EmergencyStopRetryBackoff;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            finally
            {
                if (acquired)
                {
                    this._lifecycleLock.Release();
                }

                lock (this._emergencyStopGate)
                {
                    this._inFlightEmergencyStops.Remove(dedupKey);
                }
            }
        }

        // Stop a running Arena gracefully when emergency-stopping base seasons leaves Arena without its required running base realms.
        var baseEmergencySwitches = activeSwitches
            .Where(e => e.EmergencyStop && !string.Equals(e.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (baseEmergencySwitches.Count > 0)
        {
            var arenaCascadeKey = $"arena-cascade|{string.Join(",", baseEmergencySwitches.Select(e => $"{e.Season}:{e.UpdatedAt:O}"))}";
            activeEmergencyKeys.Add(arenaCascadeKey);
            var canAttemptCascade = false;
            lock (this._emergencyStopGate)
            {
                if (!this._handledEmergencyStops.Contains(arenaCascadeKey)
                    && (!this._emergencyStopNextRetryUtc.TryGetValue(arenaCascadeKey, out var arenaNextRetry) || nowUtc >= arenaNextRetry)
                    && this._inFlightEmergencyStops.Add(arenaCascadeKey))
                {
                    canAttemptCascade = true;
                }
            }

            if (canAttemptCascade)
            {
                var arenaAcquired = false;
                try
                {
                    await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                    arenaAcquired = true;

                    var arena = this.FindSecondary(HnmoSeasonInstance.Arena);
                    if (arena?.Process is { HasExited: false } && !this.AreArenaDependenciesRunningUnlocked())
                    {
                        logger.LogWarning("Stopping Arena gracefully because Hub emergency stop left its required base realms stopped.");
                        var arenaOutcome = await this.StopSecondaryUnlockedAsync(arena, forRestart: false, cancellationToken, allowForceKill: false).ConfigureAwait(false);
                        if (arenaOutcome.ProcessExited && arenaOutcome.GracefulSaveCommitted)
                        {
                            arena.DownReason = SeasonSwitchEvaluator.ArenaDependencyReasonKey;
                            stoppedRealms.Add(HnmoSeasonInstance.Arena);
                            HostRecentEvents.Record("Emergency stop cascaded to Arena because required base seasons stopped (Hub).", options.SettingsFilePath);
                            lock (this._emergencyStopGate)
                            {
                                this._handledEmergencyStops.Add(arenaCascadeKey);
                                this._emergencyStopNextRetryUtc.Remove(arenaCascadeKey);
                            }
                        }
                        else
                        {
                            logger.LogWarning("Emergency stop cascade for Arena did not force-kill running process to prevent player data loss: {Reason}", arenaOutcome.FailureReason);
                            lock (this._emergencyStopGate)
                            {
                                this._emergencyStopNextRetryUtc[arenaCascadeKey] = nowUtc + EmergencyStopRetryBackoff;
                            }
                        }
                    }
                    else if (arena?.Process is not { HasExited: false })
                    {
                        lock (this._emergencyStopGate)
                        {
                            this._handledEmergencyStops.Add(arenaCascadeKey);
                            this._emergencyStopNextRetryUtc.Remove(arenaCascadeKey);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                finally
                {
                    if (arenaAcquired)
                    {
                        this._lifecycleLock.Release();
                    }

                    lock (this._emergencyStopGate)
                    {
                        this._inFlightEmergencyStops.Remove(arenaCascadeKey);
                    }
                }
            }
        }

        lock (this._emergencyStopGate)
        {
            if (this._handledEmergencyStops.Count > 16)
            {
                this._handledEmergencyStops.RemoveWhere(k => !activeEmergencyKeys.Contains(k));
            }

            if (this._notifiedEmergencyStops.Count > 16)
            {
                this._notifiedEmergencyStops.RemoveWhere(k => !activeEmergencyKeys.Contains(k));
            }

            if (this._emergencyStopNextRetryUtc.Count > 16)
            {
                foreach (var staleKey in this._emergencyStopNextRetryUtc.Keys.Where(k => !activeEmergencyKeys.Contains(k)).ToList())
                {
                    this._emergencyStopNextRetryUtc.Remove(staleKey);
                }
            }
        }

        return stoppedRealms;
    }

    /// <summary>Gets the admission service the launcher checks with (host window realm switches use the same rules).</summary>
    /// <returns>The admission service.</returns>
    internal ISeasonAdmissionService AdmissionServiceForControl() => this.CreateAdmissionService();

    /// <summary>Gets the realms running now, as the admission checks see them.</summary>
    /// <returns>Running realm keys.</returns>
    internal IReadOnlySet<string> RunningRealmsForControl() => this.RunningRealmsSnapshot();

    /// <summary>Gets the running seasons with the number of programs each was started for (<see cref="SeasonSwitchRestarts"/>).</summary>
    /// <returns>The seasons and numbers.</returns>
    internal IReadOnlyDictionary<string, int> StartedForPrograms()
    {
        var started = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!this.IsStandaloneSharedHostMode() && this._server is { HasExited: false })
        {
            started[HnmoSeasonInstance.SeasonSix] = this._primaryLaunchedProgramCount;
        }

        // With a Shared Host, Season 6.3 is a program like the others; the Shared Host itself is no season.
        foreach (var s in this.AllRealmSlots())
        {
            if (s.Process is { HasExited: false })
            {
                started[s.Season] = s.LaunchedProgramCount;
            }
        }

        return started;
    }

    internal Task<SeasonAdmissionDecision> CheckAdmissionForStartAsync(string? targetSeason, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = this.EffectiveHostSettings();
        var running = this.RunningRealmsSnapshot();
        var decision = this.EvaluateStartAdmission(settings, targetSeason, running);
        return Task.FromResult(decision);
    }

    /// <summary>Gets a value indicating whether seasons are being switched on or off: an enabled season that doesn't run yet waits for its turn.</summary>
    internal bool IsSwitchingSeasons => Volatile.Read(ref this._seasonSyncs) > 0;

    /// <summary>Gets the state of every season, as the host windows and the admin panel show it.</summary>
    /// <param name="onlineCounts">The players online by season, as far as the seasons were asked and answered.</param>
    /// <returns>The states.</returns>
    internal IReadOnlyList<object> RealmStatusSnapshots(IReadOnlyDictionary<string, int>? onlineCounts = null)
    {
        var now = DateTimeOffset.UtcNow;
        var live = this.EffectiveHostSettings();
        var standalone = live.StandaloneSharedHostMode;
        var switching = this.IsSwitchingSeasons;
        var s6Enabled = live.SeasonSixEnabled;
        var s6Running = standalone
            ? this._standaloneSeasonSix.Process is { HasExited: false }
            : this._server is { HasExited: false };
        var s6Readiness = this.WebReadiness?.Get(HnmoSeasonInstance.SeasonSix);
        var s6WebReady = (s6Enabled || s6Running) && (s6Readiness?.WebReady ?? false);
        var s6Restarting = standalone ? this._standaloneSeasonSix.Restarting : this._serverRestarting;
        var s6LastError = standalone ? this._standaloneSeasonSix.LastError : this._lastPrimaryError;
        var s6DownReason = standalone ? this._standaloneSeasonSix.DownReason : this._downReason;
        var s6State = s6Restarting
            ? "restarting"
            : s6Running && s6WebReady
                ? "ready"
                : s6Running || (this.IsLaunching && s6Enabled)
                    ? "starting"
                    : !s6Enabled
                        ? "off"
                        : s6LastError is not null || (!standalone && this._stage == (int)StartupStage.Failed)
                            ? "failed"
                            : "stopped";
        var s6StartedTicks = Interlocked.Read(ref standalone ? ref this._standaloneSeasonSix.StartedAtTicks : ref this._serverStartedAtTicks);
        var s6Elapsed = (s6Enabled || s6Running) && s6State is "starting" or "restarting" && s6StartedTicks > 0
            ? (int?)Math.Max(0, (int)(now - new DateTimeOffset(s6StartedTicks, TimeSpan.Zero)).TotalSeconds)
            : null;
        var s6ConnectPort = live.ConnectServerPort;
        var startedFor = this.StartedForPrograms();
        var s6Online = onlineCounts is not null && onlineCounts.TryGetValue(HnmoSeasonInstance.SeasonSix, out var s6Cnt) ? s6Cnt : 0;

        var s6Closed = s6Running && s6Readiness is not null ? RealmReadinessState.DescribeClosedPorts(s6Readiness.ClosedPorts) : null;
        var list = new List<object>(1 + this._secondary.Length)
        {
            new
            {
                season = HnmoSeasonInstance.SeasonSix,
                name = "Season 6.3",
                enabled = s6Enabled,
                running = s6Running,
                webReady = s6WebReady,
                state = s6State,
                waiting = switching && s6Enabled && (s6State is "stopped" or "failed"),
                onlineCount = s6Online,
                onlineKnown = !s6Running || onlineCounts?.ContainsKey(HnmoSeasonInstance.SeasonSix) is true,
                elapsedSeconds = s6Elapsed,
                uptimeSeconds = UptimeSeconds(s6Enabled && s6Running, s6StartedTicks, now),
                firstStartNote = false,
                downReason = !s6Enabled || s6Running ? null : s6DownReason,
                lastError = !s6Enabled || s6Running ? null : (s6LastError ?? this.LastError),
                webReason = s6Enabled || s6Running ? s6Readiness?.Reason : null,
                closedPortsEn = s6Closed?.En,
                closedPortsVi = s6Closed?.Vi,
                notOpen = s6Closed is not null || (s6State == "failed" && !IsOffOnPurpose(this._downReason)),
                connectServerPort = s6ConnectPort,
                adminUrl = SecondaryAdminUrl(options, HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standalone), live),
                startedForPrograms = startedFor.GetValueOrDefault(HnmoSeasonInstance.SeasonSix),
                visible = live.IsSeasonVisible(HnmoSeasonInstance.SeasonSix),
            },
        };

        foreach (var s in this._secondary)
        {
            var enabled = s.Enabled();
            var running = s.Process is { HasExited: false };
            var readiness = this.WebReadiness?.Get(s.Season);
            var webReady = readiness?.WebReady ?? false;
            var state = s.Restarting
                ? "restarting"
                : running && webReady
                    ? "ready"
                    : running
                        ? "starting"
                        : !enabled
                            ? "off"
                            : s.LastError is not null
                                ? "failed"
                                : "stopped";
            var startedTicks = Interlocked.Read(ref s.StartedAtTicks);
            var elapsed = state is "starting" or "restarting" && startedTicks > 0
                ? (int?)Math.Max(0, (int)(now - new DateTimeOffset(startedTicks, TimeSpan.Zero)).TotalSeconds)
                : null;
            var online = onlineCounts is not null && onlineCounts.TryGetValue(s.Season, out var secCnt) ? secCnt : 0;
            var closed = running && readiness is not null
                ? RealmReadinessState.DescribeClosedPorts(readiness.ClosedPorts)
                : enabled && !running && s is { DownReason: "port-in-use", TakenPort: > 0 } ? DescribeTakenPort(s.TakenPort) : null;
            list.Add(new
            {
                season = s.Season,
                name = s.Name,
                enabled,
                running,
                webReady,
                state,
                waiting = switching && enabled && (state is "stopped" or "failed"),
                onlineCount = online,
                onlineKnown = !running || onlineCounts?.ContainsKey(s.Season) is true,
                elapsedSeconds = elapsed,
                uptimeSeconds = UptimeSeconds(running, startedTicks, now),
                firstStartNote = s.Season is HnmoSeasonInstance.SeasonNine or HnmoSeasonInstance.Classic && state is "starting" or "restarting",
                downReason = running ? null : s.DownReason,
                lastError = running ? null : s.LastError,
                webReason = readiness?.Reason,
                closedPortsEn = closed?.En,
                closedPortsVi = closed?.Vi,
                notOpen = closed is not null || HasNotStarted(s),
                connectServerPort = s.ConnectPort(),
                adminUrl = s.AdminUrl(),
                startedForPrograms = startedFor.GetValueOrDefault(s.Season),
                visible = live.IsSeasonVisible(s.Season),
            });
        }

        return list;
    }

    private static long? UptimeSeconds(bool running, long startedTicks, DateTimeOffset now) =>
        running && startedTicks > 0 ? Math.Max(0, (long)(now - new DateTimeOffset(startedTicks, TimeSpan.Zero)).TotalSeconds) : null;

    /// <summary>Gets the state of the program with the admin panel and the server list that all seasons share.</summary>
    /// <returns>Whether it runs, its state in the words of the realms' states, and how long it has been running.</returns>
    internal (bool Running, string State, long? UptimeSeconds) SharedHostState()
    {
        var running = this._server is { HasExited: false };
        var state = this._serverRestarting
            ? "restarting"
            : running
                ? "running"
                : this._lastPrimaryError is not null ? "failed" : "stopped";
        return (running, state, UptimeSeconds(running, Interlocked.Read(ref this._serverStartedAtTicks), DateTimeOffset.UtcNow));
    }

    internal bool HasRealm(string season) =>
        string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)
        || this._secondary.Any(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));

    internal readonly record struct DetailedLifecycleOutcome(
        bool Ok,
        string? Error,
        int HttpStatusCode = StatusCodes.Status200OK,
        string? MessageKey = null,
        string? MessageEn = null,
        string? MessageVi = null)
    {
        public static DetailedLifecycleOutcome Success() => new(true, null, StatusCodes.Status200OK);

        public static DetailedLifecycleOutcome Failure(int statusCode, string key, string en, string? vi = null, string? error = null) =>
            new(false, error ?? en, statusCode, key, en, vi ?? en);
    }

    internal ControlOperationResult? TryGetOperation(string operationId) =>
        this._operations.TryGetValue(operationId, out var op) ? op.ToResult() : null;

    internal RealmOperationOutcome? GetOperationSnapshot(string operationId) =>
        this._operations.TryGetValue(operationId, out var op) ? ToRealmOperationOutcome(op.ToResult()) : null;

    private static RealmOperationOutcome ToRealmOperationOutcome(ControlOperationResult result) =>
        new(
            result.State switch
            {
                "done" => RealmOperationState.Done,
                "accepted" => RealmOperationState.Accepted,
                _ => RealmOperationState.Failed,
            },
            result.Season ?? "host",
            result.OperationId,
            result.HttpStatusCode,
            result.MessageKey,
            result.MessageEn,
            result.MessageVi);

    internal IReadOnlyList<ControlOperationResult> RecentOperations() =>
        this._operations.Values
            .OrderByDescending(o => o.StartedUtc)
            .Take(10)
            .Select(o => o.ToResult())
            .ToList();

    internal Task<ControlOperationResult> BeginControlOperationAsync(
        string action,
        string? season,
        Func<CancellationToken, Task<(bool Ok, string? Error)>> work,
        CancellationToken waitToken = default,
        CancellationToken operationToken = default) =>
        this.BeginControlOperationRichAsync(
            action,
            season,
            async ct =>
            {
                var (ok, err) = await work(ct).ConfigureAwait(false);
                return ok
                    ? DetailedLifecycleOutcome.Success()
                    : DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "operationFailed", err ?? "Operation failed.", err ?? "Thao tác thất bại.", err);
            },
            waitToken,
            operationToken);

    internal async Task<ControlOperationResult> BeginControlOperationRichAsync(
        string action,
        string? season,
        Func<CancellationToken, Task<DetailedLifecycleOutcome>> work,
        CancellationToken waitToken = default,
        CancellationToken operationToken = default,
        bool startOnThreadPool = false)
    {
        var trackSlot = action is "start" or "restart";
        var slotKey = string.IsNullOrEmpty(season)
            ? "host"
            : (HnmoSeasonInstance.TryParse(season, out var parsedSeason) ? parsedSeason : season.Trim().ToLowerInvariant());
        if (trackSlot && !this.TryAcquireOperationSlot(slotKey, out var rejectedOpId, out _))
        {
            return this._operations[rejectedOpId].ToResult();
        }

        var opId = $"{action}-{(string.IsNullOrEmpty(season) ? "all" : season)}-{Guid.NewGuid():N}"[..24];
        var state = new ControlOperationState(opId, action, season);
        this._operations[opId] = state;
        this.PruneOldOperations();

        async Task ExecuteOperationAsync()
        {
            try
            {
                var outcome = await work(operationToken).ConfigureAwait(false);
                if (outcome.Ok)
                {
                    state.Complete(true, null, StatusCodes.Status200OK, outcome.MessageKey, outcome.MessageEn, outcome.MessageVi);
                }
                else
                {
                    state.Complete(
                        false,
                        outcome.Error ?? "Operation failed.",
                        outcome.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status409Conflict : outcome.HttpStatusCode,
                        outcome.MessageKey,
                        outcome.MessageEn ?? outcome.Error,
                        outcome.MessageVi ?? outcome.MessageEn ?? outcome.Error);
                }
            }
            catch (OperationCanceledException)
            {
                state.Complete(false, "Operation was cancelled.", StatusCodes.Status409Conflict, "cancelled", "Operation was cancelled.", "Thao tác đã bị hủy.");
            }
            catch (Exception ex)
            {
                state.Complete(false, ex.Message, StatusCodes.Status500InternalServerError, "operationFailed", ex.Message, ex.Message);
            }
            finally
            {
                if (trackSlot)
                {
                    this.ReleaseOperationSlot(slotKey);
                }
            }
        }

        var workTask = startOnThreadPool
            ? Task.Run(ExecuteOperationAsync, CancellationToken.None)
            : ExecuteOperationAsync();

        try
        {
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(waitToken);
            var completed = await Task.WhenAny(workTask, Task.Delay(ResolveEffectiveEndpointWaitWindow(), waitCts.Token)).ConfigureAwait(false);
            if (completed == workTask)
            {
                waitCts.Cancel();
                await workTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        return state.ToResult();
    }

    private string NextOperationId() => $"op-{Interlocked.Increment(ref this._operationSeq)}-{Guid.NewGuid():N}"[..16];

    private bool TryAcquireOperationSlot(string realmKey, out string operationId, out RealmOperationOutcome? conflictOutcome)
    {
        lock (this._operationSync)
        {
            var blocked = realmKey.Equals("host", StringComparison.OrdinalIgnoreCase)
                ? this._inFlightRealms.Contains("host")
                : this._inFlightRealms.Contains(realmKey) || this._inFlightRealms.Contains("host");
            if (blocked)
            {
                var rejectedId = this.NextOperationId();
                var target = realmKey.Equals("host", StringComparison.OrdinalIgnoreCase) ? "host" : realmKey;
                var msgEn = $"A start or restart operation for {target} is already in progress.";
                var msgVi = $"Một thao tác bật hoặc khởi động lại cho {target} đang diễn ra.";
                var state = new ControlOperationState(rejectedId, "conflict", target);
                state.Complete(false, msgEn, StatusCodes.Status409Conflict, "operationInProgress", msgEn, msgVi);
                this._operations[rejectedId] = state;
                conflictOutcome = ToRealmOperationOutcome(state.ToResult());
                operationId = rejectedId;
                return false;
            }

            operationId = this.NextOperationId();
            this._inFlightRealms.Add(realmKey);
            conflictOutcome = null;
            return true;
        }
    }

    private void ReleaseOperationSlot(string realmKey)
    {
        lock (this._operationSync)
        {
            this._inFlightRealms.Remove(realmKey);
        }
    }

    private async Task<RealmOperationOutcome> RunSlotTrackedOutcomeAsync(
        string action,
        string slotKey,
        string? season,
        Func<CancellationToken, Task<DetailedLifecycleOutcome>> work,
        CancellationToken cancellationToken)
    {
        if (!this.TryAcquireOperationSlot(slotKey, out var opId, out var conflictOutcome))
        {
            return conflictOutcome!;
        }

        var state = new ControlOperationState(opId, action, season ?? slotKey);
        this._operations[opId] = state;
        this.PruneOldOperations();

        var workTask = Task.Run(async () =>
        {
            try
            {
                var outcome = await work(cancellationToken).ConfigureAwait(false);
                if (outcome.Ok)
                {
                    state.Complete(true, null, StatusCodes.Status200OK, outcome.MessageKey, outcome.MessageEn, outcome.MessageVi);
                }
                else
                {
                    state.Complete(
                        false,
                        outcome.Error ?? "Operation failed.",
                        outcome.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status409Conflict : outcome.HttpStatusCode,
                        outcome.MessageKey,
                        outcome.MessageEn ?? outcome.Error,
                        outcome.MessageVi ?? outcome.MessageEn ?? outcome.Error);
                }
            }
            catch (OperationCanceledException)
            {
                state.Complete(false, "Operation was cancelled.", StatusCodes.Status409Conflict, "cancelled", "Operation was cancelled.", "Thao tác đã bị hủy.");
                throw;
            }
            catch (Exception ex)
            {
                state.Complete(false, ex.Message, StatusCodes.Status500InternalServerError, "startupFailed", ex.Message, $"Không thể khởi động: {ex.Message}");
            }
            finally
            {
                this.ReleaseOperationSlot(slotKey);
            }
        }, CancellationToken.None);

        try
        {
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var completed = await Task.WhenAny(workTask, Task.Delay(ControlSyncWaitTimeout, waitCts.Token)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (completed == workTask)
            {
                waitCts.Cancel();
                await workTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
        }

        return ToRealmOperationOutcome(state.ToResult());
    }

    internal (bool Allowed, string MessageKey, string MessageEn, string MessageVi) CheckStartRealm(string season)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var normalized))
        {
            return (false, "unknownRealm", $"Unknown season '{season}'.", $"Không rõ season '{season}'.");
        }

        var switchBlock = this.CheckSeasonSwitchStartBlocked(normalized);
        if (switchBlock.Blocked)
        {
            return (false, switchBlock.ReasonKey!, switchBlock.MessageEn!, switchBlock.MessageVi!);
        }

        var s6Enabled = this.IsSeasonSixEnabled();
        var s9Enabled = this.IsSeasonNineEnabled() && options.SeasonNineDataAvailable;
        var classicEnabled = this.IsClassicEnabled();
        if (normalized == HnmoSeasonInstance.Arena && !HnmoSeasonInstance.HasArenaDependencies(s6Enabled, s9Enabled, classicEnabled))
        {
            return (
                false,
                "arenaRequiresBoth",
                "Arena needs one other season on: Season 6.3, Season 9 or Classic.",
                "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic.");
        }

        if (normalized == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            return (
                false,
                "s9DataMissing",
                "The Season 9 data pack (Data/packs/s9) is missing from this build.",
                "Thiếu gói dữ liệu Season 9 (Data/packs/s9) trong bản cài đặt này.");
        }

        if (normalized == HnmoSeasonInstance.SeasonSix && !s6Enabled)
        {
            return (
                false,
                "seasonDisabled",
                "Season 6.3 is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Season 6.3 đang tắt trong cài đặt server. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (normalized == HnmoSeasonInstance.SeasonNine && !s9Enabled)
        {
            return (
                false,
                "seasonDisabled",
                "Season 9 is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Season 9 đang tắt trong cài đặt server. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (normalized == HnmoSeasonInstance.Arena && !this.IsArenaEnabled())
        {
            return (
                false,
                "seasonDisabled",
                "Arena is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Đấu trường (Arena) đang tắt trong cài đặt server. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (normalized == HnmoSeasonInstance.Classic && !this.IsClassicEnabled())
        {
            return (
                false,
                "seasonDisabled",
                "Classic 0.97d is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Classic 0.97d đang tắt trong cài đặt server. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (this.CheckStartBlockedErrorLocalizedInternal() is { } startBlocked)
        {
            return (false, startBlocked.Key, startBlocked.En, startBlocked.Vi);
        }

        return (true, string.Empty, string.Empty, string.Empty);
    }

    private string? PendingSaveRestore()
        => UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(this.SaveFullPath, "..")))
            ?? UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(contentRoot, "..")));

    internal bool HasServerBinary()
    {
        var serverDirectory = this.Full(options.ServerPath);
        var exe = Path.Combine(serverDirectory, OperatingSystem.IsWindows() ? options.ServerProgram + ".exe" : options.ServerProgram);
        var dll = Path.Combine(serverDirectory, options.ServerProgram + ".dll");
        return File.Exists(exe) || File.Exists(dll) || File.Exists(Path.Combine(serverDirectory, options.ServerProgram));
    }

    internal IReadOnlyList<string> GetStoppedPermittedRealms()
    {
        var liveSettings = this.EffectiveHostSettings();
        var bootPlan = this.CreateAdmissionService().EvaluateBoot(liveSettings);
        var stopped = new List<string>();
        if (bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix)
            && !this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix))
        {
            stopped.Add(HnmoSeasonInstance.SeasonSix);
        }

        foreach (var sec in this._secondary)
        {
            if (sec.Enabled()
                && bootPlan.PermittedSeasons.Contains(sec.Season)
                && sec.Process is not { HasExited: false })
            {
                stopped.Add(sec.Season);
            }
        }

        return stopped;
    }

    internal (bool Allowed, string MessageKey, string MessageEn, string MessageVi) CheckStopRealm(string season)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var normalized))
        {
            return (false, "unknownRealm", $"Unknown season '{season}'.", $"Không rõ season '{season}'.");
        }

        var s6Active = this.IsSeasonSixEnabled() || this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix);
        var s9Active = (this.IsSeasonNineEnabled() && options.SeasonNineDataAvailable)
            || (this._secondary.FirstOrDefault(s => s.Season == HnmoSeasonInstance.SeasonNine)?.Process is { HasExited: false });
        var arenaActive = this.IsArenaEnabled() || (this._secondary.FirstOrDefault(s => s.Season == HnmoSeasonInstance.Arena)?.Process is { HasExited: false });
        var classicActive = this.IsClassicEnabled() || (this._secondary.FirstOrDefault(s => s.Season == HnmoSeasonInstance.Classic)?.Process is { HasExited: false });
        var live = LoadLiveHostSettings(options);

        if (normalized is HnmoSeasonInstance.SeasonSix or HnmoSeasonInstance.SeasonNine or HnmoSeasonInstance.Classic)
        {
            var postStop = new HostSettings
            {
                SeasonSixEnabled = normalized == HnmoSeasonInstance.SeasonSix ? false : s6Active,
                SeasonNineEnabled = normalized == HnmoSeasonInstance.SeasonNine ? false : s9Active,
                ArenaEnabled = arenaActive,
                ClassicEnabled = normalized == HnmoSeasonInstance.Classic ? false : classicActive,
                ExtensionData = live?.ExtensionData,
            };
            if (HostSettingsValidator.ValidateRealmCombination(postStop).FirstOrDefault() is { } realmError)
            {
                return (false, realmError.Key, realmError.MessageEn, realmError.MessageVi);
            }
        }

        return (true, string.Empty, string.Empty, string.Empty);
    }

    private ControlOperationState CreateControlOperation(string action, string? season = null)
    {
        var opId = $"{action}-{(string.IsNullOrEmpty(season) ? "all" : season)}-{Guid.NewGuid():N}"[..24];
        var state = new ControlOperationState(opId, action, season);
        this._operations[opId] = state;
        this.PruneOldOperations();
        return state;
    }

    private void MarkLifecycleActive()
    {
        lock (this._shutdownSyncGate)
        {
            Interlocked.Increment(ref this._lifecycleEpoch);
            if (this._activeShutdownTask is { IsCompleted: true })
            {
                this._activeShutdownTask = null;
            }
        }
    }

    private void PruneOldOperations()
    {
        if (this._operations.Count <= 64)
        {
            return;
        }

        foreach (var stale in this._operations.Values
                     .Where(o => o.IsCompleted)
                     .OrderBy(o => o.UpdatedUtc)
                     .Take(this._operations.Count - 48)
                     .Select(o => o.OperationId))
        {
            this._operations.TryRemove(stale, out _);
        }
    }

    internal bool IsRestoreInProgress => Volatile.Read(ref this._restoreInProgressCount) > 0;

    internal static bool IsAnyRestoreInProgress => Volatile.Read(ref _globalRestoreInProgressCount) > 0 || DatabaseRestoreLock.CurrentCount == 0;

    internal string? ActiveRestoreRunId => Volatile.Read(ref this._activeRestoreRunId);

    internal IReadOnlyList<RestoreSnapshotInfo> PruneAndListPendingSnapshots() =>
        ControlOperations.PruneAndListPendingRestoreSnapshots(
            this.SaveFullPath,
            this.ActiveRestoreRunId,
            pruneTempStreams: !this.IsRestoreInProgress && DatabaseRestoreLock.CurrentCount > 0);

    private (string En, string Vi)? CheckPendingRestoreErrorLocalized()
    {
        if (this.PendingSaveRestore() is { } pendingRestore)
        {
            return (
                $"Restore the backup {pendingRestore} (from before the update) {RescueText.RestoreEn()} first: this version's game server never runs on the newer version's database.",
                $"Hãy khôi phục bản sao lưu {pendingRestore} (từ trước khi cập nhật) {RescueText.RestoreVi()} trước: server game của phiên bản này không chạy trên cơ sở dữ liệu của phiên bản mới hơn.");
        }

        var inProgressSnapshot = this.PruneAndListPendingSnapshots().FirstOrDefault(static s => s.CanRollback);
        if (inProgressSnapshot is not null)
        {
            return (
                $"The last restore ({inProgressSnapshot.Id}) stopped halfway, so the seasons can't start. Your data from before it is safe: {RescueText.UndoEn()}.",
                $"Lần khôi phục trước ({inProgressSnapshot.Id}) bị dừng giữa chừng nên chưa bật được season nào. Dữ liệu trước đó vẫn còn: {RescueText.UndoVi()}.");
        }

        return null;
    }

    private string? CheckPendingRestoreError() =>
        this.CheckPendingRestoreErrorLocalized() is { } localized
            ? $"{localized.En} / {localized.Vi}"
            : null;

    internal static HNMO.Startup.HostPreflightResult EvaluateStartPreflight(string? installOrSaveFolder) =>
        HNMO.Startup.HostPreflightChecker.Evaluate(new HNMO.Startup.HostPreflightInput(
            OccupiedTcpPorts: new HashSet<int>(),
            FreeDiskBytes: HNMO.Startup.HostPreflightChecker.MinRecommendedFreeDiskBytes,
            PostgresDataDirExists: true,
            PostgresDataDirWritable: true,
            InstallFolder: installOrSaveFolder));

    private (string Key, string En, string Vi)? CheckStartBlockedErrorLocalizedInternal(bool finishesLoginRenames = false)
    {
        var preflight = EvaluateStartPreflight(this.SaveFullPath);
        if (!preflight.CanStart && preflight.BlockersEn.Count > 0 && preflight.BlockersVi.Count > 0)
        {
            return ("networkPathBlocked", preflight.BlockersEn[0], preflight.BlockersVi[0]);
        }

        if (this.IsRestoreInProgress)
        {
            return (
                "restoreInProgress",
                "A backup restore is currently in progress; wait until restore completes before starting any season.",
                "Quá trình khôi phục sao lưu đang chạy; vui lòng đợi hoàn tất trước khi bật server.");
        }

        if (this.CheckPendingRestoreErrorLocalized() is { } pending)
        {
            return ("saveRestorePending", pending.En, pending.Vi);
        }

        // Every way to start a program asks here: the host, the API, the countdown, the start after a crash or of the computer.
        if (this._hostLock.IsLocked)
        {
            return (
                HostLockedMessageKey,
                "HNMO is locked (emergency lock), so no season starts. Press Start on this computer, or let an Administrator start a season, to unlock it.",
                "HNMO đang bị khóa khẩn cấp nên không season nào được bật. Bấm Bật trên máy chạy HNMO này, hoặc để Administrator bật một season, để mở khóa.");
        }

        // Only a start of HNMO finishes it, so a single season must not open before.
        if (!finishesLoginRenames && LoginRenameRequests.IsUnfinished(this.SaveFullPath))
        {
            return this.DescribeUnfinishedLoginRenames();
        }

        return null;
    }

    internal const string HostLockedMessageKey = "hostLocked";

    /// <summary>Gets a value indicating whether the emergency lock holds: nothing starts until <see cref="UnlockAsync"/>.</summary>
    internal bool IsHostLocked => this._hostLock.IsLocked;

    /// <summary>
    /// Sets the emergency lock at once, before anything stops, so nothing starts from now on. <see cref="StopAllForLockAsync"/>
    /// then stops the realms.
    /// </summary>
    internal void SetHostLock() => this._hostLock.Lock();

    /// <summary>
    /// Stops every realm for the emergency lock in one go: nothing else starts or stops a realm in between. The database
    /// and the Shared Host stay up.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait, not a stop that runs.</param>
    /// <returns>
    /// Whether the lock is saved, the realms that are confirmed down (one that was down before counts), and what went wrong per realm.
    /// </returns>
    internal async Task<(bool Saved, IReadOnlyList<string> Stopped, IReadOnlyList<(string Season, string Error)> Errors)> StopAllForLockAsync(CancellationToken cancellationToken = default)
    {
        // Not the Shared Host, which stays up.
        var stopsPrimary = !this.IsStandaloneSharedHostMode();
        if (stopsPrimary)
        {
            this.BeginPrimaryStopWait();
        }

        foreach (var secondary in this.AllTrackedSecondarySlots())
        {
            BeginSecondaryStopWait(secondary);
        }

        var acquired = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;

            // Again under the lifecycle lock: an unlock that was under way when the lock was set must not win over it.
            var saved = this._hostLock.Lock();
            var stopped = new List<string>();
            var errors = new List<(string Season, string Error)>();

            // Arena first: it needs the others.
            foreach (var season in HnmoSeasonInstance.AllSeasons.OrderByDescending(s => s.Key == HnmoSeasonInstance.Arena))
            {
                var wasRunning = this.IsRealmProgramRunning(season.Key);
                string? error = null;
                try
                {
                    var outcome = await this.StopRealmUnlockedAsync(season.Key, cancellationToken).ConfigureAwait(false);
                    error = outcome.Ok ? null : outcome.Error ?? "stop failed";
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Failed stopping realm {Season} for the emergency lock.", season.Key);
                    error = ex.Message;
                }

                if (!this.IsRealmProgramRunning(season.Key))
                {
                    stopped.Add(season.Key);
                    error = wasRunning ? error : null;
                }

                if (error is not null)
                {
                    errors.Add((season.Key, error));
                }
            }

            this.LastError = this.CheckStartBlockedError();
            return (saved, HnmoSeasonInstance.AllSeasons.Select(s => s.Key).Where(stopped.Contains).ToList(), errors);
        }
        finally
        {
            if (stopsPrimary)
            {
                this.EndPrimaryStopWait();
            }

            foreach (var secondary in this.AllTrackedSecondarySlots())
            {
                EndSecondaryStopWait(secondary);
            }

            if (acquired)
            {
                this._lifecycleLock.Release();
            }
        }
    }

    /// <summary>
    /// Takes the emergency lock away. Only for a start that a person asked for: the host on this computer or a paired
    /// Administrator.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The task.</returns>
    internal async Task UnlockAsync(CancellationToken cancellationToken = default)
    {
        if (!this._hostLock.IsLocked)
        {
            return;
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!this._hostLock.Unlock())
            {
                logger.LogWarning("HNMO is unlocked, but the lock file in the save folder couldn't be deleted: HNMO is locked again after its next start.");
            }

            this.LastError = null;
        }
        finally
        {
            this._lifecycleLock.Release();
        }

        HostRecentEvents.Record("Emergency lock removed.", options.SettingsFilePath);
    }

    /// <summary>Unlocks HNMO and starts it.</summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The outcome of the start.</returns>
    internal async Task<DetailedLifecycleOutcome> UnlockAndStartGameAsync(CancellationToken cancellationToken = default)
    {
        await this.UnlockAsync(cancellationToken).ConfigureAwait(false);
        return await this.StartGameCoreAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Unlocks HNMO and starts one realm; the others stay stopped until they are started.</summary>
    /// <param name="season">The realm.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The outcome of the start.</returns>
    internal async Task<DetailedLifecycleOutcome> UnlockAndStartRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        await this.UnlockAsync(cancellationToken).ConfigureAwait(false);
        return await this.StartRealmCoreAsync(season, cancellationToken).ConfigureAwait(false);
    }

    private bool IsRealmProgramRunning(string season) =>
        season == HnmoSeasonInstance.SeasonSix && !this.IsStandaloneSharedHostMode()
            ? this._server is { HasExited: false }
            : this.FindSecondary(season)?.Process is { HasExited: false };

    private string? CheckStartBlockedError() =>
        this.CheckStartBlockedErrorLocalizedInternal() is { } blocked
            ? $"{blocked.En} / {blocked.Vi}"
            : null;

    private string? CheckShutdownBlocksRestartError()
    {
        lock (this._shutdownSyncGate)
        {
            var epoch = Interlocked.Read(ref this._lifecycleEpoch);
            if (this._activeShutdownTask is { IsCompleted: false })
            {
                return "HNMO shutdown is in progress; cannot run restart-all. / Quá trình tắt HNMO đang chạy; không thể khởi động lại toàn bộ.";
            }

            if (this._lastShutdownEpoch == epoch)
            {
                return "Cannot run restart-all after HNMO shutdown completed in this lifecycle. / Không thể khởi động lại toàn bộ sau khi quá trình tắt HNMO đã hoàn tất.";
            }
        }

        return null;
    }

    private void BeginPrimaryStopWait()
    {
        lock (this._cancelGate)
        {
            this._primaryCancelWaiters++;
            try
            {
                this._primaryStartCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void EndPrimaryStopWait()
    {
        lock (this._cancelGate)
        {
            if (this._primaryCancelWaiters > 0)
            {
                this._primaryCancelWaiters--;
            }
        }
    }

    private static void BeginSecondaryStopWait(SecondaryProgram secondary)
    {
        lock (secondary.CancelGate)
        {
            secondary.CancelWaiters++;
            try
            {
                secondary.StopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private static void EndSecondaryStopWait(SecondaryProgram secondary)
    {
        lock (secondary.CancelGate)
        {
            if (secondary.CancelWaiters > 0)
            {
                secondary.CancelWaiters--;
            }
        }
    }

    private void BeginAllStopWait()
    {
        lock (this._cancelGate)
        {
            this._allCancelWaiters++;
            this._primaryCancelWaiters++;
            try
            {
                this._shutdownCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                this._primaryStartCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        foreach (var secondary in this.AllTrackedSecondarySlots())
        {
            BeginSecondaryStopWait(secondary);
        }
    }

    private void EndAllStopWait()
    {
        foreach (var secondary in this.AllTrackedSecondarySlots())
        {
            EndSecondaryStopWait(secondary);
        }

        lock (this._cancelGate)
        {
            if (this._primaryCancelWaiters > 0)
            {
                this._primaryCancelWaiters--;
            }

            if (this._allCancelWaiters > 0)
            {
                this._allCancelWaiters--;
            }
        }
    }

    private void CancelPrimaryStart()
    {
        lock (this._cancelGate)
        {
            try
            {
                this._primaryStartCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private static void CancelSecondaryStart(SecondaryProgram secondary)
    {
        lock (secondary.CancelGate)
        {
            try
            {
                secondary.StopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void CancelAllStarts()
    {
        lock (this._cancelGate)
        {
            try
            {
                this._shutdownCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        this.CancelPrimaryStart();
        foreach (var secondary in this.AllTrackedSecondarySlots())
        {
            CancelSecondaryStart(secondary);
        }
    }

    public async Task<bool> RestartRealmAsync(string season, CancellationToken cancellationToken = default) =>
        (await this.RestartRealmDetailedAsync(season, cancellationToken).ConfigureAwait(false)).Ok;

    internal async Task<(bool Ok, string? Error)> RestartRealmDetailedAsync(string season, CancellationToken cancellationToken = default)
    {
        var outcome = await this.RestartRealmCoreAsync(season, cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    internal Task<RealmOperationOutcome> RestartRealmOutcomeAsync(string season, CancellationToken cancellationToken = default) =>
        this.RunSlotTrackedOutcomeAsync(
            "restart",
            HnmoSeasonInstance.TryParse(season, out var normalized) ? normalized : season.Trim().ToLowerInvariant(),
            season,
            ct => this.RestartRealmCoreAsync(season, ct),
            cancellationToken);

    internal async Task<DetailedLifecycleOutcome> RestartRealmCoreAsync(string season, CancellationToken cancellationToken = default)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var normalized))
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "unknownRealm", $"Unknown season '{season}'.", $"Không rõ season '{season}'.");
        }

        if (this.IsRestoreInProgress && this.CheckStartBlockedLifecycleFailure() is { } restoreBlocked)
        {
            this.LastError = restoreBlocked.Error;
            logger.LogWarning("{Message}", restoreBlocked.Error);
            return restoreBlocked;
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var check = this.CheckStartRealm(normalized);
            if (!check.Allowed)
            {
                var status = check.MessageKey is "saveRestorePending" or "restoreInProgress" or HostLockedMessageKey
                    or SeasonSwitchEvaluator.SwitchedOffReasonKey or SeasonSwitchEvaluator.ArenaDependencyReasonKey
                    ? StatusCodes.Status409Conflict
                    : StatusCodes.Status400BadRequest;
                var error = status == StatusCodes.Status409Conflict
                    ? $"{check.MessageEn} / {check.MessageVi}"
                    : check.MessageEn;
                this.LastError = error;
                logger.LogWarning("Refused restart for realm {Season}: {Reason}", normalized, check.MessageEn);
                return DetailedLifecycleOutcome.Failure(status, check.MessageKey, check.MessageEn, check.MessageVi, error);
            }

            var settings = this.EffectiveHostSettings();
            var decision = this.EvaluateStartAdmission(settings, normalized, this.RunningRealmsSnapshot());
            if (!decision.Allowed)
            {
                logger.LogWarning("Season admission refused restarting {Season}: {Reason}", normalized, decision.ReasonEn);
                return this.BuildAdmissionFailureOutcome(decision, [normalized]);
            }

            if (string.Equals(normalized, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                && !this.AreArenaDependenciesRunningUnlocked())
            {
                const string MsgEn = "Arena cannot restart until one other season is running: Season 6.3, Season 9 or Classic.";
                const string MsgVi = "Đấu trường (Arena) chỉ có thể khởi động lại khi có thêm một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.";
                logger.LogWarning("Refused restart for Arena: {Reason}", MsgEn);
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "arenaRequiresRunningRealms", MsgEn, MsgVi);
            }

            if (!this.HasServerBinary())
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi server game trong thư mục server.");
            }

            if (string.Equals(normalized, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase) && !this.IsStandaloneSharedHostMode())
            {
                this._serverRestarting = true;
                try
                {
                    var hadPrimaryProcess = this._server is { HasExited: false };
                    logger.LogInformation("Restarting Season 6.3 (keeping any other running realms and database up)...");
                    this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "restarting");
                    var stopOutcome = await this.StopPrimaryUnlockedAsync(forRestart: true, cancellationToken).ConfigureAwait(false);
                    if (!stopOutcome.ProcessExited)
                    {
                        var err = stopOutcome.FailureReason ?? "Season 6.3 did not exit cleanly; keeping handle and database untouched.";
                        this._lastPrimaryError = err;
                        this.LastError = err;
                        return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "processStillRunning", err, "Tiến trình Season 6.3 chưa thoát; hủy khởi động lại để tránh trùng lặp server.");
                    }

                    if (!stopOutcome.GracefulSaveCommitted)
                    {
                        var err = stopOutcome.FailureReason ?? "Season 6.3 did not confirm player save and graceful exit before stopping.";
                        this._lastPrimaryError = err;
                        this.LastError = err;
                        if (!stopOutcome.AlreadyExited)
                        {
                            return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "gracefulStopFailed", err, "Season 6.3 chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
                        }

                        logger.LogWarning("Season 6.3 had already exited without confirming saved player progress (realmsSaved=false); proceeding with restart.");
                    }

                    var connectPort = ResolveConnectServerPort(LoadLiveHostSettings(options), options);
                    var adminPort = Uri.TryCreate(this.SeasonSixAdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                    if (hadPrimaryProcess && !await this.WaitForPortsClosedAfterStopAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                    {
                        var portErr = $"Connect or admin port for Season 6.3 ({connectPort}/{adminPort}) is still in use.";
                        this._lastPrimaryError = portErr;
                        this.LastError = portErr;
                        return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", portErr, $"Cổng kết nối hoặc quản trị của Season 6.3 ({connectPort}/{adminPort}) vẫn đang bận.");
                    }

                    await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                    var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true);
                    var startOutcome = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, programCount: poolCount).ConfigureAwait(false);
                    this._lastPrimaryError = startOutcome.Ok ? null : startOutcome.Error;
                    if (!startOutcome.Ok)
                    {
                        this.LastError = startOutcome.Error;
                    }
                    else if (stopOutcome.AlreadyExited)
                    {
                        return startOutcome with
                        {
                            MessageKey = "restartedWithoutSaveConfirmation",
                            MessageEn = "Season 6.3 restarted after exiting previously without confirming saved player progress.",
                            MessageVi = "Season 6.3 đã khởi động lại sau khi thoát trước đó mà chưa xác nhận lưu người chơi.",
                        };
                    }

                    return startOutcome;
                }
                finally
                {
                    this._serverRestarting = false;
                }
            }

            var secondary = this.FindSecondary(normalized);
            if (secondary is null || !secondary.Enabled())
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "seasonDisabled", $"Season '{normalized}' is disabled or not registered.", $"Season '{normalized}' đang tắt hoặc chưa được đăng ký.");
            }

            secondary.Restarting = true;
            try
            {
                var hadSecondaryProcess = secondary.Process is { HasExited: false };
                logger.LogInformation("Restarting {Name} (keeping Season 6.3, other realms, and database up)...", secondary.Name);
                var stopOutcome = await this.StopSecondaryUnlockedAsync(secondary, forRestart: true, cancellationToken).ConfigureAwait(false);
                if (!stopOutcome.ProcessExited)
                {
                    var err = stopOutcome.FailureReason ?? $"{secondary.Name} did not exit cleanly; keeping handle and database untouched.";
                    secondary.LastError = err;
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "processStillRunning", err, $"Tiến trình {secondary.Name} chưa thoát; hủy khởi động lại.");
                }

                if (!stopOutcome.GracefulSaveCommitted)
                {
                    var err = stopOutcome.FailureReason ?? $"{secondary.Name} did not confirm player save and graceful exit before stopping.";
                    secondary.LastError = err;
                    if (!stopOutcome.AlreadyExited)
                    {
                        return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "gracefulStopFailed", err, $"{secondary.Name} chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
                    }

                    logger.LogWarning("{Name} had already exited without confirming saved player progress (realmsSaved=false); proceeding with restart.", secondary.Name);
                }

                var connectPort = ResolveRestartWaitConnectPort(this.IsStandaloneSharedHostMode(), secondary.ConnectPort());
                var adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var sUri) ? sUri.Port : 0;
                if (hadSecondaryProcess && !await this.WaitForPortsClosedAfterStopAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                {
                    var portErr = $"Connect or admin port for {secondary.Name} ({connectPort}/{adminPort}) is still in use.";
                    secondary.LastError = portErr;
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", portErr, $"Cổng kết nối hoặc quản trị của {secondary.Name} ({connectPort}/{adminPort}) vẫn đang bận.");
                }

                secondary.ZeroExitCount = 0;
                var secPoolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [secondary]);
                var secStartOutcome = await this.StartSecondaryDetailedUnlockedAsync(secondary, cancellationToken, secPoolCount).ConfigureAwait(false);
                if (stopOutcome.AlreadyExited && secStartOutcome.Ok)
                {
                    return secStartOutcome with
                    {
                        MessageKey = "restartedWithoutSaveConfirmation",
                        MessageEn = $"{secondary.Name} restarted after exiting previously without confirming saved player progress.",
                        MessageVi = $"{secondary.Name} đã khởi động lại sau khi thoát trước đó mà chưa xác nhận lưu người chơi.",
                    };
                }

                return secStartOutcome;
            }
            finally
            {
                secondary.Restarting = false;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed restarting realm {Season}.", season);
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "startupFailed", ex.Message, $"Không thể khởi động lại {normalized}: {ex.Message}");
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task<bool> StartRealmAsync(string season, CancellationToken cancellationToken = default) =>
        (await this.StartRealmDetailedAsync(season, cancellationToken).ConfigureAwait(false)).Ok;

    internal async Task<(bool Ok, string? Error)> StartRealmDetailedAsync(string season, CancellationToken cancellationToken = default)
    {
        var outcome = await this.StartRealmCoreAsync(season, cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    internal Task<RealmOperationOutcome> StartRealmOutcomeAsync(string season, CancellationToken cancellationToken = default) =>
        this.RunSlotTrackedOutcomeAsync(
            "start",
            HnmoSeasonInstance.TryParse(season, out var normalized) ? normalized : season.Trim().ToLowerInvariant(),
            season,
            ct => this.StartRealmCoreAsync(season, ct),
            cancellationToken);

    internal async Task<DetailedLifecycleOutcome> StartRealmCoreAsync(string season, CancellationToken cancellationToken = default)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var normalized))
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "unknownRealm", $"Unknown season '{season}'.", $"Không rõ season '{season}'.");
        }

        if (this.IsRestoreInProgress && this.CheckStartBlockedLifecycleFailure() is { } restoreBlocked)
        {
            this.LastError = restoreBlocked.Error;
            logger.LogWarning("{Message}", restoreBlocked.Error);
            return restoreBlocked;
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var check = this.CheckStartRealm(normalized);
            if (!check.Allowed)
            {
                var status = check.MessageKey is "saveRestorePending" or "restoreInProgress" or HostLockedMessageKey
                    or SeasonSwitchEvaluator.SwitchedOffReasonKey or SeasonSwitchEvaluator.ArenaDependencyReasonKey
                    ? StatusCodes.Status409Conflict
                    : StatusCodes.Status400BadRequest;
                var error = status == StatusCodes.Status409Conflict
                    ? $"{check.MessageEn} / {check.MessageVi}"
                    : check.MessageEn;
                this.LastError = error;
                logger.LogWarning("Refused start for realm {Season}: {Reason}", normalized, check.MessageEn);
                return DetailedLifecycleOutcome.Failure(status, check.MessageKey, check.MessageEn, check.MessageVi, error);
            }

            var settings = this.EffectiveHostSettings();
            var running = this.RunningRealmsSnapshot();
            var decision = this.EvaluateStartAdmission(settings, normalized, running);
            if (!decision.Allowed)
            {
                logger.LogWarning("Season admission refused starting {Season}: {Reason}", normalized, decision.ReasonEn);
                return this.BuildAdmissionFailureOutcome(decision, [normalized]);
            }

            if (string.Equals(normalized, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                && !this.AreArenaDependenciesRunningUnlocked())
            {
                const string MsgEn = "Arena cannot start until one other season is running: Season 6.3, Season 9 or Classic.";
                const string MsgVi = "Đấu trường (Arena) chỉ có thể bật khi có thêm một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.";
                logger.LogWarning("Refused start for Arena: {Reason}", MsgEn);
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "arenaRequiresRunningRealms", MsgEn, MsgVi);
            }

            if (!this.HasServerBinary())
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi server game trong thư mục server.");
            }

            if (string.Equals(normalized, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase) && !this.IsStandaloneSharedHostMode())
            {
                if (this._server is { HasExited: false })
                {
                    return DetailedLifecycleOutcome.Success();
                }

                await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true);
                var (_, restartedS6Siblings, s6PoolStopFailure) = await this.RestartMismatchedPoolProfileRealmsDetailedLockedAsync([normalized], cancellationToken).ConfigureAwait(false);
                try
                {
                    if (s6PoolStopFailure is { } psf)
                    {
                        var fallbackPoolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, restartedS6Siblings);
                        await this.RestartSiblingsInDependencyOrderLockedAsync(restartedS6Siblings, fallbackPoolCount, cancellationToken).ConfigureAwait(false);
                        this._lastPrimaryError = psf.Error;
                        this.LastError = psf.Error;
                        logger.LogWarning("Pool-profile resize stop failed before starting Season 6.3: {Reason}", psf.MessageEn ?? psf.Error);
                        return psf;
                    }

                    var outcome = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, programCount: poolCount).ConfigureAwait(false);
                    this._lastPrimaryError = outcome.Ok ? null : outcome.Error;
                    if (!outcome.Ok)
                    {
                        this.LastError = outcome.Error;
                    }

                    await this.RestartSiblingsInDependencyOrderLockedAsync(restartedS6Siblings, poolCount, cancellationToken).ConfigureAwait(false);

                    return outcome;
                }
                finally
                {
                    foreach (var sibling in restartedS6Siblings)
                    {
                        sibling.Restarting = false;
                    }
                }
            }

            var secondary = this.FindSecondary(normalized);
            if (secondary is null || !secondary.Enabled())
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "seasonDisabled", $"Season '{normalized}' is disabled or not registered.", $"Season '{normalized}' đang tắt hoặc chưa được đăng ký.");
            }

            if (secondary.Process is { HasExited: false })
            {
                return DetailedLifecycleOutcome.Success();
            }

            if (this.IsStandaloneSharedHostMode() && this._server is not { HasExited: false })
            {
                await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                var sharedHostPoolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true, [secondary]);
                var sharedHostOutcome = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, programCount: sharedHostPoolCount).ConfigureAwait(false);
                if (!sharedHostOutcome.Ok)
                {
                    return sharedHostOutcome;
                }
            }

            secondary.ZeroExitCount = 0;
            var secPoolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [secondary]);
            var (restartPrimarySibling, restartedSiblings, secPoolStopFailure) = await this.RestartMismatchedPoolProfileRealmsDetailedLockedAsync([normalized], cancellationToken).ConfigureAwait(false);
            try
            {
                async Task RestartCapturedSiblingsAsync(int targetPoolCount)
                {
                    if (restartPrimarySibling)
                    {
                        var s6Settings = this.EffectiveHostSettings();
                        if (!s6Settings.SeasonSixEnabled)
                        {
                            logger.LogInformation("Skipping Season 6.3 pool-profile sibling restart because Season 6.3 is now disabled.");
                        }
                        else
                        {
                            var s6Admission = this.EvaluateStartAdmission(s6Settings, HnmoSeasonInstance.SeasonSix, this.RunningRealmsSnapshot());
                            if (!s6Admission.Allowed)
                            {
                                _ = this.BuildAdmissionFailureOutcome(s6Admission, [HnmoSeasonInstance.SeasonSix]);
                                logger.LogWarning("Season admission refused restarting sibling Season 6.3: {Reason}", s6Admission.ReasonEn);
                            }
                            else
                            {
                                await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                                _ = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, programCount: targetPoolCount).ConfigureAwait(false);
                            }
                        }
                    }

                    await this.RestartSiblingsInDependencyOrderLockedAsync(restartedSiblings, targetPoolCount, cancellationToken).ConfigureAwait(false);
                }

                if (secPoolStopFailure is { } psf)
                {
                    var fallbackPoolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: restartPrimarySibling, restartedSiblings);
                    await RestartCapturedSiblingsAsync(fallbackPoolCount).ConfigureAwait(false);
                    this.LastError = psf.Error;
                    logger.LogWarning("Pool-profile resize stop failed before starting {Season}: {Reason}", normalized, psf.MessageEn ?? psf.Error);
                    return psf;
                }

                await RestartCapturedSiblingsAsync(secPoolCount).ConfigureAwait(false);

                if (string.Equals(normalized, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                    && !this.AreArenaDependenciesRunningUnlocked())
                {
                    const string MsgEn = "Arena cannot start until one other season is running: Season 6.3, Season 9 or Classic.";
                    const string MsgVi = "Đấu trường (Arena) chỉ có thể bật khi có thêm một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.";
                    secondary.DownReason = "arena-requires-running-realms";
                    secondary.LastError = MsgEn;
                    logger.LogWarning("Refused start for Arena after pool-profile sibling restart: {Reason}", MsgEn);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "arenaRequiresRunningRealms", MsgEn, MsgVi);
                }

                return await this.StartSecondaryDetailedUnlockedAsync(secondary, cancellationToken, secPoolCount).ConfigureAwait(false);
            }
            finally
            {
                if (restartPrimarySibling)
                {
                    this._serverRestarting = false;
                }

                foreach (var sibling in restartedSiblings)
                {
                    sibling.Restarting = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed starting realm {Season}.", season);
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "startupFailed", ex.Message, $"Không thể khởi động {normalized}: {ex.Message}");
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task<bool> StopRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        var (ok, _) = await this.StopRealmDetailedAsync(season, cancellationToken).ConfigureAwait(false);
        return ok;
    }

    internal async Task<(bool Ok, string? Error)> StopRealmDetailedAsync(string season, CancellationToken cancellationToken = default)
    {
        var outcome = await this.StopRealmCoreAsync(season, enforceStopRules: false, cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    internal async Task<RealmOperationOutcome> StopRealmOutcomeAsync(string season, CancellationToken cancellationToken = default)
    {
        var opId = this.NextOperationId();
        var outcome = await this.StopRealmCoreAsync(season, enforceStopRules: true, cancellationToken).ConfigureAwait(false);
        var norm = HnmoSeasonInstance.TryParse(season, out var parsed) ? parsed : season.Trim().ToLowerInvariant();
        var state = new ControlOperationState(opId, "stop", norm);
        state.Complete(outcome.Ok, outcome.Error, outcome.HttpStatusCode, outcome.MessageKey, outcome.MessageEn, outcome.MessageVi);
        this._operations[opId] = state;
        return ToRealmOperationOutcome(state.ToResult());
    }

    internal static int ResolveRestartWaitConnectPort(bool standaloneSharedHost, int secondaryConnectPort)
        => standaloneSharedHost ? 0 : secondaryConnectPort;

    internal static bool ShouldUsePrimaryStopWait(bool isS6, bool standaloneSharedHost)
        => isS6 && !standaloneSharedHost;

    internal static bool ShouldCascadeStopArenaOnSecondaryExit(bool standaloneSharedHost, string season)
        => (standaloneSharedHost && string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
           || string.Equals(season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
           || string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase);

    internal static string PrimaryDisplayName(bool standaloneSharedHost)
        => standaloneSharedHost ? "Shared Host" : "Season 6.3";

    internal async Task<DetailedLifecycleOutcome> StopRealmCoreAsync(string season, bool enforceStopRules, CancellationToken cancellationToken = default)
    {
        var isS6 = string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase);
        var standalone = this.IsStandaloneSharedHostMode();
        var targetSecondary = isS6
            ? (standalone ? this._standaloneSeasonSix : null)
            : this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        if (ShouldUsePrimaryStopWait(isS6, standalone))
        {
            this.BeginPrimaryStopWait();
        }
        else if (targetSecondary is not null)
        {
            BeginSecondaryStopWait(targetSecondary);
        }

        var acquired = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;

            if (enforceStopRules)
            {
                var check = this.CheckStopRealm(season);
                if (!check.Allowed)
                {
                    logger.LogWarning("Refused stop for realm {Season}: {Reason}", season, check.MessageEn);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, check.MessageKey, check.MessageEn, check.MessageVi);
                }
            }

            return await this.StopRealmUnlockedAsync(season, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed stopping realm {Season}.", season);
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "stopFailed", ex.Message, ex.Message);
        }
        finally
        {
            if (ShouldUsePrimaryStopWait(isS6, standalone))
            {
                this.EndPrimaryStopWait();
            }
            else if (targetSecondary is not null)
            {
                EndSecondaryStopWait(targetSecondary);
            }

            if (acquired)
            {
                this._lifecycleLock.Release();
            }
        }
    }

    /// <summary>Stops one realm. The caller holds the lifecycle lock and has announced the stop to a running start.</summary>
    /// <param name="season">The realm.</param>
    /// <param name="cancellationToken">Cancels the stop.</param>
    /// <returns>The outcome.</returns>
    private async Task<DetailedLifecycleOutcome> StopRealmUnlockedAsync(string season, CancellationToken cancellationToken)
    {
        var isS6 = string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase);
        var standalone = this.IsStandaloneSharedHostMode();
        var targetSecondary = isS6
            ? (standalone ? this._standaloneSeasonSix : null)
            : this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        if (isS6
            || string.Equals(season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
            || string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase))
        {
            var remainingS6 = !isS6 && this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix);
            var remainingS9 = !string.Equals(season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
                && this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonNine);
            var remainingClassic = !string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase)
                && this.IsRealmRunningUnlocked(HnmoSeasonInstance.Classic);
            if (!HnmoSeasonInstance.HasArenaDependencies(remainingS6, remainingS9, remainingClassic))
            {
                await this.CascadeStopArenaIfRunningUnlockedAsync(forRestart: false, cancellationToken).ConfigureAwait(false);
            }
        }

        if (isS6 && !standalone)
        {
            var outcome = await this.StopPrimaryUnlockedAsync(forRestart: false, cancellationToken).ConfigureAwait(false);
            if (!outcome.ProcessExited)
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "processStillRunning", outcome.FailureReason ?? "Season 6.3 process did not exit.", "Tiến trình Season 6.3 chưa thoát.");
            }

            if (!outcome.GracefulSaveCommitted)
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "gracefulStopFailed", outcome.FailureReason ?? "Season 6.3 did not exit cleanly; keeping process handle and database running.", "Season 6.3 chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
            }

            return DetailedLifecycleOutcome.Success();
        }

        if (targetSecondary is null)
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "unknownRealm", $"Unknown season '{season}'.", $"Không rõ season '{season}'.");
        }

        var secOutcome = await this.StopSecondaryUnlockedAsync(targetSecondary, forRestart: false, cancellationToken).ConfigureAwait(false);
        if (!secOutcome.ProcessExited)
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "processStillRunning", secOutcome.FailureReason ?? $"{targetSecondary.Name} process did not exit.", $"Tiến trình {targetSecondary.Name} chưa thoát.");
        }

        if (!secOutcome.GracefulSaveCommitted)
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "gracefulStopFailed", secOutcome.FailureReason ?? $"{targetSecondary.Name} did not exit cleanly; keeping process handle and database running.", $"{targetSecondary.Name} chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
        }

        targetSecondary.ExplicitlyStopped = true;
        return DetailedLifecycleOutcome.Success();
    }

    public async Task<(int Started, int Stopped)> SyncSecondaryProgramsAsync(CancellationToken cancellationToken = default)
    {
        var outcome = await this.SyncSecondaryProgramsDetailedAsync(cancellationToken).ConfigureAwait(false);
        return (outcome.Started, outcome.Stopped);
    }

    internal async Task<RealmActionOutcome> SyncSecondaryProgramsDetailedAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref this._seasonSyncs);
        try
        {
            return await this.SyncSecondaryProgramsCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref this._seasonSyncs);
        }
    }

    private async Task<RealmActionOutcome> SyncSecondaryProgramsCoreAsync(CancellationToken cancellationToken)
    {
        if (this.IsRestoreInProgress && this.CheckStartBlockedLifecycleFailure() is { } restoreBlocked)
        {
            this.LastError = restoreBlocked.Error;
            logger.LogWarning("Skipping secondary realm sync because a backup restore is in progress.");
            return new RealmActionOutcome(false, restoreBlocked.HttpStatusCode, restoreBlocked.MessageKey ?? "restoreInProgress", restoreBlocked.MessageEn ?? restoreBlocked.Error!, restoreBlocked.MessageVi ?? restoreBlocked.Error!);
        }

        var started = 0;
        var stopped = 0;
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var prevS6Enabled = options.SeasonSixEnabled;
            var prevS9Enabled = options.SeasonNineEnabled;
            var prevArenaEnabled = options.ArenaEnabled;
            var prevClassicEnabled = options.ClassicEnabled;
            var prevWasS6Enabled = this._wasSeasonSixEnabled;
            var settings = this.EffectiveHostSettings();
            var standalone = this.IsStandaloneSharedHostMode();

            // 1. Structural combination check before mutating options, state, or stopping any realm (covers direct callers too).
            var realmErrors = HostSettingsValidator.ValidateRealmCombination(settings);
            if ((realmErrors.FirstOrDefault(e => e.Key == "arenaRequiresBoth") ?? realmErrors.FirstOrDefault()) is { } realmError)
            {
                var err = $"{realmError.MessageEn} / {realmError.MessageVi}";
                this.LastError = err;
                logger.LogWarning("Refused syncing realms: {Reason}", realmError.MessageEn);
                this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                return new RealmActionOutcome(
                    false,
                    StatusCodes.Status400BadRequest,
                    realmError.Key,
                    realmError.MessageEn,
                    realmError.MessageVi,
                    Started: 0,
                    Stopped: 0);
            }

            // 2. Lifecycle block check (restoreInProgress / saveRestorePending) before mutating or stopping any realm.
            if (this.CheckStartBlockedLifecycleFailure() is { } blockedFailure)
            {
                this.LastError = blockedFailure.Error;
                logger.LogWarning("{Message}", blockedFailure.Error);
                this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                return new RealmActionOutcome(
                    false,
                    blockedFailure.HttpStatusCode,
                    blockedFailure.MessageKey ?? "saveRestorePending",
                    blockedFailure.MessageEn ?? blockedFailure.Error!,
                    blockedFailure.MessageVi ?? blockedFailure.Error!,
                    Started: 0,
                    Stopped: 0);
            }

            // 3. Unconditional admission check against enabled playable seasons + realms that will remain running
            // (disabled realms are stopped before any new realm starts).
            var remainingRunning = this.RunningRealmsSnapshot();
            remainingRunning.RemoveWhere(realm => !HnmoSeasonInstance.IsEnabled(settings, realm));
            var decision = this.EvaluateStartAdmission(settings, targetSeason: null, remainingRunning);
            if (!decision.Allowed)
            {
                var blockedSeasons = HnmoSeasonInstance.EnabledPlayableSeasons(settings)
                    .Where(season => !this.IsRealmRunningUnlocked(season))
                    .ToList();
                var admissionFailure = this.BuildAdmissionFailureOutcome(decision, blockedSeasons);
                logger.LogWarning("Season admission refused syncing realms: {Reason}", decision.ReasonEn);
                this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                return new RealmActionOutcome(
                    false,
                    admissionFailure.HttpStatusCode,
                    admissionFailure.MessageKey ?? decision.ReasonKey,
                    admissionFailure.MessageEn ?? decision.ReasonEn,
                    admissionFailure.MessageVi ?? decision.ReasonVi,
                    Started: 0,
                    Stopped: 0);
            }

            var s6Enabled = settings.SeasonSixEnabled;
            var s9Enabled = settings.SeasonNineEnabled;
            var effectiveS9Enabled = s9Enabled && options.SeasonNineDataAvailable;
            var classicEnabled = settings.ClassicEnabled;
            var arenaEnabled = settings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(s6Enabled, effectiveS9Enabled, classicEnabled);

            var flagsChanged = prevS6Enabled != s6Enabled
                || prevS9Enabled != s9Enabled
                || prevArenaEnabled != arenaEnabled
                || prevClassicEnabled != classicEnabled;

            bool IsDesiredEnabled(SecondaryProgram sec) =>
                string.Equals(sec.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                    ? arenaEnabled
                    : HnmoSeasonInstance.IsEnabled(settings, sec.Season);

            // With a Shared Host, Season 6.3 is a realm slot like the others; _server is the Shared Host, which no season's
            // switch or admission stops.
            // 4. Check binary and port availability upfront before mutating flags or stopping any running realm.
            var willStopS6 = !standalone && !s6Enabled && this._server is { HasExited: false };
            var willStopSecondaries = this.AllRealmSlots().Any(sec => !IsDesiredEnabled(sec) && sec.Process is { HasExited: false });
            var hostActiveBeforeSync = this._databaseStarted
                || willStopS6
                || willStopSecondaries
                || this._server is { HasExited: false }
                || this.AllTrackedSecondarySlots().Any(s => s.Process is { HasExited: false });
            var wantStartS6 = !standalone
                && s6Enabled
                && (!this._wasSeasonSixEnabled || hostActiveBeforeSync)
                && this._server is not { HasExited: false };
            var wantStartSecondaries = this.AllRealmSlots()
                .Where(sec => IsDesiredEnabled(sec)
                    && sec.Process is not { HasExited: false }
                    && !(string.Equals(sec.Season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase) && !options.SeasonNineDataAvailable))
                .ToList();

            var hasBinary = this.HasServerBinary();
            if ((wantStartS6 || wantStartSecondaries.Count > 0) && !hasBinary && hostActiveBeforeSync)
            {
                const string MissingEn = "The game server executable is missing in the server folder.";
                const string MissingVi = "Thiếu tệp thực thi server game trong thư mục server.";
                this.LastError = $"{MissingEn} / {MissingVi}";
                logger.LogWarning("Refused syncing realms before stopping running realms: {Reason}", MissingEn);
                this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                return new RealmActionOutcome(
                    false,
                    StatusCodes.Status400BadRequest,
                    "serverProgramMissing",
                    MissingEn,
                    MissingVi,
                    Started: 0,
                    Stopped: 0);
            }

            // Refuse switching to a Hub-disabled season upfront before stopping any currently running realm.
            if (wantStartS6 && !prevS6Enabled)
            {
                var s6SwitchBlock = this.CheckSeasonSwitchStartBlocked(HnmoSeasonInstance.SeasonSix);
                if (s6SwitchBlock.Blocked)
                {
                    this.LastError = $"{s6SwitchBlock.MessageEn} / {s6SwitchBlock.MessageVi}";
                    logger.LogWarning("Refused syncing realms before stopping running realms: {Reason}", s6SwitchBlock.MessageEn);
                    this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                    return new RealmActionOutcome(
                        false,
                        StatusCodes.Status409Conflict,
                        s6SwitchBlock.ReasonKey!,
                        s6SwitchBlock.MessageEn!,
                        s6SwitchBlock.MessageVi!,
                        Started: 0,
                        Stopped: 0);
                }
            }

            foreach (var sec in wantStartSecondaries)
            {
                var wasSecEnabled = string.Equals(sec.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                    ? (prevArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(prevS6Enabled, prevS9Enabled, prevClassicEnabled))
                    : string.Equals(sec.Season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
                        ? prevS9Enabled
                        : string.Equals(sec.Season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)
                            ? prevS6Enabled
                            : prevClassicEnabled;
                if (!wasSecEnabled)
                {
                    var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(sec.Season);
                    if (secSwitchBlock.Blocked)
                    {
                        this.LastError = $"{secSwitchBlock.MessageEn} / {secSwitchBlock.MessageVi}";
                        logger.LogWarning("Refused syncing realms before stopping running realms: {Reason}", secSwitchBlock.MessageEn);
                        this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                        return new RealmActionOutcome(
                            false,
                            StatusCodes.Status409Conflict,
                            secSwitchBlock.ReasonKey!,
                            secSwitchBlock.MessageEn!,
                            secSwitchBlock.MessageVi!,
                            Started: 0,
                            Stopped: 0);
                    }
                }
            }

            var prevEffectiveArenaEnabled = prevArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(prevS6Enabled, prevS9Enabled, prevClassicEnabled);
            bool WasEnabledBeforeSync(string season) => season switch
            {
                HnmoSeasonInstance.SeasonSix => prevS6Enabled,
                HnmoSeasonInstance.SeasonNine => prevS9Enabled,
                HnmoSeasonInstance.Arena => prevEffectiveArenaEnabled,
                HnmoSeasonInstance.Classic => prevClassicEnabled,
                _ => false,
            };

            bool IsSeasonTouched(string season) => season switch
            {
                HnmoSeasonInstance.SeasonSix => prevS6Enabled != s6Enabled,
                HnmoSeasonInstance.SeasonNine => prevS9Enabled != s9Enabled,
                HnmoSeasonInstance.Arena => prevEffectiveArenaEnabled != arenaEnabled,
                HnmoSeasonInstance.Classic => prevClassicEnabled != classicEnabled,
                _ => false,
            };

            bool HasOtherTouchedSeason(string season) =>
                (!string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase) && IsSeasonTouched(HnmoSeasonInstance.SeasonSix))
                || (!string.Equals(season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase) && IsSeasonTouched(HnmoSeasonInstance.SeasonNine))
                || (!string.Equals(season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase) && IsSeasonTouched(HnmoSeasonInstance.Arena))
                || (!string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase) && IsSeasonTouched(HnmoSeasonInstance.Classic));

            // A season whose switch didn't change may stay down without undoing the rest: when another switch changed, or, in a
            // sync without a change, when other seasons were stopped or started.
            bool MayStayDown(string season) => !IsSeasonTouched(season) && (HasOtherTouchedSeason(season) || stopped > 0 || started > 0);

            if (hasBinary)
            {
                if (wantStartS6)
                {
                    var s6ConnectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                    var s6AdminPort = Uri.TryCreate(this.SeasonSixAdminUrl(), UriKind.Absolute, out var s6AdminUri) ? s6AdminUri.Port : 0;
                    await InstallerAdminPort.ReleaseAsync(s6AdminPort).ConfigureAwait(false);
                    if (await IsAnyPortOpenAsync(s6ConnectPort, s6AdminPort, cancellationToken).ConfigureAwait(false))
                    {
                        var portEn = $"Another program uses Season 6.3 port ({s6ConnectPort}/{s6AdminPort}).";
                        var portVi = $"Một chương trình khác đang dùng cổng Season 6.3 ({s6ConnectPort}/{s6AdminPort}).";
                        if (!IsSeasonTouched(HnmoSeasonInstance.SeasonSix) && HasOtherTouchedSeason(HnmoSeasonInstance.SeasonSix))
                        {
                            this._lastPrimaryError = $"{portEn} / {portVi}";
                            this.LastError = this._lastPrimaryError;
                            logger.LogWarning("Skipping already-enabled Season 6.3 upfront port check during sync so other changes can proceed: {Reason}", portEn);
                        }
                        else
                        {
                            this.LastError = $"{portEn} / {portVi}";
                            logger.LogWarning("Refused syncing realms before stopping running realms: {Reason}", portEn);
                            this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                            return new RealmActionOutcome(
                                false,
                                StatusCodes.Status409Conflict,
                                "portInUse",
                                portEn,
                                portVi,
                                Started: 0,
                                Stopped: 0);
                        }
                    }
                }

                foreach (var sec in wantStartSecondaries)
                {
                    var secPort = standalone ? 0 : sec.ConnectPort();
                    var secAdminPort = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var secAdminUri) ? secAdminUri.Port : 0;
                    if (await IsAnyPortOpenAsync(secPort, secAdminPort, cancellationToken).ConfigureAwait(false))
                    {
                        var portEn = $"Another program uses {sec.Name} port ({(standalone ? string.Empty : $"{secPort}/")}{secAdminPort}).";
                        var portVi = $"Một chương trình khác đang dùng cổng {sec.Name} ({(standalone ? string.Empty : $"{secPort}/")}{secAdminPort}).";
                        if (!IsSeasonTouched(sec.Season) && HasOtherTouchedSeason(sec.Season))
                        {
                            sec.LastError = $"{portEn} / {portVi}";
                            logger.LogWarning("Skipping already-enabled {Name} upfront port check during sync so other changes can proceed: {Reason}", sec.Name, portEn);
                            continue;
                        }

                        this.LastError = $"{portEn} / {portVi}";
                        logger.LogWarning("Refused syncing realms before stopping running realms: {Reason}", portEn);
                        this.RevertSeasonFlagsAndPersistLocked(prevS6Enabled, prevS9Enabled, prevArenaEnabled, prevClassicEnabled, prevWasS6Enabled, settings);
                        return new RealmActionOutcome(
                            false,
                            StatusCodes.Status409Conflict,
                            "portInUse",
                            portEn,
                            portVi,
                            Started: 0,
                            Stopped: 0);
                    }
                }
            }
            options.SeasonSixEnabled = s6Enabled;
            options.SeasonNineEnabled = s9Enabled;
            options.ArenaEnabled = arenaEnabled;
            options.ClassicEnabled = classicEnabled;

            var stoppedPrimary = false;
            var stoppedSecondaries = new List<SecondaryProgram>();
            var startedPrimary = false;
            var startedSecondaries = new List<SecondaryProgram>();

            async Task<RealmActionOutcome> RollbackSyncFailureAsync(RealmActionOutcome failure)
            {
                options.SeasonSixEnabled = prevS6Enabled;
                options.SeasonNineEnabled = prevS9Enabled;
                options.ArenaEnabled = prevArenaEnabled;
                options.ClassicEnabled = prevClassicEnabled;
                this._wasSeasonSixEnabled = prevWasS6Enabled;

                if (flagsChanged && !string.IsNullOrWhiteSpace(options.SettingsFilePath) && File.Exists(options.SettingsFilePath))
                {
                    var canPersistRevert = (prevS6Enabled || prevS9Enabled || prevClassicEnabled)
                        && (!prevArenaEnabled || HnmoSeasonInstance.HasArenaDependencies(prevS6Enabled, prevS9Enabled, prevClassicEnabled));
                    if (canPersistRevert)
                    {
                        try
                        {
                            var reverted = HostSettingsStore.LoadToSave(options.SettingsFilePath);
                            if (reverted.SeasonSixEnabled != settings.SeasonSixEnabled
                                || reverted.SeasonNineEnabled != settings.SeasonNineEnabled
                                || reverted.ArenaEnabled != settings.ArenaEnabled
                                || reverted.ClassicEnabled != settings.ClassicEnabled)
                            {
                                logger.LogInformation("Skipping persisting reverted season flags after failed sync because a newer settings save was observed on disk.");
                            }
                            else
                            {
                                reverted.SeasonSixEnabled = prevS6Enabled;
                                reverted.SeasonNineEnabled = prevS9Enabled;
                                reverted.ClassicEnabled = prevClassicEnabled;
                                reverted.ArenaEnabled = prevArenaEnabled;
                                if (HostSettingsValidator.ValidateRealmCombination(reverted).Count == 0)
                                {
                                    HostSettingsStore.Save(options.SettingsFilePath, reverted);
                                }
                                else
                                {
                                    logger.LogWarning("Skipping persisting reverted season flags after failed sync because the previous combination failed validation.");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.LogWarning(ex, "Rollback failed persisting reverted season flags to '{SettingsFile}'; continuing process rollback.", options.SettingsFilePath);
                        }
                    }
                    else
                    {
                        logger.LogWarning("Skipping persisting reverted season flags after failed sync because the previous combination is invalid (all-off or missing Arena dependencies).");
                    }
                }

                // Stop newly started realms that were not enabled before sync (Arena first).
                foreach (var startedSec in startedSecondaries
                    .Where(s => !WasEnabledBeforeSync(s.Season) && s.Process is { HasExited: false })
                    .OrderByDescending(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
                    .ToList())
                {
                    var undoStop = await this.StopSecondaryUnlockedAsync(startedSec, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    if (undoStop.ProcessExited)
                    {
                        started = Math.Max(0, started - 1);
                    }
                    else
                    {
                        logger.LogWarning("Rollback failed stopping newly started {Name}: {Reason}", startedSec.Name, undoStop.FailureReason);
                    }
                }

                if (startedPrimary && !standalone && !prevS6Enabled && this._server is { HasExited: false })
                {
                    var undoPrimary = await this.StopPrimaryUnlockedAsync(forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    if (undoPrimary.ProcessExited)
                    {
                        this._primaryIntentionalStop = true;
                        if (undoPrimary.GracefulSaveCommitted)
                        {
                            this._downReason = "stopped";
                        }

                        this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "off");
                        started = Math.Max(0, started - 1);
                    }
                    else
                    {
                        logger.LogWarning("Rollback failed stopping newly started Season 6.3: {Reason}", undoPrimary.FailureReason);
                    }
                }

                // Restart realms that were running before sync and stopped during this sync (S6 and non-Arena before Arena).
                var rollbackPrimary = stoppedPrimary && (standalone || prevS6Enabled) && this.HasServerBinary() && this._server is not { HasExited: false };
                var rollbackSecondaries = stoppedSecondaries
                    .Where(s => WasEnabledBeforeSync(s.Season) && s.Process is not { HasExited: false } && this.HasServerBinary())
                    .Distinct()
                    .ToList();
                var rollbackPoolCount = this.ResolveRunningProgramCountForPoolsLocked(rollbackPrimary, rollbackSecondaries);

                if (rollbackPrimary && this.CheckStartBlockedLifecycleFailure() is null)
                {
                    await this.EnsureDatabaseRunningUnlockedAsync(CancellationToken.None).ConfigureAwait(false);
                    var rbS6 = await this.StartPrimaryDetailedUnlockedAsync(CancellationToken.None, programCount: rollbackPoolCount).ConfigureAwait(false);
                    if (rbS6.Ok)
                    {
                        stopped = Math.Max(0, stopped - 1);
                    }
                    else
                    {
                        logger.LogWarning("Rollback failed restarting {Name}: {Reason}", PrimaryDisplayName(standalone), rbS6.Error);
                    }
                }

                foreach (var rbSec in rollbackSecondaries.Where(s => !string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)))
                {
                    if (this.CheckStartBlockedLifecycleFailure() is not null)
                    {
                        break;
                    }

                    var rbRes = await this.StartSecondaryDetailedUnlockedAsync(rbSec, CancellationToken.None, rollbackPoolCount).ConfigureAwait(false);
                    if (rbRes.Ok)
                    {
                        stopped = Math.Max(0, stopped - 1);
                    }
                    else
                    {
                        logger.LogWarning("Rollback failed restarting {Name}: {Reason}", rbSec.Name, rbRes.Error);
                    }
                }

                var rollbackArena = rollbackSecondaries.FirstOrDefault(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase));
                if (rollbackArena is not null && this.AreArenaDependenciesRunningUnlocked() && this.CheckStartBlockedLifecycleFailure() is null)
                {
                    var rbArena = await this.StartSecondaryDetailedUnlockedAsync(rollbackArena, CancellationToken.None, rollbackPoolCount).ConfigureAwait(false);
                    if (rbArena.Ok)
                    {
                        stopped = Math.Max(0, stopped - 1);
                    }
                    else
                    {
                        logger.LogWarning("Rollback failed restarting Arena: {Reason}", rbArena.Error);
                    }
                }

                var combinedError = string.Equals(failure.MessageEn, failure.MessageVi, StringComparison.Ordinal)
                    ? failure.MessageEn
                    : $"{failure.MessageEn} / {failure.MessageVi}";
                this.LastError = combinedError;
                return failure with { Started = started, Stopped = stopped };
            }

            // Stop disabled realms first (Arena before S9/Classic, and disabled S6) so switching realms frees slots and closes ports.
            if (!arenaEnabled)
            {
                var (arenaSec, arenaStop) = await this.CascadeStopArenaDetailedIfRunningUnlockedAsync(forRestart: false, cancellationToken).ConfigureAwait(false);
                if (arenaSec is not null && arenaStop is { } aStop)
                {
                    if (!aStop.ProcessExited)
                    {
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            StatusCodes.Status409Conflict,
                            "processStillRunning",
                            aStop.FailureReason ?? "Arena process did not exit.",
                            "Tiến trình Arena chưa thoát.")).ConfigureAwait(false);
                    }

                    stoppedSecondaries.Add(arenaSec);
                    stopped++;

                    if (!aStop.GracefulSaveCommitted)
                    {
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            StatusCodes.Status500InternalServerError,
                            "gracefulStopFailed",
                            aStop.FailureReason ?? "Arena did not exit cleanly; aborting sync.",
                            "Arena chưa xác nhận lưu người chơi và thoát an toàn trước khi đồng bộ.")).ConfigureAwait(false);
                    }
                }
            }

            foreach (var secondary in this.AllRealmSlots())
            {
                if (string.Equals(secondary.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!secondary.Enabled() && secondary.Process is { HasExited: false })
                {
                    var outcome = await this.StopSecondaryUnlockedAsync(secondary, forRestart: false, cancellationToken).ConfigureAwait(false);
                    if (!outcome.ProcessExited)
                    {
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            StatusCodes.Status409Conflict,
                            "processStillRunning",
                            outcome.FailureReason ?? $"{secondary.Name} process did not exit.",
                            $"Tiến trình {secondary.Name} chưa thoát.")).ConfigureAwait(false);
                    }

                    stoppedSecondaries.Add(secondary);
                    stopped++;

                    if (!outcome.GracefulSaveCommitted)
                    {
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            StatusCodes.Status500InternalServerError,
                            "gracefulStopFailed",
                            outcome.FailureReason ?? $"{secondary.Name} did not exit cleanly; aborting sync.",
                            $"{secondary.Name} chưa xác nhận lưu người chơi và thoát an toàn trước khi đồng bộ.")).ConfigureAwait(false);
                    }
                }
            }

            if (!standalone && !s6Enabled && this._server is { HasExited: false })
            {
                var stopRes = await this.StopPrimaryUnlockedAsync(forRestart: false, cancellationToken).ConfigureAwait(false);
                if (!stopRes.ProcessExited)
                {
                    return await RollbackSyncFailureAsync(new RealmActionOutcome(
                        false,
                        StatusCodes.Status409Conflict,
                        "processStillRunning",
                        stopRes.FailureReason ?? "Season 6.3 process did not exit.",
                        "Tiến trình Season 6.3 chưa thoát.")).ConfigureAwait(false);
                }

                this._primaryIntentionalStop = true;
                this._downReason = "stopped";
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "off");
                stoppedPrimary = true;
                stopped++;

                if (!stopRes.GracefulSaveCommitted)
                {
                    return await RollbackSyncFailureAsync(new RealmActionOutcome(
                        false,
                        StatusCodes.Status500InternalServerError,
                        "gracefulStopFailed",
                        stopRes.FailureReason ?? "Season 6.3 did not exit cleanly; aborting sync.",
                        "Season 6.3 chưa xác nhận lưu người chơi và thoát an toàn trước khi đồng bộ.")).ConfigureAwait(false);
                }
            }

            var hostActive = this._databaseStarted
                || stopped > 0
                || this._server is { HasExited: false }
                || this.AllTrackedSecondarySlots().Any(s => s.Process is { HasExited: false });
            var startS6 = false;
            if (!standalone
                && s6Enabled
                && (!this._wasSeasonSixEnabled || hostActive)
                && this._server is not { HasExited: false }
                && this.HasServerBinary())
            {
                var s6SwitchBlock = this.CheckSeasonSwitchStartBlocked(HnmoSeasonInstance.SeasonSix);
                if (s6SwitchBlock.Blocked)
                {
                    this._downReason = s6SwitchBlock.ReasonKey;
                    this._lastPrimaryError = s6SwitchBlock.MessageEn;
                    this.LastError = s6SwitchBlock.MessageEn;
                    logger.LogWarning("Season switch blocked Season 6.3 start during sync: {Reason}", s6SwitchBlock.MessageEn);
                }
                else
                {
                    var connectPort = ResolveConnectServerPort(LoadLiveHostSettings(options), options);
                    var adminPort = Uri.TryCreate(this.SeasonSixAdminUrl(), UriKind.Absolute, out var s6PostAdminUri) ? s6PostAdminUri.Port : 0;
                    await InstallerAdminPort.ReleaseAsync(adminPort).ConfigureAwait(false);
                    if (await IsAnyPortOpenAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                    {
                        var portEn = $"Another program uses Season 6.3 port ({connectPort}/{adminPort}).";
                        var portVi = $"Một chương trình khác đang dùng cổng Season 6.3 ({connectPort}/{adminPort}).";
                        if (!IsSeasonTouched(HnmoSeasonInstance.SeasonSix) && HasOtherTouchedSeason(HnmoSeasonInstance.SeasonSix))
                        {
                            this._lastPrimaryError = $"{portEn} / {portVi}";
                            this.LastError = this._lastPrimaryError;
                            logger.LogWarning("Skipping already-enabled Season 6.3 start during sync because its port is in use: {Reason}", portEn);
                        }
                        else
                        {
                            logger.LogWarning("Refused Season 6.3 start after stop step: {Reason}", portEn);
                            return await RollbackSyncFailureAsync(new RealmActionOutcome(
                                false,
                                StatusCodes.Status409Conflict,
                                "portInUse",
                                portEn,
                                portVi)).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        startS6 = true;
                    }
                }
            }

            var toStart = new List<SecondaryProgram>();
            foreach (var secondary in this.AllRealmSlots())
            {
                if (secondary.Enabled()
                    && secondary.Season == HnmoSeasonInstance.SeasonNine
                    && !options.SeasonNineDataAvailable
                    && !this.IsRealmRunningUnlocked(secondary.Season))
                {
                    secondary.DownReason = "missing-data";
                    continue;
                }

                if (!secondary.Enabled() || secondary.Process is { HasExited: false } || !this.HasServerBinary())
                {
                    continue;
                }

                var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(secondary.Season);
                if (secSwitchBlock.Blocked)
                {
                    secondary.DownReason = secSwitchBlock.ReasonKey;
                    secondary.LastError = secSwitchBlock.MessageEn;
                    logger.LogWarning("Season switch blocked {Name} start during sync: {Reason}", secondary.Name, secSwitchBlock.MessageEn);
                    continue;
                }

                var secPort = standalone ? 0 : secondary.ConnectPort();
                var secAdminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var secPostAdminUri) ? secPostAdminUri.Port : 0;
                if (await IsAnyPortOpenAsync(secPort, secAdminPort, cancellationToken).ConfigureAwait(false))
                {
                    var portEn = $"Another program uses {secondary.Name} port ({(standalone ? string.Empty : $"{secPort}/")}{secAdminPort}).";
                    var portVi = $"Một chương trình khác đang dùng cổng {secondary.Name} ({(standalone ? string.Empty : $"{secPort}/")}{secAdminPort}).";
                    if (!IsSeasonTouched(secondary.Season) && HasOtherTouchedSeason(secondary.Season))
                    {
                        secondary.LastError = $"{portEn} / {portVi}";
                        logger.LogWarning("Skipping already-enabled {Name} start during sync because its port is in use: {Reason}", secondary.Name, portEn);
                        continue;
                    }

                    logger.LogWarning("Refused {Name} start after stop step: {Reason}", secondary.Name, portEn);
                    return await RollbackSyncFailureAsync(new RealmActionOutcome(
                        false,
                        StatusCodes.Status409Conflict,
                        "portInUse",
                        portEn,
                        portVi)).ConfigureAwait(false);
                }

                toStart.Add(secondary);
            }

            var startSharedHost = standalone && toStart.Count > 0 && this._server is not { HasExited: false } && this.HasServerBinary();
            var targetPoolCount = this.ResolveRunningProgramCountForPoolsLocked(startS6 || startSharedHost, toStart);
            var starting = toStart.Select(s => s.Season).ToList();
            if (startS6)
            {
                starting.Add(HnmoSeasonInstance.SeasonSix);
            }

            var (restartPrimary, restartedSecondaries, poolStopFailure) = await this.RestartMismatchedPoolProfileRealmsDetailedLockedAsync(starting, cancellationToken).ConfigureAwait(false);
            if (restartPrimary)
            {
                stoppedPrimary = true;
            }

            foreach (var sec in restartedSecondaries)
            {
                if (!stoppedSecondaries.Contains(sec))
                {
                    stoppedSecondaries.Add(sec);
                }

                if (!toStart.Contains(sec))
                {
                    toStart.Add(sec);
                }
            }

            try
            {
                if (poolStopFailure is { } psf)
                {
                    logger.LogWarning("Pool-profile resize stop failed during sync: {Reason}", psf.MessageEn ?? psf.Error);
                    return await RollbackSyncFailureAsync(new RealmActionOutcome(
                        false,
                        psf.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status500InternalServerError : psf.HttpStatusCode,
                        psf.MessageKey ?? "gracefulStopFailed",
                        psf.MessageEn ?? psf.Error ?? "Failed stopping running server for pool resize.",
                        psf.MessageVi ?? psf.MessageEn ?? "Không thể dừng server đang chạy để điều chỉnh kết nối.")).ConfigureAwait(false);
                }

                if (restartPrimary)
                {
                    if ((!standalone && !s6Enabled) || !this.HasServerBinary())
                    {
                        const string MissingEn = "The game server executable is missing in the server folder.";
                        const string MissingVi = "Thiếu tệp thực thi server game trong thư mục server.";
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            StatusCodes.Status400BadRequest,
                            "serverProgramMissing",
                            MissingEn,
                            MissingVi)).ConfigureAwait(false);
                    }

                    if (this.CheckStartBlockedLifecycleFailure() is { } rpBlocked)
                    {
                        logger.LogWarning("{Message}", rpBlocked.Error);
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            rpBlocked.HttpStatusCode,
                            rpBlocked.MessageKey ?? "saveRestorePending",
                            rpBlocked.MessageEn ?? rpBlocked.Error!,
                            rpBlocked.MessageVi ?? rpBlocked.Error!)).ConfigureAwait(false);
                    }

                    startSharedHost = standalone;
                    startS6 = !standalone;
                }

                if (startS6 || startSharedHost)
                {
                    if (this.CheckStartBlockedLifecycleFailure() is { } s6Blocked)
                    {
                        logger.LogWarning("{Message}", s6Blocked.Error);
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            s6Blocked.HttpStatusCode,
                            s6Blocked.MessageKey ?? "saveRestorePending",
                            s6Blocked.MessageEn ?? s6Blocked.Error!,
                            s6Blocked.MessageVi ?? s6Blocked.Error!)).ConfigureAwait(false);
                    }

                    await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                    var startRes = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, programCount: targetPoolCount).ConfigureAwait(false);
                    this._lastPrimaryError = startRes.Ok ? null : startRes.Error;
                    if (startRes.Ok)
                    {
                        startedPrimary = true;
                        started++;
                    }
                    else if (!standalone && !restartPrimary && !IsSeasonTouched(HnmoSeasonInstance.SeasonSix) && HasOtherTouchedSeason(HnmoSeasonInstance.SeasonSix))
                    {
                        this._downReason = "failed";
                        this.LastError = startRes.MessageEn ?? startRes.Error ?? "Season 6.3 failed to start.";
                        logger.LogWarning("Already-enabled Season 6.3 failed to start during sync; keeping other sync changes: {Reason}", this.LastError);
                    }
                    else
                    {
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            startRes.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status500InternalServerError : startRes.HttpStatusCode,
                            startRes.MessageKey ?? "startupFailed",
                            startRes.MessageEn ?? startRes.Error ?? $"{PrimaryDisplayName(standalone)} failed to start.",
                            startRes.MessageVi ?? startRes.MessageEn ?? $"Không thể khởi động {PrimaryDisplayName(standalone)}.")).ConfigureAwait(false);
                    }
                }

                if (toStart.Count > 0)
                {
                    if (this.CheckStartBlockedLifecycleFailure() is { } secBlocked)
                    {
                        logger.LogWarning("{Message}", secBlocked.Error);
                        return await RollbackSyncFailureAsync(new RealmActionOutcome(
                            false,
                            secBlocked.HttpStatusCode,
                            secBlocked.MessageKey ?? "saveRestorePending",
                            secBlocked.MessageEn ?? secBlocked.Error!,
                            secBlocked.MessageVi ?? secBlocked.Error!)).ConfigureAwait(false);
                    }

                    var nonArenaStarts = toStart.Where(s => !string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (nonArenaStarts.Count > 0)
                    {
                        var results = await Task.WhenAll(nonArenaStarts.Select(async s => (Secondary: s, Outcome: await this.StartSecondaryDetailedUnlockedAsync(s, cancellationToken, targetPoolCount).ConfigureAwait(false)))).ConfigureAwait(false);
                        foreach (var (sec, outcome) in results)
                        {
                            if (outcome.Ok)
                            {
                                startedSecondaries.Add(sec);
                                started++;
                            }
                        }

                        var failed = results.FirstOrDefault(r => !r.Outcome.Ok && !MayStayDown(r.Secondary.Season));
                        if (failed.Secondary is not null)
                        {
                            var fo = failed.Outcome;
                            return await RollbackSyncFailureAsync(new RealmActionOutcome(
                                false,
                                fo.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status500InternalServerError : fo.HttpStatusCode,
                                fo.MessageKey ?? "startupFailed",
                                fo.MessageEn ?? fo.Error ?? $"{failed.Secondary.Name} failed to start.",
                                fo.MessageVi ?? fo.MessageEn ?? $"Không thể khởi động {failed.Secondary.Name}.")).ConfigureAwait(false);
                        }
                    }

                    var arenaStart = toStart.FirstOrDefault(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase));
                    if (arenaStart is not null)
                    {
                        if (this.AreArenaDependenciesRunningUnlocked())
                        {
                            var arenaOutcome = await this.StartSecondaryDetailedUnlockedAsync(arenaStart, cancellationToken, targetPoolCount).ConfigureAwait(false);
                            if (arenaOutcome.Ok)
                            {
                                startedSecondaries.Add(arenaStart);
                                started++;
                            }
                            else if (MayStayDown(HnmoSeasonInstance.Arena))
                            {
                                arenaStart.DownReason = "failed";
                                arenaStart.LastError = arenaOutcome.MessageEn ?? arenaOutcome.Error ?? "Arena failed to start.";
                                logger.LogWarning("Already-enabled Arena failed to start during sync; keeping other sync changes: {Reason}", arenaStart.LastError);
                            }
                            else
                            {
                                return await RollbackSyncFailureAsync(new RealmActionOutcome(
                                    false,
                                    arenaOutcome.HttpStatusCode == StatusCodes.Status200OK ? StatusCodes.Status500InternalServerError : arenaOutcome.HttpStatusCode,
                                    arenaOutcome.MessageKey ?? "startupFailed",
                                    arenaOutcome.MessageEn ?? arenaOutcome.Error ?? "Arena failed to start.",
                                    arenaOutcome.MessageVi ?? arenaOutcome.MessageEn ?? "Không thể khởi động Arena.")).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            const string MsgEn = "Arena cannot start until one other season is running: Season 6.3, Season 9 or Classic.";
                            const string MsgVi = "Đấu trường (Arena) chỉ có thể bật khi có thêm một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.";
                            arenaStart.DownReason = "arena-requires-running-realms";
                            arenaStart.LastError = MsgEn;
                            return await RollbackSyncFailureAsync(new RealmActionOutcome(
                                false,
                                StatusCodes.Status409Conflict,
                                "arenaRequiresRunningRealms",
                                MsgEn,
                                MsgVi)).ConfigureAwait(false);
                        }
                    }
                }
            }
            finally
            {
                if (restartPrimary)
                {
                    this._serverRestarting = false;
                }

                foreach (var sec in restartedSecondaries)
                {
                    sec.Restarting = false;
                }
            }

            this._wasSeasonSixEnabled = s6Enabled;
            return new RealmActionOutcome(true, 200, "synced", "Seasons synced.", "Đã đồng bộ các season.", Started: started, Stopped: stopped);
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public string SaveFullPath => this.Full(options.SavePath);

    public string PostgresToolPath(string name) => this.PostgresTool(name);

    public string LogFolderPath => this.LogDirectory;

    public async Task EnsureDatabaseRunningAsync(CancellationToken cancellationToken)
    {
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    private async Task EnsureDatabaseRunningUnlockedAsync(CancellationToken cancellationToken)
    {
        await this._databaseStartLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._databaseStarted)
            {
                this.RemoveDatabasePidOfAnotherProgram();
                var pgCtl = this.PostgresTool("pg_ctl");
                var alive = File.Exists(pgCtl)
                    ? await this.DatabaseRunningAsync(cancellationToken).ConfigureAwait(false)
                    : await IsPortOpenAsync(options.DatabasePort, cancellationToken).ConfigureAwait(false);
                if (alive && await this.WaitUntilDatabaseAnswersOrEndsAsync(cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                logger.LogWarning("PostgreSQL is no longer running despite cached state; restarting database before starting realm.");
                this._databaseStarted = false;
            }

            Directory.CreateDirectory(this.LogDirectory);
            await this.StartDatabaseAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._databaseStartLock.Release();
        }
    }

    // PostgreSQL still counts as running for a moment after it was ended, and while it shuts down. Whoever believed that went
    // on without a database until the next start of HNMO. So wait until it answers, or until it is really gone (or until
    // answerUntil expires, throwing a plain error rather than pretending it runs).
    private async Task<bool> WaitUntilDatabaseAnswersOrEndsAsync(CancellationToken cancellationToken)
    {
        var answerUntil = DateTime.UtcNow + DatabaseAnswerTimeout;
        while (true)
        {
            if (await IsPortOpenAsync(options.DatabasePort, cancellationToken).ConfigureAwait(false))
            {
                if (await this.DoesDatabaseAnswerAsync(cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }
            else if (this.RemoveDatabasePidOfAnotherProgram())
            {
                return false;
            }

            if (!await this.DatabaseRunningAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (DateTime.UtcNow >= answerUntil)
            {
                var seconds = Math.Max(1, (int)Math.Ceiling(DatabaseAnswerTimeout.TotalSeconds));
                var message = $"The database did not answer or finish shutting down within {seconds} seconds on port {options.DatabasePort}. / "
                    + $"Cơ sở dữ liệu không phản hồi hoặc chưa tắt xong trong {seconds} giây trên cổng {options.DatabasePort}.";
                logger.LogError("{Message}", message);
                throw new InvalidOperationException(message);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> DoesDatabaseAnswerAsync(CancellationToken cancellationToken)
    {
        var psql = this.PostgresTool("psql");
        if (!File.Exists(psql))
        {
            return true;
        }

        try
        {
            await RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-tAc", "SELECT 1"], cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return IsDatabaseAnswerError(ex.Message);
        }
    }

    internal static bool IsDatabaseAnswerError(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return false;
        }

        foreach (var line in message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Contains("FATAL:", StringComparison.OrdinalIgnoreCase)
                && !DatabaseNotReadyFatalMessages.Any(m => line.Contains(m, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    public void RotateLogsIfNeeded()
    {
        var cfg = MaintenanceSettings.Load(this.SaveFullPath);
        var maxFileBytes = Math.Max(1L, cfg.MaxLogFileMb) * 1024L * 1024L;
        var maxTotalBytes = Math.Max(10L, cfg.MaxLogTotalMb) * 1024L * 1024L;
        if (this._serverLogWriter is { } writer)
        {
            writer.MaxFileBytes = maxFileBytes;
            writer.MaxDays = cfg.MaxLogDays;
            writer.MaxTotalBytes = maxTotalBytes;
        }

        RollingLogWriter.RotateExternalLogIfNeeded(Path.Combine(this.LogDirectory, "database.log"), maxFileBytes, cfg.MaxLogDays, maxTotalBytes);
        RollingLogWriter.EnforceRetention(this.LogDirectory, cfg.MaxLogDays, maxTotalBytes);
    }

    public async Task RunVacuumAnalyzeAsync(CancellationToken cancellationToken)
    {
        var psql = this.PostgresTool("psql");
        var baseDb = this.SharedDatabaseName();
        var databases = await DiscoverHnmoDatabasesAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), cancellationToken, baseDb).ConfigureAwait(false);
        foreach (var db in databases)
        {
            await RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), db, ["-v", "ON_ERROR_STOP=1", "-c", "VACUUM ANALYZE;"], cancellationToken).ConfigureAwait(false);
        }
    }

    private static readonly SemaphoreSlim DatabaseRestoreLock = new(1, 1);

    public Task RestoreDatabaseSqlAsync(string sqlFilePath, CancellationToken cancellationToken)
    {
        return this.RestoreDatabaseSqlAsync(
            () => new FileStream(sqlFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true),
            cancellationToken);
    }

    public async Task RestoreDatabaseSqlAsync(Stream sqlStream, CancellationToken cancellationToken)
    {
        if (sqlStream.CanSeek)
        {
            await this.RestoreDatabaseSqlAsync(
                () =>
                {
                    sqlStream.Position = 0;
                    return new LeaveOpenReadStream(sqlStream);
                },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        // Fallback for non-seekable caller streams: compress into an auto-deleted private temporary file so plaintext SQL never hits disk and heap stays bounded.
        var scratchDir = Path.Combine(this.Full(options.SavePath), ControlOperations.RestoreSnapshotDirectoryName);
        Directory.CreateDirectory(scratchDir);
        OwnerOnlyPermissions.RestrictDirectory(scratchDir, logger);
        var stagingPath = Path.Combine(scratchDir, $"stream-{Guid.NewGuid():N}.sql.gz");
        using (File.Create(stagingPath))
        {
        }

        OwnerOnlyPermissions.RestrictFile(stagingPath, logger);
        await using var staging = new FileStream(
            stagingPath,
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await using (var gzip = new GZipStream(staging, CompressionLevel.Fastest, leaveOpen: true))
        {
            await sqlStream.CopyToAsync(gzip, 64 * 1024, cancellationToken).ConfigureAwait(false);
        }

        await this.RestoreDatabaseSqlAsync(
            () =>
            {
                staging.Position = 0;
                return new GZipStream(staging, CompressionMode.Decompress, leaveOpen: true);
            },
            cancellationToken).ConfigureAwait(false);
    }

    internal bool AnyRealmProcessRunning()
    {
        if (this._server is { HasExited: false })
        {
            return true;
        }

        if (this.AllTrackedSecondarySlots().Any(s => s.Process is { HasExited: false }))
        {
            return true;
        }

        if (IsLivePidFile(this.ServerPidFile))
        {
            return true;
        }

        return this.AllTrackedSecondarySlots().Any(s => IsLivePidFile(this.SecondaryPidFile(s.Season)));
    }

    private static bool IsLivePidFile(string pidFilePath)
    {
        if (!File.Exists(pidFilePath))
        {
            return false;
        }

        try
        {
            var parts = File.ReadAllText(pidFilePath).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], out var pid) || !long.TryParse(parts[1], out var started))
            {
                return false;
            }

            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited
                && Math.Abs(proc.StartTime.ToUniversalTime().Ticks - started) <= TimeSpan.TicksPerSecond * 5;
        }
        catch
        {
            return false;
        }
    }

    internal Func<bool>? IsUpdateInProgress { get; set; }

    internal bool IsRestoreBlockedByUpdate(string? restoreFileName = null, string? saveDirectory = null)
    {
        if (this.IsUpdateInProgress?.Invoke() == true)
        {
            return true;
        }

        var installRoot = Path.GetFullPath(Path.Combine(contentRoot, ".."));
        if (UpdateApplier.IsForwardUpdateActive(installRoot, restoreFileName))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(saveDirectory))
        {
            var saveParent = Path.GetDirectoryName(Path.GetFullPath(saveDirectory));
            if (!string.IsNullOrWhiteSpace(saveParent)
                && !string.Equals(saveParent, installRoot, StringComparison.OrdinalIgnoreCase)
                && UpdateApplier.IsForwardUpdateActive(saveParent, restoreFileName))
            {
                return true;
            }
        }

        return false;
    }

    internal async Task<RestoreExecutionOutcome> ExecuteBackupRestoreAsync(
        string saveDirectory,
        string fileName,
        InstallIdChoice choice,
        bool allowDatabaseRestore,
        CancellationToken cancellationToken = default,
        bool allowMissingRealms = false,
        bool allowLegacyUnverified = false)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        if (this.IsRestoreBlockedByUpdate(fileName, fullSaveDir))
        {
            return new RestoreExecutionOutcome(
                false,
                false,
                StatusCodes.Status409Conflict,
                "restoreBlockedByUpdate",
                "Cannot restore a backup while an update is in progress. Wait for the update to finish and try again. / Không thể khôi phục bản sao lưu trong khi đang cập nhật.");
        }

        Interlocked.Increment(ref _globalRestoreInProgressCount);
        Interlocked.Increment(ref this._restoreInProgressCount);
        var lifecycleHeld = false;
        var restoreHeld = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lifecycleHeld = true;
            await DatabaseRestoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            restoreHeld = true;

            if (this.IsRestoreBlockedByUpdate(fileName, fullSaveDir))
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "restoreBlockedByUpdate",
                    "Cannot restore a backup while an update is in progress. Wait for the update to finish and try again. / Không thể khôi phục bản sao lưu trong khi đang cập nhật.");
            }

            var origin = ControlOperations.InspectBackupOrigin(fullSaveDir, fileName);
            if (origin.FromOtherFolder && choice == InstallIdChoice.NotGiven)
            {
                return new RestoreExecutionOutcome(
                    Ok: false,
                    DbRestored: false,
                    StatusCode: StatusCodes.Status409Conflict,
                    ErrorKey: "installIdChoiceRequired",
                    Error: new InstallIdChoiceRequiredException().Message);
            }

            try
            {
                ControlOperations.VerifyBackupArchiveChecksums(fullSaveDir, fileName, allowLegacyUnverified);
            }
            catch (LegacyBackupUnverifiedException ex)
            {
                return new RestoreExecutionOutcome(
                    Ok: false,
                    DbRestored: false,
                    StatusCode: StatusCodes.Status409Conflict,
                    ErrorKey: "legacyBackupUnverified",
                    Error: ex.Message);
            }

            if (allowDatabaseRestore)
            {
                var mismatch = await DatabaseRestoreCoordinator.CheckBackupDatabaseNameMismatchAsync(
                    fullSaveDir,
                    fileName,
                    this.SharedDatabaseName(),
                    cancellationToken).ConfigureAwait(false);
                if (mismatch is not null)
                {
                    logger.LogWarning(
                        "Aborted backup restore of {File}: backup uses database name '{BackupDb}' but server DatabaseName is '{ConfiguredDb}'.",
                        fileName,
                        mismatch.BackupDatabaseName,
                        mismatch.ConfiguredDatabaseName);
                    return new RestoreExecutionOutcome(
                        Ok: false,
                        DbRestored: false,
                        StatusCode: StatusCodes.Status409Conflict,
                        ErrorKey: "restoreDatabaseNameMismatch",
                        Error: mismatch.CombinedMessage,
                        BackupDatabaseName: mismatch.BackupDatabaseName,
                        ConfiguredDatabaseName: mismatch.ConfiguredDatabaseName);
                }
            }

            var stopReport = await this.StopForRestoreUnlockedAsync().ConfigureAwait(false);
            if (!stopReport.AllRealmsExited || this.AnyRealmProcessRunning())
            {
                var err = stopReport.Error
                    ?? "Cannot restore while a game server is still running and could not be stopped. / Không thể khôi phục khi một server vẫn đang chạy và chưa thể dừng.";
                logger.LogError("Aborted backup restore of {File}: realms remained running ({Error}).", fileName, err);
                return new RestoreExecutionOutcome(false, false, StatusCodes.Status409Conflict, "restoreRealmsStillRunning", err);
            }

            if (!stopReport.DatabaseStoppedOk)
            {
                var err = $"Cannot restore because stopping the server failed ({stopReport.Error}). / Không thể khôi phục vì tắt server thất bại ({stopReport.Error}).";
                logger.LogError("Aborted backup restore of {File}: database stop failed ({Error}).", fileName, stopReport.Error);
                return new RestoreExecutionOutcome(false, false, StatusCodes.Status409Conflict, "restoreStopFailed", err);
            }

            var hasDatabaseSql = allowDatabaseRestore && ControlOperations.BackupArchiveContainsDatabaseSql(fullSaveDir, fileName);
            var dbRestored = await DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                fullSaveDir,
                fileName,
                choice,
                hasDatabaseSql,
                hasDatabaseSql ? this.PostgresTool("psql") : null,
                hasDatabaseSql ? this.PostgresTool("pg_dump") : null,
                ct => this.EnsureDatabaseRunningUnlockedAsync(ct),
                options.DatabasePort,
                this.CurrentDatabasePassword(),
                p => OwnerOnlyPermissions.RestrictDirectory(p, logger),
                p => OwnerOnlyPermissions.RestrictFile(p, logger),
                runId => Volatile.Write(ref this._activeRestoreRunId, runId),
                logger,
                CancellationToken.None,
                allowMissingRealms: allowMissingRealms,
                allowLegacyUnverified: allowLegacyUnverified,
                baseDatabaseName: this.SharedDatabaseName()).ConfigureAwait(false);

            if (dbRestored)
            {
                SeasonDatabaseLoginStore.ClearPreparedStamps(fullSaveDir);
                if (!allowMissingRealms)
                {
                    LoginRenameRequests.EndInterrupted(fullSaveDir, DateTime.UtcNow);
                }
            }

            return new RestoreExecutionOutcome(true, dbRestored, StatusCodes.Status200OK, null, null);
        }
        finally
        {
            Volatile.Write(ref this._activeRestoreRunId, null);
            if (restoreHeld)
            {
                DatabaseRestoreLock.Release();
            }

            if (lifecycleHeld)
            {
                this._lifecycleLock.Release();
            }

            Interlocked.Decrement(ref this._restoreInProgressCount);
            Interlocked.Decrement(ref _globalRestoreInProgressCount);
        }
    }

    internal async Task<RestoreExecutionOutcome> RollbackPendingSnapshotAsync(
        string saveDirectory,
        string snapshotId,
        bool allowDatabaseRestore,
        CancellationToken cancellationToken = default)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        if (this.IsRestoreBlockedByUpdate(null, fullSaveDir))
        {
            return new RestoreExecutionOutcome(
                false,
                false,
                StatusCodes.Status409Conflict,
                "restoreBlockedByUpdate",
                "Cannot roll back a restore snapshot while an update is in progress. / Không thể hoàn tác bản chụp trong khi đang cập nhật.");
        }

        Interlocked.Increment(ref _globalRestoreInProgressCount);
        Interlocked.Increment(ref this._restoreInProgressCount);
        var lifecycleHeld = false;
        var restoreHeld = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lifecycleHeld = true;
            await DatabaseRestoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            restoreHeld = true;

            if (this.IsRestoreBlockedByUpdate(null, fullSaveDir))
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "restoreBlockedByUpdate",
                    "Cannot roll back a restore snapshot while an update is in progress. / Không thể hoàn tác bản chụp trong khi đang cập nhật.");
            }

            var runDir = ControlOperations.ResolveRestoreSnapshotDirectory(fullSaveDir, snapshotId);
            if (runDir is null)
            {
                return new RestoreExecutionOutcome(false, false, StatusCodes.Status404NotFound, "snapshotNotFound", "Snapshot not found. / Không tìm thấy bản chụp khôi phục.");
            }

            var manifest = ControlOperations.TryReadRestoreSnapshotManifest(runDir);
            if (!ControlOperations.IsRollbackEligibleManifest(manifest))
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "incompleteSnapshotCannotRollback",
                    "This incomplete snapshot has no in-progress manifest (no live data was changed). Roll back is refused; discard this snapshot instead. / Bản chụp này chưa hoàn tất trước khi dữ liệu gốc thay đổi (dữ liệu hiện tại vẫn nguyên vẹn). Không thể hoàn tác; hãy bỏ bản chụp này.");
            }

            Volatile.Write(ref this._activeRestoreRunId, snapshotId);
            var dbFiles = new List<(string Db, string File)>();
            foreach (var sub in new[] { Path.Combine(runDir, "db"), runDir })
            {
                if (!Directory.Exists(sub))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(sub, "*.sql.gz", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileName(file);
                    if (name.StartsWith("stream-", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var db = name[..^".sql.gz".Length];
                    if (IsSafeDatabaseIdentifier(db, this.SharedDatabaseName()) && !dbFiles.Any(x => x.Db == db))
                    {
                        dbFiles.Add((db, file));
                    }
                }
            }

            var preExisting = new HashSet<string>(manifest?.PreExistingDatabases ?? dbFiles.Select(x => x.Db), StringComparer.Ordinal);
            var newlyCreatedDbs = (manifest?.TargetDatabases ?? [])
                .Where(db => IsSafeDatabaseIdentifier(db, this.SharedDatabaseName()) && !preExisting.Contains(db))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            // Every rescue copy is checked before anything is stopped or dropped (i369): with one missing or cut off, nothing is
            // changed and the rescue copy stays.
            if (allowDatabaseRestore)
            {
                try
                {
                    if ((manifest?.Databases ?? []).FirstOrDefault(db => dbFiles.All(x => x.Db != db)) is { } missingDb)
                    {
                        throw new InvalidDataException(DatabaseRestoreCoordinator.MissingRescueCopyMessage(missingDb));
                    }

                    foreach (var (_, file) in dbFiles)
                    {
                        await DatabaseRestoreCoordinator.VerifyCompressedDumpAsync(file, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch (InvalidDataException ex)
                {
                    logger.LogError(ex, "The rescue copy {SnapshotId} can't be used; nothing was changed.", snapshotId);
                    return new RestoreExecutionOutcome(false, false, StatusCodes.Status409Conflict, "rescueCopyNotUsable", ex.Message);
                }
            }

            var stopReport = await this.StopForRestoreUnlockedAsync().ConfigureAwait(false);
            if (!stopReport.AllRealmsExited || this.AnyRealmProcessRunning())
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "restoreRealmsStillRunning",
                    stopReport.Error ?? "Cannot roll back snapshot while a server is running. / Không thể hoàn tác khi server đang chạy.");
            }

            if (!stopReport.DatabaseStoppedOk)
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "restoreStopFailed",
                    $"Cannot roll back snapshot because stopping the server failed ({stopReport.Error}). / Không thể hoàn tác vì tắt server thất bại ({stopReport.Error}).");
            }

            var dbRestored = false;
            if (allowDatabaseRestore && (dbFiles.Count > 0 || newlyCreatedDbs.Count > 0))
            {
                await this.EnsureDatabaseRunningUnlockedAsync(CancellationToken.None).ConfigureAwait(false);
                var psql = this.PostgresTool("psql");
                foreach (var created in newlyCreatedDbs)
                {
                    await DatabaseRestoreCoordinator.DropDatabaseIfExistsAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), created, CancellationToken.None).ConfigureAwait(false);
                }

                foreach (var (db, file) in dbFiles)
                {
                    await DatabaseRestoreCoordinator.RestoreSingleDatabaseFromCompressedFileAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), db, file, CancellationToken.None).ConfigureAwait(false);
                    dbRestored = true;
                }
            }

            ControlOperations.RollbackLiveSaveFilesFromSnapshot(fullSaveDir, runDir);
            Directory.Delete(runDir, recursive: true);
            logger.LogInformation("Rolled back pre-restore crash snapshot {SnapshotId} (dbRestored={DbRestored}).", snapshotId, dbRestored);
            return new RestoreExecutionOutcome(
                true,
                dbRestored,
                StatusCodes.Status200OK,
                null,
                dbRestored
                    ? "Rolled back save files and databases from crash snapshot. / Đã khôi phục tệp lưu và cơ sở dữ liệu về bản chụp trước sự cố."
                    : "Rolled back save files from crash snapshot. / Đã khôi phục tệp lưu về bản chụp trước sự cố.");
        }
        finally
        {
            Volatile.Write(ref this._activeRestoreRunId, null);
            if (restoreHeld)
            {
                DatabaseRestoreLock.Release();
            }

            if (lifecycleHeld)
            {
                this._lifecycleLock.Release();
            }

            Interlocked.Decrement(ref this._restoreInProgressCount);
            Interlocked.Decrement(ref _globalRestoreInProgressCount);
        }
    }

    public async Task RestoreDatabaseSqlAsync(Func<Stream> openSqlStream, CancellationToken cancellationToken)
    {
        var baseDb = this.SharedDatabaseName();
        IReadOnlyList<string>? sectionDatabases;
        await using (var scanStream = openSqlStream())
        {
            sectionDatabases = await DatabaseRestoreCoordinator.InspectDumpSectionsAsync(scanStream, cancellationToken, baseDb).ConfigureAwait(false);
        }

        var targets = sectionDatabases ?? [baseDb];
        var isMultiSection = sectionDatabases is not null;

        Interlocked.Increment(ref _globalRestoreInProgressCount);
        Interlocked.Increment(ref this._restoreInProgressCount);
        var lifecycleHeld = false;
        var restoreHeld = false;
        try
        {
            // Acquire _lifecycleLock before DatabaseRestoreLock to match ExecuteBackupRestoreAsync / RollbackPendingSnapshotAsync lock order.
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lifecycleHeld = true;
            await DatabaseRestoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            restoreHeld = true;

            await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
            var psql = this.PostgresTool("psql");
            var pgDump = this.PostgresTool("pg_dump");

            var existingDbs = await DatabaseRestoreCoordinator.DiscoverExistingAllowlistedDatabasesAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), cancellationToken, baseDatabaseName: baseDb).ConfigureAwait(false);
            var existingSet = new HashSet<string>(existingDbs, StringComparer.Ordinal);

            var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(
                this.Full(options.SavePath),
                out var runId,
                p => OwnerOnlyPermissions.RestrictDirectory(p, logger));
            Volatile.Write(ref this._activeRestoreRunId, runId);
            var snapshotPaths = new Dictionary<string, string>(StringComparer.Ordinal);

            var mutatedExisting = new List<string>();
            var createdNew = new List<string>();
            var liveMutationStarted = false;
            var restoreSucceeded = false;
            var rollbackSucceeded = false;
            try
            {
                var toSnapshot = targets.Where(existingSet.Contains).Distinct(StringComparer.Ordinal).ToList();
                if (toSnapshot.Count > 0)
                {
                    var dbSnapDir = Path.Combine(runDir, "db");
                    Directory.CreateDirectory(dbSnapDir);
                    OwnerOnlyPermissions.RestrictDirectory(dbSnapDir, logger);
                    foreach (var db in toSnapshot)
                    {
                        var snapPath = Path.Combine(dbSnapDir, $"{db}.sql.gz");
                        await DatabaseRestoreCoordinator.RunPgDumpCompressedToFileAsync(pgDump, options.DatabasePort, this.CurrentDatabasePassword(), db, snapPath, cancellationToken, logger, p => OwnerOnlyPermissions.RestrictFile(p, logger)).ConfigureAwait(false);
                        snapshotPaths[db] = snapPath;
                    }
                }

                ControlOperations.WriteRestoreSnapshotManifest(
                    runDir,
                    new RestoreSnapshotManifest
                    {
                        RunId = runId,
                        State = "in-progress",
                        CreatedUtc = DateTimeOffset.UtcNow,
                        HasSaveFiles = false,
                        Databases = toSnapshot,
                        PreExistingDatabases = existingDbs,
                        TargetDatabases = targets,
                    },
                    p => OwnerOnlyPermissions.RestrictFile(p, logger));

                liveMutationStarted = true;
                await DatabaseRestoreCoordinator.ExecuteDatabaseStreamRestoreUnlockedAsync(
                    openSqlStream,
                    isMultiSection,
                    psql,
                    options.DatabasePort,
                    this.CurrentDatabasePassword(),
                    existingSet,
                    mutatedExisting,
                    createdNew,
                    cancellationToken).ConfigureAwait(false);

                ControlOperations.WriteRestoreSnapshotManifest(
                    runDir,
                    new RestoreSnapshotManifest
                    {
                        RunId = runId,
                        State = "completed",
                        CreatedUtc = DateTimeOffset.UtcNow,
                        HasSaveFiles = false,
                        Databases = toSnapshot,
                        PreExistingDatabases = existingDbs,
                        TargetDatabases = targets,
                    },
                    p => OwnerOnlyPermissions.RestrictFile(p, logger));

                // Only now: until the restore is fully recorded, the recovery snapshot has to be kept.
                restoreSucceeded = true;
                SeasonDatabaseLoginStore.ClearPreparedStamps(this.SaveFullPath);
            }
            catch (Exception restoreEx)
            {
                var rollbackErrors = new List<Exception>();
                for (var i = createdNew.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        await DatabaseRestoreCoordinator.DropDatabaseIfExistsAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), createdNew[i], CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        rollbackErrors.Add(ex);
                    }
                }

                for (var i = mutatedExisting.Count - 1; i >= 0; i--)
                {
                    var db = mutatedExisting[i];
                    if (!snapshotPaths.TryGetValue(db, out var snapPath) || !File.Exists(snapPath))
                    {
                        rollbackErrors.Add(new FileNotFoundException(DatabaseRestoreCoordinator.MissingRescueCopyMessage(db)));
                        continue;
                    }

                    try
                    {
                        await DatabaseRestoreCoordinator.RestoreSingleDatabaseFromCompressedFileAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), db, snapPath, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        rollbackErrors.Add(ex);
                    }
                }

                if (rollbackErrors.Count > 0)
                {
                    throw new AggregateException("Database restore failed and live-database rollback encountered errors; recovery snapshots preserved on disk.", [restoreEx, .. rollbackErrors]);
                }

                rollbackSucceeded = true;
                throw;
            }
            finally
            {
                Volatile.Write(ref this._activeRestoreRunId, null);
                if (!liveMutationStarted || restoreSucceeded || rollbackSucceeded)
                {
                    try
                    {
                        Directory.Delete(runDir, recursive: true);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            Volatile.Write(ref this._activeRestoreRunId, null);
            if (restoreHeld)
            {
                DatabaseRestoreLock.Release();
            }

            if (lifecycleHeld)
            {
                this._lifecycleLock.Release();
            }

            Interlocked.Decrement(ref this._restoreInProgressCount);
            Interlocked.Decrement(ref _globalRestoreInProgressCount);
        }
    }

    internal static Task<IReadOnlyList<string>> DiscoverHnmoDatabasesAsync(string psqlPath, int port, string password, CancellationToken cancellationToken, string? baseDatabaseName = null) =>
        DatabaseRestoreCoordinator.DiscoverHnmoDatabasesAsync(psqlPath, port, password, cancellationToken, baseDatabaseName: baseDatabaseName);

    internal static IReadOnlyList<(string Database, string Sql)>? SplitDatabaseDumpSections(string sqlContent) =>
        DatabaseRestoreCoordinator.SplitDatabaseDumpSections(sqlContent);

    internal static bool IsSafeDatabaseIdentifier(string name, string? baseDatabaseName = null) =>
        DatabaseRestoreCoordinator.IsSafeDatabaseIdentifier(name, baseDatabaseName);

    private sealed class LeaveOpenReadStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // The game server's process of the last start (id and start time), so a server left running by a
    // window that was closed hard can be found and stopped at the next start.
    private string ServerPidFile => Path.Combine(this.Full(options.SavePath), "server.pid");

    private string Full(string path) => Path.GetFullPath(Path.Combine(contentRoot, path));

    private string DatabaseDirectory => Path.Combine(this.Full(options.SavePath), "database");

    private string LogDirectory => Path.Combine(this.Full(options.SavePath), "logs");

    private string? _postgresBin;

    // Asked for at each use, so that a folder link which was removed meanwhile is made again.
    private string PostgresTool(string name) => DatabasePath.For(this.PostgresToolFile(name));

    private string PostgresToolFile(string name) => Path.Combine(this._postgresBin ??= this.FindPostgres(), OperatingSystem.IsWindows() ? name + ".exe" : name);

    // Use a configured PostgreSQL or the portable copy for this platform. Older
    // packages and saves from other PostgreSQL versions can use the system tools.
    private string FindPostgres()
    {
        var tool = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        var candidates = new List<string> { this.Full(options.PostgresPath) };
        if (OperatingSystem.IsWindows())
        {
            candidates.Add(this.Full("../postgres/bin"));
        }

        if (!OperatingSystem.IsWindows() && this.CanUseBundledPostgres())
        {
            var family = OperatingSystem.IsMacOS() ? "osx" : "linux";
            var architecture = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X64 => "x64",
                _ => null,
            };
            if (architecture is not null)
            {
                candidates.Add(this.Full($"../postgres/{family}-{architecture}/bin"));
            }
        }

        if (OperatingSystem.IsLinux())
        {
            foreach (var version in new[] { "17", "16", "15", "14" })
            {
                candidates.Add($"/usr/lib/postgresql/{version}/bin");
            }

            candidates.Add("/usr/pgsql-16/bin");
        }
        else if (OperatingSystem.IsMacOS())
        {
            foreach (var root in new[] { "/opt/homebrew/opt", "/usr/local/opt" })
            {
                foreach (var version in new[] { "postgresql@17", "postgresql@16", "postgresql@15", "postgresql" })
                {
                    candidates.Add($"{root}/{version}/bin");
                }
            }

            candidates.Add("/Applications/Postgres.app/Contents/Versions/latest/bin");
            candidates.Add("/opt/homebrew/bin");
            candidates.Add("/usr/local/bin");
        }

        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        var found = candidates.FirstOrDefault(directory => File.Exists(Path.Combine(directory, tool)));
        if (found is null)
        {
            var hint = OperatingSystem.IsMacOS() ? "brew install postgresql@16 (or Postgres.app)"
                : OperatingSystem.IsLinux() ? "sudo apt install postgresql-16"
                : "the folder's postgres folder is missing";
            throw new InvalidOperationException($"PostgreSQL wasn't found. Install it: {hint}.");
        }

        logger.LogInformation("PostgreSQL: {Path}", found);
        return found;
    }

    private bool CanUseBundledPostgres()
    {
        const string BundledMajorVersion = "16";
        var versionFile = Path.Combine(this.DatabaseDirectory, "PG_VERSION");
        return !File.Exists(versionFile) || File.ReadAllText(versionFile).Trim() == BundledMajorVersion;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return Task.CompletedTask;
        }

        this.StopWhenTheHostStops();

        // Closing the window (Windows) or the terminal (SIGHUP) ends this program at once, without the
        // usual shutdown: stop the game server and the database right here, or they stay behind.
        // Note: in plain console-window mode on Windows, close/logoff only gives ~5 s before the OS kills the process;
        // use the tray's "Stop HNMO" or Windows service mode (--service) for the full graceful save window.
        this._closeWindow = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => this.StopNowSync());
        AppDomain.CurrentDomain.ProcessExit += (_, _) => this.StopNowSync();

        // Start in the background, so the web part answers right away and shows the game/control page while the server comes up.
        lock (this._cancelGate)
        {
            this._shutdownCts.Dispose();
            this._shutdownCts = new CancellationTokenSource();
        }

        var stopToken = this._shutdownCts.Token;
        var pendingCrashSnapshots = this.PruneAndListPendingSnapshots();
        if (pendingCrashSnapshots.Count > 0)
        {
            logger.LogWarning(
                "Detected {Count} incomplete pre-restore crash snapshot(s) in {Directory}; use Control / Admin Panel to roll back or discard before restoring again.",
                pendingCrashSnapshots.Count,
                Path.Combine(this.SaveFullPath, ControlOperations.RestoreSnapshotDirectoryName));
        }

        if (this.CheckPendingRestoreError() is { } pendingRestoreMsg)
        {
            // M1 / crash-restore block: never run realms on stale update files or an interrupted mid-restore state until rolled back or discarded.
            this.LastError = pendingRestoreMsg;
            this._downReason = "pending-restore";
            logger.LogWarning("{Message}", pendingRestoreMsg);
        }
        else
        {
            _ = Task.Run(async () =>
            {
                await this._lifecycleLock.WaitAsync(stopToken).ConfigureAwait(false);
                try
                {
                    if (this.IsRestoreInProgress || this._server is { HasExited: false } || this._intentionalStop || Volatile.Read(ref this._stopped) != 0)
                    {
                        return;
                    }

                    await this.LaunchUnlockedAsync(stopToken, openControlOnFailure: true).ConfigureAwait(false);
                }
                finally
                {
                    this._lifecycleLock.Release();
                }
            }, CancellationToken.None);
        }

        // Owner decision 7929136411 (i349): never auto-open a browser on first run or later runs.
        return Task.CompletedTask;
    }

    internal Func<string?, ILogger?, bool> OpenBrowserForTest { get; set; } = OpenBrowser;

    internal Func<bool>? IsConsoleWindowForTest { get; set; }

    internal bool ShouldOpenBrowserOnStart => false;

    internal bool IsConsoleWindow() =>
        this.IsConsoleWindowForTest?.Invoke()
        ?? (!options.HeadlessNoBrowser && !options.NoBrowser && InteractiveConsole && !Console.IsInputRedirected);

    internal static string BuildConsoleAdminUrl(string adminUrl, bool firstRun, string? hostToken)
    {
        var baseUrl = adminUrl.TrimEnd('/');
        if (!firstRun)
        {
            return $"{baseUrl}/server-control";
        }

        var url = $"{baseUrl}/create-host-account";
        return string.IsNullOrWhiteSpace(hostToken) ? url : $"{url}#host={hostToken.Trim()}";
    }

    internal static bool ShouldSuppressBrowserHeadless(string[] args, string? noBrowserEnv)
    {
        if (args.Any(arg => string.Equals(arg, "--service", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var env = noBrowserEnv?.Trim();
        return string.Equals(env, "1", StringComparison.Ordinal)
            || string.Equals(env, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(env, "yes", StringComparison.OrdinalIgnoreCase);
    }

    public async Task StartGameAsync(CancellationToken cancellationToken = default) =>
        await this.StartGameDetailedAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<(bool Ok, string? Error)> StartGameDetailedAsync(CancellationToken cancellationToken = default)
    {
        var outcome = await this.StartGameCoreAsync(cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    internal Task<RealmOperationOutcome> StartGameOutcomeAsync(CancellationToken cancellationToken = default) =>
        this.RunSlotTrackedOutcomeAsync("start", "host", "host", ct => this.StartGameCoreAsync(ct), cancellationToken);

    internal async Task<DetailedLifecycleOutcome> StartGameCoreAsync(CancellationToken cancellationToken = default)
    {
        if (this.CheckStartBlockedLifecycleFailure(finishesLoginRenames: true) is { } earlyBlocked)
        {
            this.LastError = earlyBlocked.Error;
            logger.LogWarning("{Message}", earlyBlocked.Error);
            return earlyBlocked;
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.CheckStartBlockedLifecycleFailure(finishesLoginRenames: true) is { } blockedOutcome)
            {
                // M1: never this version's game server on the database of the newer one it went back from, an installer's
                // Start either (nit a): the restore marks the save as back first (UpdateApplier.SaveRestored).
                this.LastError = blockedOutcome.Error;
                logger.LogWarning("{Message}", blockedOutcome.Error);
                return blockedOutcome;
            }

            var liveSettings = this.EffectiveHostSettings();
            var bootPlan = this.EvaluateBootAdmission(liveSettings);
            if (bootPlan.PermittedSeasons.Count == 0)
            {
                logger.LogWarning("Season admission refused starting servers: {Reason}", bootPlan.Decision.ReasonEn);
                return this.BuildAdmissionFailureOutcome(
                    bootPlan.Decision,
                    [HnmoSeasonInstance.SeasonSix, .. this._secondary.Where(s => s.Enabled()).Select(s => s.Season)],
                    bootPlan.UnknownProbeSeasons);
            }

            if (this.OverrideAdmissionServiceForTest is not null
                || GrandfatherSealStore.IsChecked(this.SaveFullPath)
                || bootPlan.UnknownProbeSeasons is { Count: > 0 }
                || bootPlan.Decision.ReasonKey == SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey)
            {
                this.ApplyUnpermittedBootDownReasons(bootPlan);
            }

            var allAlreadyUp = this.IsStandaloneSharedHostMode()
                ? this._server is { HasExited: false }
                    && this.AllRealmSlots().All(s => !s.Enabled() || !bootPlan.PermittedSeasons.Contains(s.Season) || s.Process is { HasExited: false })
                : (!bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix) || this._server is { HasExited: false })
                    && this._secondary.All(s => !s.Enabled() || !bootPlan.PermittedSeasons.Contains(s.Season) || s.Process is { HasExited: false });
            if (allAlreadyUp)
            {
                return DetailedLifecycleOutcome.Success();
            }

            Interlocked.Exchange(ref this._stopped, 0);
            this._intentionalStop = false;
            this._primaryIntentionalStop = false;
            this._serverZeroExitCount = 0;
            if (bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix)
                || this._downReason != SeasonAdmissionRules.GrandfatherProbeFailedDownReason)
            {
                this._downReason = null;
                this._lastPrimaryError = null;
            }
            CancellationTokenSource linked;
            lock (this._cancelGate)
            {
                if (this._allCancelWaiters > 0)
                {
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", "Cancelled because a stop was requested.", "Đã hủy vì có yêu cầu dừng.");
                }

                this._shutdownCts.Dispose();
                this._shutdownCts = new CancellationTokenSource();
                linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, cancellationToken);
            }

            using (linked)
            {
                return await this.LaunchDetailedUnlockedAsync(linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task StopGameAsync(CancellationToken cancellationToken = default) =>
        await this.StopGameDetailedAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<(bool Ok, string? Error)> StopGameDetailedAsync(CancellationToken cancellationToken = default)
    {
        var outcome = await this.StopGameCoreAsync(cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    internal async Task<RealmOperationOutcome> StopGameOutcomeAsync(CancellationToken cancellationToken = default)
    {
        var opId = this.NextOperationId();
        var outcome = await this.StopGameCoreAsync(cancellationToken).ConfigureAwait(false);
        var state = new ControlOperationState(opId, "stop", "host");
        state.Complete(outcome.Ok, outcome.Error, outcome.HttpStatusCode, outcome.MessageKey, outcome.MessageEn, outcome.MessageVi);
        this._operations[opId] = state;
        return ToRealmOperationOutcome(state.ToResult());
    }

    internal async Task<DetailedLifecycleOutcome> StopGameCoreAsync(CancellationToken cancellationToken = default)
    {
        this.BeginAllStopWait();
        var acquired = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            var report = await this.StopNowWithReportUnlockedAsync(stopDatabase: true, forRestart: false, cancellationToken).ConfigureAwait(false);
            if (report.Ok)
            {
                return DetailedLifecycleOutcome.Success();
            }

            var code = !report.AllRealmsExited ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
            var key = !report.AllRealmsExited ? "processStillRunning" : "gracefulStopFailed";
            var err = report.Error ?? "Failed to stop HNMO cleanly.";
            return DetailedLifecycleOutcome.Failure(code, key, err, err);
        }
        finally
        {
            this.EndAllStopWait();
            if (acquired)
            {
                this._lifecycleLock.Release();
            }
        }
    }

    public async Task RestartGameAsync(CancellationToken cancellationToken = default) =>
        await this.RestartGameDetailedAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<(bool Ok, string? Error)> RestartGameDetailedAsync(CancellationToken cancellationToken = default)
    {
        var outcome = await this.RestartGameCoreAsync(cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    internal Task<RealmOperationOutcome> RestartGameOutcomeAsync(CancellationToken cancellationToken = default) =>
        this.RunSlotTrackedOutcomeAsync("restart", "host", "host", ct => this.RestartGameCoreAsync(ct), cancellationToken);

    internal async Task<DetailedLifecycleOutcome> RestartGameCoreAsync(CancellationToken cancellationToken = default)
    {
        if (this.CheckStartBlockedLifecycleFailure(finishesLoginRenames: true) is { } earlyBlocked)
        {
            this.LastError = earlyBlocked.Error;
            logger.LogWarning("{Message}", earlyBlocked.Error);
            return earlyBlocked;
        }

        if (this.CheckShutdownBlocksRestartError() is { } shutdownErr)
        {
            this.LastError = shutdownErr;
            logger.LogWarning("{Message}", shutdownErr);
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "shutdownBlocked", shutdownErr, shutdownErr);
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.CheckStartBlockedLifecycleFailure(finishesLoginRenames: true) is { } blockedOutcome)
            {
                this.LastError = blockedOutcome.Error;
                logger.LogWarning("{Message}", blockedOutcome.Error);
                return blockedOutcome;
            }

            if (this.CheckShutdownBlocksRestartError() is { } lockedShutdownErr)
            {
                this.LastError = lockedShutdownErr;
                logger.LogWarning("{Message}", lockedShutdownErr);
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "shutdownBlocked", lockedShutdownErr, lockedShutdownErr);
            }

            var liveSettings = this.EffectiveHostSettings();
            var bootPlan = this.EvaluateBootAdmission(liveSettings);
            if (bootPlan.PermittedSeasons.Count == 0)
            {
                logger.LogWarning("Season admission refused restarting servers: {Reason}", bootPlan.Decision.ReasonEn);
                return this.BuildAdmissionFailureOutcome(
                    bootPlan.Decision,
                    [HnmoSeasonInstance.SeasonSix, .. this._secondary.Where(s => s.Enabled()).Select(s => s.Season)],
                    bootPlan.UnknownProbeSeasons);
            }

            if (this.OverrideAdmissionServiceForTest is not null
                || GrandfatherSealStore.IsChecked(this.SaveFullPath)
                || bootPlan.UnknownProbeSeasons is { Count: > 0 }
                || bootPlan.Decision.ReasonKey == SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey)
            {
                this.ApplyUnpermittedBootDownReasons(bootPlan);
            }

            if (!this.HasServerBinary())
            {
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi server game trong thư mục server.");
            }

            var hasUnblockedPermittedSeason = false;
            SeasonSwitchBlockDecision? restartFirstSwitchBlock = null;
            foreach (var permitted in bootPlan.PermittedSeasons)
            {
                var block = this.CheckSeasonSwitchStartBlocked(permitted);
                if (block.Blocked)
                {
                    restartFirstSwitchBlock ??= block;
                }
                else
                {
                    hasUnblockedPermittedSeason = true;
                }
            }

            if (!hasUnblockedPermittedSeason && restartFirstSwitchBlock is not null)
            {
                this.LastError = restartFirstSwitchBlock.MessageEn;
                logger.LogWarning("Refused restart-all before stopping running realms because every permitted season is blocked by Hub season switch: {Reason}", restartFirstSwitchBlock.MessageEn);
                return DetailedLifecycleOutcome.Failure(
                    StatusCodes.Status409Conflict,
                    restartFirstSwitchBlock.ReasonKey!,
                    restartFirstSwitchBlock.MessageEn!,
                    restartFirstSwitchBlock.MessageVi!,
                    $"{restartFirstSwitchBlock.MessageEn} / {restartFirstSwitchBlock.MessageVi}");
            }

            this._serverRestarting = true;
            foreach (var sec in this.AllTrackedSecondarySlots())
            {
                sec.Restarting = true;
            }

            try
            {
                var stopReport = await this.StopNowWithReportUnlockedAsync(stopDatabase: true, forRestart: true, cancellationToken).ConfigureAwait(false);
                var onlyAlreadyExitedFailures = !stopReport.Ok
                    && stopReport.AllRealmsExited
                    && stopReport.DatabaseStoppedOk
                    && stopReport.ForceKilledRealms.Count == 0
                    && stopReport.UnconfirmedRealms is { Count: > 0 } unconfirmed
                    && stopReport.AlreadyExitedRealms is { Count: > 0 } alreadyExited
                    && unconfirmed.Count == alreadyExited.Count
                    && unconfirmed.All(r => alreadyExited.Contains(r, StringComparer.OrdinalIgnoreCase));
                if (!stopReport.Ok && !onlyAlreadyExitedFailures)
                {
                    var code = !stopReport.AllRealmsExited ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
                    var key = !stopReport.AllRealmsExited ? "processStillRunning" : "gracefulStopFailed";
                    return DetailedLifecycleOutcome.Failure(code, key, stopReport.Error ?? "Failed to stop servers cleanly.", stopReport.Error);
                }

                if (onlyAlreadyExitedFailures)
                {
                    var alreadyExitedNames = string.Join(", ", stopReport.AlreadyExitedRealms!);
                    logger.LogWarning(
                        "Proceeding with restart-all after realm(s) ({Names}) had already exited without confirming saved player progress (realmsSaved=false).",
                        alreadyExitedNames);
                }

                Interlocked.Exchange(ref this._stopped, 0);
                this._intentionalStop = false;
                this._primaryIntentionalStop = false;
                this._serverZeroExitCount = 0;
                this._downReason = null;
                this._lastPrimaryError = null;
                CancellationTokenSource linked;
                lock (this._cancelGate)
                {
                    this._shutdownCts.Dispose();
                    this._shutdownCts = new CancellationTokenSource();
                    linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, cancellationToken);
                }

                using (linked)
                {
                    var launchOutcome = await this.LaunchDetailedUnlockedAsync(linked.Token).ConfigureAwait(false);
                    if (onlyAlreadyExitedFailures && launchOutcome.Ok)
                    {
                        var alreadyExitedNames = string.Join(", ", stopReport.AlreadyExitedRealms!);
                        return launchOutcome with
                        {
                            MessageKey = "restartedWithoutSaveConfirmation",
                            MessageEn = $"HNMO restarted; server(s) ({alreadyExitedNames}) had already exited without confirming saved player progress.",
                            MessageVi = $"HNMO đã khởi động lại; các server ({alreadyExitedNames}) đã thoát trước đó mà chưa xác nhận lưu người chơi.",
                        };
                    }

                    return launchOutcome;
                }
            }
            finally
            {
                this._serverRestarting = false;
                foreach (var sec in this.AllTrackedSecondarySlots())
                {
                    sec.Restarting = false;
                }
            }
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <summary>
    /// Saves the players and stops the seasons as soon as this program is asked to end (a service, Ctrl+C, the computer
    /// shuts down). <see cref="StopAsync"/> alone is too late: before it, the web server waits until every open game page
    /// is closed, and the players only leave when their season ends. That used up all the time a service gets.
    /// </summary>
    private void StopWhenTheHostStops()
        => lifetime.ApplicationStopping.Register(() => _ = Task.Run(() => this.StopAsync(CancellationToken.None)));

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var outcome = await this.RequestShutdownStopAsync(cancellationToken).ConfigureAwait(false);
        if (!outcome.Ok)
        {
            logger.LogWarning("Shutdown completed with errors: {Error}", outcome.Error);
        }
    }

    public void RequestShutdownStop() => this.StopNowSync();

    /// <summary>The next stop is for an update, which starts HNMO again.</summary>
    internal void MarkStopForUpdate() => this._startsAgainAfterStop = true;

    internal Task<ShutdownOutcome> RequestShutdownStopAsync(CancellationToken cancellationToken = default)
    {
        lock (this._shutdownSyncGate)
        {
            var epoch = Interlocked.Read(ref this._lifecycleEpoch);
            if (this._activeShutdownTask is { } existing && !existing.IsCompleted)
            {
                return existing;
            }

            if (this._lastShutdownEpoch == epoch && this._lastShutdown is { } last)
            {
                var stillUp = this.AnyRealmProcessRunning() || !last.DatabaseStopped;
                if (!stillUp)
                {
                    return Task.FromResult(last);
                }
            }

            var task = this.ExecuteShutdownStopAsync(epoch, cancellationToken);
            this._activeShutdownTask = task;
            return task;
        }
    }

    private async Task<ShutdownOutcome> ExecuteShutdownStopAsync(long epoch, CancellationToken cancellationToken)
    {
        var opState = this.CreateControlOperation("shutdown");
        this.BeginAllStopWait();
        var acquired = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            epoch = Interlocked.Read(ref this._lifecycleEpoch);

            if (this._lastShutdownEpoch == epoch
                && this._lastShutdown is { } existing
                && !this.AnyRealmProcessRunning()
                && existing.DatabaseStopped)
            {
                opState.Complete(existing.Ok, existing.Error);
                return existing;
            }

            this._intentionalStop = true;
            this._primaryIntentionalStop = true;
            this._downReason = "stopped";
            Interlocked.Exchange(ref this._stopped, 1);

            var report = await this.StopNowWithReportUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
            var outcome = this.RecordShutdownOutcome(report, epoch);
            opState.Complete(outcome.Ok, outcome.Error);
            return outcome;
        }
        catch (OperationCanceledException)
        {
            this.StopNowSync();
            var fallback = this._lastShutdown ?? BuildShutdownOutcome(new StopAllReport(
                false,
                !this.AnyRealmProcessRunning(),
                !this._databaseStarted,
                [],
                "Shutdown wait was cancelled before graceful stop finished. / Yêu cầu tắt đã bị huỷ trước khi hoàn tất lưu và dừng.",
                RealmsSaved: false));
            opState.Complete(fallback.Ok, fallback.Error);
            return fallback;
        }
        catch (Exception ex)
        {
            var report = new StopAllReport(false, !this.AnyRealmProcessRunning(), !this._databaseStarted, [], ex.Message, RealmsSaved: false);
            var outcome = this.RecordShutdownOutcome(report, epoch);
            opState.Complete(false, outcome.Error);
            return outcome;
        }
        finally
        {
            this.EndAllStopWait();
            if (acquired)
            {
                this._lifecycleLock.Release();
            }
        }
    }

    // Synchronous emergency fallback when the OS closes the window / raises SIGHUP / AppDomain.ProcessExit.
    // On Windows in plain console-window mode, close/logoff only allows ~5 s before forced termination;
    // prefer "Stop HNMO" or Windows service mode (--service) for full graceful save time.
    private void StopNowSync()
    {
        var epoch = Interlocked.Read(ref this._lifecycleEpoch);
        this.BeginAllStopWait();
        var restoreActiveAtEntry = this.IsRestoreInProgress || IsAnyRestoreInProgress;
        var acquired = false;
        try
        {
            acquired = this._lifecycleLock.Wait(restoreActiveAtEntry ? TimeSpan.FromMilliseconds(50) : GracefulStopTimeout + TimeSpan.FromSeconds(2));
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            this._intentionalStop = true;
            this._primaryIntentionalStop = true;
            this._downReason = "stopped";
            var alreadyStopped = Interlocked.Exchange(ref this._stopped, 1) == 1;
            var pgRunning = this._databaseStarted || File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid"));
            if (alreadyStopped && !this.AnyRealmProcessRunning() && !pgRunning)
            {
                return;
            }

            var allRealmsExited = true;
            var realmsExitedCount = 0;
            var forceKilledRealms = new List<string>();
            var unconfirmedRealms = new List<string>();
            var failures = new List<string>();
            var primaryLabel = this.IsStandaloneSharedHostMode() ? "Shared Host" : "Season 6.3";

            try
            {
                if (this._server is { HasExited: false } proc)
                {
                    logger.LogInformation("Stopping the game server...");
                    forceKilledRealms.Add(primaryLabel);
                    unconfirmedRealms.Add(primaryLabel);
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(5000);
                    if (!proc.HasExited)
                    {
                        allRealmsExited = false;
                        failures.Add($"{primaryLabel} remained running during emergency stop.");
                    }
                    else
                    {
                        realmsExitedCount++;
                    }
                }
                else if (this._server is { HasExited: true } exitedPrimary)
                {
                    realmsExitedCount++;
                    unconfirmedRealms.Add(primaryLabel);
                    var reason = BuildAlreadyExitedReason(primaryLabel, exitedPrimary, emergencyStop: true);
                    logger.LogWarning("{Reason}", reason);
                    failures.Add(reason);
                }

                if (this._server is null or { HasExited: true })
                {
                    Interlocked.Increment(ref this._serverGeneration);
                    this._server = null;
                    this._serverShutdownToken = null;
                    if (File.Exists(this.ServerPidFile))
                    {
                        File.Delete(this.ServerPidFile);
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                allRealmsExited = allRealmsExited && this._server is not { HasExited: false };
                if (!unconfirmedRealms.Contains(primaryLabel, StringComparer.Ordinal))
                {
                    unconfirmedRealms.Add(primaryLabel);
                }

                failures.Add($"{primaryLabel} stop failed: {ex.Message}");
                logger.LogWarning(ex, "The game server didn't stop cleanly.");
            }

            foreach (var secondary in this.AllTrackedSecondarySlots())
            {
                secondary.IntentionalStop = true;
                secondary.DownReason = "stopped";
                CancelSecondaryStart(secondary);
                try
                {
                    if (secondary.Process is { HasExited: false } secProc)
                    {
                        forceKilledRealms.Add(secondary.Name);
                        unconfirmedRealms.Add(secondary.Name);
                        secProc.Kill(entireProcessTree: true);
                        secProc.WaitForExit(5000);
                        if (!secProc.HasExited)
                        {
                            allRealmsExited = false;
                            failures.Add($"{secondary.Name} remained running during emergency stop.");
                        }
                        else
                        {
                            realmsExitedCount++;
                        }
                    }
                    else if (secondary.Process is { HasExited: true } exitedSecondary)
                    {
                        realmsExitedCount++;
                        unconfirmedRealms.Add(secondary.Name);
                        var reason = BuildAlreadyExitedReason(secondary.Name, exitedSecondary, emergencyStop: true);
                        logger.LogWarning("{Reason}", reason);
                        failures.Add(reason);
                    }

                    if (secondary.Process is null or { HasExited: true })
                    {
                        Interlocked.Increment(ref secondary.Generation);
                        secondary.Process = null;
                        secondary.ShutdownToken = null;
                        var pidFile = this.SecondaryPidFile(secondary.Season);
                        if (File.Exists(pidFile))
                        {
                            File.Delete(pidFile);
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    allRealmsExited = allRealmsExited && secondary.Process is not { HasExited: false };
                    if (!unconfirmedRealms.Contains(secondary.Name, StringComparer.Ordinal))
                    {
                        unconfirmedRealms.Add(secondary.Name);
                    }

                    failures.Add($"{secondary.Name} stop failed: {ex.Message}");
                    logger.LogWarning(ex, "The {Name} game server didn't stop cleanly.", secondary.Name);
                }
                finally
                {
                    secondary.Log?.Dispose();
                    secondary.Log = null;
                }
            }

            this._serverLogWriter?.Dispose();
            this._serverLogWriter = null;

            var databaseStoppedOk = true;
            if (this._databaseStarted || File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid")))
            {
                var alivePrimary = this._server is { HasExited: false };
                var aliveSecondary = this.AllTrackedSecondarySlots().FirstOrDefault(s => s.Process is { HasExited: false });
                if (this.IsRestoreInProgress || IsAnyRestoreInProgress)
                {
                    databaseStoppedOk = false;
                    logger.LogWarning("Keeping PostgreSQL running during emergency stop because a backup or snapshot restore is in progress.");
                    failures.Add("Kept PostgreSQL running because a restore is in progress. / Vẫn giữ PostgreSQL chạy vì quá trình khôi phục đang diễn ra.");
                }
                else if (alivePrimary || aliveSecondary is not null)
                {
                    allRealmsExited = false;
                    databaseStoppedOk = false;
                    var who = alivePrimary ? primaryLabel : aliveSecondary!.Name;
                    logger.LogWarning("Keeping PostgreSQL running because a game server process is still alive ({Process}).", who);
                    failures.Add($"Kept PostgreSQL running because {who} remained alive. / Vẫn giữ PostgreSQL chạy vì {who} chưa dừng.");
                }
                else if (File.Exists(this.PostgresToolFile("pg_ctl")))
                {
                    logger.LogInformation("Stopping the database...");
                    var (dbOk, dbErr) = this.StopDatabase("fast");
                    if (!dbOk)
                    {
                        databaseStoppedOk = false;
                        failures.Add(dbErr ?? "Failed to stop PostgreSQL.");
                    }
                }
                else
                {
                    this._databaseStarted = false;
                }
            }

            if (forceKilledRealms.Count > 0)
            {
                var killedNames = string.Join(", ", forceKilledRealms);
                failures.Insert(0, $"Force-killed server(s) ({killedNames}) — unsaved player progress may have been lost. / Đã buộc dừng server ({killedNames}) — dữ liệu người chơi chưa lưu có thể bị mất.");
            }

            var combinedError = failures.Count > 0 ? string.Join(" ", failures) : null;
            if (combinedError is not null)
            {
                this.LastError = combinedError;
            }

            var realmsSaved = allRealmsExited && forceKilledRealms.Count == 0 && unconfirmedRealms.Count == 0;
            this.RecordShutdownOutcome(
                new StopAllReport(
                    failures.Count == 0,
                    allRealmsExited,
                    databaseStoppedOk,
                    forceKilledRealms,
                    combinedError,
                    realmsSaved,
                    RealmsSavedCount: 0,
                    RealmsExitedCount: realmsExitedCount,
                    UnconfirmedRealms: unconfirmedRealms),
                epoch);

            this._closeWindow?.Dispose();
        }
        finally
        {
            this.EndAllStopWait();
            if (acquired)
            {
                this._lifecycleLock.Release();
            }
        }
    }

    private async Task<(bool Ok, string? Error)> StopNowUnlockedAsync(bool stopDatabase, bool forRestart, CancellationToken cancellationToken)
    {
        var isShutdownStop = stopDatabase && !forRestart && (this._intentionalStop || this._activeShutdownTask is { IsCompleted: false });
        var epoch = Interlocked.Read(ref this._lifecycleEpoch);
        var report = await this.StopNowWithReportUnlockedAsync(stopDatabase, forRestart, cancellationToken).ConfigureAwait(false);
        if (isShutdownStop)
        {
            this.RecordShutdownOutcome(report, epoch);
        }

        return (report.Ok, report.Error);
    }

    /// <summary>Stops everything for a restore, which starts HNMO again afterwards.</summary>
    private async Task<StopAllReport> StopForRestoreUnlockedAsync()
    {
        this._startsAgainAfterStop = true;
        try
        {
            return await this.StopNowWithReportUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            this._startsAgainAfterStop = false;
        }
    }

    private async Task<StopAllReport> StopNowWithReportUnlockedAsync(bool stopDatabase, bool forRestart, CancellationToken cancellationToken)
    {
        this._intentionalStop = true;
        this._primaryIntentionalStop = true;
        this._downReason = forRestart ? "restarting" : "stopped";
        this.CancelAllStarts();
        Interlocked.Exchange(ref this._stopped, 1);

        var failures = new List<string>();
        var forceKilledRealms = new List<string>();
        var unconfirmedRealms = new List<string>();
        var stillStartingRealms = new List<string>();
        var alreadyExitedRealms = new List<string>();
        var allRealmsExited = true;
        var realmsSaved = true;
        var realmsSavedCount = 0;
        var realmsExitedCount = 0;
        var databaseStoppedOk = true;

        var standalone = this.IsStandaloneSharedHostMode();
        var primaryLabel = standalone ? "Shared Host" : "Season 6.3";
        var primaryHadProcess = this._server is not null;
        var secondaryTargets = this.AllTrackedSecondarySlots()
            .Select(secondary => (Secondary: secondary, HadProcess: secondary.Process is not null))
            .ToArray();
        StopOutcome primaryOutcome;
        (SecondaryProgram Secondary, bool HadProcess, StopOutcome Outcome)[] secondaryOutcomes;
        if (standalone)
        {
            // Stop realm child processes before Shared Host so they unregister cleanly.
            var secondaryTasks = secondaryTargets
                .Select(async target => (target.Secondary, target.HadProcess, Outcome: await this.StopSecondaryUnlockedAsync(target.Secondary, forRestart, cancellationToken).ConfigureAwait(false)))
                .ToArray();
            secondaryOutcomes = await Task.WhenAll(secondaryTasks).ConfigureAwait(false);
            primaryOutcome = await this.StopPrimaryUnlockedAsync(forRestart, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var primaryTask = this.StopPrimaryUnlockedAsync(forRestart, cancellationToken);
            var secondaryTasks = secondaryTargets
                .Select(async target => (target.Secondary, target.HadProcess, Outcome: await this.StopSecondaryUnlockedAsync(target.Secondary, forRestart, cancellationToken).ConfigureAwait(false)))
                .ToArray();

            primaryOutcome = await primaryTask.ConfigureAwait(false);
            secondaryOutcomes = await Task.WhenAll(secondaryTasks).ConfigureAwait(false);
        }

        void RecordOutcome(string realmName, bool hadProcess, StopOutcome outcome)
        {
            if (!outcome.ProcessExited)
            {
                allRealmsExited = false;
            }
            else if (hadProcess)
            {
                realmsExitedCount++;
            }

            if (outcome.WasForceKilled)
            {
                forceKilledRealms.Add(realmName);
            }

            if (outcome.AlreadyExited)
            {
                alreadyExitedRealms.Add(realmName);
            }

            if (outcome.StillStarting)
            {
                stillStartingRealms.Add(realmName);
            }

            if (!outcome.ProcessExited || !outcome.GracefulSaveCommitted)
            {
                realmsSaved = false;
                unconfirmedRealms.Add(realmName);
                failures.Add(outcome.FailureReason ?? $"{realmName} did not stop gracefully.");
            }
            else if (hadProcess)
            {
                realmsSavedCount++;
            }
        }

        RecordOutcome(primaryLabel, primaryHadProcess, primaryOutcome);

        foreach (var (secondary, hadProcess, secOutcome) in secondaryOutcomes)
        {
            RecordOutcome(secondary.Name, hadProcess, secOutcome);
        }

        if (stopDatabase && (this._databaseStarted || File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid"))))
        {
            var alivePrimary = this._server is { HasExited: false };
            var aliveSecondary = this.AllTrackedSecondarySlots().FirstOrDefault(s => s.Process is { HasExited: false });
            if (alivePrimary || aliveSecondary is not null)
            {
                allRealmsExited = false;
                databaseStoppedOk = false;
                var who = alivePrimary ? primaryLabel : aliveSecondary!.Name;
                logger.LogWarning("Keeping PostgreSQL running because a game server process is still alive ({Process}).", who);
                failures.Add($"Kept PostgreSQL running because {who} remained alive. / Vẫn giữ PostgreSQL chạy vì {who} chưa dừng.");
            }
            else if (File.Exists(this.PostgresToolFile("pg_ctl")))
            {
                logger.LogInformation("Stopping the database...");
                var (dbOk, dbErr) = this.StopDatabase("fast");
                if (!dbOk)
                {
                    databaseStoppedOk = false;
                    failures.Add(dbErr ?? "Failed to stop PostgreSQL.");
                }
            }
            else
            {
                this._databaseStarted = false;
            }
        }

        if (!forRestart)
        {
            this._closeWindow?.Dispose();
        }

        if (forceKilledRealms.Count > 0)
        {
            realmsSaved = false;
            var forceKilledWithPlayers = forceKilledRealms
                .Where(n => !stillStartingRealms.Contains(n, StringComparer.Ordinal))
                .ToArray();
            if (forceKilledWithPlayers.Length > 0)
            {
                var killedNames = string.Join(", ", forceKilledWithPlayers);
                failures.Insert(
                    0,
                    $"Force-killed server(s) ({killedNames}) — unsaved player progress may have been lost. / Đã buộc dừng server ({killedNames}) — dữ liệu người chơi chưa lưu có thể bị mất.");
            }
        }

        if (failures.Count > 0)
        {
            if (stillStartingRealms.Count > 0)
            {
                logger.LogWarning(
                    "Shutdown realm summary: saved={Saved}, exited={Exited}, unconfirmed={Unconfirmed} ({UnconfirmedNames}), forceKilled={ForceKilled}, stillStarting={StillStarting}.",
                    realmsSavedCount,
                    realmsExitedCount,
                    unconfirmedRealms.Count,
                    unconfirmedRealms.Count > 0 ? string.Join(", ", unconfirmedRealms) : "none",
                    forceKilledRealms.Count,
                    stillStartingRealms.Count);
            }
            else
            {
                logger.LogWarning(
                    "Shutdown realm summary: saved={Saved}, exited={Exited}, unconfirmed={Unconfirmed} ({UnconfirmedNames}), forceKilled={ForceKilled}.",
                    realmsSavedCount,
                    realmsExitedCount,
                    unconfirmedRealms.Count,
                    unconfirmedRealms.Count > 0 ? string.Join(", ", unconfirmedRealms) : "none",
                    forceKilledRealms.Count);
            }

            var combined = string.Join(" ", failures);
            this.LastError = combined;
            return new StopAllReport(false, allRealmsExited, databaseStoppedOk, forceKilledRealms, combined, realmsSaved, realmsSavedCount, realmsExitedCount, unconfirmedRealms, alreadyExitedRealms, stillStartingRealms);
        }

        if (realmsExitedCount > 0)
        {
            if (stillStartingRealms.Count > 0)
            {
                logger.LogInformation(
                    "Shutdown realm summary: saved={Saved}, exited={Exited}, unconfirmed=0, forceKilled=0, stillStarting={StillStarting}.",
                    realmsSavedCount,
                    realmsExitedCount,
                    stillStartingRealms.Count);
            }
            else
            {
                logger.LogInformation(
                    "Shutdown realm summary: saved={Saved}, exited={Exited}, unconfirmed=0, forceKilled=0.",
                    realmsSavedCount,
                    realmsExitedCount);
            }
        }

        return new StopAllReport(true, allRealmsExited, databaseStoppedOk, forceKilledRealms, null, realmsSaved, realmsSavedCount, realmsExitedCount, unconfirmedRealms, alreadyExitedRealms, stillStartingRealms);
    }

    private ShutdownOutcome RecordShutdownOutcome(StopAllReport report, long epoch)
    {
        lock (this._shutdownSyncGate)
        {
            if (this._lastShutdownEpoch == epoch && this._lastShutdown is { } existing)
            {
                var incomingHasRealmWork = HasRealmShutdownWork(report);
                var existingHasRealmWork = HasRealmShutdownWork(existing);
                if (!incomingHasRealmWork && existingHasRealmWork)
                {
                    if (report.DatabaseStoppedOk || !existing.DatabaseStopped)
                    {
                        return existing;
                    }

                    // Keep the first stop's realm counts/lists while surfacing a new PostgreSQL stop failure.
                    var mergedError = string.IsNullOrWhiteSpace(existing.Error)
                        ? report.Error
                        : string.IsNullOrWhiteSpace(report.Error) ? existing.Error : $"{existing.Error} {report.Error}";
                    var merged = BuildShutdownOutcome(new StopAllReport(
                        Ok: false,
                        AllRealmsExited: existing.AllRealmsExited,
                        DatabaseStoppedOk: false,
                        ForceKilledRealms: existing.ForceKilledRealms,
                        Error: mergedError,
                        RealmsSaved: existing.RealmsSaved,
                        RealmsSavedCount: existing.RealmsSavedCount,
                        RealmsExitedCount: existing.RealmsExitedCount,
                        UnconfirmedRealms: existing.UnconfirmedRealms,
                        StillStartingRealms: existing.StillStartingRealms));
                    this._lastShutdown = merged;
                    WriteLastShutdownFile(this.SaveFullPath, merged, logger);
                    return merged;
                }

                if (!incomingHasRealmWork && !existingHasRealmWork && report.Ok && !existing.Ok)
                {
                    return existing;
                }
            }

            var outcome = BuildShutdownOutcome(report);
            this._lastShutdown = outcome;
            this._lastShutdownEpoch = epoch;
            WriteLastShutdownFile(this.SaveFullPath, outcome, logger);
            return outcome;
        }
    }

    private static bool HasRealmShutdownWork(StopAllReport report) =>
        report.RealmsSavedCount > 0
        || report.RealmsExitedCount > 0
        || report.ForceKilledRealms.Count > 0
        || report.UnconfirmedRealms is { Count: > 0 }
        || report.StillStartingRealms is { Count: > 0 }
        || !report.AllRealmsExited;

    private static bool HasRealmShutdownWork(ShutdownOutcome outcome) =>
        outcome.RealmsSavedCount > 0
        || outcome.RealmsExitedCount > 0
        || outcome.ForceKilledRealms.Count > 0
        || outcome.UnconfirmedRealms is { Count: > 0 }
        || outcome.StillStartingRealms is { Count: > 0 }
        || !outcome.AllRealmsExited;

    internal static ShutdownOutcome CreateNoLauncherShutdownOutcome() =>
        BuildShutdownOutcome(new StopAllReport(true, true, true, [], null, RealmsSaved: true));

    internal static ShutdownOutcome BuildShutdownOutcome(StopAllReport report)
    {
        var unconfirmed = report.UnconfirmedRealms ?? [];
        var stillStarting = report.StillStartingRealms ?? [];
        var isClean = report.Ok
            && report.RealmsSaved
            && report.AllRealmsExited
            && report.DatabaseStoppedOk
            && report.ForceKilledRealms.Count == 0
            && unconfirmed.Count == 0
            && stillStarting.Count == 0;
        if (isClean)
        {
            return new ShutdownOutcome(
                Ok: true,
                State: "done",
                RealmsSaved: true,
                AllRealmsExited: true,
                DatabaseStopped: true,
                ForceKilledRealms: report.ForceKilledRealms,
                Error: null,
                SummaryEn: "HNMO stopped cleanly: all seasons saved players and PostgreSQL stopped.",
                SummaryVi: "HNMO đã tắt an toàn: tất cả server đã lưu người chơi và PostgreSQL đã dừng.",
                CompletedUtc: DateTimeOffset.UtcNow,
                RealmsSavedCount: report.RealmsSavedCount,
                RealmsExitedCount: report.RealmsExitedCount,
                UnconfirmedRealms: unconfirmed,
                StillStartingRealms: stillStarting);
        }

        var stillStartingSet = new HashSet<string>(stillStarting, StringComparer.Ordinal);
        var enParts = new List<string>();
        var viParts = new List<string>();
        if (!report.AllRealmsExited)
        {
            var runningList = unconfirmed.Count > 0 ? $" ({string.Join(", ", unconfirmed)})" : string.Empty;
            enParts.Add($"One or more servers stayed running during shutdown{runningList}.");
            viParts.Add($"Một hoặc nhiều server vẫn đang chạy khi tắt{runningList}.");
        }

        var killedWithPlayers = report.ForceKilledRealms
            .Where(n => !stillStartingSet.Contains(n))
            .ToArray();
        if (killedWithPlayers.Length > 0)
        {
            var killed = string.Join(", ", killedWithPlayers);
            enParts.Add($"Force-killed server(s) ({killed}) — unsaved player progress may have been lost.");
            viParts.Add($"Đã buộc dừng server ({killed}) — dữ liệu người chơi chưa lưu có thể bị mất.");
        }

        var otherUnconfirmed = unconfirmed
            .Where(n => !report.ForceKilledRealms.Contains(n, StringComparer.Ordinal) && !stillStartingSet.Contains(n))
            .ToArray();
        if ((!report.RealmsSaved || unconfirmed.Count > 0)
            && (otherUnconfirmed.Length > 0 || (stillStarting.Count == 0 && report.AllRealmsExited && killedWithPlayers.Length == 0)))
        {
            var listToShow = otherUnconfirmed.Length > 0 ? otherUnconfirmed : [.. unconfirmed];
            var unconfirmedList = listToShow.Length > 0 ? $" ({string.Join(", ", listToShow)})" : string.Empty;
            enParts.Add($"One or more servers exited without confirming saved player progress{unconfirmedList}.");
            viParts.Add($"Một hoặc nhiều server đã thoát nhưng chưa xác nhận lưu người chơi{unconfirmedList}.");
        }

        if (stillStarting.Count > 0)
        {
            var names = string.Join(", ", stillStarting);
            var verb = stillStarting.Count == 1 ? "was" : "were";
            enParts.Add($"{names} {verb} still starting, no players; stopping may have cut off database preparation.");
            viParts.Add($"{names} đang khởi động, chưa có người chơi; quá trình chuẩn bị dữ liệu có thể đã bị gián đoạn.");
        }

        if (!report.DatabaseStoppedOk)
        {
            enParts.Add("PostgreSQL did not stop cleanly.");
            viParts.Add("PostgreSQL chưa dừng an toàn.");
        }

        if (enParts.Count == 0 && !string.IsNullOrWhiteSpace(report.Error))
        {
            enParts.Add(report.Error);
            viParts.Add(report.Error);
        }

        return new ShutdownOutcome(
            Ok: false,
            State: "failed",
            RealmsSaved: report.RealmsSaved && report.AllRealmsExited && report.ForceKilledRealms.Count == 0 && unconfirmed.Count == 0 && stillStarting.Count == 0,
            AllRealmsExited: report.AllRealmsExited,
            DatabaseStopped: report.DatabaseStoppedOk,
            ForceKilledRealms: report.ForceKilledRealms,
            Error: report.Error,
            SummaryEn: string.Join(" ", enParts),
            SummaryVi: string.Join(" ", viParts),
            CompletedUtc: DateTimeOffset.UtcNow,
            RealmsSavedCount: report.RealmsSavedCount,
            RealmsExitedCount: report.RealmsExitedCount,
            UnconfirmedRealms: unconfirmed,
            StillStartingRealms: stillStarting);
    }

    internal static ShutdownOutcome? TryReadLastShutdown(string saveDir)
    {
        try
        {
            var path = Path.Combine(saveDir, LastShutdownFileName);
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<ShutdownOutcome>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void WriteLastShutdownFile(string saveDir, ShutdownOutcome outcome, ILogger? log)
    {
        try
        {
            Directory.CreateDirectory(saveDir);
            var target = Path.Combine(saveDir, LastShutdownFileName);
            var temp = Path.Combine(saveDir, $"{LastShutdownFileName}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temp, JsonSerializer.Serialize(outcome, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.LogWarning(ex, "Could not write {File}.", LastShutdownFileName);
        }
    }

    private async Task<StopOutcome> StopPrimaryUnlockedAsync(
        bool forRestart,
        CancellationToken cancellationToken,
        bool allowForceKill = true,
        SeasonSwitchEntry? emergencySwitch = null,
        bool sendEmergencyNotice = true)
    {
        var prevIntentionalStop = this._primaryIntentionalStop;
        var prevDownReason = this._downReason;
        this._primaryIntentionalStop = true;
        this._downReason = forRestart ? "restarting" : "stopped";
        this.CancelPrimaryStart();

        var outcome = await this.StopProcessGracefullyAsync(
            this._server,
            this.IsStandaloneSharedHostMode() ? "Shared Host" : "Season 6.3",
            this.IsStandaloneSharedHostMode() ? this.SharedHostAdminUrl() : this.SeasonSixAdminUrl(),
            this._serverShutdownToken,
            forRestart || this._startsAgainAfterStop,
            () => this.ResetPrimaryWebReadiness(forRestart ? "restarting" : "stopping"),
            cancellationToken,
            allowForceKill,
            emergencySwitch,
            sendEmergencyNotice).ConfigureAwait(false);

        if (outcome.ProcessExited)
        {
            Interlocked.Increment(ref this._serverGeneration);
            this._server = null;
            this._serverShutdownToken = null;
            try
            {
                if (File.Exists(this.ServerPidFile))
                {
                    File.Delete(this.ServerPidFile);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            this._serverLogWriter?.Dispose();
            this._serverLogWriter = null;
            if (!outcome.GracefulSaveCommitted)
            {
                this._downReason = "stop-failed";
                this._lastPrimaryError = outcome.FailureReason;
                this.LastError = outcome.FailureReason;
            }
        }
        else
        {
            this._primaryIntentionalStop = prevIntentionalStop;
            this._downReason = prevDownReason;
            this._lastPrimaryError = outcome.FailureReason;
            this.LastError = outcome.FailureReason;
        }

        return outcome;
    }

    private async Task<StopOutcome> StopSecondaryUnlockedAsync(
        SecondaryProgram secondary,
        bool forRestart,
        CancellationToken cancellationToken,
        bool allowForceKill = true,
        SeasonSwitchEntry? emergencySwitch = null,
        bool sendEmergencyNotice = true)
    {
        var prevIntentionalStop = secondary.IntentionalStop;
        var prevDownReason = secondary.DownReason;
        secondary.IntentionalStop = true;
        secondary.DownReason = forRestart ? "restarting" : "stopped";
        CancelSecondaryStart(secondary);

        var outcome = await this.StopProcessGracefullyAsync(
            secondary.Process,
            secondary.Name,
            secondary.AdminUrl(),
            secondary.ShutdownToken,
            forRestart || this._startsAgainAfterStop,
            () => this.WebReadiness?.Reset(secondary.Season, forRestart ? "restarting" : "stopping"),
            cancellationToken,
            allowForceKill,
            emergencySwitch,
            sendEmergencyNotice).ConfigureAwait(false);

        if (outcome.ProcessExited)
        {
            Interlocked.Increment(ref secondary.Generation);
            secondary.Process = null;
            secondary.ShutdownToken = null;
            try
            {
                var pidFile = this.SecondaryPidFile(secondary.Season);
                if (File.Exists(pidFile))
                {
                    File.Delete(pidFile);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            secondary.Log?.Dispose();
            secondary.Log = null;
            if (!outcome.GracefulSaveCommitted)
            {
                secondary.DownReason = "stop-failed";
                secondary.LastError = outcome.FailureReason;
            }
        }
        else
        {
            // Keep crash auto-restart semantics accurate while the hung process remains alive.
            secondary.IntentionalStop = prevIntentionalStop;
            secondary.DownReason = prevDownReason;
            secondary.LastError = outcome.FailureReason;
        }

        return outcome;
    }

    private async Task<StopOutcome> StopProcessGracefullyAsync(
        Process? process,
        string name,
        string adminUrl,
        string? shutdownToken,
        bool startsAgain,
        Action resetReadiness,
        CancellationToken cancellationToken,
        bool allowForceKill = true,
        SeasonSwitchEntry? emergencySwitch = null,
        bool sendEmergencyNotice = true)
    {
        resetReadiness();
        if (process is null)
        {
            return new StopOutcome(ProcessExited: true, GracefulSaveCommitted: true, FailureReason: null);
        }

        if (process.HasExited)
        {
            try
            {
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
            }

            var alreadyExitedReason = BuildAlreadyExitedReason(name, process, emergencyStop: false);
            logger.LogWarning("{Reason}", alreadyExitedReason);
            return new StopOutcome(
                ProcessExited: true,
                GracefulSaveCommitted: false,
                FailureReason: alreadyExitedReason,
                WasForceKilled: false,
                AlreadyExited: true);
        }

        logger.LogInformation("Saving players and stopping {Name} gracefully...", name);
        var adminBase = adminUrl.TrimEnd('/');
        var saveTimeout = GracefulSaveTimeout;
        string? failureReason = null;
        string? saveNoticeNonFatalFailure = null;
        var sawStartingHeader = false;
        var shutdownAccepted = false;
        int? shutdownSavedCount = null;

        HttpRequestMessage CreateLegacyNoticeRequest()
        {
            object noticeBody = emergencySwitch is null
                ? new { minutesLeft = 0, savePlayers = true }
                : new { minutesLeft = (int?)null, savePlayers = true, log = $"Hub emergency stop ({emergencySwitch.Season}): {emergencySwitch.ReasonEn}" };
            var req = new HttpRequestMessage(HttpMethod.Post, $"{adminBase}{LauncherHostUpdateActions.NoticePath}")
            {
                Content = new StringContent(JsonSerializer.Serialize(noticeBody), Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
            return req;
        }

        // Hub emergency stop (i335): tell players in-game (EN + VI) BEFORE the save, then follow the normal
        // save-first graceful path below. A failed notice never blocks the save or the graceful stop.
        if (sendEmergencyNotice && emergencySwitch is not null && options.HostSetupToken.Length > 0)
        {
            var (noticeEn, noticeVi) = SeasonSwitchEvaluator.FormatEmergencyInGameNotices(emergencySwitch);
            foreach (var msg in new[] { noticeEn, noticeVi })
            {
                try
                {
                    using var msgReq = new HttpRequestMessage(HttpMethod.Post, $"{adminBase}/api/internal/host-window/message")
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { message = msg }), Encoding.UTF8, "application/json"),
                    };
                    msgReq.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                    using var msgResp = await GracefulShutdownClient.SendAsync(msgReq, cancellationToken).ConfigureAwait(false);
                    if (!msgResp.IsSuccessStatusCode)
                    {
                        logger.LogWarning("{Name} emergency-stop in-game notice returned HTTP {StatusCode}.", name, (int)msgResp.StatusCode);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    logger.LogWarning(ex, "{Name} emergency-stop in-game notice failed; continuing with player save and graceful stop.", name);
                }
            }
        }

        if (!string.IsNullOrEmpty(shutdownToken))
        {
            var saveResult = await this.SendGracefulHttpWithRetryAsync(
                () =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{adminBase}/api/internal/save-players");
                    req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", shutdownToken);
                    return req;
                },
                process,
                name,
                "save-players",
                saveTimeout,
                treatNotFoundAsDistinct: true,
                cancellationToken,
                watchStartingHeader: true).ConfigureAwait(false);

            if (saveResult.SawStartingHeader)
            {
                sawStartingHeader = true;
            }

            if (saveResult.Outcome == ShutdownRequestOutcome.NotFound)
            {
                if (options.HostSetupToken.Length > 0)
                {
                    logger.LogInformation("{Name} does not expose /api/internal/save-players (HTTP 404); falling back to legacy update-notice.", name);
                    saveResult = await this.SendGracefulHttpWithRetryAsync(
                        CreateLegacyNoticeRequest,
                        process,
                        name,
                        "save-players",
                        saveTimeout,
                        treatNotFoundAsDistinct: false,
                        cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    logger.LogInformation("{Name} does not expose /api/internal/save-players (HTTP 404) and no host setup token is configured; proceeding to shutdown-and-save.", name);
                }
            }

            if (saveResult.Outcome == ShutdownRequestOutcome.Success)
            {
                var (preSaveOk, preSavedCount) = ParseShutdownSaveResponse(saveResult.Body);
                if (!preSaveOk)
                {
                    saveNoticeNonFatalFailure = $"{name} save-players response reported ok=false.";
                    logger.LogWarning("{Reason} Proceeding to shutdown-and-save.", saveNoticeNonFatalFailure);
                }
                else if (preSavedCount.HasValue)
                {
                    logger.LogInformation("{Name} pre-save completed (saved={Saved}).", name, preSavedCount.Value);
                }
            }
            else if (saveResult.Outcome == ShutdownRequestOutcome.TimedOut)
            {
                failureReason = saveResult.Error;
            }
            else if (saveResult.Outcome == ShutdownRequestOutcome.Failed)
            {
                saveNoticeNonFatalFailure = saveResult.Error;
                logger.LogWarning("{Reason} Proceeding to shutdown-and-save.", saveNoticeNonFatalFailure);
            }
        }
        else if (options.HostSetupToken.Length > 0)
        {
            var saveResult = await this.SendGracefulHttpWithRetryAsync(
                CreateLegacyNoticeRequest,
                process,
                name,
                "save-players",
                saveTimeout,
                treatNotFoundAsDistinct: false,
                cancellationToken).ConfigureAwait(false);

            if (saveResult.Outcome == ShutdownRequestOutcome.TimedOut)
            {
                failureReason = saveResult.Error;
            }
            else if (saveResult.Outcome == ShutdownRequestOutcome.Failed)
            {
                saveNoticeNonFatalFailure = saveResult.Error;
                logger.LogWarning("{Reason} Proceeding to shutdown-and-save.", saveNoticeNonFatalFailure);
            }
        }

        if (!string.IsNullOrEmpty(shutdownToken))
        {
            if (process.HasExited)
            {
                var exitedErr = BuildAlreadyExitedReason(name, process, emergencyStop: false);
                if (failureReason is null)
                {
                    failureReason = exitedErr;
                }
                else
                {
                    logger.LogWarning("{Reason}", exitedErr);
                }
            }
            else
            {
                var shutdownResult = await this.SendGracefulHttpWithRetryAsync(
                    () =>
                    {
                        var req = new HttpRequestMessage(HttpMethod.Post, $"{adminBase}/api/internal/shutdown");
                        req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", shutdownToken);
                        if (startsAgain)
                        {
                            // The server then keeps this folder's place on the computer (AdminPanelEdgeProtection.StartsAgainHeader).
                            req.Headers.TryAddWithoutValidation("X-HNMO-Starts-Again", "1");
                        }

                        return req;
                    },
                    process,
                    name,
                    "shutdown-and-save",
                    saveTimeout,
                    treatNotFoundAsDistinct: false,
                    cancellationToken,
                    watchStartingHeader: true).ConfigureAwait(false);

                if (shutdownResult.SawStartingHeader)
                {
                    sawStartingHeader = true;
                }
                else if (shutdownResult.Outcome == ShutdownRequestOutcome.Success)
                {
                    sawStartingHeader = false;
                }

                if (shutdownResult.Outcome == ShutdownRequestOutcome.Success)
                {
                    var (confirmed, savedCount) = ParseShutdownSaveResponse(shutdownResult.Body);
                    if (confirmed)
                    {
                        shutdownAccepted = true;
                        shutdownSavedCount = savedCount;
                    }
                    else
                    {
                        var shutdownErr = $"{name} shutdown-and-save response reported ok=false.";
                        if (failureReason is null)
                        {
                            failureReason = shutdownErr;
                        }
                        else
                        {
                            logger.LogWarning("{Reason}", shutdownErr);
                        }
                    }
                }
                else if (failureReason is null)
                {
                    failureReason = shutdownResult.Error;
                }
                else
                {
                    logger.LogWarning("{Reason}", shutdownResult.Error);
                }
            }
        }
        else
        {
            failureReason ??= $"{name} has no internal shutdown token to verify graceful save.";
        }

        var stopTimeout = !allowForceKill && GracefulStopTimeout == DefaultGracefulStopTimeout
            ? DefaultGracefulShutdownTimeout
            : ResolveEffectiveGracefulStopTimeout();
        var exitedGracefully = false;
        if (shutdownAccepted)
        {
            try
            {
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(stopTimeout, cancellationToken).ConfigureAwait(false);
                exitedGracefully = process.HasExited;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TimeoutException)
            {
            }
        }

        if (exitedGracefully && shutdownAccepted && failureReason is null)
        {
            var exitCode = TryReadExitCode(process);
            if (exitCode is int code && code != 0)
            {
                failureReason = $"{name} accepted graceful shutdown but exited with non-zero code {code}.";
            }
            else
            {
                if (shutdownSavedCount.HasValue)
                {
                    logger.LogInformation("{Name} stopped gracefully (saved={Saved}).", name, shutdownSavedCount.Value);
                }
                else
                {
                    logger.LogInformation("{Name} stopped gracefully.", name);
                }

                return new StopOutcome(ProcessExited: true, GracefulSaveCommitted: true, FailureReason: null);
            }
        }

        var cause = failureReason ?? saveNoticeNonFatalFailure ?? $"{name} did not stop gracefully within {stopTimeout.TotalSeconds:0.#}s (process exit wait timed out after shutdown was accepted).";
        if (!allowForceKill)
        {
            // Hub emergency stop (i335): never kill a realm whose save was not confirmed.
            logger.LogWarning("{Reason} Skipping force-kill for Hub emergency stop to protect player data.", cause);
            return new StopOutcome(
                ProcessExited: process.HasExited,
                GracefulSaveCommitted: false,
                FailureReason: $"{cause} Force-kill was skipped to protect player data. / Đã bỏ qua buộc dừng để bảo vệ dữ liệu người chơi.",
                WasForceKilled: false,
                StillStarting: sawStartingHeader);
        }

        if (!process.HasExited)
        {
            logger.LogWarning("{Reason} Terminating {Name} process.", cause, name);
        }
        else
        {
            logger.LogWarning("{Reason}", cause);
        }

        var ranForceKill = false;
        try
        {
            if (!process.HasExited)
            {
                ranForceKill = true;
                if (this.KillProcessForTests is not null)
                {
                    if (!this.KillProcessForTests(process))
                    {
                        throw new InvalidOperationException("Simulated fallback Kill refusal.");
                    }
                }
                else
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromMilliseconds(ResolveProcessKillWaitMs()), CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (TimeoutException)
        {
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning(ex, "Fallback termination of {Name} encountered an error.", name);
        }

        if (!process.HasExited)
        {
            return new StopOutcome(
                ProcessExited: false,
                GracefulSaveCommitted: false,
                FailureReason: $"{name} remained running after fallback termination; keeping handle and database untouched. / {name} vẫn đang chạy sau khi thử dừng khẩn cấp.",
                WasForceKilled: false,
                StillStarting: sawStartingHeader);
        }

        string honestMessage;
        if (sawStartingHeader)
        {
            honestMessage = $"{name} was still starting, no players; stopping may have cut off database preparation ({cause}) / {name} đang khởi động, chưa có người chơi; quá trình chuẩn bị dữ liệu có thể đã bị gián đoạn.";
        }
        else if (ranForceKill)
        {
            honestMessage = $"{name} was force-killed after graceful save failed/timed out and may have lost unsaved progress ({cause}) / {name} đã bị buộc dừng sau khi lưu người chơi thất bại/hết giờ và có thể đã mất dữ liệu chưa lưu.";
        }
        else
        {
            honestMessage = $"{name} exited without confirming saved progress ({cause}) / {name} đã thoát nhưng không xác nhận được việc lưu dữ liệu.";
        }

        return new StopOutcome(ProcessExited: true, GracefulSaveCommitted: false, FailureReason: honestMessage, WasForceKilled: ranForceKill, StillStarting: sawStartingHeader);
    }

    private const string StartingHeaderName = "X-HNMO-Starting";

    private enum ShutdownRequestOutcome
    {
        Success,
        NotFound,
        Failed,
        TimedOut,
    }

    private readonly record struct HttpRetryResult(
        ShutdownRequestOutcome Outcome,
        string? Body,
        string? Error,
        bool SawStartingHeader = false);

    private async Task<HttpRetryResult> SendGracefulHttpWithRetryAsync(
        Func<HttpRequestMessage> createRequest,
        Process process,
        string name,
        string stepName,
        TimeSpan budget,
        bool treatNotFoundAsDistinct,
        CancellationToken cancellationToken,
        bool watchStartingHeader = false)
    {
        using var stepCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stepCts.CancelAfter(budget);
        var startTimestamp = Stopwatch.GetTimestamp();
        string? lastError = null;
        var lastSawStartingHeader = false;
        var attempt = 0;

        while (true)
        {
            attempt++;
            System.Net.Http.Headers.RetryConditionHeaderValue? retryAfterHeader = null;

            try
            {
                using var req = createRequest();
                using var resp = await GracefulShutdownClient.SendAsync(req, stepCts.Token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync(stepCts.Token).ConfigureAwait(false);
                    return new HttpRetryResult(ShutdownRequestOutcome.Success, body, null, SawStartingHeader: false);
                }

                var statusCode = (int)resp.StatusCode;
                if (treatNotFoundAsDistinct && resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return new HttpRetryResult(ShutdownRequestOutcome.NotFound, null, $"{name} {stepName} request returned HTTP 404.");
                }

                if (watchStartingHeader)
                {
                    lastSawStartingHeader = resp.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                        && resp.Headers.TryGetValues(StartingHeaderName, out var startingValues)
                        && startingValues.Any(v => string.Equals(v.Trim(), "1", StringComparison.Ordinal));
                }

                lastError = $"{name} {stepName} request returned HTTP {statusCode}.";
                if (resp.StatusCode == System.Net.HttpStatusCode.TooManyRequests || statusCode >= 500)
                {
                    retryAfterHeader = resp.Headers.RetryAfter;
                }
                else
                {
                    return new HttpRetryResult(ShutdownRequestOutcome.Failed, null, lastError, lastSawStartingHeader);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (stepCts.IsCancellationRequested)
            {
                var timeoutMsg = lastError is null
                    ? $"{name} {stepName} request timed out after {budget.TotalSeconds:0.#}s."
                    : $"{name} {stepName} request timed out after {budget.TotalSeconds:0.#}s (last error: {lastError}).";
                return new HttpRetryResult(ShutdownRequestOutcome.TimedOut, null, timeoutMsg, lastSawStartingHeader);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                lastError = $"{name} {stepName} request failed ({ex.Message}).";
                if (ex is not HttpRequestException)
                {
                    return new HttpRetryResult(ShutdownRequestOutcome.Failed, null, lastError, lastSawStartingHeader);
                }
            }

            if (process.HasExited)
            {
                return new HttpRetryResult(ShutdownRequestOutcome.Failed, null, lastError, lastSawStartingHeader);
            }

            var remaining = budget - Stopwatch.GetElapsedTime(startTimestamp);
            if (remaining <= TimeSpan.FromMilliseconds(25) || stepCts.IsCancellationRequested)
            {
                var timeoutMsg = $"{name} {stepName} request timed out after {budget.TotalSeconds:0.#}s (last error: {lastError}).";
                return new HttpRetryResult(ShutdownRequestOutcome.TimedOut, null, timeoutMsg, lastSawStartingHeader);
            }

            var delay = ComputeRetryDelay(attempt, retryAfterHeader, remaining);
            logger.LogWarning(
                "{Name} {Step} attempt {Attempt} failed ({Reason}); retrying in {DelayMs}ms (remaining {RemainingMs}ms).",
                name,
                stepName,
                attempt,
                lastError,
                (int)delay.TotalMilliseconds,
                (int)remaining.TotalMilliseconds);

            if (delay > TimeSpan.Zero)
            {
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stepCts.Token);
                var delayTask = Task.Delay(delay, delayCts.Token);
                var exitTask = SafeWaitForProcessExitAsync(process, delayCts.Token);
                try
                {
                    await Task.WhenAny(delayTask, exitTask).ConfigureAwait(false);
                }
                finally
                {
                    delayCts.Cancel();
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (process.HasExited)
                {
                    return new HttpRetryResult(ShutdownRequestOutcome.Failed, null, lastError, lastSawStartingHeader);
                }

                if (stepCts.IsCancellationRequested)
                {
                    var timeoutMsg = $"{name} {stepName} request timed out after {budget.TotalSeconds:0.#}s (last error: {lastError}).";
                    return new HttpRetryResult(ShutdownRequestOutcome.TimedOut, null, timeoutMsg, lastSawStartingHeader);
                }
            }
        }
    }

    private static TimeSpan ComputeRetryDelay(
        int attempt,
        System.Net.Http.Headers.RetryConditionHeaderValue? retryAfter,
        TimeSpan remaining)
    {
        var shift = Math.Min(Math.Max(attempt - 1, 0), 5);
        var backoffMs = Math.Min(250 * (1 << shift), 5_000);
        var delay = TimeSpan.FromMilliseconds(backoffMs);

        if (retryAfter is not null)
        {
            if (retryAfter.Delta is { } delta && delta > TimeSpan.Zero)
            {
                delay = delta;
            }
            else if (retryAfter.Date is { } date)
            {
                var dateDelta = date - DateTimeOffset.UtcNow;
                if (dateDelta > TimeSpan.Zero)
                {
                    delay = dateDelta;
                }
            }
        }

        return delay <= remaining ? delay : remaining;
    }

    private static async Task SafeWaitForProcessExitAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static (bool Confirmed, int? SavedCount) ParseShutdownSaveResponse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (true, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (false, null);
            }

            int? savedCount = null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.True)
                    {
                        return (false, null);
                    }
                }
                else if (string.Equals(prop.Name, "saved", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Number
                    && prop.Value.TryGetInt32(out var parsed))
                {
                    savedCount = parsed;
                }
            }

            return (true, savedCount);
        }
        catch (JsonException)
        {
            return (false, null);
        }
    }

    /// <summary>
    /// Returns why the game server refused to start, when starting it again ends the same way: a newer version already
    /// moved the game data, or the host's settings file can't be read.
    /// </summary>
    /// <param name="exitCode">The exit code of the game server, if it ended.</param>
    internal static StartRefusal? RefusedStart(int? exitCode) => exitCode switch
    {
        HostSettingsStore.NewerDataExitCode => new("newerData", NewerDataText.En, NewerDataText.Vi, NewerDataText.Both),
        HostSettingsStore.UnreadableSettingsExitCode => new("settingsUnreadable", HostSettingsUnreadableException.En, HostSettingsUnreadableException.Vi, HostSettingsUnreadableException.Both),
        _ => null,
    };

    /// <summary>Why the game server refused to start.</summary>
    /// <param name="Key">The key of the message.</param>
    /// <param name="En">The English text.</param>
    /// <param name="Vi">The Vietnamese text.</param>
    /// <param name="Both">Both texts.</param>
    internal sealed record StartRefusal(string Key, string En, string Vi, string Both);

    private static int? TryReadExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string BuildAlreadyExitedReason(string name, Process process, bool emergencyStop)
    {
        var exitCode = TryReadExitCode(process);
        var exitEn = exitCode.HasValue ? $" (exit code {exitCode.Value})" : string.Empty;
        var exitVi = exitCode.HasValue ? $" (mã thoát {exitCode.Value})" : string.Empty;
        if (emergencyStop)
        {
            return $"{name} had already exited before emergency stop{exitEn} without confirming saved player progress. / {name} đã thoát trước khi dừng khẩn cấp{exitVi} và chưa xác nhận lưu người chơi.";
        }

        return $"{name} had already exited before graceful shutdown{exitEn} without confirming saved player progress. / {name} đã thoát trước khi tắt an toàn{exitVi} và chưa xác nhận lưu người chơi.";
    }

    private (bool Ok, string? Error) StopDatabase(string mode)
    {
        try
        {
            if (this.IsDatabaseGone())
            {
                // The computer lost power or the database was killed: its postmaster.pid is left over and there is nothing to stop.
                logger.LogInformation("The database isn't running any more; there is nothing to stop.");
                this._databaseStarted = false;
                return (true, null);
            }

            var pgStopSeconds = Math.Max(5, (int)DatabaseStopTimeout.TotalSeconds);
            var waitMs = (int)Math.Clamp(DatabaseStopTimeout.TotalMilliseconds + 5_000, 5_000, int.MaxValue);
            using var process = Process.Start(new ProcessStartInfo(this.PostgresTool("pg_ctl"), ["stop", "-D", DatabasePath.For(this.DatabaseDirectory), "-m", mode, "-w", "-t", pgStopSeconds.ToString()])
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            });
            if (process is null)
            {
                var msg = "pg_ctl stop failed to start.";
                this.LastError = msg;
                logger.LogWarning("{Message}", msg);
                return (false, msg);
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(waitMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                var msg = $"pg_ctl stop timed out after {waitMs / 1000}s while stopping PostgreSQL.";
                this.LastError = msg;
                logger.LogWarning("{Message}", msg);
                return (false, msg);
            }

            var stdout = stdoutTask.GetAwaiter().GetResult().Trim();
            var stderr = stderrTask.GetAwaiter().GetResult().Trim();
            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrEmpty(stderr) ? stdout : stderr;
                var msg = string.IsNullOrEmpty(detail)
                    ? $"PostgreSQL stop (pg_ctl stop) failed with exit code {process.ExitCode}."
                    : $"PostgreSQL stop (pg_ctl stop) failed with exit code {process.ExitCode}: {detail}";
                this.LastError = msg;
                logger.LogWarning("{Message}", msg);
                return (false, msg);
            }

            this._databaseStarted = false;
            return (true, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            var msg = $"The database didn't stop cleanly: {ex.Message}";
            this.LastError = msg;
            logger.LogWarning(ex, "The database didn't stop cleanly.");
            return (false, msg);
        }
    }

    // Asked before a stop: "pg_ctl stop" fails when the process in postmaster.pid is gone.
    private bool IsDatabaseGone()
    {
        if (this.RemoveDatabasePidOfAnotherProgram())
        {
            return true;
        }

        using var process = Process.Start(new ProcessStartInfo(this.PostgresTool("pg_ctl"), ["status", "-D", DatabasePath.For(this.DatabaseDirectory)])
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        });
        if (process is null)
        {
            return false;
        }

        process.OutputDataReceived += static (_, _) => { };
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        const int noServerIsRunning = 3;
        return process.WaitForExit(10_000) && process.ExitCode == noServerIsRunning;
    }

    // After a power cut or crash, postmaster.pid can hold a dead PID or a PID reused by another program.
    // Remove it ONLY when no live postgres/postmaster process holds that PID; in doubt, keep the file.
    private bool RemoveDatabasePidOfAnotherProgram() =>
        TryRemoveStalePostmasterPid(this.DatabaseDirectory, logger);

    internal static bool TryRemoveStalePostmasterPid(
        string databaseDirectory,
        ILogger? log = null,
        Func<int, (bool Exists, string? ProcessName)>? probeProcess = null,
        Func<bool>? anyPostgresRunning = null)
    {
        var pidFile = Path.Combine(databaseDirectory, "postmaster.pid");
        try
        {
            if (!File.Exists(pidFile) || !int.TryParse(File.ReadLines(pidFile).FirstOrDefault()?.Trim(), out var id) || id <= 0)
            {
                return false;
            }

            var (exists, name) = probeProcess is not null ? probeProcess(id) : ProbeLiveProcess(id);
            if (!exists)
            {
                return false;
            }

            if (string.IsNullOrEmpty(name)
                || name.StartsWith("postgres", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("postmaster", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Never remove postmaster.pid if any postgres/postmaster worker or child process is still running.
            if (anyPostgresRunning is not null ? anyPostgresRunning() : AnyPostgresProcessRunning())
            {
                return false;
            }

            log?.LogInformation("The database's old process number {ProcessId} belongs to another program ({Program}) now; the left-over postmaster.pid is removed.", id, name);
            File.Delete(pidFile);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false; // Unable to verify process ownership safely; keep postmaster.pid.
        }
    }

    private static bool AnyPostgresProcessRunning()
    {
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    if (!process.HasExited
                        && (process.ProcessName.StartsWith("postgres", StringComparison.OrdinalIgnoreCase)
                            || process.ProcessName.StartsWith("postmaster", StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Process exited or cannot be inspected; continue scanning others.
                }
                finally
                {
                    process.Dispose();
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return true; // Fail-closed: keep postmaster.pid if process enumeration fails.
        }
    }

    private static (bool Exists, string? ProcessName) ProbeLiveProcess(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.HasExited ? (false, null) : (true, process.ProcessName);
        }
        catch (ArgumentException)
        {
            return (false, null);
        }
    }

    // A game server of this folder that's still running from an earlier start (its window was closed
    // hard, or the computer slept): stopped, so this start can go on.
    private async Task StopLeftoverServerAsync(CancellationToken cancellationToken)
    {
        await this.StopLeftoverPidFileAsync(this.ServerPidFile, options.ConnectServerPort, this.IsStandaloneSharedHostMode() ? "Shared Host" : "Season 6.3", cancellationToken).ConfigureAwait(false);
        foreach (var secondary in this.AllTrackedSecondarySlots())
        {
            await this.StopLeftoverPidFileAsync(this.SecondaryPidFile(secondary.Season), secondary.ConnectPort(), secondary.Name, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task StopLeftoverPidFileAsync(string pidFile, int port, string label, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(pidFile))
            {
                return;
            }

            var parts = (await File.ReadAllTextAsync(pidFile, cancellationToken).ConfigureAwait(false)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            File.Delete(pidFile);
            if (parts.Length < 2 || !int.TryParse(parts[0], out var id) || !long.TryParse(parts[1], out var started))
            {
                return;
            }

            using var process = Process.GetProcessById(id);
            // The start time as another process reads it can differ by a little (rounding): a few seconds' slack.
            if (process.HasExited || Math.Abs(process.StartTime.ToUniversalTime().Ticks - started) > TimeSpan.TicksPerSecond * 5)
            {
                return; // the id belongs to another program now
            }

            logger.LogWarning("The {Label} game server of an earlier start is still running (process {Id}); stopping it.", label, id);
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < 15 && await IsPortOpenAsync(port, cancellationToken).ConfigureAwait(false); i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            // Not running any more, or not ours: the port check below says what's left.
            logger.LogInformation("No {Label} game server left from an earlier start ({Reason}).", label, ex.Message);
        }
    }

    private async Task<(bool Ok, string? Error)> LaunchUnlockedAsync(CancellationToken cancellationToken, bool openControlOnFailure = false)
    {
        var outcome = await this.LaunchDetailedUnlockedAsync(cancellationToken, openControlOnFailure).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    private async Task<DetailedLifecycleOutcome> LaunchInCurrentModeUnlockedAsync(CancellationToken cancellationToken, bool openControlOnFailure = false)
    {
        LaunchProgressReporter? progress = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (this.CheckStartBlockedLifecycleFailure(finishesLoginRenames: true) is { } blockedOutcome)
            {
                this.LastError = blockedOutcome.Error;
                logger.LogWarning("{Message}", blockedOutcome.Error);
                return blockedOutcome;
            }

            this.MarkLifecycleActive();
            this.IsLaunching = true;
            this.LastError = null;
            this._lastPrimaryError = null;
            Interlocked.Exchange(ref this._launchStartedTicks, DateTime.UtcNow.Ticks);
            this._stage = (int)StartupStage.Starting;
            logger.LogInformation("HNMO is starting. Please wait; the first start can take several minutes.");
            var stepWatch = Stopwatch.StartNew();
            void StepDone(string step)
            {
                logger.LogInformation("Start: {Step} took {Seconds:0.0} s.", step, stepWatch.Elapsed.TotalSeconds);
                stepWatch.Restart();
            }

            Directory.CreateDirectory(this.LogDirectory);
            var firstStart = !File.Exists(Path.Combine(this.DatabaseDirectory, "PG_VERSION"));
            progress = new LaunchProgressReporter(Console.Out, InteractiveConsole, record: line => logger.LogInformation(LauncherConsoleLoggerProvider.ProgressEvent, "{Progress}", line));
            ActiveProgress = progress;
            progress.Begin(firstStart);
            this._progress = progress;
            if (this._triesWorldDataMove)
            {
                progress.ExpectMove();
            }

            var standalone = this.IsStandaloneSharedHostMode();
            var s6Enabled = this.IsSeasonSixEnabled();
            var s9Enabled = this.IsSeasonNineEnabled();
            var connectPort = ResolveConnectServerPort(LoadLiveHostSettings(options), options);
            progress.SetPhase(LaunchPhase.Preparing, "Preparing");
            StepDone("reading the settings");
            var liveSettings = this.EffectiveHostSettings();
            var bootPlan = this.EvaluateBootAdmission(liveSettings);
            StepDone("checking which seasons may run");
            if (bootPlan.PermittedSeasons.Count == 0)
            {
                return this.BuildRefusedBootOutcome(bootPlan, liveSettings);
            }

            s6Enabled = s6Enabled && bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix);
            SeasonSwitchBlockDecision? firstSwitchBlock = null;
            if (s6Enabled && !standalone)
            {
                var s6SwitchBlock = this.CheckSeasonSwitchStartBlocked(HnmoSeasonInstance.SeasonSix);
                if (s6SwitchBlock.Blocked)
                {
                    s6Enabled = false;
                    firstSwitchBlock ??= s6SwitchBlock;
                    if (this._server is not { HasExited: false })
                    {
                        this._downReason = s6SwitchBlock.ReasonKey;
                    }

                    this._lastPrimaryError = s6SwitchBlock.MessageEn;
                    this.LastError = s6SwitchBlock.MessageEn;
                    logger.LogWarning("Season switch blocked Season 6.3 start: {Reason}", s6SwitchBlock.MessageEn);
                }
            }

            var permittedUnblockedSecondaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sec in this.AllRealmSlots().Where(s => s.Enabled() && bootPlan.PermittedSeasons.Contains(s.Season)))
            {
                var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(sec.Season);
                if (secSwitchBlock.Blocked)
                {
                    firstSwitchBlock ??= secSwitchBlock;
                    if (sec.Process is not { HasExited: false })
                    {
                        sec.DownReason = secSwitchBlock.ReasonKey;
                    }

                    sec.LastError = secSwitchBlock.MessageEn;
                    logger.LogWarning("Season switch blocked {Name} start: {Reason}", sec.Name, secSwitchBlock.MessageEn);
                    continue;
                }

                permittedUnblockedSecondaries.Add(sec.Season);
            }

            if (standalone)
            {
                s6Enabled = permittedUnblockedSecondaries.Contains(HnmoSeasonInstance.SeasonSix);
            }

            if (!s6Enabled && permittedUnblockedSecondaries.Count == 0 && firstSwitchBlock is not null)
            {
                this.LastError = $"{firstSwitchBlock.MessageEn} / {firstSwitchBlock.MessageVi}";
                this._stage = (int)StartupStage.Failed;
                return DetailedLifecycleOutcome.Failure(
                    StatusCodes.Status409Conflict,
                    firstSwitchBlock.ReasonKey!,
                    firstSwitchBlock.MessageEn!,
                    firstSwitchBlock.MessageVi!,
                    $"{firstSwitchBlock.MessageEn} / {firstSwitchBlock.MessageVi}");
            }

            var startPrimaryProcess = standalone || s6Enabled;
            StepDone("checking the season switches");

            await this.StopLeftoverServerAsync(cancellationToken).ConfigureAwait(false);
            StepDone("ending programs of an earlier start");
            if (startPrimaryProcess && await IsPortOpenAsync(connectPort, cancellationToken).ConfigureAwait(false))
            {
                return this.BuildPortInUseOutcome(connectPort);
            }

            StepDone("checking the game port");
            await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
            StepDone("creating or starting the database");
            if (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._stopped) != 0)
            {
                await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", "Cancelled because a stop was requested.", "Đã hủy vì có yêu cầu dừng.");
            }

            if (standalone && await this.BringWorldDataBackAtStartUnlockedAsync(progress, cancellationToken).ConfigureAwait(false))
            {
                return DetailedLifecycleOutcome.Success();
            }

            if (await this.TryAdoptAlreadyMovedModeAtStartUnlockedAsync(standalone, cancellationToken).ConfigureAwait(false))
            {
                return DetailedLifecycleOutcome.Success();
            }

            if (!await this.CarryOutLoginRenamesUnlockedAsync(progress, cancellationToken).ConfigureAwait(false)
                && this.CheckStartBlockedLifecycleFailure() is { } unfinished)
            {
                await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                this.LastError = unfinished.Error;
                this._stage = (int)StartupStage.Failed;
                return unfinished;
            }

            if (this.OverrideAdmissionServiceForTest is null
                && !GrandfatherSealStore.IsChecked(this.SaveFullPath)
                && await IsPortOpenAsync(options.DatabasePort, cancellationToken).ConfigureAwait(false)
                && !await this.WaitsDataInCopyAsync(this.SharedDatabaseName(), cancellationToken).ConfigureAwait(false))
            {
                var s6EnabledBeforeProbe = s6Enabled;
                (liveSettings, bootPlan) = this.ProbePre108GrandfatherAndReevaluateBoot();
                if (bootPlan.PermittedSeasons.Count == 0)
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    return this.BuildRefusedBootOutcome(bootPlan, liveSettings);
                }

                s6Enabled = this.IsSeasonSixEnabled() && bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix);
                if (!s6Enabled
                    && this.IsSeasonSixEnabled()
                    && bootPlan.UnknownProbeSeasons is not null
                    && bootPlan.UnknownProbeSeasons.Contains(HnmoSeasonInstance.SeasonSix))
                {
                    if (standalone)
                    {
                        this._standaloneSeasonSix.DownReason = SeasonAdmissionRules.GrandfatherProbeFailedDownReason;
                        this._standaloneSeasonSix.LastError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
                    }
                    else
                    {
                        if (this._server is not { HasExited: false })
                        {
                            this._downReason = SeasonAdmissionRules.GrandfatherProbeFailedDownReason;
                        }

                        this._lastPrimaryError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
                    }

                    this.LastError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
                    logger.LogWarning(
                        "Season 6.3 skipped on unattended boot because its database could not be checked: {Reason}",
                        SeasonAdmissionRules.GrandfatherProbeFailedMessageEn);
                }
                if (s6Enabled)
                {
                    var s6SwitchBlockAfterProbe = this.CheckSeasonSwitchStartBlocked(HnmoSeasonInstance.SeasonSix);
                    if (s6SwitchBlockAfterProbe.Blocked && standalone)
                    {
                        s6Enabled = false;
                        firstSwitchBlock ??= s6SwitchBlockAfterProbe;
                    }
                    else if (s6SwitchBlockAfterProbe.Blocked)
                    {
                        s6Enabled = false;
                        firstSwitchBlock ??= s6SwitchBlockAfterProbe;
                        if (this._server is not { HasExited: false })
                        {
                            this._downReason = s6SwitchBlockAfterProbe.ReasonKey;
                        }

                        this._lastPrimaryError = s6SwitchBlockAfterProbe.MessageEn;
                        this.LastError = s6SwitchBlockAfterProbe.MessageEn;
                        logger.LogWarning("Season switch kept Season 6.3 disabled after grandfather probe: {Reason}", s6SwitchBlockAfterProbe.MessageEn);
                    }
                }

                var hasUnblockedSecondaryAfterProbe = this._secondary.Any(s =>
                    s.Enabled()
                    && bootPlan.PermittedSeasons.Contains(s.Season)
                    && !this.CheckSeasonSwitchStartBlocked(s.Season).Blocked);
                if (!s6Enabled && !hasUnblockedSecondaryAfterProbe && firstSwitchBlock is not null)
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    this.LastError = $"{firstSwitchBlock.MessageEn} / {firstSwitchBlock.MessageVi}";
                    this._stage = (int)StartupStage.Failed;
                    return DetailedLifecycleOutcome.Failure(
                        StatusCodes.Status409Conflict,
                        firstSwitchBlock.ReasonKey!,
                        firstSwitchBlock.MessageEn!,
                        firstSwitchBlock.MessageVi!,
                        $"{firstSwitchBlock.MessageEn} / {firstSwitchBlock.MessageVi}");
                }

                if (!s6EnabledBeforeProbe && s6Enabled && await IsPortOpenAsync(connectPort, cancellationToken).ConfigureAwait(false))
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    return this.BuildPortInUseOutcome(connectPort);
                }

                if (s6Enabled && this._downReason is SeasonAdmissionRules.HubLinkRequiredDownReason or SeasonAdmissionRules.SeveralSeasonsDisabledDownReason or SeasonAdmissionRules.GrandfatherProbeFailedDownReason)
                {
                    this._downReason = null;
                }

                foreach (var sec in this.AllRealmSlots())
                {
                    if (sec.DownReason is SeasonAdmissionRules.HubLinkRequiredDownReason or SeasonAdmissionRules.SeveralSeasonsDisabledDownReason or SeasonAdmissionRules.GrandfatherProbeFailedDownReason
                        && bootPlan.PermittedSeasons.Contains(sec.Season))
                    {
                        sec.DownReason = null;
                    }
                }
            }

            // The check of the old data above may have allowed Season 6.3 or taken it out.
            startPrimaryProcess = standalone || s6Enabled;

            if (!bootPlan.Decision.Allowed && bootPlan.Decision.ReasonKey == SeasonAdmissionRules.HubLinkRequiredErrorKey)
            {
                logger.LogWarning(
                    "Multi-season configuration on unattended boot is falling back to primary season without mutating disk settings: {Reason}",
                    bootPlan.Decision.ReasonEn);
            }

            var runnableSecondaries = new List<SecondaryProgram>();
            foreach (var sec in this.AllRealmSlots().Where(s => s.Enabled() && bootPlan.PermittedSeasons.Contains(s.Season)))
            {
                if (await this.CanSecondaryStartInSyncLockedAsync(sec, cancellationToken).ConfigureAwait(false))
                {
                    runnableSecondaries.Add(sec);
                }
            }

            var bootPoolCount = this.ResolveRunningProgramCountForPoolsLocked(startPrimaryProcess && this.HasServerBinary(), runnableSecondaries);

            if (startPrimaryProcess)
            {
                progress.SetPhase(LaunchPhase.StartingServer, standalone ? "Setting up the shared host" : "Setting up the game server");
                logger.LogInformation(standalone
                    ? "The shared host is starting on the pinned AdminPanel and ConnectServer ports before any realm processes."
                    : "The game server is starting. The first start sets up the save game and takes a few minutes; this window stays open.");
                var primaryOutcome = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, progress, bootPoolCount).ConfigureAwait(false);
                if (!primaryOutcome.Ok)
                {
                    if (cancellationToken.IsCancellationRequested || this._intentionalStop || Volatile.Read(ref this._stopped) != 0)
                    {
                        await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                        return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", primaryOutcome.Error ?? "Cancelled because a stop was requested.", primaryOutcome.MessageVi ?? "Đã hủy vì có yêu cầu dừng.");
                    }

                    if (this._triesWorldDataMove)
                    {
                        await this.ReturnToOldModeUnlockedAsync(new WorldDataMoveReportResult(false, WorldDataMoveTexts.SharedHostFailed, primaryOutcome.Error), cancellationToken).ConfigureAwait(false);
                        return primaryOutcome;
                    }

                    this.LastError = primaryOutcome.Error ?? (standalone ? "Shared Host failed to start." : "Season 6.3 failed to start.");
                    this._lastPrimaryError = this.LastError;
                    this._stage = (int)StartupStage.Failed;
                    return primaryOutcome;
                }

                if (this._triesWorldDataMove && !await this.MoveWorldDataAtStartUnlockedAsync(s6Enabled, progress, cancellationToken).ConfigureAwait(false))
                {
                    return DetailedLifecycleOutcome.Success();
                }

                if (standalone && !s6Enabled)
                {
                    this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "off");
                }
            }
            else
            {
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "off");
                if (this.IsSeasonSixEnabled()
                    && !bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix)
                    && bootPlan.UnknownProbeSeasons?.Contains(HnmoSeasonInstance.SeasonSix) is not true
                    && bootPlan.Decision is { Allowed: false, ReasonKey: SeasonAdmissionRules.HubLinkRequiredErrorKey or SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey })
                {
                    this._downReason = ResolveAdmissionDownReason(bootPlan.Decision.ReasonKey);
                    logger.LogWarning("Season 6.3 skipped on unattended boot due to multi-season rule ({ReasonKey}): {Reason}", bootPlan.Decision.ReasonKey, bootPlan.Decision.ReasonEn);
                }
                else
                {
                    logger.LogInformation("Season 6.3 is disabled; starting enabled realms...");
                }
            }

            progress.SetPhase(LaunchPhase.WaitingPorts, "Opening the connect server and the other ports");
            var enabledSecondaries = new List<SecondaryProgram>();
            foreach (var sec in this.AllRealmSlots())
            {
                if (!sec.Enabled())
                {
                    continue;
                }

                if (!bootPlan.PermittedSeasons.Contains(sec.Season))
                {
                    if (string.Equals(sec.Season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase) && !options.SeasonNineDataAvailable)
                    {
                        sec.DownReason = "missing-data";
                        logger.LogWarning("{Name} skipped on unattended boot because Data/packs/s9 is missing.", sec.Name);
                    }
                    else if (bootPlan.UnknownProbeSeasons is not null && bootPlan.UnknownProbeSeasons.Contains(sec.Season))
                    {
                        sec.DownReason = SeasonAdmissionRules.GrandfatherProbeFailedDownReason;
                        sec.LastError = SeasonAdmissionRules.GrandfatherProbeFailedMessageEn;
                        logger.LogWarning(
                            "{Name} skipped on unattended boot because its database could not be checked: {Reason}",
                            sec.Name,
                            SeasonAdmissionRules.GrandfatherProbeFailedMessageEn);
                    }
                    else if (!bootPlan.Decision.Allowed && bootPlan.Decision.ReasonKey is SeasonAdmissionRules.HubLinkRequiredErrorKey or SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey)
                    {
                        sec.DownReason = ResolveAdmissionDownReason(bootPlan.Decision.ReasonKey);
                        logger.LogWarning("{Name} skipped on unattended boot due to multi-season rule ({ReasonKey}): {Reason}", sec.Name, bootPlan.Decision.ReasonKey, bootPlan.Decision.ReasonEn);
                    }
                    else if (string.Equals(sec.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                        && !HnmoSeasonInstance.HasArenaDependencies(
                            bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonSix),
                            bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.SeasonNine),
                            bootPlan.PermittedSeasons.Contains(HnmoSeasonInstance.Classic)))
                    {
                        sec.DownReason = "arena-requires-running-realms";
                        logger.LogWarning("{Name} skipped on unattended boot because its required realms are not permitted to run.", sec.Name);
                    }

                    continue;
                }

                var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(sec.Season);
                if (secSwitchBlock.Blocked)
                {
                    if (sec.Process is not { HasExited: false })
                    {
                        sec.DownReason = secSwitchBlock.ReasonKey;
                    }

                    sec.LastError = secSwitchBlock.MessageEn;
                    logger.LogWarning("{Name} skipped on boot due to Hub season switch: {Reason}", sec.Name, secSwitchBlock.MessageEn);
                    continue;
                }

                enabledSecondaries.Add(sec);
            }

            if (enabledSecondaries.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._stopped) != 0)
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", "Cancelled because a stop was requested.", "Đã hủy vì có yêu cầu dừng.");
                }

                var nonArenaSecondaries = enabledSecondaries
                    .Where(s => !string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var arenaSecondary = enabledSecondaries
                    .FirstOrDefault(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase));

                var secondaryOutcomeList = new List<DetailedLifecycleOutcome>(enabledSecondaries.Count);
                if (nonArenaSecondaries.Count > 0)
                {
                    var nonArenaOutcomes = await WithProgressAsync(
                        logger,
                        "Still starting additional seasons (this can take a few minutes)",
                        () => Task.WhenAll(nonArenaSecondaries.Select(s => this.StartSecondaryDetailedUnlockedAsync(s, cancellationToken, bootPoolCount)))).ConfigureAwait(false);
                    secondaryOutcomeList.AddRange(nonArenaOutcomes);
                }

                if (arenaSecondary is not null)
                {
                    if (cancellationToken.IsCancellationRequested || this._intentionalStop || Volatile.Read(ref this._stopped) != 0)
                    {
                        await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                        return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", "Cancelled because a stop was requested.", "Đã hủy vì có yêu cầu dừng.");
                    }

                    if (this.AreArenaDependenciesRunningUnlocked())
                    {
                        secondaryOutcomeList.Add(await this.StartSecondaryDetailedUnlockedAsync(arenaSecondary, cancellationToken, bootPoolCount).ConfigureAwait(false));
                    }
                    else
                    {
                        arenaSecondary.DownReason = "arena-requires-running-realms";
                        arenaSecondary.LastError = "Arena cannot start until one other season is running: Season 6.3, Season 9 or Classic.";
                    }
                }
                if (cancellationToken.IsCancellationRequested || this._intentionalStop || Volatile.Read(ref this._stopped) != 0)
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", "Cancelled because a stop was requested.", "Đã hủy vì có yêu cầu dừng.");
                }

                if ((!s6Enabled || standalone) && secondaryOutcomeList.Count > 0)
                {
                    var failedSecondary = secondaryOutcomeList.FirstOrDefault(r => !r.Ok);
                    if (failedSecondary.Error is not null && secondaryOutcomeList.All(r => !r.Ok))
                    {
                        this.LastError = failedSecondary.Error;
                        this._stage = (int)StartupStage.Failed;
                        return failedSecondary;
                    }
                }
            }

            // "Ready" means a web player gets in: primary realm's server list and game servers' greetings through /relay
            // (RealmReadiness), with a deadline. When the web way still fails then, the start isn't "failed" (desktop
            // players can play, and a taken bridge port is bound again as soon as it is free), but it is said loudly
            // and /api/readiness, /api/control/status and the control page show which endpoint fails.
            var primarySeason = this.PrimarySeason;
            if (!this.IsRealmRunningUnlocked(primarySeason))
            {
                // It didn't start, but another one did: that one is what players can reach.
                primarySeason = this._secondary.Select(s => s.Season).FirstOrDefault(this.IsRealmRunningUnlocked) ?? primarySeason;
            }

            if (this.WebReadiness is { } readiness)
            {
                progress.SetPhase(LaunchPhase.WaitingPorts, "Checking that the web game can connect");
                var web = await WithProgressAsync(
                    logger,
                    "Still checking that the web game can connect",
                    () => readiness.WaitReadyAsync(primarySeason, WebReadyTimeout, cancellationToken)).ConfigureAwait(false);
                this.WebIssue = web.WebReady ? null : web.Reason;
                if (!web.WebReady)
                {
                    logger.LogError("The game server runs, but web players can't connect yet ({State}): {Reason}. Desktop players can play. See /api/readiness.", web.State, web.Reason);
                }
            }

            var closedSeasons = await this.FindClosedSeasonsAsync(cancellationToken).ConfigureAwait(false);
            var completion = CompletionText(closedSeasons);
            if (closedSeasons.Count > 0)
            {
                var next = NextStepText(closedSeasons);
                logger.LogWarning("{English} {EnglishNext} {Vietnamese} {VietnameseNext}", completion.En, next.En, completion.Vi, next.Vi);
            }

            var primaryAdminUrl = this.IsStandaloneSharedHostMode()
                ? options.AdminUrl.TrimEnd('/')
                : ResolveHostAdminUrl(options, LoadLiveHostSettings(options), primarySeason);
            progress.Complete(completion.En);
            ActiveProgress = null;
            this._progress = null;
            this._stage = (int)StartupStage.Ready;
            var adminSetupUrl = $"{primaryAdminUrl.TrimEnd('/')}/create-host-account";
            var adminControlUrl = $"{primaryAdminUrl.TrimEnd('/')}/server-control";

            // Started as a service there is no address to open in a browser, but there is still one to play at.
            var playUrl = options.OpenBrowserUrl ?? $"http://localhost:{options.WebPort}/";
            logger.LogInformation("{State}. Play: {Play}  Admin panel: {Admin} (this computer only)", closedSeasons.Count == 0 ? "HNMO is ready" : "HNMO is running", playUrl, adminControlUrl);
            var firstRun = !this.HasHostAccountReady();
            var consoleWindow = this.IsConsoleWindow();
            // Never open a browser by itself (owner rule): print the exact address without the host token.
            const bool opened = false;
            // The last lines of the window: the exact addresses (never the host token).
            foreach (var line in ReadyLines(firstRun, firstRun ? adminSetupUrl : adminControlUrl, playUrl, primaryAdminUrl, opened, consoleWindow))
            {
                Console.WriteLine(line);
                logger.LogInformation(LauncherConsoleLoggerProvider.ProgressEvent, "{Line}", line);
            }

            return DetailedLifecycleOutcome.Success();
        }
        catch (OperationCanceledException) when (this._intentionalStop || cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("HNMO launch cancelled because a stop was requested.");
            this._stage = (int)StartupStage.Idle;
            await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", "Cancelled because a stop was requested.", "Đã hủy vì có yêu cầu dừng.");
        }
        catch (Exception ex)
        {
            var plain = StartFailure.Explain(ex, this.SaveFullPath);
            var shown = plain is { } text ? $"{text.En} / {text.Vi}" : ex.Message;
            this.LastError = shown;
            this._lastPrimaryError = shown;
            this._stage = (int)StartupStage.Failed;
            progress?.Abort();
            ActiveProgress = null;
            this._progress = null;
            logger.LogError(ex, "HNMO couldn't start. See the logs in {LogDirectory}.", this.LogDirectory);
            _ = openControlOnFailure;

            return DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "startupFailed", plain?.En ?? ex.Message, plain?.Vi ?? $"Không thể khởi động server: {ex.Message}");
        }
        finally
        {
            if (this._stage == (int)StartupStage.Starting)
            {
                this._stage = (int)StartupStage.Idle; // stopped before it was ready: nothing to wait for
            }

            this.IsLaunching = false;
            if (ActiveProgress == progress)
            {
                ActiveProgress = null;
            }

            this._progress = null;
            progress?.Dispose();
        }
    }

    /// <summary>The last lines of the start window: where to go next (first run: Google-first / offline host sign-up).</summary>
    internal static IReadOnlyList<string> ReadyLines(bool firstRun, string controlUrl, string? playUrl, string adminUrl, bool browserOpened, bool consoleShortcutAvailable = false)
    {
        var lines = new List<string>();
        if (!browserOpened)
        {
            if (consoleShortcutAvailable)
            {
                lines.Add(firstRun
                    ? "No browser could be opened automatically. Press O in this window to open the sign-up page (or open it from the HNMO icon next to the clock)."
                    : "No browser opened by itself. Press O in this window to open the admin panel.");
                lines.Add(firstRun
                    ? "Không tự mở được trình duyệt. Nhấn phím O trong cửa sổ này để mở trang đăng ký (hoặc mở từ biểu tượng HNMO cạnh đồng hồ)."
                    : "Không tự mở trình duyệt. Nhấn phím O trong cửa sổ này để mở trang quản trị.");
            }
            else
            {
                lines.Add("No browser opened by itself. Open the address below yourself (copy it into your browser).");
            }
        }
        else if (firstRun)
        {
            lines.Add("Opened the host sign-up page in your browser (Google-first, or offline host link on the page).");
            lines.Add("Đã mở trang đăng ký chủ server trên trình duyệt (Google trước, hoặc liên kết ngoại tuyến trên trang).");
            if (consoleShortcutAvailable)
            {
                lines.Add("Press O in this window to open the admin panel again.");
                lines.Add("Nhấn phím O trong cửa sổ này để mở lại trang quản trị.");
            }
        }

        if (firstRun)
        {
            lines.Add($"Open {controlUrl} to sign up and finish the setup (Google-first, or offline host link on the page)");
            lines.Add("(on Linux/macOS, run ./start-hnmo.sh in your terminal to print the sign-up URL with the host token; it is never written to logs)");
            lines.Add("(first run: create the host account in the admin panel; the setup wizard opens right after)");
            lines.Add($"Play: {playUrl}   Admin panel: {adminUrl} (this computer only)");
        }
        else
        {
            lines.Add($"Play: {playUrl}");
            lines.Add($"Server control: {controlUrl}   Admin panel: {adminUrl} (this computer only)");
        }

        return lines;
    }

    private async Task StartDatabaseAsync(CancellationToken cancellationToken)
    {
        DatabasePath.RemoveLeftOverLinks(logger);
        if (!File.Exists(Path.Combine(this.DatabaseDirectory, "PG_VERSION")))
        {
            if (IsNonEmptyDirectory(this.DatabaseDirectory))
            {
                throw new InvalidOperationException(BuildNonEmptyDatabaseWithoutVersionError(this.DatabaseDirectory));
            }

            var databaseParent = Path.GetDirectoryName(this.DatabaseDirectory)
                ?? throw new InvalidOperationException($"Invalid database directory '{this.DatabaseDirectory}'.");
            Directory.CreateDirectory(databaseParent);
            FolderRights.EnsureForCurrentUser(databaseParent, logger);

            var templateDir = Path.Combine(AppContext.BaseDirectory, "..", "pgdata-template");
            var usedTemplate = false;
            if (File.Exists(Path.Combine(templateDir, "pgdata-template.meta.json"))
                && DiskSpaceHelper.TryGetAvailableFreeBytes(databaseParent, out var templateFreeBytes))
            {
                try
                {
                    var pgExe = this.PostgresTool("postgres");
                    var verPsi = new ProcessStartInfo(pgExe, "--version")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true,
                    };
                    string verText;
                    using (var verProc = Process.Start(verPsi) ?? throw new InvalidOperationException("Could not run postgres --version."))
                    {
                        verText = await verProc.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                        await verProc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    var verParts = verText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var verRaw = verParts.Length >= 3 ? verParts[2] : string.Empty;
                    var dotParts = verRaw.Split('.');
                    var pgMajorMinor = dotParts.Length >= 2 ? $"{dotParts[0]}.{dotParts[1]}" : verRaw;
                    var unpackRes = await PgDataTemplateUnpacker.TryUnpackAsync(
                        templateDir,
                        this.DatabaseDirectory,
                        this.Full(options.SavePath),
                        pgMajorMinor,
                        templateFreeBytes,
                        cancellationToken,
                        overridePassword: this.CurrentDatabasePassword(),
                        rotatePasswordAsync: (dir, pw, ct) => PgDataTemplateUnpacker.RotateRolePasswordSingleUserAsync(pgExe, dir, pw, ct)).ConfigureAwait(false);
                    if (unpackRes.UsedTemplate)
                    {
                        logger.LogInformation("Pre-seeded database unpacked and password rotated via single-user mode.");
                        usedTemplate = true;
                    }
                    else if (unpackRes.FallbackToLiveInit)
                    {
                        logger.LogWarning("Template unpack skipped ({Reason}); falling back to live initdb.", unpackRes.MessageEn);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Template unpack/rotation failed; falling back to live initdb.");
                }
            }

            if (!usedTemplate)
            {
            var stagingDir = Path.Combine(databaseParent, $"database.init-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDir);

            this._progress?.SetPhase(LaunchPhase.CreatingDatabase, "Creating the save game database");
            logger.LogInformation("Creating the save game database in {Directory} (staging: {StagingDirectory})...", this.DatabaseDirectory, stagingDir);
            var passwordFile = Path.Combine(this.Full(options.SavePath), $"db-password-{Guid.NewGuid():N}.tmp");
            await File.WriteAllTextAsync(passwordFile, this.CurrentDatabasePassword(), cancellationToken).ConfigureAwait(false);
            try
            {
                await WithProgressAsync(
                    logger,
                    "Still creating the save game database (the first time can take a few minutes on Windows)",
                    () => RunAsync(this.PostgresTool("initdb"), ["-D", DatabasePath.For(stagingDir), "-U", "postgres", "--pwfile", DatabasePath.For(passwordFile), "-A", "scram-sha-256", "-E", "UTF8", "--locale=C"], cancellationToken)).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(Path.Combine(stagingDir, "PG_VERSION")))
                {
                    throw new InvalidOperationException(
                        $"PostgreSQL initdb did not produce PG_VERSION in '{stagingDir}'; existing directory '{this.DatabaseDirectory}' was preserved untouched. / "
                        + $"PostgreSQL initdb không tạo được PG_VERSION trong '{stagingDir}'; thư mục '{this.DatabaseDirectory}' đã được giữ nguyên.");
                }

                await this.MoveInitializedDatabaseFromStagingAsync(stagingDir, cancellationToken).ConfigureAwait(false);
                logger.LogInformation("The save game database is created.");
            }
            finally
            {
                await DeleteStagingDirectoryBestEffortAsync(stagingDir, logger).ConfigureAwait(false);
                try
                {
                    if (File.Exists(passwordFile))
                    {
                        File.Delete(passwordFile);
                    }
                }
                catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(cleanupEx, "Could not clean temporary database password file.");
                }
            }
            }
        }

        this.RemoveDatabasePidOfAnotherProgram();
        if (File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid"))
            && await this.DatabaseRunningAsync(cancellationToken).ConfigureAwait(false)
            && await this.WaitUntilDatabaseAnswersOrEndsAsync(cancellationToken).ConfigureAwait(false))
        {
            // Still running from an earlier start whose window was closed hard: use it.
            logger.LogInformation("The database is still running from an earlier start; using it.");
            this._databaseStarted = true;
            this._databaseMaxConnections = await this.ReadMaxConnectionsAsync(cancellationToken).ConfigureAwait(false);
            await this.EnsureDatabaseExistsAsync(this.SharedDatabaseName(), cancellationToken).ConfigureAwait(false);
            await this.SettleOpenCoinChangesBeforeLaunchAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var portConflict = await CheckDatabasePortBeforeStartAsync(
            options.DatabasePort,
            ct => File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid"))
                ? this.DatabaseRunningAsync(ct)
                : Task.FromResult(false),
            IsPortOpenAsync,
            PortOwner.Describe,
            cancellationToken).ConfigureAwait(false);
        if (portConflict is not null)
        {
            logger.LogError("{Message}", portConflict);
            throw new InvalidOperationException(portConflict);
        }

        var cfg = MaintenanceSettings.Load(this.SaveFullPath);
        RollingLogWriter.RotateExternalLogIfNeeded(
            Path.Combine(this.LogDirectory, "database.log"),
            Math.Max(1L, cfg.MaxLogFileMb) * 1024L * 1024L,
            cfg.MaxLogDays,
            Math.Max(10L, cfg.MaxLogTotalMb) * 1024L * 1024L);

        this._progress?.SetPhase(LaunchPhase.StartingDatabase, "Starting the database");
        logger.LogInformation("Starting the database on port {Port}...", options.DatabasePort);
        var logFile = Path.Combine(this.LogDirectory, "database.log");
        var socketDirectory = ResolveUnixSocketDirectory(options.DatabasePort, this.DatabaseDirectory, OperatingSystem.IsMacOS());
        if (OperatingSystem.IsMacOS() && !string.Equals(socketDirectory, this.DatabaseDirectory, StringComparison.Ordinal))
        {
            EnsurePrivateUnixSocketDirectory(socketDirectory);
            logger.LogInformation("Database path exceeds macOS socket path limit ({MaxBytes} bytes); using private socket directory {SocketDirectory}.", MacOsUnixSocketPathMaxBytes, socketDirectory);
        }

        async Task StartAsync(int? maxConnections)
        {
            var settings = DatabaseStartSettings(options.DatabasePort, this.DatabaseDirectory, maxConnections, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), socketDirectoryOverride: socketDirectory);
            using var startTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            startTimeoutCts.CancelAfter(DatabaseStartTimeout + TimeSpan.FromSeconds(10));
            try
            {
                // Only kill pg_ctl waiter (not child postgres) on cancel so StopDatabase("fast") can shut postgres down cleanly.
                await WithProgressAsync(logger, "Still starting the database", () => RunAsync(this.PostgresTool("pg_ctl"), ["start", "-D", DatabasePath.For(this.DatabaseDirectory), "-l", DatabasePath.For(logFile), "-o", settings, "-w", "-t", ((int)DatabaseStartTimeout.TotalSeconds).ToString()], startTimeoutCts.Token, killProcessTreeOnCancel: false)).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && startTimeoutCts.IsCancellationRequested)
            {
                throw new InvalidOperationException($"pg_ctl start timed out after {DatabaseStartTimeout.TotalSeconds:0}s.", ex);
            }
        }

        this._databaseMaxConnections = await StartWithConnectionLimitAsync(
            StartAsync,
            () => this.DatabaseRunningAsync(cancellationToken),
            () => LogLength(logFile),
            from => ReadLogFrom(logFile, from),
            logger,
            cancellationToken).ConfigureAwait(false);

        this._databaseStarted = true;
        logger.LogInformation("The database is running.");
        await this.EnsureDatabaseExistsAsync(this.SharedDatabaseName(), cancellationToken).ConfigureAwait(false);
        await this.SettleOpenCoinChangesBeforeLaunchAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SettleOpenCoinChangesBeforeLaunchAsync(CancellationToken cancellationToken)
    {
        try
        {
            var owner = new NpgsqlConnectionStringBuilder(this.BuildOwnerConnectionString());
            var host = string.IsNullOrWhiteSpace(owner.Host) ? "127.0.0.1" : owner.Host;
            if (!await LocalPortProbe.IsOpenAsync(host, owner.Port, TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false))
            {
                logger.LogDebug("Skipped pre-launch open coin check because PostgreSQL is not listening on {Host}:{Port}.", host, owner.Port);
                return;
            }

            var settled = await OpenCoinChanges.SettleStoppedOnLaunchAsync(
                host,
                owner.Port,
                owner.Username ?? "postgres",
                owner.Password ?? string.Empty,
                owner.Database ?? this.SharedDatabaseName(),
                cancellationToken).ConfigureAwait(false);
            if (settled > 0)
            {
                logger.LogInformation("Settled {Count} open coin change(s) from stopped seasons or prior logins before launch.", settled);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is NpgsqlException or TimeoutException)
        {
            // Mock/fake-script database tests or unreachable local endpoints skip pre-launch Npgsql settlement cleanly.
            logger.LogDebug(ex, "Skipped pre-launch open coin check because PostgreSQL could not be reached.");
        }
    }

    private static bool IsNonEmptyDirectory(string path) =>
        Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any();

    private static string BuildNonEmptyDatabaseWithoutVersionError(string databaseDirectory) =>
        $"Database directory '{databaseDirectory}' already contains files without PG_VERSION, so HNMO refused to delete or overwrite it. "
        + "Existing database files were preserved untouched. Move or back up that directory before retrying. / "
        + $"Thư mục cơ sở dữ liệu '{databaseDirectory}' đã có tệp nhưng thiếu PG_VERSION, nên HNMO không xóa hay ghi đè. "
        + "Các tệp cơ sở dữ liệu hiện có đã được giữ nguyên. Hãy di chuyển hoặc sao lưu thư mục này trước khi thử lại.";

    private async Task MoveInitializedDatabaseFromStagingAsync(string stagingDir, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(this.DatabaseDirectory))
            {
                if (IsNonEmptyDirectory(this.DatabaseDirectory))
                {
                    throw new InvalidOperationException(BuildNonEmptyDatabaseWithoutVersionError(this.DatabaseDirectory));
                }

                Directory.Delete(this.DatabaseDirectory, recursive: false);
            }

            try
            {
                Directory.Move(stagingDir, this.DatabaseDirectory);
                return;
            }
            catch (Exception ex) when (attempt < 5 && (ex is IOException or UnauthorizedAccessException) && !cancellationToken.IsCancellationRequested)
            {
                if (IsNonEmptyDirectory(this.DatabaseDirectory))
                {
                    throw new InvalidOperationException(BuildNonEmptyDatabaseWithoutVersionError(this.DatabaseDirectory), ex);
                }

                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task DeleteStagingDirectoryBestEffortAsync(string stagingDir, ILogger log)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (!Directory.Exists(stagingDir))
            {
                return;
            }

            try
            {
                Directory.Delete(stagingDir, recursive: true);
                return;
            }
            catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 10)
                {
                    log.LogWarning(cleanupEx, "Could not remove temporary database staging directory {StagingDirectory} after interrupted initdb.", stagingDir);
                    return;
                }

                await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Starts the database with the highest connection limit of <see cref="DatabaseConnectionLimits.StartConnectionLimits"/>
    /// this computer allows. Only a start which PostgreSQL's log shows failing on a system limit (shared memory or
    /// semaphores, see <see cref="IsSystemLimitFailure"/>) is tried again, with the next lower limit, and after the last
    /// one with PostgreSQL's own default. Any other failure is thrown at once, with the lines PostgreSQL logged.
    /// </summary>
    /// <param name="start">Starts the database with the specified <c>max_connections</c> (<c>null</c>: PostgreSQL's
    /// default); throws <see cref="InvalidOperationException"/> when it fails.</param>
    /// <param name="isRunning">Whether the database runs.</param>
    /// <param name="logLength">The current length of the database log.</param>
    /// <param name="readLogFrom">Reads the database log from the specified position.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The <c>max_connections</c> the database runs with.</returns>
    internal static async Task<int> StartWithConnectionLimitAsync(
        Func<int?, Task> start,
        Func<Task<bool>> isRunning,
        Func<long> logLength,
        Func<long, string> readLogFrom,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        int?[] limits = [.. DatabaseConnectionLimits.StartConnectionLimits.Select(limit => (int?)limit), null];
        for (var attempt = 0; ; attempt++)
        {
            var limit = limits[attempt];
            var logStart = logLength();
            try
            {
                await start(limit).ConfigureAwait(false);
                return limit ?? DatabaseConnectionLimits.DefaultServerMaxConnections;
            }
            catch (InvalidOperationException ex) when (!cancellationToken.IsCancellationRequested)
            {
                var logged = readLogFrom(logStart);
                if (limit is null
                    || !IsSystemLimitFailure(logged)
                    || await isRunning().ConfigureAwait(false))
                {
                    // Not a system limit (or it runs anyway, e.g. pg_ctl gave up waiting): a lower limit wouldn't help.
                    var cause = LastLines(logged, 20);
                    throw new InvalidOperationException(
                        cause.Length == 0 ? ex.Message : $"{ex.Message.TrimEnd()} The database log says:{Environment.NewLine}{cause}",
                        ex);
                }

                var next = limits[attempt + 1];
                logger.LogWarning(
                    "The database didn't start with max_connections={MaxConnections}, the computer's shared memory or semaphores don't allow it ({Reason}); starting it with {Next}.",
                    limit,
                    LastLines(logged, 3).ReplaceLineEndings(" "),
                    next is { } nextLimit ? $"max_connections={nextLimit}" : "PostgreSQL's default");
            }
        }
    }

    /// <summary>
    /// Whether PostgreSQL's log shows a start which failed because of the computer's shared memory or semaphore limits,
    /// which a lower <c>max_connections</c> can avoid (e.g. macOS: "could not create semaphores: No space left on
    /// device", with "Failed system call was semget").
    /// </summary>
    /// <param name="log">The lines PostgreSQL logged.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool IsSystemLimitFailure(string log)
    {
        bool Has(string text) => log.Contains(text, StringComparison.OrdinalIgnoreCase);
        return Has("could not create semaphores")
               || Has("could not create shared memory segment")
               || Has("could not map anonymous shared memory")
               || (Has("No space left on device") && (Has("semget") || Has("shmget")));
    }

    private static string LastLines(string text, int count)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - count)));
    }

    private static long LogLength(string logFile)
    {
        try
        {
            return File.Exists(logFile) ? new FileInfo(logFile).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static string ReadLogFrom(string logFile, long position)
    {
        try
        {
            using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(Math.Min(position, stream.Length), SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>The <c>max_connections</c> of the running database; <c>null</c>, if it can't be read.</summary>
    private async Task<int?> ReadMaxConnectionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var psql = this.PostgresTool("psql");
            var shown = await RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-t", "-A", "-c", "SHOW max_connections;"], cancellationToken).ConfigureAwait(false);
            return int.TryParse(shown.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning("Couldn't read the running database's connection limit ({Reason}); each game server reads it itself.", ex.Message);
            return null;
        }
    }

    /// <summary>
    /// The settings PostgreSQL is started with (<c>pg_ctl start -o</c>). Given on the command line, they win over the
    /// save folder's <c>postgresql.conf</c> (also over a value a host set there): a new save folder and one made by an
    /// earlier version get the same limit at every start, and nothing in the save folder is written.
    /// </summary>
    /// <param name="port">The database port.</param>
    /// <param name="databaseDirectory">The database directory (the socket's folder on Linux and macOS).</param>
    /// <param name="maxConnections">The <c>max_connections</c> to start with; <c>null</c> for PostgreSQL's default.</param>
    /// <returns>The settings.</returns>
    /// <summary>Maximum UTF-8 byte length of a Unix-domain socket path (<c>sun_path</c> minus NUL) on macOS.</summary>
    internal const int MacOsUnixSocketPathMaxBytes = 103;

    /// <summary>
    /// Resolves the directory passed to PostgreSQL's <c>unix_socket_directories</c>. On macOS, paths whose
    /// <c>.s.PGSQL.&lt;port&gt;</c> socket path exceeds 103 UTF-8 bytes (checking both raw and APFS NFD forms)
    /// fall back to a short user-private directory under <c>/tmp</c>. Windows and Linux keep <paramref name="databaseDirectory"/>.
    /// </summary>
    /// <param name="port">The PostgreSQL port.</param>
    /// <param name="databaseDirectory">The database directory.</param>
    /// <param name="isMacOs">Whether running on macOS.</param>
    /// <param name="userId">Effective user ID override (tests only); defaults to <c>geteuid()</c> on macOS.</param>
    /// <returns>The directory to place PostgreSQL's Unix socket in.</returns>
    internal static string ResolveUnixSocketDirectory(int port, string databaseDirectory, bool isMacOs, uint? userId = null)
    {
        if (!isMacOs)
        {
            return databaseDirectory;
        }

        var normalized = databaseDirectory.Normalize(NormalizationForm.FormD);
        var socketName = $".s.PGSQL.{port}";
        var maxBytes = Math.Max(
            Encoding.UTF8.GetByteCount(Path.Combine(databaseDirectory, socketName)),
            Encoding.UTF8.GetByteCount(Path.Combine(normalized, socketName)));
        if (maxBytes <= MacOsUnixSocketPathMaxBytes)
        {
            return databaseDirectory;
        }

        var uid = userId ?? GetEffectiveUid();
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12];
        return $"/tmp/hnmo-pg-{uid}-{hash}";
    }

    internal static string EscapeShellSingleQuoted(string value)
        => value.Replace("'", "'\\''", StringComparison.Ordinal);

    [DllImport("libc")]
    private static extern uint geteuid();

    private static uint GetEffectiveUid()
        => OperatingSystem.IsWindows() ? 0u : geteuid();

    private static void EnsurePrivateUnixSocketDirectory(string socketDirectory)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        var expectedUid = GetEffectiveUid().ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!Directory.Exists(socketDirectory))
        {
            if (File.Exists(socketDirectory) || new DirectoryInfo(socketDirectory).LinkTarget is not null)
            {
                throw new InvalidOperationException($"Cannot use unsafe PostgreSQL socket path '{socketDirectory}'.");
            }

            Directory.CreateDirectory(socketDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var statInfo = ReadUnixStatOwnerAndType(socketDirectory);
        if (statInfo != $"{expectedUid}:Directory")
        {
            throw new InvalidOperationException($"Cannot use PostgreSQL socket directory '{socketDirectory}' (expected owner uid {expectedUid} and Directory, got '{statInfo}').");
        }

        File.SetUnixFileMode(socketDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string ReadUnixStatOwnerAndType(string path)
    {
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/stat", ["-f", "%u:%HT", path])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        });
        if (process is null)
        {
            return string.Empty;
        }

        var output = process.StandardOutput.ReadToEnd().Trim();
        return process.WaitForExit(5_000) && process.ExitCode == 0 ? output : string.Empty;
    }

    internal static string DatabaseStartSettings(int port, string databaseDirectory, int? maxConnections)
        => DatabaseStartSettings(port, databaseDirectory, maxConnections, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    internal static string DatabaseStartSettings(int port, string databaseDirectory, int? maxConnections, bool isWindows, bool isMacOs, uint? userId = null, string? socketDirectoryOverride = null)
    {
        // Only reachable from this computer. Enable prepared transactions so Season 9 / Arena two-phase shared-coin
        // coordination works on new and existing save folders without editing postgresql.conf.
        var settings = $"-p {port} -c listen_addresses=127.0.0.1 {DatabaseConnectionLimits.PreparedTransactionsStartSettings}";
        if (maxConnections is { } limit)
        {
            // Up to three server programs (Season 6.3, Season 9, the Arena) share this database server; their pools
            // together stay well below this limit (DatabaseConnectionLimits). PostgreSQL's default is 100.
            settings += $" {DatabaseConnectionLimits.StartSettingsFor(limit)}";
        }

        if (!isWindows)
        {
            // Linux and macOS: keep the database's socket file in the save folder when it fits the OS socket path limit.
            var socketDirectory = socketDirectoryOverride ?? ResolveUnixSocketDirectory(port, databaseDirectory, isMacOs, userId);
            settings += $" -c unix_socket_directories='{EscapeShellSingleQuoted(socketDirectory)}'";
        }

        return settings;
    }

    internal string HostSeasonDatabaseName(string season) => HnmoSeasonInstance.DatabaseNameFor(season, this.SharedDatabaseName());

    internal string HostSeasonDatabaseName(string season, bool standaloneSharedHost)
        => HnmoSeasonInstance.ResolveRealmDatabaseName(season, this.SharedDatabaseName(), standaloneSharedHost);

    /// <summary>The database a season's program uses in the launcher's save game database: hnmo (or hnmo_s6 in standalone split mode), hnmo_s9, hnmo_arena, or hnmo_classic.</summary>
    /// <param name="season">The season key (HnmoSeasonInstance).</param>
    /// <returns>The database name.</returns>
    internal static string SeasonDatabaseName(string season) => HnmoSeasonInstance.DatabaseNameFor(season, MainDatabaseName);

    /// <summary>The database a season's program uses, splitting Season 6.3 onto <c>hnmo_s6</c> when <paramref name="standaloneSharedHost"/> is <see langword="true"/>.</summary>
    /// <param name="season">The season key (HnmoSeasonInstance).</param>
    /// <param name="standaloneSharedHost">Whether standalone Shared Host split mode is enabled.</param>
    /// <returns>The database name.</returns>
    internal static string SeasonDatabaseName(string season, bool standaloneSharedHost)
        => HnmoSeasonInstance.ResolveRealmDatabaseName(season, MainDatabaseName, standaloneSharedHost);

    // The launcher creates the empty database through the maintenance database, so the game server's first probes
    // find it (no 'FATAL: database "hnmo" does not exist' lines in PostgreSQL's log). The server keeps the empty
    // database and builds its tables in it; it drops a database only when it has tables or on -reinit.
    // Returns true ONLY when this call actually created a brand-new empty database.
    private async Task<bool> EnsureDatabaseExistsAsync(string database, CancellationToken cancellationToken)
    {
        // A few tries: right after the first start PostgreSQL can still refuse a connection for a moment on a slow
        // disk. A failure is written at warning level (with what psql said) so the first-run log shows why the
        // database log has a note, instead of the reason being lost.
        const int Tries = 3;
        for (var attempt = 1; attempt <= Tries; attempt++)
        {
            try
            {
                var psql = this.PostgresTool("psql");
                var found = await RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT 1 FROM pg_database WHERE datname = '{database}';"], cancellationToken).ConfigureAwait(false);
                if (found.Trim() != "1")
                {
                    if (await this.HasCopyOfInterruptedRestoreAsync(database, cancellationToken).ConfigureAwait(false))
                    {
                        logger.LogWarning("The {Database} database isn't created: its data still waits in a copy of an interrupted snapshot restore. The game server puts it back.", database);
                        return false;
                    }

                    await RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE {database};"], cancellationToken).ConfigureAwait(false);
                    await RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"REVOKE ALL ON DATABASE {database} FROM PUBLIC;"], cancellationToken).ConfigureAwait(false);
                    logger.LogInformation("The {Database} database is created (empty; the game server builds its tables).", database);
                    return true;
                }

                return false;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                if (attempt == Tries)
                {
                    // Fail closed for --init-world: never report created when creation could not be verified.
                    logger.LogWarning("Couldn't make sure the {Database} database exists before the game server starts ({Reason}); the database log may show a few harmless notes.", database, ex.Message);
                    return false;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }

        return false;
    }

    // Between the two renames of a snapshot restore the database has no name of its own, only the one of its old copy. The
    // server renames it back; a new empty database must not take its place. An error is the caller's to handle.
    private async Task<bool> HasCopyOfInterruptedRestoreAsync(string database, CancellationToken cancellationToken)
    {
        var found = await RunPsqlAsync(
            this.PostgresTool("psql"),
            options.DatabasePort,
            this.CurrentDatabasePassword(),
            "postgres",
            ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT 'copy' FROM pg_database WHERE datname ~ '{SnapshotCopyNames.GetOldCopyPattern(database)}' LIMIT 1;"],
            cancellationToken).ConfigureAwait(false);
        return found.Trim() == "copy";
    }

    // The answer of the probe for old data is kept for good, so it isn't asked while the data waits in a copy. When this can't
    // be read, the probe runs as usual: it keeps nothing when it can't read the database either.
    private async Task<bool> WaitsDataInCopyAsync(string database, CancellationToken cancellationToken)
    {
        try
        {
            var found = await RunPsqlAsync(this.PostgresTool("psql"), options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT 1 FROM pg_database WHERE datname = '{database}';"], cancellationToken).ConfigureAwait(false);
            return found.Trim() != "1" && await this.HasCopyOfInterruptedRestoreAsync(database, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    // Whether an earlier first start of a season ended before its world was finished. When it can't be read, the answer is no:
    // then the server refuses, instead of building a world over data which nobody has seen.
    private async Task<bool> IsWorldUnfinishedAsync(string database, CancellationToken cancellationToken)
    {
        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(this.BuildOwnerConnectionString()) { Database = database, Timeout = 10 }.ConnectionString;
            var state = await RealmWorldProbe.InspectAsync(connectionString, cancellationToken).ConfigureAwait(false);
            if (!RealmWorldProbe.MayBuildWorld(state))
            {
                return false;
            }

            logger.LogWarning("The first start of the {Database} database was interrupted ({State}); its game world is built now.", database, state);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or IOException or TimeoutException or System.Net.Sockets.SocketException)
        {
            logger.LogWarning("Couldn't read whether the {Database} database has a finished game world ({Reason}); none is built.", database, ex.Message);
            return false;
        }
    }

    // Checks whether the legacy shared database already holds a seeded Season 6.3 world (config."GameConfiguration").
    // Fails closed (returns true) on probe errors so --init-world is never passed to split s6 on an upgrading host.
    private async Task<bool> DoesDatabaseHaveLegacyWorldAsync(string database, CancellationToken cancellationToken)
    {
        if (this.DoesDatabaseHaveLegacyWorldForTests is { } forTests)
        {
            return await forTests(database, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var psql = this.PostgresTool("psql");
            var exists = await RunPsqlAsync(
                psql,
                options.DatabasePort,
                this.CurrentDatabasePassword(),
                "postgres",
                ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT 1 FROM pg_database WHERE datname = '{database}';"],
                cancellationToken).ConfigureAwait(false);
            if (exists.Trim() != "1")
            {
                // The world may be in the copy, so it isn't a new installation.
                return await this.HasCopyOfInterruptedRestoreAsync(database, cancellationToken).ConfigureAwait(false);
            }

            var hasTables = await RunPsqlAsync(
                psql,
                options.DatabasePort,
                this.CurrentDatabasePassword(),
                database,
                ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", "SELECT (to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL AND to_regclass('config.\"GameConfiguration\"') IS NOT NULL)::text;"],
                cancellationToken).ConfigureAwait(false);
            if (!string.Equals(hasTables.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var hasRows = await RunPsqlAsync(
                psql,
                options.DatabasePort,
                this.CurrentDatabasePassword(),
                database,
                ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", "SELECT EXISTS (SELECT 1 FROM config.\"GameConfiguration\")::text;"],
                cancellationToken).ConfigureAwait(false);
            return string.Equals(hasRows.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning("Could not probe whether {Database} contains a legacy Season 6.3 world ({Reason}); assuming it may exist so split s6 will not receive --init-world.", database, ex.Message);
            return true;
        }
    }

    // Runs a long step and says every 15 seconds that it is still going, so the window never looks stuck.
    private static Task WithProgressAsync(ILogger log, string message, Func<Task> work) =>
        WithProgressAsync<object?>(log, message, async () =>
        {
            await work().ConfigureAwait(false);
            return null;
        });

    private static async Task<T> WithProgressAsync<T>(ILogger log, string message, Func<Task<T>> work)
    {
        var started = DateTime.UtcNow;
        using var done = new CancellationTokenSource();
        var ticker = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), done.Token).ConfigureAwait(false);
                    log.LogInformation("{Message}... ({Seconds} s)", message, (int)(DateTime.UtcNow - started).TotalSeconds);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            await done.CancelAsync().ConfigureAwait(false);
            await ticker.ConfigureAwait(false);
        }
    }

    private async Task<bool> DatabaseRunningAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RunAsync(this.PostgresTool("pg_ctl"), ["status", "-D", DatabasePath.For(this.DatabaseDirectory)], cancellationToken).ConfigureAwait(false);
            return true; // exit code 0: running
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Counts the programs which run after the planned starts, and with a Shared Host also decides which of the planned seasons get small pools.</summary>
    /// <param name="includePrimaryStart">Whether the primary program (Season 6.3 or the Shared Host) starts, too.</param>
    /// <param name="plannedSecondaries">The seasons which are about to start.</param>
    /// <returns>The number of programs.</returns>
    private int ResolveRunningProgramCountForPoolsLocked(bool includePrimaryStart, IReadOnlyCollection<SecondaryProgram>? plannedSecondaries = null)
    {
        this._poolPlan = this.IsStandaloneSharedHostMode() && plannedSecondaries is not null
            ? SeasonSwitchRestarts.PlanStarts(
                this.StartedForPrograms(),
                plannedSecondaries.Where(s => s.Process is not { HasExited: false }).Select(s => s.Season).ToArray(),
                this._databaseMaxConnections)
            : null;
        var count = (includePrimaryStart || this._server is { HasExited: false }) ? 1 : 0;
        foreach (var sec in this.AllRealmSlots())
        {
            if (sec.Process is { HasExited: false } || plannedSecondaries?.Contains(sec) == true)
            {
                count++;
            }
        }

        return Math.Max(1, count);
    }

    private async Task<bool> CanSecondaryStartInSyncLockedAsync(SecondaryProgram secondary, CancellationToken cancellationToken)
    {
        if (!secondary.Enabled() || secondary.Process is { HasExited: false })
        {
            return false;
        }

        if (this.CheckSeasonSwitchStartBlocked(secondary.Season).Blocked)
        {
            return false;
        }

        if (secondary.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            return false;
        }

        if (!this.HasServerBinary())
        {
            return false;
        }

        var port = this.IsStandaloneSharedHostMode() ? 0 : secondary.ConnectPort();
        var adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
        return !await IsAnyPortOpenAsync(port, adminPort, cancellationToken).ConfigureAwait(false);
    }

    private async Task RestartSiblingsInDependencyOrderLockedAsync(
        IReadOnlyList<SecondaryProgram> siblings,
        int poolCount,
        CancellationToken cancellationToken)
    {
        foreach (var sibling in siblings.OrderBy(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)))
        {
            if (!sibling.Enabled())
            {
                continue;
            }

            var siblingAdmission = this.EvaluateStartAdmission(this.EffectiveHostSettings(), sibling.Season, this.RunningRealmsSnapshot());
            if (!siblingAdmission.Allowed)
            {
                _ = this.BuildAdmissionFailureOutcome(siblingAdmission, [sibling.Season]);
                logger.LogWarning("Season admission refused restarting sibling {Name}: {Reason}", sibling.Name, siblingAdmission.ReasonEn);
                continue;
            }

            if (string.Equals(sibling.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                && !this.AreArenaDependenciesRunningUnlocked())
            {
                sibling.DownReason = "arena-requires-running-realms";
                sibling.LastError = "Arena cannot restart until one other season is running: Season 6.3, Season 9 or Classic.";
                logger.LogWarning("Refused restarting sibling Arena because no other season (Season 6.3, Season 9 or Classic) is running.");
                continue;
            }

            await this.StartSecondaryDetailedUnlockedAsync(sibling, cancellationToken, poolCount).ConfigureAwait(false);
        }
    }

    /// <summary>Stops the running seasons whose database pools have to become smaller before others start (<see cref="SeasonSwitchRestarts"/>).</summary>
    /// <param name="starting">The seasons which are about to start.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The stopped seasons, for the caller to start again.</returns>
    internal async Task<(bool RestartPrimary, List<SecondaryProgram> RestartedSecondaries)> RestartMismatchedPoolProfileRealmsLockedAsync(
        IReadOnlyCollection<string> starting,
        CancellationToken cancellationToken)
    {
        var (restartPrimary, restartedSecondaries, _) = await this.RestartMismatchedPoolProfileRealmsDetailedLockedAsync(starting, cancellationToken).ConfigureAwait(false);
        return (restartPrimary, restartedSecondaries);
    }

    private async Task<(bool RestartPrimary, List<SecondaryProgram> RestartedSecondaries, DetailedLifecycleOutcome? StopFailure)> RestartMismatchedPoolProfileRealmsDetailedLockedAsync(
        IReadOnlyCollection<string> starting,
        CancellationToken cancellationToken)
    {
        var startedFor = this.StartedForPrograms();
        var on = startedFor.Keys.Union(starting, StringComparer.Ordinal).ToArray();
        var keepRunning = startedFor.Keys
            .Where(s => !(s == HnmoSeasonInstance.SeasonSix ? this.IsSeasonSixEnabled() : this.FindSecondary(s)?.Enabled() is true)
                || this.CheckSeasonSwitchStartBlocked(s).Blocked)
            .ToArray();
        var standalone = this.IsStandaloneSharedHostMode();
        var restarts = SeasonSwitchRestarts.Get(startedFor, on, this._databaseMaxConnections, keepRunning, standalone);
        var restartPrimary = false;
        var restartedSecondaries = new List<SecondaryProgram>();
        var label = PrimaryDisplayName(standalone);

        if (!standalone && restarts.Contains(HnmoSeasonInstance.SeasonSix) && this._server is { HasExited: false })
        {
            logger.LogWarning(
                "The database pools of {TargetCount} running realms don't fit max_connections={MaxConnections}; restarting Season 6.3 with smaller ones (was started for {PreviousCount}).",
                on.Length,
                this._databaseMaxConnections,
                this._primaryLaunchedProgramCount);
            this._serverRestarting = true;
            var stopRes = await this.StopPrimaryUnlockedAsync(forRestart: true, cancellationToken).ConfigureAwait(false);
            if (!stopRes.ProcessExited)
            {
                this._serverRestarting = false;
                return (
                    false,
                    restartedSecondaries,
                    DetailedLifecycleOutcome.Failure(
                        StatusCodes.Status409Conflict,
                        "processStillRunning",
                        stopRes.FailureReason ?? $"{label} process did not exit.",
                        $"Tiến trình {label} chưa thoát."));
            }

            var connectPort = ResolveConnectServerPort(LoadLiveHostSettings(options), options);
            var adminPort = Uri.TryCreate(standalone ? this.SharedHostAdminUrl() : this.SeasonSixAdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
            _ = await this.WaitForPortsClosedAfterStopAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false);
            restartPrimary = true;

            if (!stopRes.GracefulSaveCommitted)
            {
                return (
                    restartPrimary,
                    restartedSecondaries,
                    DetailedLifecycleOutcome.Failure(
                        StatusCodes.Status500InternalServerError,
                        "gracefulStopFailed",
                        (stopRes.FailureReason ?? $"{label} did not exit cleanly before pool resize.") + $" Already stopped for restart: {label}.",
                        $"{label} chưa xác nhận lưu người chơi và thoát an toàn trước khi điều chỉnh kết nối. Đã dừng để khởi động lại: {label}."));
            }
        }

        foreach (var sec in this.AllRealmSlots())
        {
            if (!restarts.Contains(sec.Season) || sec.Process is not { HasExited: false })
            {
                continue;
            }

            logger.LogWarning(
                "The database pools of {TargetCount} running realms don't fit max_connections={MaxConnections}; restarting {Name} with smaller ones (was started for {PreviousCount}).",
                on.Length,
                this._databaseMaxConnections,
                sec.Name,
                sec.LaunchedProgramCount);
            sec.Restarting = true;
            var stopRes = await this.StopSecondaryUnlockedAsync(sec, forRestart: true, cancellationToken).ConfigureAwait(false);
            if (!stopRes.ProcessExited)
            {
                sec.Restarting = false;
                var endedNames = new List<string>();
                if (restartPrimary)
                {
                    endedNames.Add(label);
                }

                foreach (var endedSec in restartedSecondaries)
                {
                    endedNames.Add(endedSec.Name);
                }

                var endedSuffixEn = endedNames.Count > 0 ? $" Already stopped for restart: {string.Join(", ", endedNames)}." : string.Empty;
                var endedSuffixVi = endedNames.Count > 0 ? $" Đã dừng để khởi động lại: {string.Join(", ", endedNames)}." : string.Empty;
                return (
                    restartPrimary,
                    restartedSecondaries,
                    DetailedLifecycleOutcome.Failure(
                        StatusCodes.Status409Conflict,
                        "processStillRunning",
                        (stopRes.FailureReason ?? $"{sec.Name} process did not exit.") + endedSuffixEn,
                        $"Tiến trình {sec.Name} chưa thoát.{endedSuffixVi}"));
            }

            var port = standalone ? 0 : sec.ConnectPort();
            var adminPort = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
            _ = await this.WaitForPortsClosedAfterStopAsync(port, adminPort, cancellationToken).ConfigureAwait(false);
            restartedSecondaries.Add(sec);

            if (!stopRes.GracefulSaveCommitted)
            {
                var endedNames = new List<string>();
                if (restartPrimary)
                {
                    endedNames.Add(label);
                }

                foreach (var endedSec in restartedSecondaries)
                {
                    endedNames.Add(endedSec.Name);
                }

                var endedSuffixEn = endedNames.Count > 0 ? $" Already stopped for restart: {string.Join(", ", endedNames)}." : string.Empty;
                var endedSuffixVi = endedNames.Count > 0 ? $" Đã dừng để khởi động lại: {string.Join(", ", endedNames)}." : string.Empty;
                return (
                    restartPrimary,
                    restartedSecondaries,
                    DetailedLifecycleOutcome.Failure(
                        StatusCodes.Status500InternalServerError,
                        "gracefulStopFailed",
                        (stopRes.FailureReason ?? $"{sec.Name} did not exit cleanly before pool resize.") + endedSuffixEn,
                        $"{sec.Name} chưa xác nhận lưu người chơi và thoát an toàn trước khi điều chỉnh kết nối.{endedSuffixVi}"));
            }
        }

        return (restartPrimary, restartedSecondaries, null);
    }
    private static async Task<bool> IsAnyPortOpenAsync(int port1, int port2, CancellationToken cancellationToken)
    {
        if (port1 > 0 && await IsPortOpenAsync(port1, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        return port2 > 0 && await IsPortOpenAsync(port2, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> WaitForPortsClosedAfterStopAsync(int port1, int port2, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            if (!await IsAnyPortOpenAsync(port1, port2, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }

        return !await IsAnyPortOpenAsync(port1, port2, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(bool Ok, string? Error)> StartPrimaryUnlockedAsync(CancellationToken cancellationToken, LaunchProgressReporter? progress = null)
    {
        var outcome = await this.StartPrimaryDetailedUnlockedAsync(cancellationToken, progress).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    private async Task<DetailedLifecycleOutcome> StartPrimaryDetailedUnlockedAsync(CancellationToken cancellationToken, LaunchProgressReporter? progress = null, int? programCount = null)
    {
        if (this._server is { HasExited: false })
        {
            return DetailedLifecycleOutcome.Success();
        }

        var s6SwitchBlock = this.CheckPrimarySwitchStartBlocked();
        if (s6SwitchBlock.Blocked)
        {
            this._downReason = s6SwitchBlock.ReasonKey;
            this._lastPrimaryError = s6SwitchBlock.MessageEn;
            this.LastError = s6SwitchBlock.MessageEn;
            logger.LogWarning("Season switch refused starting Season 6.3: {Reason}", s6SwitchBlock.MessageEn);
            return DetailedLifecycleOutcome.Failure(
                StatusCodes.Status409Conflict,
                s6SwitchBlock.ReasonKey!,
                s6SwitchBlock.MessageEn!,
                s6SwitchBlock.MessageVi!,
                $"{s6SwitchBlock.MessageEn} / {s6SwitchBlock.MessageVi}");
        }

        if (this.CheckStartBlockedLifecycleFailure() is { } blockedOutcome)
        {
            this._lastPrimaryError = blockedOutcome.Error;
            this.LastError = blockedOutcome.Error;
            logger.LogWarning("{Message}", blockedOutcome.Error);
            return blockedOutcome;
        }

        var standalone = this.IsStandaloneSharedHostMode();
        var label = PrimaryDisplayName(standalone);
        CancellationTokenSource linked;
        lock (this._cancelGate)
        {
            if (this._allCancelWaiters > 0 || this._primaryCancelWaiters > 0)
            {
                var cancelledMsg = $"{label} start cancelled because a stop was requested.";
                this._downReason = "stopped";
                this._lastPrimaryError = cancelledMsg;
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", cancelledMsg, $"Đã hủy bật {label} vì có yêu cầu dừng.");
            }

            this._primaryStartCts.Dispose();
            this._primaryStartCts = new CancellationTokenSource();
            linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, this._primaryStartCts.Token, cancellationToken);
        }

        this.MarkLifecycleActive();

        long generation = 0;
        Process? startedProc = null;
        using (linked)
        {
            try
            {
                var connectPort = ResolveConnectServerPort(LoadLiveHostSettings(options), options);
                await this.StopLeftoverPidFileAsync(this.ServerPidFile, connectPort, label, linked.Token).ConfigureAwait(false);
                if (await IsPortOpenAsync(connectPort, linked.Token).ConfigureAwait(false))
                {
                    var owner = PortOwner.Describe(connectPort);
                    var msg =
                        $"Another program uses port {connectPort}"
                        + (owner is null ? " (another HNMO folder, or a game server started by hand)" : $": {owner}")
                        + ". Close it (Task Manager: \".NET Host\" / \"dotnet\" / \"HNMO\"), or restart the computer, then start HNMO again.";
                    this._lastPrimaryError = msg;
                    this._downReason = "port-in-use";
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", msg, $"Một chương trình khác đang dùng cổng {label} ({connectPort}).");
                }

                var adminUrl = standalone ? this.SharedHostAdminUrl() : this.SeasonSixAdminUrl();
                var adminPort = Uri.TryCreate(adminUrl, UriKind.Absolute, out var adminUri) ? adminUri.Port : 0;
                await InstallerAdminPort.ReleaseAsync(adminPort).ConfigureAwait(false);
                if (adminPort > 0 && await IsPortOpenAsync(adminPort, linked.Token).ConfigureAwait(false))
                {
                    var owner = PortOwner.Describe(adminPort);
                    var msg = $"Another program uses port {adminPort}{(owner is null ? string.Empty : $": {owner}")} ({label} admin panel).";
                    this._lastPrimaryError = msg;
                    this._downReason = "port-in-use";
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", msg, $"Một chương trình khác đang dùng cổng {label} ({adminPort}).");
                }

                if (!this.HasServerBinary())
                {
                    const string MissingMsg = "The game server executable is missing in the server folder.";
                    this._downReason = "missing-binary";
                    this._lastPrimaryError = MissingMsg;
                    this.LastError = MissingMsg;
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "serverProgramMissing", MissingMsg, "Thiếu tệp thực thi server game trong thư mục server.");
                }

                this._primaryIntentionalStop = false;
                this._serverZeroExitCount = 0;
                this._downReason = null;
                this._lastPrimaryError = null;
                this.ResetPrimaryWebReadiness("starting");

                generation = Interlocked.Increment(ref this._serverGeneration);
                startedProc = await this.StartServerUnlockedAsync(generation, adminUrl, progress, programCount, linked.Token).ConfigureAwait(false);
                Func<bool> serverExited = () => Volatile.Read(ref this._serverGeneration) != generation
                    || !ReferenceEquals(this._server, startedProc)
                    || startedProc.HasExited;

                if (progress is not null)
                {
                    await WithProgressAsync(logger, "Still starting the game server (the first start takes a few minutes)", () => WaitForPortAsync(connectPort, ServerStartTimeout, linked.Token, serverExited)).ConfigureAwait(false);
                }
                else
                {
                    await WaitForPortAsync(connectPort, ServerStartTimeout, linked.Token, serverExited).ConfigureAwait(false);
                }

                if (adminPort > 0)
                {
                    await WaitForPortAsync(adminPort, ServerStartTimeout, linked.Token, serverExited).ConfigureAwait(false);
                }

                if (startedProc.HasExited)
                {
                    throw new InvalidOperationException($"{label} exited unexpectedly during startup (exit code {startedProc.ExitCode}).");
                }

                return DetailedLifecycleOutcome.Success();
            }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
            {
                var startedExitCode = startedProc is null ? null : TryReadExitCode(startedProc);
                if (generation != 0)
                {
                    this.CleanupAbortedPrimaryStart(startedProc, generation);
                }

                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                if (RefusedStart(startedExitCode) is { } refusal)
                {
                    this._downReason = "failed";
                    this._lastPrimaryError = refusal.Both;
                    this.LastError = refusal.Both;
                    this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "failed");
                    logger.LogError("Season 6.3 doesn't start: {Message}", refusal.Both);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, refusal.Key, refusal.En, refusal.Vi, refusal.Both);
                }

                var cancelledByStop = ex is OperationCanceledException;
                var earlyExit = !cancelledByStop
                    && (ex.Message.Contains("stopped before opening port", StringComparison.OrdinalIgnoreCase)
                        || ex.Message.Contains("exited unexpectedly during startup", StringComparison.OrdinalIgnoreCase));
                var msg = cancelledByStop
                    ? $"{label} start cancelled because a stop was requested."
                    : ex.Message;
                this._downReason = cancelledByStop ? "stopped" : "failed";
                this._lastPrimaryError = msg;
                this.ResetPrimaryWebReadiness(cancelledByStop ? "stopped" : "failed");
                logger.LogWarning("{Label} didn't start cleanly: {Message}", label, msg);
                return cancelledByStop
                    ? DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", msg, $"Đã hủy bật {label} vì có yêu cầu dừng.")
                    : earlyExit
                        ? DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "processExitedEarly", msg, $"{label} đã thoát trước khi mở cổng ({msg}).")
                        : DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "startupFailed", msg, $"Không thể khởi động {label}: {msg}");
            }
        }
    }

    // The Shared Host holds every realm's connect server, so while it is down no enabled realm can be offered to web
    // players; in the legacy layout the primary process is Season 6.3 itself.
    internal void ResetPrimaryWebReadiness(string reason)
    {
        if (this.WebReadiness is not { } readiness)
        {
            return;
        }

        if (!this.IsStandaloneSharedHostMode())
        {
            readiness.Reset(HnmoSeasonInstance.SeasonSix, reason);
            return;
        }

        foreach (var slot in this.AllRealmSlots().Where(s => s.Enabled()))
        {
            readiness.Reset(slot.Season, reason);
        }
    }

    private void CleanupAbortedPrimaryStart(Process? startedProc, long generation)
    {
        if (Volatile.Read(ref this._serverGeneration) == generation)
        {
            Interlocked.Increment(ref this._serverGeneration);
        }

        if (startedProc is not null)
        {
            try
            {
                if (!startedProc.HasExited)
                {
                    startedProc.Kill(entireProcessTree: true);
                    startedProc.WaitForExit(3000);
                }
            }
            catch
            {
            }

            if (ReferenceEquals(this._server, startedProc))
            {
                this._server = null;
                this._serverShutdownToken = null;
            }
        }

        try
        {
            if (File.Exists(this.ServerPidFile))
            {
                File.Delete(this.ServerPidFile);
            }
        }
        catch
        {
        }

        this._serverLogWriter?.Dispose();
        this._serverLogWriter = null;
    }

    /// <summary>Tells a game server where the settings file is, and makes sure that it is there.</summary>
    internal static void HandOverSettingsFile(IDictionary<string, string?> environment, string? settingsPath, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            return;
        }

        environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
        try
        {
            if (HostSettingsStore.PutBackIfMissing(settingsPath))
            {
                logger.LogWarning("The host's settings file was gone: HNMO wrote it again with the settings it last read.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The host's settings file is gone and couldn't be written again.");
        }
    }

    private async Task<Process> StartServerUnlockedAsync(long generation, string adminUrl, LaunchProgressReporter? launchProgress, int? programCount, CancellationToken cancellationToken)
    {
        var serverDirectory = this.Full(options.ServerPath);
        var (gameAddress, refreshSeconds) = this.CurrentGameAddress();
        var (program, arguments, bundledRuntimeDir) = ResolveServerInvocation(serverDirectory, options.ServerProgram, gameAddress);

        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = serverDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        if (bundledRuntimeDir is not null)
        {
            start.Environment["DOTNET_ROOT"] = bundledRuntimeDir;
        }

        ApplyBundleExtractDirectory(start.Environment, this.SaveFullPath);

        start.Environment["ASPNETCORE_URLS"] = adminUrl;
        start.Environment[HostSettingsStore.LauncherWebPortVariableName] = options.WebPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (options.FolderPortOffset > 0)
        {
            start.Environment[DeveloperFolderPortPlanner.EnvironmentVariableName] = options.FolderPortOffset.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (this._databaseMaxConnections is { } maxConnections)
        {
            // The pools of the server program fit the connections PostgreSQL runs with (DatabaseConnectionLimits).
            start.Environment[DatabaseConnectionLimits.MaxConnectionsVariableName] = maxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var effectiveProgramCount = Math.Max(1, programCount ?? this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true));
        this._primaryLaunchedProgramCount = effectiveProgramCount;
        start.Environment[DatabaseConnectionLimits.ProgramCountVariableName] = effectiveProgramCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        logger.LogInformation(
            "Starting {Name} with {Var}={ProgramCount} (poolProfile={Profile}).",
            PrimaryDisplayName(this.IsStandaloneSharedHostMode()),
            DatabaseConnectionLimits.ProgramCountVariableName,
            effectiveProgramCount,
            this.IsStandaloneSharedHostMode() ? "shared host" : DatabaseConnectionLimits.IsCompactForProgramCount(effectiveProgramCount) ? "compact" : "standard");

        this.ApplyChildDatabaseEnvironment(start.Environment);
        start.Environment["HNMO_S9_DATA_AVAILABLE"] = options.SeasonNineDataAvailable ? "1" : "0";
        ServerStartArguments.ApplyEnvironment(start.Environment, gameAddress, refreshSeconds);
        if (ServerStartArguments.IsGatewayMode(gameAddress))
        {
            logger.LogInformation("Gateway mode: the game servers advertise {Address} to players from the internet.", gameAddress!.Trim());
        }
        if (options.HostSetupToken.Length > 0)
        {
            start.Environment[HostSetupSecret.EnvironmentVariableName] = options.HostSetupToken;
        }

        HandOverSettingsFile(start.Environment, options.SettingsFilePath, logger);

        var standalone = this.IsStandaloneSharedHostMode();
        if (standalone)
        {
            var liveForShared = LoadLiveHostSettings(options);
            foreach (var pair in BuildSharedHostEnvironment(options.HostSetupToken, ResolveSharedDatabaseName(liveForShared)))
            {
                start.Environment[pair.Key] = pair.Value;
            }
        }

        var effectiveSharedDb = this.EffectiveHostSettings().DatabaseName;
        var sharedDbName = string.IsNullOrWhiteSpace(effectiveSharedDb) ? MainDatabaseName : effectiveSharedDb.Trim();
        await this.PrepareAndApplySeasonDatabaseLoginAsync(
            start,
            targetDatabase: sharedDbName,
            seasonKey: standalone ? null : HnmoSeasonInstance.SeasonSix,
            isSharedHost: standalone,
            passInitWorld: false,
            gameAddress,
            cancellationToken).ConfigureAwait(false);

        this._serverShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        start.Environment["HNMO_SHUTDOWN_TOKEN"] = this._serverShutdownToken;

        this._serverLogWriter?.Dispose();
        var cfg = MaintenanceSettings.Load(this.SaveFullPath);
        var logWriter = new RollingLogWriter(
            this.LogDirectory,
            "server.log",
            Math.Max(1L, cfg.MaxLogFileMb) * 1024L * 1024L,
            cfg.MaxLogDays,
            Math.Max(10L, cfg.MaxLogTotalMb) * 1024L * 1024L);
        this._serverLogWriter = logWriter;
        Interlocked.Exchange(ref this._serverStartedAtTicks, DateTimeOffset.UtcNow.Ticks);
        var startedProc = Process.Start(start) ?? throw new InvalidOperationException("The game server didn't start.");
        this._server = startedProc;
        File.WriteAllText(this.ServerPidFile, $"{startedProc.Id} {startedProc.StartTime.ToUniversalTime().Ticks}");
        startedProc.OutputDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); launchProgress?.ObserveServerLine(e.Data); } };
        startedProc.ErrorDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); launchProgress?.ObserveServerLine(e.Data); } };
        startedProc.BeginOutputReadLine();
        startedProc.BeginErrorReadLine();
        startedProc.EnableRaisingEvents = true;
        startedProc.Exited += (_, _) =>
        {
            if (Volatile.Read(ref this._serverGeneration) != generation || !ReferenceEquals(this._server, startedProc))
            {
                return;
            }

            var exitCode = startedProc.ExitCode;
            // Nothing listens any more: stop offering the Realm now, not at the next probe round.
            this.ResetPrimaryWebReadiness("the game server stopped");
            if (exitCode == HostSettingsStore.RestartExitCode && !this._intentionalStop && !this._primaryIntentionalStop && Volatile.Read(ref this._stopped) == 0)
            {
                logger.LogInformation("Restarting HNMO...");
                this.RestartSelf();
                return;
            }

            if (this._intentionalStop || this._primaryIntentionalStop || this._serverRestarting || Volatile.Read(ref this._stopped) != 0)
            {
                return;
            }

            logger.LogWarning("The game server crashed/stopped unexpectedly (exit code {ExitCode}). See {Log}.", exitCode, Path.Combine(this.LogDirectory, "server.log"));
            _ = Task.Run(() => this.HandleUnexpectedServerExitAsync(startedProc, generation, exitCode));
        };
        return startedProc;
    }

    // A program next to Season 6.3's: Season 9 (HostSettings.SeasonNineEnabled; its own database hnmo_s9, ports 100
    // higher, admin panel on the next port) or the Arena (HostSettings.ArenaEnabled; hnmo_arena, ports 200 higher, admin
    // panel two ports up). Logins and coins come from Season 6.3's database. Started after Season 6.3's is up.
    private async Task<(bool Success, string? Error)> StartSecondaryUnlockedAsync(SecondaryProgram secondary, CancellationToken cancellationToken)
    {
        var outcome = await this.StartSecondaryDetailedUnlockedAsync(secondary, cancellationToken).ConfigureAwait(false);
        return (outcome.Ok, outcome.Error);
    }

    private async Task<DetailedLifecycleOutcome> StartSecondaryDetailedUnlockedAsync(SecondaryProgram secondary, CancellationToken cancellationToken, int? programCount = null, bool ignoreDisabledForRollback = false)
    {
        if (!ignoreDisabledForRollback && !secondary.Enabled())
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "seasonDisabled", $"{secondary.Name} is disabled.", $"{secondary.Name} đang tắt.");
        }

        if (secondary.Process is { HasExited: false })
        {
            return DetailedLifecycleOutcome.Success();
        }

        var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(secondary.Season);
        if (secSwitchBlock.Blocked)
        {
            secondary.DownReason = secSwitchBlock.ReasonKey;
            secondary.LastError = secSwitchBlock.MessageEn;
            logger.LogWarning("Season switch refused starting {Name}: {Reason}", secondary.Name, secSwitchBlock.MessageEn);
            return DetailedLifecycleOutcome.Failure(
                StatusCodes.Status409Conflict,
                secSwitchBlock.ReasonKey!,
                secSwitchBlock.MessageEn!,
                secSwitchBlock.MessageVi!,
                $"{secSwitchBlock.MessageEn} / {secSwitchBlock.MessageVi}");
        }

        if (this.CheckStartBlockedLifecycleFailure() is { } blockedOutcome)
        {
            secondary.LastError = blockedOutcome.Error;
            logger.LogWarning("{Message}", blockedOutcome.Error);
            return blockedOutcome;
        }

        if (secondary.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            var err = "Season 9 data pack (Data/packs/s9) is not installed in this folder; Season 9 cannot start.";
            secondary.DownReason = "missing-data";
            secondary.LastError = err;
            logger.LogWarning("{Message}", err);
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "s9DataMissing", err, "Thiếu gói dữ liệu Season 9 (Data/packs/s9) trong bản cài đặt này.");
        }

        var port = secondary.ConnectPort();
        var adminUrl = secondary.AdminUrl();
        var adminPort = Uri.TryCreate(adminUrl, UriKind.Absolute, out var secAdminUri) ? secAdminUri.Port : 0;

        CancellationTokenSource linked;
        lock (secondary.CancelGate)
        {
            if (secondary.CancelWaiters > 0 || Volatile.Read(ref this._allCancelWaiters) > 0)
            {
                var errMsg = $"{secondary.Name} start cancelled because a stop was requested.";
                secondary.DownReason = "stopped";
                secondary.LastError = errMsg;
                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", errMsg, $"Đã hủy bật {secondary.Name} vì có yêu cầu dừng.");
            }

            secondary.StopCts.Dispose();
            secondary.StopCts = new CancellationTokenSource();
            linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, secondary.StopCts.Token, cancellationToken);
        }

        this.MarkLifecycleActive();

        Process? spawnedProcess = null;
        long generation = 0;
        using (linked)
        {
            try
            {
                var standalone = this.IsStandaloneSharedHostMode();
                await this.StopLeftoverPidFileAsync(this.SecondaryPidFile(secondary.Season), port, secondary.Name, linked.Token).ConfigureAwait(false);
                if (!standalone && await IsPortOpenAsync(port, linked.Token).ConfigureAwait(false))
                {
                    var msg = $"{secondary.Name} isn't started: another program uses port {port}.";
                    secondary.DownReason = "port-in-use";
                    secondary.TakenPort = port;
                    secondary.LastError = msg;
                    logger.LogWarning("{Message}", msg);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", msg, $"Một chương trình khác đang dùng cổng {secondary.Name} ({port}).");
                }

                await InstallerAdminPort.ReleaseAsync(adminPort).ConfigureAwait(false);
                if (adminPort > 0 && await IsPortOpenAsync(adminPort, linked.Token).ConfigureAwait(false))
                {
                    var msg = $"{secondary.Name} isn't started: another program uses port {adminPort}.";
                    secondary.DownReason = "port-in-use";
                    secondary.TakenPort = adminPort;
                    secondary.LastError = msg;
                    logger.LogWarning("{Message}", msg);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "portInUse", msg, $"Một chương trình khác đang dùng cổng {secondary.Name} ({adminPort}).");
                }

                var liveSettingsForSecondary = standalone ? LoadLiveHostSettings(options) : null;
                var sharedDbName = this.SharedDatabaseName();
                await this.EnsureDatabaseRunningUnlockedAsync(linked.Token).ConfigureAwait(false);
                var passInitWorld = false;
                if (this._databaseStarted)
                {
                    var databaseName = this.HostSeasonDatabaseName(secondary.Season, standalone);
                    if (standalone
                        && string.Equals(secondary.Season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)
                        && await this.DoesDatabaseHaveLegacyWorldAsync(sharedDbName, linked.Token).ConfigureAwait(false))
                    {
                        var isMoved = options.MovesWorldData ? await this.IsWorldDataMovedAsync(sharedDbName, linked.Token).ConfigureAwait(false) : true;
                        if (isMoved is null)
                        {
                            // Which copy is the right one isn't known, and playing on the wrong one would lose what was played.
                            const string UnknownEn = "Season 6.3 isn't started, because HNMO couldn't read which of its databases is the right one. Nothing was changed. Try again in a moment.";
                            const string UnknownVi = "Season 6.3 chưa bật được vì HNMO chưa đọc được cơ sở dữ liệu nào đang dùng. Không có gì bị thay đổi. Hãy thử lại sau ít phút.";
                            secondary.DownReason = "failed";
                            secondary.LastError = UnknownEn;
                            logger.LogError("{Message}", UnknownEn);
                            return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "worldDataMove", UnknownEn, UnknownVi);
                        }

                        if (isMoved == false)
                        {
                            // Season 6.3 was off when HNMO changed to this mode: its data is moved before it opens.
                            var moved = this.IsUpdateConfirmed()
                                ? await this.RunWorldDataMoveAsync(progress: null, linked.Token).ConfigureAwait(false)
                                : new WorldDataMoveReportResult(false, WorldDataMoveTexts.NotConfirmed);
                            if (!moved.Ok)
                            {
                                var (en, vi) = WorldDataMoveTexts.Explain(new WorldDataMoveState(WorldDataMoveState.Failed, 1, null, moved.Reason, moved.Detail, moved.NeededMegabytes, moved.FreeMegabytes));
                                en = $"Season 6.3 isn't started, because its data couldn't be moved into its own database. {en}";
                                vi = $"Season 6.3 chưa bật được vì chưa chuyển được dữ liệu sang cơ sở dữ liệu riêng. {vi}";
                                secondary.DownReason = "failed";
                                secondary.LastError = en;
                                logger.LogError("{Message} ({Reason}: {Detail})", en, moved.Reason, moved.Detail);
                                return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "worldDataMove", en, vi);
                            }

                            this.RememberWorldDataMove(WorldDataMoveState.Done, moved with { Reason = WorldDataMoveTexts.Moved });
                        }

                        // Upgrading host: leave hnmo_s6 to SplitSeasonSixMigrator and never pass --init-world.
                        logger.LogInformation("Detected legacy Season 6.3 world in {SourceDb}; deferring {TargetDb} creation and migration to SplitSeasonSixMigrator.", sharedDbName, databaseName);
                    }
                    else
                    {
                        var created = await this.EnsureDatabaseExistsAsync(databaseName, linked.Token).ConfigureAwait(false);
                        var isUnfinished = standalone && !created && await this.IsWorldUnfinishedAsync(databaseName, linked.Token).ConfigureAwait(false);
                        passInitWorld = ShouldPassInitWorld(secondary.Season, created, standalone, sourceHasLegacyWorld: false, worldIsUnfinished: isUnfinished);
                    }
                }

                if (!this.HasServerBinary())
                {
                    const string MissingMsg = "The game server executable is missing in the server folder.";
                    secondary.DownReason = "missing-binary";
                    secondary.LastError = MissingMsg;
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status400BadRequest, "serverProgramMissing", MissingMsg, "Thiếu tệp thực thi server game trong thư mục server.");
                }

                var (gameAddress, refreshSeconds) = this.CurrentGameAddress();
                var (program, arguments) = this.ServerCommand(gameAddress, initWorld: passInitWorld);
                var start = new ProcessStartInfo(program, arguments)
                {
                    WorkingDirectory = this.Full(options.ServerPath),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                ApplyBundleExtractDirectory(start.Environment, this.SaveFullPath);
                start.Environment["ASPNETCORE_URLS"] = adminUrl;
                start.Environment[HostSettingsStore.LauncherWebPortVariableName] = options.WebPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (options.FolderPortOffset > 0 && !start.Environment.ContainsKey(DeveloperFolderPortPlanner.EnvironmentVariableName))
                {
                    start.Environment[DeveloperFolderPortPlanner.EnvironmentVariableName] = options.FolderPortOffset.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                if (this._databaseMaxConnections is { } maxConnections)
                {
                    // The pools of the server program fit the connections PostgreSQL runs with (DatabaseConnectionLimits).
                    start.Environment[DatabaseConnectionLimits.MaxConnectionsVariableName] = maxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var effectiveProgramCount = Math.Max(1, programCount ?? this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [secondary]));
                if (this._poolPlan?.TryGetValue(secondary.Season, out var plannedCount) is true)
                {
                    effectiveProgramCount = plannedCount;
                }

                secondary.LaunchedProgramCount = effectiveProgramCount;
                start.Environment[DatabaseConnectionLimits.ProgramCountVariableName] = effectiveProgramCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                logger.LogInformation(
                    "Starting {Name} ({Season}) with {Var}={ProgramCount} (poolProfile={Profile}).",
                    secondary.Name,
                    secondary.Season,
                    DatabaseConnectionLimits.ProgramCountVariableName,
                    effectiveProgramCount,
                    DatabaseConnectionLimits.IsCompactForProgramCount(effectiveProgramCount) ? "compact" : "standard");

                this.ApplyChildDatabaseEnvironment(start.Environment);
                start.Environment[HnmoSeasonInstance.EnvironmentVariableName] = secondary.Season;
                start.Environment["HNMO_S9_DATA_AVAILABLE"] = options.SeasonNineDataAvailable ? "1" : "0";
                ServerStartArguments.ApplyEnvironment(start.Environment, gameAddress, refreshSeconds);
                if (options.HostSetupToken.Length > 0)
                {
                    start.Environment[HostSetupSecret.EnvironmentVariableName] = options.HostSetupToken;
                }

                HandOverSettingsFile(start.Environment, options.SettingsFilePath, logger);

                if (standalone)
                {
                    foreach (var pair in BuildRealmProcessEnvironment(
                        secondary.Season,
                        ResolveHostAdminUrl(options, liveSettingsForSecondary),
                        options.HostSetupToken,
                        splitSeasonSixDatabase: true,
                        sharedHostDatabaseName: sharedDbName))
                    {
                        start.Environment[pair.Key] = pair.Value;
                    }
                }

                await this.PrepareAndApplySeasonDatabaseLoginAsync(
                    start,
                    targetDatabase: this.HostSeasonDatabaseName(secondary.Season, standalone),
                    seasonKey: secondary.Season,
                    isSharedHost: false,
                    passInitWorld,
                    gameAddress,
                    linked.Token).ConfigureAwait(false);

                secondary.ShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                start.Environment["HNMO_SHUTDOWN_TOKEN"] = secondary.ShutdownToken;
                secondary.IntentionalStop = false;
                secondary.ExplicitlyStopped = false;
                secondary.DownReason = null;
                secondary.LastError = null;

                // A new start is not offered to web players before its own probe passes.
                this.WebReadiness?.Reset(secondary.Season, "starting");
                var cfg = MaintenanceSettings.Load(this.SaveFullPath);
                secondary.Log?.Dispose();
                var logWriter = new RollingLogWriter(
                    this.LogDirectory,
                    secondary.LogFile,
                    Math.Max(1L, cfg.MaxLogFileMb) * 1024L * 1024L,
                    cfg.MaxLogDays,
                    Math.Max(10L, cfg.MaxLogTotalMb) * 1024L * 1024L);
                secondary.Log = logWriter;
                Interlocked.Exchange(ref secondary.StartedAtTicks, DateTimeOffset.UtcNow.Ticks);
                generation = Interlocked.Increment(ref secondary.Generation);
                spawnedProcess = Process.Start(start) ?? throw new InvalidOperationException($"The {secondary.Name} game server didn't start.");
                secondary.Process = spawnedProcess;
                File.WriteAllText(this.SecondaryPidFile(secondary.Season), $"{spawnedProcess.Id} {spawnedProcess.StartTime.ToUniversalTime().Ticks}");
                spawnedProcess.OutputDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); } };
                spawnedProcess.ErrorDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); } };
                spawnedProcess.BeginOutputReadLine();
                spawnedProcess.BeginErrorReadLine();
                spawnedProcess.EnableRaisingEvents = true;
                var procRef = spawnedProcess;
                var genRef = generation;
                spawnedProcess.Exited += (_, _) =>
                {
                    if (Interlocked.Read(ref secondary.Generation) != genRef || !ReferenceEquals(secondary.Process, procRef))
                    {
                        return;
                    }

                    var exitCode = procRef.ExitCode;

                    // Nothing listens any more: stop offering the Realm now, not at the next probe round.
                    this.WebReadiness?.Reset(secondary.Season, "the game server stopped");
                    if (this._intentionalStop || Volatile.Read(ref this._stopped) != 0 || secondary.IntentionalStop || secondary.Restarting)
                    {
                        if (!secondary.Restarting)
                        {
                            secondary.DownReason = "stopped";
                        }

                        return;
                    }

                    if (exitCode == HostSettingsStore.RestartExitCode)
                    {
                        logger.LogInformation("Restarting {Name}...", secondary.Name);
                        _ = Task.Run(() => this.RestartSecondaryAsync(secondary, procRef, genRef));
                        return;
                    }

                    logger.LogWarning("The {Name} game server stopped (exit code {ExitCode}). See {Log}.", secondary.Name, exitCode, Path.Combine(this.LogDirectory, secondary.LogFile));
                    _ = Task.Run(() => this.HandleUnexpectedSecondaryExitAsync(secondary, procRef, genRef, exitCode));
                };

                Func<bool> secExited = () => Interlocked.Read(ref secondary.Generation) != genRef
                    || !ReferenceEquals(secondary.Process, procRef)
                    || procRef.HasExited;
                if (!standalone)
                {
                    await WaitForPortAsync(port, SecondaryStartTimeout, linked.Token, secExited).ConfigureAwait(false);
                }

                if (adminPort > 0)
                {
                    await WaitForPortAsync(adminPort, SecondaryStartTimeout, linked.Token, secExited).ConfigureAwait(false);
                }

                if (procRef.HasExited)
                {
                    throw new InvalidOperationException($"{secondary.Name} exited unexpectedly during startup (exit code {procRef.ExitCode}).");
                }

                logger.LogInformation("{Name} is starting (connect server {Port}, admin panel {Admin}). Its first start sets up its save and takes a few minutes.", secondary.Name, port, adminUrl);
                return DetailedLifecycleOutcome.Success();
            }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
            {
                var spawnedExitCode = spawnedProcess is null ? null : TryReadExitCode(spawnedProcess);
                this.CleanupAbortedSecondaryStart(secondary, spawnedProcess, generation);
                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                if (RefusedStart(spawnedExitCode) is { } refusal)
                {
                    secondary.DownReason = "failed";
                    secondary.LastError = refusal.Both;
                    this.WebReadiness?.Reset(secondary.Season, "failed");
                    logger.LogError("{Name} doesn't start: {Message}", secondary.Name, refusal.Both);
                    return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, refusal.Key, refusal.En, refusal.Vi, refusal.Both);
                }

                var cancelledByStop = ex is OperationCanceledException;
                var earlyExit = !cancelledByStop
                    && (ex.Message.Contains("stopped before opening port", StringComparison.OrdinalIgnoreCase)
                        || ex.Message.Contains("exited unexpectedly during startup", StringComparison.OrdinalIgnoreCase));
                var errMsg = cancelledByStop
                    ? $"{secondary.Name} start cancelled because a stop was requested."
                    : ex.Message;
                secondary.DownReason = cancelledByStop ? "stopped" : "failed";
                secondary.LastError = errMsg;
                this.WebReadiness?.Reset(secondary.Season, cancelledByStop ? "stopped" : "failed");
                logger.LogError(ex, "{Name} couldn't start{Rest}.", secondary.Name, this.IsSeasonSixRunning ? "; Season 6.3 runs on" : string.Empty);
                return cancelledByStop
                    ? DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "cancelled", errMsg, $"Đã hủy bật {secondary.Name} vì có yêu cầu dừng.")
                    : earlyExit
                        ? DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "processExitedEarly", errMsg, $"{secondary.Name} đã thoát trước khi mở cổng ({errMsg}).")
                        : DetailedLifecycleOutcome.Failure(StatusCodes.Status500InternalServerError, "startupFailed", errMsg, $"Không thể khởi động {secondary.Name}: {errMsg}");
            }
        }
    }

    private void CleanupAbortedSecondaryStart(SecondaryProgram secondary, Process? spawnedProcess, long generation)
    {
        if (generation != 0 && Interlocked.Read(ref secondary.Generation) == generation)
        {
            Interlocked.Increment(ref secondary.Generation);
        }

        if (spawnedProcess is not null)
        {
            try
            {
                if (!spawnedProcess.HasExited)
                {
                    spawnedProcess.Kill(entireProcessTree: true);
                    spawnedProcess.WaitForExit(3000);
                }
            }
            catch
            {
            }

            if (ReferenceEquals(secondary.Process, spawnedProcess))
            {
                secondary.Process = null;
                secondary.ShutdownToken = null;
            }
        }

        try
        {
            var pidFile = this.SecondaryPidFile(secondary.Season);
            if (File.Exists(pidFile))
            {
                File.Delete(pidFile);
            }
        }
        catch
        {
        }

        secondary.Log?.Dispose();
        secondary.Log = null;
    }

    // The GameAddress of the settings file as it is now (a change applies at the next start of a game server), or the
    // one this program started with.
    private (string? Address, int RefreshSeconds) CurrentGameAddress()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(options.SettingsFilePath) && HostSettingsStore.TryLoad(options.SettingsFilePath) is { } live)
            {
                return (live.GameAddress, live.GameAddressRefreshSeconds);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The settings file couldn't be read; the game servers start with the address settings HNMO started with.");
        }

        return (options.GameAddress, options.GameAddressRefreshSeconds);
    }

    private (string Program, string[] Arguments) ServerCommand(string? gameAddress, bool initWorld = false)
    {
        var serverDirectory = this.Full(options.ServerPath);
        var (program, arguments, _) = ResolveServerInvocation(serverDirectory, options.ServerProgram, gameAddress, initWorld);
        return (program, arguments);
    }

    internal static (string Program, string[] Arguments, string? BundledRuntimeDir) ResolveServerInvocation(
        string serverDirectory,
        string serverProgram,
        string? gameAddress,
        bool initWorld = false)
    {
        var dllPath = Path.Combine(serverDirectory, serverProgram + ".dll");
        var apphostPath = Path.Combine(serverDirectory, OperatingSystem.IsWindows() ? serverProgram + ".exe" : serverProgram);
        var bundledDotnet = FindBundledDotnet(serverDirectory);
        string[] arguments = initWorld
            ? [.. ServerStartArguments.For(gameAddress), "--init-world"]
            : ServerStartArguments.For(gameAddress);

        if (bundledDotnet is not null && File.Exists(dllPath))
        {
            return (bundledDotnet, [dllPath, .. arguments], Path.GetDirectoryName(bundledDotnet));
        }

        if (!File.Exists(apphostPath) && File.Exists(dllPath))
        {
            // Portable package without a matching runtime/<rid> override: inherit the current .NET host.
            return (Environment.ProcessPath ?? "dotnet", [dllPath, .. arguments], null);
        }

        return (apphostPath, arguments, bundledDotnet is null ? null : Path.GetDirectoryName(bundledDotnet));
    }

    internal const string BundleExtractBaseDirEnvironmentVariable = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";

    internal static string? ApplyBundleExtractDirectory(
        IDictionary<string, string?> environment,
        string? saveDirectory,
        bool onlyIfUnset = false)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return null;
        }

        if (onlyIfUnset
            && environment.TryGetValue(BundleExtractBaseDirEnvironmentVariable, out var existing)
            && !string.IsNullOrWhiteSpace(existing))
        {
            return existing;
        }

        var bundleExtractDir = Path.Combine(saveDirectory, "bundle-extract");
        try
        {
            Directory.CreateDirectory(bundleExtractDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Hardened or read-only root: still pass the path so single-file hosts do not fall back to $HOME.
        }

        environment[BundleExtractBaseDirEnvironmentVariable] = bundleExtractDir;
        return bundleExtractDir;
    }

    private static string? FindBundledDotnet(string serverDirectory)
    {
        string rid;
        if (OperatingSystem.IsWindows())
        {
            rid = "win-x64";
        }
        else if (OperatingSystem.IsLinux())
        {
            rid = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64
                ? "linux-arm64"
                : "linux-x64";
        }
        else if (OperatingSystem.IsMacOS())
        {
            rid = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64
                ? "osx-arm64"
                : "osx-x64";
        }
        else
        {
            return null;
        }

        var exeName = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var rootCandidate = Path.GetFullPath(Path.Combine(serverDirectory, "..", "runtime", rid, exeName));
        if (File.Exists(rootCandidate))
        {
            return rootCandidate;
        }

        return null;
    }

    internal static int ComputeSelfHealBackoffSeconds(int attempt) => attempt switch
    {
        <= 1 => 2,
        2 => 5,
        3 => 10,
        4 => 20,
        _ => 30,
    };

    internal static string SummarizeStopReason(IReadOnlyList<string> tail, int exitCode)
    {
        for (var i = tail.Count - 1; i >= 0; i--)
        {
            var line = tail[i]?.Trim();
            if (!string.IsNullOrEmpty(line))
            {
                return line.Length > 180 ? line[..180] : line;
            }
        }

        return $"process exited with code {exitCode}";
    }

    private bool EvaluateAutoRestartEligibility(
        HostSettings hostSettings,
        string season,
        out string? blockedDownReason,
        out string? blockedReasonEn,
        out string? blockedReasonVi)
    {
        if (!HnmoSeasonInstance.IsEnabled(hostSettings, season))
        {
            blockedDownReason = "stopped";
            blockedReasonEn = null;
            blockedReasonVi = null;
            return false;
        }

        var running = this.RunningRealmsSnapshot();
        running.Remove(season);
        var admission = this.EvaluateStartAdmission(hostSettings, season, running);
        if (!admission.Allowed)
        {
            blockedDownReason = admission.ReasonKey switch
            {
                SeasonAdmissionRules.HubLinkRequiredErrorKey => SeasonAdmissionRules.HubLinkRequiredDownReason,
                SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey => SeasonAdmissionRules.SeveralSeasonsDisabledDownReason,
                "s9DataMissing" => "missing-data",
                _ => admission.ReasonKey,
            };
            blockedReasonEn = admission.ReasonEn;
            blockedReasonVi = admission.ReasonVi;
            return false;
        }

        if (string.Equals(season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
            && !this.AreArenaDependenciesRunningUnlocked())
        {
            blockedDownReason = "arena-requires-running-realms";
            blockedReasonEn = "Arena cannot auto-restart until one other season is running: Season 6.3, Season 9 or Classic.";
            blockedReasonVi = "Đấu trường (Arena) không thể tự khởi động lại khi chưa có season nào khác đang chạy: Season 6.3, Season 9 hoặc Classic.";
            return false;
        }

        blockedDownReason = null;
        blockedReasonEn = null;
        blockedReasonVi = null;
        return true;
    }

    private async Task HandleUnexpectedServerExitAsync(Process exitedProcess, long generation, int exitCode)
    {
        try
        {
            if (Volatile.Read(ref this._serverGeneration) != generation || !ReferenceEquals(this._server, exitedProcess))
            {
                return;
            }

            if (RefusedStart(exitCode) is { } refusal)
            {
                // Starting it again ends the same way: tell the host instead.
                this._downReason = "failed";
                this._lastPrimaryError = refusal.Both;
                this.LastError = refusal.Both;
                return;
            }

            var saveDir = this.SaveFullPath;
            var settings = MaintenanceSettings.Load(saveDir);
            var existing = CrashWatchStore.ListIncidents(saveDir)
                .Where(i => !i.SummaryEn.StartsWith("[Season ", StringComparison.Ordinal) && !i.SummaryEn.StartsWith("[Arena]", StringComparison.Ordinal));
            var priorTimes = existing.Select(i => i.OccurredAtUtc).ToList();
            var now = DateTimeOffset.UtcNow;
            var tail = ControlOperations.ReadTailLines(Path.Combine(this.LogDirectory, "server.log"), 12);
            var why = SummarizeStopReason(tail, exitCode);
            var standalone = this.IsStandaloneSharedHostMode();
            var primaryLabel = PrimaryDisplayName(standalone);
            logger.LogWarning("{Label} stopped unexpectedly (exit code {ExitCode}; reason: {Why}).", primaryLabel, exitCode, why);

            var s6SwitchBlock = this.CheckPrimarySwitchStartBlocked();
            if (s6SwitchBlock.Blocked)
            {
                this._downReason = s6SwitchBlock.ReasonKey;
                this._lastPrimaryError = s6SwitchBlock.MessageEn;
                this.LastError = s6SwitchBlock.MessageEn;
                CrashWatchStore.RecordIncident(saveDir, new CrashIncident
                {
                    Id = Guid.NewGuid().ToString("N")[..12],
                    OccurredAtUtc = now,
                    OccurredAtSydney = ControlOperations.FormatSydneyTime(now),
                    ExitCode = exitCode,
                    AutoRestarted = false,
                    DelaySeconds = 0,
                    SummaryEn = s6SwitchBlock.MessageEn!,
                    SummaryVi = s6SwitchBlock.MessageVi!,
                    TailExcerpt = string.Join("\n", tail),
                    Acknowledged = false,
                });
                logger.LogWarning("Season switch blocked crash auto-restart for Season 6.3: {Reason}", s6SwitchBlock.MessageEn);
                return;
            }

            // The Shared Host is not a season: it comes back whatever seasons are on (or none).
            string? blockedDownReason = null;
            string? blockedReasonEn = null;
            string? blockedReasonVi = null;
            var autoRestartAllowed = standalone || this.EvaluateAutoRestartEligibility(
                this.EffectiveHostSettings(),
                HnmoSeasonInstance.SeasonSix,
                out blockedDownReason,
                out blockedReasonEn,
                out blockedReasonVi);
            var decision = CrashWatchPolicy.Evaluate(settings, exitCode, intentionalStop: false, priorTimes, now);
            var shouldSelfHealZeroExit = false;
            var selfHealDelaySeconds = decision.DelaySeconds;
            if (!decision.IsCrash)
            {
                if (!autoRestartAllowed)
                {
                    this._downReason = blockedDownReason ?? "stopped";
                    if (blockedReasonEn is not null)
                    {
                        this._lastPrimaryError = blockedReasonEn;
                        this.LastError = blockedReasonEn;
                    }

                    await this.CascadeStopArenaAfterUnexpectedExitAsync().ConfigureAwait(false);
                    return;
                }

                var attempt = Interlocked.Increment(ref this._serverZeroExitCount);
                var maxRestarts = Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60);
                shouldSelfHealZeroExit = !this._intentionalStop && !this._primaryIntentionalStop && !this._serverRestarting && Volatile.Read(ref this._stopped) == 0 && attempt <= maxRestarts;
                selfHealDelaySeconds = ComputeSelfHealBackoffSeconds(attempt);
                this._downReason = shouldSelfHealZeroExit ? "restarting" : "stopped";
                if (!shouldSelfHealZeroExit)
                {
                    if (!this._intentionalStop && Volatile.Read(ref this._stopped) == 0)
                    {
                        await this.CascadeStopArenaAfterUnexpectedExitAsync().ConfigureAwait(false);
                    }
                    return;
                }

                logger.LogWarning("Self-healing {Label} in {DelaySeconds}s (attempt {Attempt}; last exit reason: {Why}).", primaryLabel, selfHealDelaySeconds, attempt, why);
            }
            else
            {
                this._downReason = !autoRestartAllowed
                    ? (blockedDownReason ?? "stopped")
                    : (decision.ShouldRestart ? "crashed" : (decision.CrashesLastHour > Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60) ? "limit" : "crashed"));
            }

            var willAutoRestart = autoRestartAllowed && (decision.ShouldRestart || shouldSelfHealZeroExit);
            var summaryEn = !decision.IsCrash
                ? $"{primaryLabel} stopped unexpectedly ({why}); restarting in {selfHealDelaySeconds}s."
                : (decision.ShouldRestart && !autoRestartAllowed)
                    ? $"{primaryLabel} crashed ({why}); auto-restart was skipped ({blockedReasonEn ?? "disabled in host settings"})."
                    : decision.SummaryEn;
            var summaryVi = !decision.IsCrash
                ? $"{primaryLabel} tự dừng ({why}); đang khởi động lại sau {selfHealDelaySeconds} giây."
                : (decision.ShouldRestart && !autoRestartAllowed)
                    ? $"{primaryLabel} gặp sự cố ({why}); đã bỏ qua tự động khởi động lại ({blockedReasonVi ?? "đang tắt trong cài đặt server"})."
                    : decision.SummaryVi;
            var incident = new CrashIncident
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                OccurredAtUtc = now,
                OccurredAtSydney = ControlOperations.FormatSydneyTime(now),
                ExitCode = exitCode,
                AutoRestarted = willAutoRestart,
                DelaySeconds = willAutoRestart ? selfHealDelaySeconds : 0,
                SummaryEn = summaryEn,
                SummaryVi = summaryVi,
                TailExcerpt = string.Join("\n", tail),
                Acknowledged = false,
            };
            CrashWatchStore.RecordIncident(saveDir, incident);
            this.LastError = !autoRestartAllowed && blockedReasonEn is not null ? blockedReasonEn : incident.SummaryEn;
            this._lastPrimaryError = this.LastError;

            // Record incident and LastError before cascade-stopping Arena so incident visibility is never delayed by graceful-stop timeouts.
            var cascadeStoppedArena = await this.CascadeStopArenaAfterUnexpectedExitAsync().ConfigureAwait(false);
            if (willAutoRestart && !this.IsRestoreInProgress && !this._intentionalStop && !this._primaryIntentionalStop && !this._serverRestarting && Volatile.Read(ref this._stopped) == 0)
            {
                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, this._primaryStartCts.Token);
                    await Task.Delay(TimeSpan.FromSeconds(selfHealDelaySeconds), linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (this.IsRestoreInProgress)
                {
                    return;
                }

                await this.RestartPrimaryAfterCrashAsync(exitedProcess, generation, cascadeStoppedArena).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (this._shutdownCts.IsCancellationRequested)
        {
            logger.LogDebug("Crash watch handler canceled due to shutdown.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception inside crash watch handler.");
        }
    }

    internal async Task TryAutoRestartPrimaryForTestAsync()
    {
        if (this._server is { } proc)
        {
            await this.RestartPrimaryAfterCrashAsync(proc, Volatile.Read(ref this._serverGeneration)).ConfigureAwait(false);
        }
    }

    private async Task RestartPrimaryAfterCrashAsync(Process exitedProcess, long generation, bool cascadeStoppedArena = false)
    {
        if (this.IsRestoreInProgress)
        {
            return;
        }

        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.CheckStartBlockedError() is not null
                || this.CheckPrimarySwitchStartBlocked().Blocked
                || Volatile.Read(ref this._serverGeneration) != generation
                || !ReferenceEquals(this._server, exitedProcess)
                || this._intentionalStop
                || this._primaryIntentionalStop
                || this._serverRestarting
                || Volatile.Read(ref this._stopped) != 0
                || this._server is { HasExited: false })
            {
                return;
            }

            var standalone = this.IsStandaloneSharedHostMode();
            var hostSettings = this.EffectiveHostSettings();
            if (!standalone && !hostSettings.SeasonSixEnabled)
            {
                this._downReason = "stopped";
                logger.LogInformation("Skipping crash auto-restart for Season 6.3 because it is disabled in host settings.");
                return;
            }

            var running = this.RunningRealmsSnapshot();
            running.Remove(HnmoSeasonInstance.SeasonSix);
            var admission = standalone
                ? new SeasonAdmissionDecision(true, string.Empty, string.Empty, string.Empty)
                : this.EvaluateStartAdmission(hostSettings, HnmoSeasonInstance.SeasonSix, running);
            if (!admission.Allowed)
            {
                this._downReason = ResolveAdmissionDownReason(admission.ReasonKey);
                this._lastPrimaryError = admission.ReasonEn;
                this.LastError = admission.ReasonEn;
                logger.LogWarning("Season admission refused crash auto-restart for Season 6.3: {Reason}", admission.ReasonEn);
                return;
            }

            var arenaToRestart = cascadeStoppedArena ? this.FindSecondary(HnmoSeasonInstance.Arena) : null;
            var plannedSecondaries = arenaToRestart is not null && !arenaToRestart.ExplicitlyStopped && arenaToRestart.Enabled() && arenaToRestart.Process is not { HasExited: false }
                ? new[] { arenaToRestart }
                : Array.Empty<SecondaryProgram>();

            await this.EnsureDatabaseRunningUnlockedAsync(this._shutdownCts.Token).ConfigureAwait(false);
            var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true, plannedSecondaries);
            var outcome = await this.StartPrimaryDetailedUnlockedAsync(this._shutdownCts.Token, programCount: poolCount).ConfigureAwait(false);
            this._lastPrimaryError = outcome.Ok ? null : outcome.Error;
            if (!outcome.Ok)
            {
                this.LastError = outcome.Error;
            }
            else if (arenaToRestart is not null)
            {
                await this.RestartCascadeStoppedArenaIfReadyLockedAsync(arenaToRestart).ConfigureAwait(false);
            }
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    internal SeasonAdmissionDecision EvaluateRealmStartOrBoot(
        HostSettings settings,
        string normalizedSeason,
        IReadOnlySet<string> running)
    {
        var admission = this.CreateAdmissionService();
        var decision = admission.EvaluateStart(settings, normalizedSeason, running);
        if (decision.Allowed)
        {
            return decision;
        }

        var effectiveSettings = settings.SeasonNineEnabled && !options.SeasonNineDataAvailable
            ? CloneWithoutSeasonNine(settings)
            : settings;
        if (!ReferenceEquals(effectiveSettings, settings)
            && !string.Equals(normalizedSeason, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
            && HostSettingsStore.IsGrandfatheredAllowedFor(effectiveSettings, normalizedSeason)
            && running.All(r => HostSettingsStore.IsGrandfatheredAllowedFor(effectiveSettings, r)))
        {
            var grandfatheredDecision = admission.EvaluateStart(effectiveSettings, normalizedSeason, running, overrideLinkStatus: decision.LinkStatus);
            if (grandfatheredDecision.Allowed)
            {
                return grandfatheredDecision;
            }
        }

        // Fall back to unattended boot policy only when no other playable realm is running.
        var otherRunning = running.Any(r => !string.Equals(r, normalizedSeason, StringComparison.OrdinalIgnoreCase));
        if (!otherRunning)
        {
            var bootPlan = admission.EvaluateBoot(effectiveSettings, overrideLinkStatus: decision.LinkStatus);
            if (bootPlan.PermittedSeasons.Contains(normalizedSeason))
            {
                return new SeasonAdmissionDecision(
                    Allowed: true,
                    ReasonKey: "bootPrimaryFallback",
                    ReasonEn: "Primary season boot fallback allowed while no other playable season is running.",
                    ReasonVi: "Cho phép khởi động dự phòng server chính khi không có season nào khác đang chạy.",
                    IsGrandfathered: decision.IsGrandfathered || bootPlan.Decision.IsGrandfathered,
                    EnabledCount: decision.EnabledCount,
                    MaxAllowed: decision.MaxAllowed,
                    LinkStatus: decision.LinkStatus);
            }
        }

        return decision;
    }

    internal static HostSettings CloneWithoutSeasonNine(HostSettings settings)
    {
        var clone = settings.CloneAdmissionSnapshot();
        clone.SeasonNineEnabled = false;
        clone.ArenaEnabled = settings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(settings.SeasonSixEnabled, false, settings.ClassicEnabled);
        clone.LauncherEnabled = settings.LauncherEnabled;
        clone.AdminPort = settings.AdminPort;
        clone.ConnectServerPort = settings.ConnectServerPort;
        clone.DatabasePort = settings.DatabasePort;
        clone.DatabasePassword = settings.DatabasePassword;
        clone.WebPort = settings.WebPort;
        clone.ExtensionData = settings.ExtensionData is { } ext ? new Dictionary<string, JsonElement>(ext) : null;
        return clone;
    }

    internal void RevertSeasonFlagsAndPersistLocked(
        bool prevS6,
        bool prevS9,
        bool prevArena,
        bool prevClassic,
        bool prevWasS6,
        HostSettings? observedSettings = null)
    {
        options.SeasonSixEnabled = prevS6;
        options.SeasonNineEnabled = prevS9;
        options.ArenaEnabled = prevArena;
        options.ClassicEnabled = prevClassic;
        this._wasSeasonSixEnabled = prevWasS6;

        // The Shared Host runs without any season too; the legacy layout always needs one.
        if ((!prevS6 && !prevS9 && !prevClassic && !this.IsStandaloneSharedHostMode())
            || (prevArena && !HnmoSeasonInstance.HasArenaDependencies(prevS6, prevS9, prevClassic)))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(options.SettingsFilePath) || !File.Exists(options.SettingsFilePath))
        {
            return;
        }

        try
        {
            var disk = HostSettingsStore.LoadToSave(options.SettingsFilePath);
            if (observedSettings is not null
                && (disk.SeasonSixEnabled != observedSettings.SeasonSixEnabled
                    || disk.SeasonNineEnabled != observedSettings.SeasonNineEnabled
                    || disk.ArenaEnabled != observedSettings.ArenaEnabled
                    || disk.ClassicEnabled != observedSettings.ClassicEnabled))
            {
                return;
            }

            if (disk.SeasonSixEnabled == prevS6
                && disk.SeasonNineEnabled == prevS9
                && disk.ArenaEnabled == prevArena
                && disk.ClassicEnabled == prevClassic)
            {
                return;
            }

            disk.SeasonSixEnabled = prevS6;
            disk.SeasonNineEnabled = prevS9;
            disk.ArenaEnabled = prevArena;
            disk.ClassicEnabled = prevClassic;
            HostSettingsStore.Save(options.SettingsFilePath, disk);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not revert hnmo-settings.json season flags to match rolled-back in-memory launcher options.");
        }
    }

    internal async Task<int> RollbackStoppedRealmsAfterRefusedSyncAsync(
        bool stoppedPrimary,
        IReadOnlyList<SecondaryProgram> stoppedSecondaries)
    {
        if ((!stoppedPrimary && stoppedSecondaries.Count == 0)
            || this._shutdownCts.IsCancellationRequested
            || this._intentionalStop
            || Volatile.Read(ref this._stopped) != 0
            || this.CheckStartBlockedLifecycleFailure() is not null)
        {
            return 0;
        }

        // Never bind rollback to a caller token that may already be canceled; only host shutdown aborts rollback.
        var rollbackToken = this._shutdownCts.Token;
        var hasBinary = this.HasServerBinary();
        var needPrimary = stoppedPrimary && this._server is not { HasExited: false } && hasBinary;
        var rollbackSecondaries = stoppedSecondaries
            .Where(s => s.Process is not { HasExited: false }
                && hasBinary
                && !(string.Equals(s.Season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase) && !options.SeasonNineDataAvailable))
            .Distinct()
            .ToList();
        var standalone = this.IsStandaloneSharedHostMode();
        var willHaveS6 = standalone
            ? this.IsRealmRunningUnlocked(HnmoSeasonInstance.SeasonSix)
                || rollbackSecondaries.Any(s => string.Equals(s.Season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
            : this._server is { HasExited: false } || needPrimary;
        var willHaveS9 = this.FindSecondary(HnmoSeasonInstance.SeasonNine)?.Process is { HasExited: false }
            || rollbackSecondaries.Any(s => string.Equals(s.Season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase));
        var willHaveClassic = this.FindSecondary(HnmoSeasonInstance.Classic)?.Process is { HasExited: false }
            || rollbackSecondaries.Any(s => string.Equals(s.Season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase));
        if (!HnmoSeasonInstance.HasArenaDependencies(willHaveS6, willHaveS9, willHaveClassic))
        {
            rollbackSecondaries.RemoveAll(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase));
        }

        var rollbackProgramCount = this.ResolveRunningProgramCountForPoolsLocked(
            includePrimaryStart: needPrimary,
            plannedSecondaries: rollbackSecondaries);

        var restarted = 0;
        if (needPrimary)
        {
            try
            {
                await this.EnsureDatabaseRunningUnlockedAsync(rollbackToken).ConfigureAwait(false);
                var startRes = await this.StartPrimaryDetailedUnlockedAsync(rollbackToken, programCount: rollbackProgramCount).ConfigureAwait(false);
                if (startRes.Ok)
                {
                    restarted++;
                }
                else
                {
                    logger.LogWarning("Failed to restart {Label} after refused sync: {Error}", PrimaryDisplayName(standalone), startRes.Error);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !rollbackToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Unexpected failure while restarting {Label} after refused sync.", PrimaryDisplayName(standalone));
            }
        }

        foreach (var secondary in rollbackSecondaries.OrderBy(s => string.Equals(s.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase) ? 1 : 0))
        {
            if (rollbackToken.IsCancellationRequested || this._intentionalStop || Volatile.Read(ref this._stopped) != 0)
            {
                break;
            }

            if (secondary.Process is { HasExited: false })
            {
                continue;
            }

            if (string.Equals(secondary.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                && !this.AreArenaDependenciesRunningUnlocked())
            {
                continue;
            }

            try
            {
                // Ignore live hnmo-settings.json disabled flags while rolling back realms stopped mid-sync.
                var secRes = await this.StartSecondaryDetailedUnlockedAsync(
                    secondary,
                    rollbackToken,
                    programCount: rollbackProgramCount,
                    ignoreDisabledForRollback: true).ConfigureAwait(false);
                if (secRes.Ok)
                {
                    restarted++;
                }
                else
                {
                    logger.LogWarning("Failed to restart {Name} after refused sync: {Error}", secondary.Name, secRes.Error);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !rollbackToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Unexpected failure while restarting {Name} after refused sync.", secondary.Name);
            }
        }

        return restarted;
    }
    internal async Task TryAutoRestartSecondaryForTestAsync(string season)
    {
        if (this.FindSecondary(season) is { } secondary && secondary.Process is { } proc)
        {
            await this.RestartSecondaryAsync(secondary, proc, Interlocked.Read(ref secondary.Generation)).ConfigureAwait(false);
        }
    }

    private async Task RestartCascadeStoppedArenaIfReadyLockedAsync(SecondaryProgram arena)
    {
        if (arena.ExplicitlyStopped
            || this._intentionalStop
            || Volatile.Read(ref this._stopped) != 0
            || !arena.Enabled()
            || arena.Process is { HasExited: false }
            || !this.AreArenaDependenciesRunningUnlocked()
            || this.CheckStartBlockedError() is not null
            || !this.HasServerBinary())
        {
            return;
        }

        var running = this.RunningRealmsSnapshot();
        running.Remove(HnmoSeasonInstance.Arena);
        var arenaAdmission = this.EvaluateRealmStartOrBoot(this.EffectiveHostSettings(), HnmoSeasonInstance.Arena, running);
        if (!arenaAdmission.Allowed)
        {
            arena.DownReason = ResolveAdmissionDownReason(arenaAdmission.ReasonKey);
            arena.LastError = arenaAdmission.ReasonEn;
            logger.LogWarning("Season admission refused crash auto-restart for {Name}: {Reason}", arena.Name, arenaAdmission.ReasonEn);
            return;
        }

        var arenaProgramCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [arena]);
        var arenaRes = await this.StartSecondaryDetailedUnlockedAsync(arena, this._shutdownCts.Token, programCount: arenaProgramCount).ConfigureAwait(false);
        if (!arenaRes.Ok)
        {
            arena.LastError = arenaRes.Error;
        }
    }

    private async Task RestartSecondaryAsync(SecondaryProgram secondary, Process exitedProcess, long generation, bool cascadeStoppedArena = false)
    {
        if (this.IsRestoreInProgress || this._shutdownCts.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var shutdownToken = this._shutdownCts.Token;
            await this._lifecycleLock.WaitAsync(shutdownToken).ConfigureAwait(false);
            try
            {
                if (this.CheckStartBlockedError() is not null
                    || Interlocked.Read(ref secondary.Generation) != generation
                    || !ReferenceEquals(secondary.Process, exitedProcess)
                    || this._intentionalStop
                    || Volatile.Read(ref this._stopped) != 0
                    || secondary.IntentionalStop
                    || secondary.Restarting
                    || !secondary.Enabled())
                {
                    return;
                }

                var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(secondary.Season);
                if (secSwitchBlock.Blocked)
                {
                    secondary.DownReason = secSwitchBlock.ReasonKey;
                    secondary.LastError = secSwitchBlock.MessageEn;
                    logger.LogWarning("Season switch refused auto-restart for {Name}: {Reason}", secondary.Name, secSwitchBlock.MessageEn);
                    return;
                }

                var running = this.RunningRealmsSnapshot();
                running.Remove(secondary.Season);
                var admission = this.EvaluateStartAdmission(this.EffectiveHostSettings(), secondary.Season, running);
                if (!admission.Allowed)
                {
                    secondary.DownReason = ResolveAdmissionDownReason(admission.ReasonKey);
                    secondary.LastError = admission.ReasonEn;
                    logger.LogWarning("Season admission refused crash auto-restart for {Name}: {Reason}", secondary.Name, admission.ReasonEn);
                    return;
                }

                if (string.Equals(secondary.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                    && !this.AreArenaDependenciesRunningUnlocked())
                {
                    secondary.DownReason = "arena-requires-running-realms";
                    secondary.LastError = "Arena cannot auto-restart while no other season (Season 6.3, Season 9 or Classic) is running.";
                    logger.LogWarning("Refused crash auto-restart for Arena because no other season (Season 6.3, Season 9 or Classic) is running.");
                    return;
                }

                var arenaToRestart = cascadeStoppedArena && !string.Equals(secondary.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
                    ? this.FindSecondary(HnmoSeasonInstance.Arena)
                    : null;
                var plannedSecondaries = arenaToRestart is not null && !arenaToRestart.ExplicitlyStopped && arenaToRestart.Enabled() && arenaToRestart.Process is not { HasExited: false }
                    ? new[] { secondary, arenaToRestart }
                    : new[] { secondary };

                var crashProgramCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, plannedSecondaries);
                var startRes = await this.StartSecondaryDetailedUnlockedAsync(secondary, shutdownToken, programCount: crashProgramCount).ConfigureAwait(false);
                if (!startRes.Ok)
                {
                    secondary.LastError = startRes.Error;
                }
                else if (arenaToRestart is not null)
                {
                    await this.RestartCascadeStoppedArenaIfReadyLockedAsync(arenaToRestart).ConfigureAwait(false);
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }
        }
        catch (OperationCanceledException) when (this._shutdownCts.IsCancellationRequested)
        {
            logger.LogDebug("Crash auto-restart for {Name} canceled due to shutdown.", secondary.Name);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to restart {Name}.", secondary.Name);
        }
    }

    private async Task HandleUnexpectedSecondaryExitAsync(SecondaryProgram secondary, Process exitedProcess, long generation, int exitCode)
    {
        try
        {
            if (Interlocked.Read(ref secondary.Generation) != generation || !ReferenceEquals(secondary.Process, exitedProcess))
            {
                return;
            }

            if (RefusedStart(exitCode) is { } refusal)
            {
                secondary.DownReason = "failed";
                secondary.LastError = refusal.Both;
                return;
            }

            var saveDir = this.SaveFullPath;
            var settings = MaintenanceSettings.Load(saveDir);
            var prefix = $"[{secondary.Name}]";
            var existing = CrashWatchStore.ListIncidents(saveDir)
                .Where(i => i.SummaryEn.StartsWith(prefix, StringComparison.Ordinal));
            var priorTimes = existing.Select(i => i.OccurredAtUtc).ToList();
            var now = DateTimeOffset.UtcNow;
            var tail = ControlOperations.ReadTailLines(Path.Combine(this.LogDirectory, secondary.LogFile), 12);
            var why = SummarizeStopReason(tail, exitCode);
            logger.LogWarning("{Name} stopped unexpectedly (exit code {ExitCode}; reason: {Why}).", secondary.Name, exitCode, why);

            var secSwitchBlock = this.CheckSeasonSwitchStartBlocked(secondary.Season);
            if (secSwitchBlock.Blocked)
            {
                secondary.DownReason = secSwitchBlock.ReasonKey;
                secondary.LastError = secSwitchBlock.MessageEn;
                CrashWatchStore.RecordIncident(saveDir, new CrashIncident
                {
                    Id = Guid.NewGuid().ToString("N")[..12],
                    OccurredAtUtc = now,
                    OccurredAtSydney = ControlOperations.FormatSydneyTime(now),
                    ExitCode = exitCode,
                    AutoRestarted = false,
                    DelaySeconds = 0,
                    SummaryEn = $"[{secondary.Name}] {secSwitchBlock.MessageEn}",
                    SummaryVi = $"[{secondary.Name}] {secSwitchBlock.MessageVi}",
                    TailExcerpt = string.Join("\n", tail),
                    Acknowledged = false,
                });
                logger.LogWarning("Season switch blocked crash auto-restart for {Name}: {Reason}", secondary.Name, secSwitchBlock.MessageEn);
                return;
            }

            var shouldCascadeArena = ShouldCascadeStopArenaOnSecondaryExit(this.IsStandaloneSharedHostMode(), secondary.Season);
            var autoRestartAllowed = this.EvaluateAutoRestartEligibility(
                this.EffectiveHostSettings(),
                secondary.Season,
                out var blockedDownReason,
                out var blockedReasonEn,
                out var blockedReasonVi);
            var decision = CrashWatchPolicy.Evaluate(settings, exitCode, intentionalStop: false, priorTimes, now);
            var shouldSelfHealZeroExit = false;
            var selfHealDelaySeconds = decision.DelaySeconds;
            if (!decision.IsCrash)
            {
                if (!autoRestartAllowed)
                {
                    secondary.DownReason = blockedDownReason ?? "stopped";
                    if (blockedReasonEn is not null)
                    {
                        secondary.LastError = blockedReasonEn;
                    }

                    if (shouldCascadeArena)
                    {
                        await this.CascadeStopArenaAfterUnexpectedExitAsync().ConfigureAwait(false);
                    }

                    return;
                }

                var attempt = Interlocked.Increment(ref secondary.ZeroExitCount);
                var maxRestarts = Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60);
                shouldSelfHealZeroExit = !this._intentionalStop && Volatile.Read(ref this._stopped) == 0 && !secondary.IntentionalStop && !secondary.Restarting && secondary.Enabled() && attempt <= maxRestarts;
                selfHealDelaySeconds = ComputeSelfHealBackoffSeconds(attempt);
                secondary.DownReason = shouldSelfHealZeroExit ? "restarting" : "stopped";
                if (!shouldSelfHealZeroExit)
                {
                    if (!this._intentionalStop
                        && Volatile.Read(ref this._stopped) == 0
                        && shouldCascadeArena)
                    {
                        await this.CascadeStopArenaAfterUnexpectedExitAsync().ConfigureAwait(false);
                    }

                    return;
                }

                logger.LogWarning("Self-healing {Name} in {DelaySeconds}s (attempt {Attempt}; last exit reason: {Why}).", secondary.Name, selfHealDelaySeconds, attempt, why);
            }
            else
            {
                secondary.DownReason = !autoRestartAllowed
                    ? (blockedDownReason ?? "stopped")
                    : (decision.ShouldRestart ? "crashed" : (decision.CrashesLastHour > Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60) ? "limit" : "crashed"));
            }

            var willAutoRestart = autoRestartAllowed && (decision.ShouldRestart || shouldSelfHealZeroExit);
            var secSummaryEn = !decision.IsCrash
                ? $"[{secondary.Name}] stopped unexpectedly ({why}); restarting in {selfHealDelaySeconds}s."
                : (decision.ShouldRestart && !autoRestartAllowed)
                    ? $"[{secondary.Name}] crashed ({why}); auto-restart was skipped ({blockedReasonEn ?? "disabled in host settings"})."
                    : $"[{secondary.Name}] {decision.SummaryEn}";
            var secSummaryVi = !decision.IsCrash
                ? $"[{secondary.Name}] tự dừng ({why}); đang khởi động lại sau {selfHealDelaySeconds} giây."
                : (decision.ShouldRestart && !autoRestartAllowed)
                    ? $"[{secondary.Name}] gặp sự cố ({why}); đã bỏ qua tự động khởi động lại ({blockedReasonVi ?? "đang tắt trong cài đặt server"})."
                    : $"[{secondary.Name}] {decision.SummaryVi}";
            var incident = new CrashIncident
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                OccurredAtUtc = now,
                OccurredAtSydney = ControlOperations.FormatSydneyTime(now),
                ExitCode = exitCode,
                AutoRestarted = willAutoRestart,
                DelaySeconds = willAutoRestart ? selfHealDelaySeconds : 0,
                SummaryEn = secSummaryEn,
                SummaryVi = secSummaryVi,
                TailExcerpt = string.Join("\n", tail),
                Acknowledged = false,
            };
            CrashWatchStore.RecordIncident(saveDir, incident);
            secondary.LastError = !autoRestartAllowed && blockedReasonEn is not null ? blockedReasonEn : incident.SummaryEn;

            // Record incident and LastError before cascade-stopping Arena so incident visibility is never delayed by graceful-stop timeouts.
            var cascadeStoppedArena = false;
            if (shouldCascadeArena)
            {
                cascadeStoppedArena = await this.CascadeStopArenaAfterUnexpectedExitAsync().ConfigureAwait(false);
            }

            if (willAutoRestart && !this.IsRestoreInProgress && !this._intentionalStop && Volatile.Read(ref this._stopped) == 0 && !secondary.IntentionalStop && !secondary.Restarting)
            {
                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, secondary.StopCts.Token);
                    await Task.Delay(TimeSpan.FromSeconds(selfHealDelaySeconds), linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await this.RestartSecondaryAsync(secondary, exitedProcess, generation, cascadeStoppedArena).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception inside crash watch handler for {Name}.", secondary.Name);
        }
    }

    private void RestartSelf()
    {
        this.StopNowSync();
        var exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe))
        {
            var rawArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = contentRoot,
                UseShellExecute = false,
            };
            foreach (var arg in rawArgs)
            {
                psi.ArgumentList.Add(arg);
            }

            Process.Start(psi);
        }

        lifetime.StopApplication();
    }

    private static Task<string> RunPsqlAsync(string psqlPath, int port, string password, string database, string[] args, CancellationToken cancellationToken) =>
        DatabaseRestoreCoordinator.RunPsqlAsync(psqlPath, port, password, database, args, cancellationToken);

    private static async Task RunAsync(string program, string[] arguments, CancellationToken cancellationToken, bool killProcessTreeOnCancel = true)
    {
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: killProcessTreeOnCancel);
                    await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(program)} failed: {await error.ConfigureAwait(false)}{await output.ConfigureAwait(false)}");
        }
    }

    internal static Task<bool> IsPortOpenAsync(int port, CancellationToken cancellationToken) =>
        LocalPortProbe.IsOpenAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(500), cancellationToken);

    /// <summary>
    /// Checks whether <paramref name="port"/> is already held by another program before starting PostgreSQL.
    /// Returns <c>null</c> when the port is free or held by this folder's own running database.
    /// </summary>
    internal static async Task<string?> CheckDatabasePortBeforeStartAsync(
        int port,
        Func<CancellationToken, Task<bool>> isOwnDatabaseRunningAsync,
        Func<int, CancellationToken, Task<bool>> isPortOpenAsync,
        Func<int, string?> describePortOwner,
        CancellationToken cancellationToken)
    {
        if (port is <= 0 or > 65535)
        {
            return null;
        }

        if (await isOwnDatabaseRunningAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (!await isPortOpenAsync(port, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var owner = describePortOwner(port);
        var holderEn = string.IsNullOrWhiteSpace(owner) ? "another program" : owner;
        var holderVi = string.IsNullOrWhiteSpace(owner) ? "một chương trình khác" : owner;
        return $"Database port {port} is already used by {holderEn}. Close that program or change DatabasePort in save/hnmo-settings.json, then start HNMO again. / "
            + $"Cổng cơ sở dữ liệu {port} đang được {holderVi} sử dụng. Hãy tắt chương trình đó hoặc đổi DatabasePort trong save/hnmo-settings.json rồi khởi động lại HNMO.";
    }

    private static async Task WaitForPortAsync(int port, TimeSpan timeout, CancellationToken cancellationToken, Func<bool>? aborted = null)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (aborted?.Invoke() == true)
            {
                throw new InvalidOperationException($"The game server stopped before opening port {port}.");
            }

            if (await IsPortOpenAsync(port, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException(IsPortTaken(port)
            ? $"The game server didn't open port {port} in time: another program uses this port."
            : $"The game server didn't open port {port} in time.");
    }

    // Also true for a program which listens on another address of this computer only, so that a connection to 127.0.0.1 doesn't find it.
    private static bool IsPortTaken(int port)
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            probe.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, port));
            return false;
        }
        catch (SocketException ex)
        {
            return ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied;
        }
    }

    /// <summary>
    /// Opens the address in the default browser. Windows: the shell first, then <c>cmd /c start</c>, then explorer.exe;
    /// every attempt and its result goes to the log, so a PC where no page appeared can say why.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <param name="logger">Where the result is noted (null: the console).</param>
    /// <returns>True when an attempt started without an error (the browser can still be slow to show).</returns>
    internal static bool OpenBrowser(string? url, ILogger? logger = null)
    {
        if (string.IsNullOrEmpty(url))
        {
            return false;
        }

        var safeUrl = LauncherFileLoggerProvider.StripHostToken(url);
        foreach (var (name, start) in BrowserAttempts(url))
        {
            try
            {
                using var process = start();
                if (process is { } started && !name.StartsWith("shell", StringComparison.Ordinal) && started.WaitForExit(5000) && started.ExitCode != 0 && name != "explorer.exe")
                {
                    throw new InvalidOperationException($"{name} ended with exit code {started.ExitCode}");
                }

                Note(logger, $"Browser opened with {name}: {safeUrl}");
                return true;
            }
            catch (Exception ex)
            {
                Note(logger, $"The browser didn't open with {name}: {ex.GetType().Name}: {LauncherFileLoggerProvider.StripHostToken(ex.Message)}");
            }
        }

        Note(logger, $"No browser could be opened by HNMO. Open this address yourself: {safeUrl}");
        return false;
    }

    private static void Note(ILogger? logger, string message)
    {
        if (logger is null)
        {
            Console.WriteLine(message);
        }
        else
        {
            logger.LogInformation("{Message}", message);
        }
    }

    private static IEnumerable<(string Name, Func<Process?> Start)> BrowserAttempts(string url)
    {
        if (OperatingSystem.IsWindows())
        {
            yield return ("shell (default browser)", () => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
            yield return ("cmd /c start", () => Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "start", string.Empty, url]) { UseShellExecute = false, CreateNoWindow = true }));
            yield return ("explorer.exe", () => Process.Start(new ProcessStartInfo("explorer.exe", [url]) { UseShellExecute = false }));
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return ("open", () => Process.Start(new ProcessStartInfo("open", [url]) { UseShellExecute = false }));
        }
        else
        {
            yield return ("xdg-open", () => Process.Start(new ProcessStartInfo("xdg-open", [url]) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true }));
        }
    }
}

// A game server program next to Season 6.3's (Season 9 or the Arena) and what the launcher knows of it.
/// <summary>A season which isn't open at the end of a start.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Ports">Its closed ports (none: another reason).</param>
/// <param name="Running">Whether its program runs and goes on trying to open them.</param>
internal sealed record ClosedSeason(string Name, IReadOnlyList<int> Ports, bool Running);

internal sealed class SecondaryProgram(string season, string name, string logFile, Func<bool> enabled, Func<int> connectPort, Func<string> adminUrl)
{
    public string Season { get; } = season;

    public string Name { get; } = name;

    public string LogFile { get; } = logFile;

    public Func<bool> Enabled { get; } = enabled;

    public Func<int> ConnectPort { get; } = connectPort;

    public Func<string> AdminUrl { get; } = adminUrl;

    public Process? Process { get; set; }

    public long Generation;

    public RollingLogWriter? Log { get; set; }

    public volatile bool IntentionalStop;

    public volatile bool ExplicitlyStopped;

    public volatile bool Restarting;

    public long StartedAtTicks;

    public int ZeroExitCount;

    public int LaunchedProgramCount;

    public volatile string? DownReason;

    /// <summary>The port which another program uses, while <see cref="DownReason"/> is "port-in-use".</summary>
    public volatile int TakenPort;

    public volatile string? LastError;

    public string? ShutdownToken { get; set; }

    public object CancelGate { get; } = new();

    public int CancelWaiters;

    public CancellationTokenSource StopCts { get; set; } = new();
}

internal readonly record struct StopOutcome(
    bool ProcessExited,
    bool GracefulSaveCommitted,
    string? FailureReason,
    bool WasForceKilled = false,
    bool AlreadyExited = false,
    bool StillStarting = false);

internal sealed record StopAllReport(
    bool Ok,
    bool AllRealmsExited,
    bool DatabaseStoppedOk,
    IReadOnlyList<string> ForceKilledRealms,
    string? Error,
    bool RealmsSaved = true,
    int RealmsSavedCount = 0,
    int RealmsExitedCount = 0,
    IReadOnlyList<string>? UnconfirmedRealms = null,
    IReadOnlyList<string>? AlreadyExitedRealms = null,
    IReadOnlyList<string>? StillStartingRealms = null);

internal sealed record ShutdownOutcome(
    bool Ok,
    string State,
    bool RealmsSaved,
    bool AllRealmsExited,
    bool DatabaseStopped,
    IReadOnlyList<string> ForceKilledRealms,
    string? Error,
    string SummaryEn,
    string SummaryVi,
    DateTimeOffset CompletedUtc,
    int RealmsSavedCount = 0,
    int RealmsExitedCount = 0,
    IReadOnlyList<string>? UnconfirmedRealms = null,
    IReadOnlyList<string>? StillStartingRealms = null);

internal sealed record RestoreExecutionOutcome(
    bool Ok,
    bool DbRestored,
    int StatusCode,
    string? ErrorKey,
    string? Error,
    string? BackupDatabaseName = null,
    string? ConfiguredDatabaseName = null);

internal sealed record ControlOperationResult(
    string OperationId,
    string Action,
    string? Season,
    string State,
    bool Ok,
    string? Error,
    DateTimeOffset StartedUtc,
    DateTimeOffset? CompletedUtc,
    [property: System.Text.Json.Serialization.JsonIgnore] int HttpStatusCode = StatusCodes.Status200OK,
    string? MessageKey = null,
    string? MessageEn = null,
    string? MessageVi = null)
{
    public string Status => this.State;

    public bool Accepted => string.Equals(this.State, "accepted", StringComparison.Ordinal);

    public string? Message => this.Ok
        ? null
        : (this.MessageEn is not null && this.MessageVi is not null ? $"{this.MessageEn} / {this.MessageVi}" : this.Error);
}

internal sealed class ControlOperationState(string operationId, string action, string? season)
{
    private readonly object _gate = new();
    private string _state = "accepted";
    private bool _ok;
    private string? _error;
    private int _httpStatusCode = StatusCodes.Status202Accepted;
    private string? _messageKey;
    private string? _messageEn;
    private string? _messageVi;
    private DateTimeOffset? _completedUtc;
    private DateTimeOffset _updatedUtc = DateTimeOffset.UtcNow;

    public string OperationId { get; } = operationId;

    public string Action { get; } = action;

    public string? Season { get; } = season;

    public DateTimeOffset StartedUtc { get; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc
    {
        get
        {
            lock (this._gate)
            {
                return this._updatedUtc;
            }
        }
    }

    public bool IsCompleted
    {
        get
        {
            lock (this._gate)
            {
                return this._state is "done" or "failed";
            }
        }
    }

    public void Complete(
        bool ok,
        string? error,
        int? httpStatusCode = null,
        string? messageKey = null,
        string? messageEn = null,
        string? messageVi = null)
    {
        lock (this._gate)
        {
            var now = DateTimeOffset.UtcNow;
            this._state = ok ? "done" : "failed";
            this._ok = ok;
            this._error = ok ? null : error;
            this._httpStatusCode = httpStatusCode ?? (ok ? StatusCodes.Status200OK : StatusCodes.Status409Conflict);
            this._messageKey = messageKey;
            this._messageEn = ok ? messageEn : (messageEn ?? error);
            this._messageVi = ok ? (messageVi ?? messageEn) : (messageVi ?? messageEn ?? error);
            this._completedUtc = now;
            this._updatedUtc = now;
        }
    }

    public ControlOperationResult ToResult()
    {
        lock (this._gate)
        {
            return new ControlOperationResult(
                this.OperationId,
                this.Action,
                this.Season,
                this._state,
                this._ok,
                this._error,
                this.StartedUtc,
                this._completedUtc,
                this._httpStatusCode,
                this._messageKey,
                this._messageEn,
                this._messageVi);
        }
    }
}
