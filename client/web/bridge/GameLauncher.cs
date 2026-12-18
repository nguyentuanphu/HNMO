// Starts the whole game from one program: a portable PostgreSQL that keeps the save
// game in the HNMO folder, then the game server (with its admin panel), then opens the
// browser. Stopping HNMO (closing its window or Ctrl+C) stops both again.
//
// Only active when "Launcher:Enabled" is true, which the HNMO folder sets; in
// development the server and database are started separately.

using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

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

    public string? SettingsFilePath { get; set; }

    public int WebPort { get; set; } = 8080;

    /// <summary>Gets or sets the address advertised for public hosting behind a router or NAT (HostSettings.GameAddress); empty: local default.</summary>
    public string GameAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets how often a looked up GameAddress is looked up again (HostSettings.GameAddressRefreshSeconds).</summary>
    public int GameAddressRefreshSeconds { get; set; } = 300;

    /// <summary>Gets or sets a value indicating whether the Season 9 data pack is present in this package.</summary>
    public bool SeasonNineDataAvailable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Season 6.3 game server program runs (HostSettings.SeasonSixEnabled).</summary>
    public bool SeasonSixEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a Season 9 game server program runs (HostSettings.SeasonNineEnabled).</summary>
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

    /// <summary>Gets the active primary AdminPanel URL (Season 6.3 when enabled, otherwise Season 9, otherwise Classic 0.97d).</summary>
    public string PrimaryAdminUrl => this.SeasonSixEnabled
        ? this.AdminUrl
        : this.SeasonNineEnabled
            ? this.SeasonNineAdminUrl
            : this.ClassicEnabled
                ? this.ClassicAdminUrl
                : this.AdminUrl;

    /// <summary>Gets the active primary ConnectServer port (Season 6.3 when enabled, otherwise Season 9, otherwise Classic 0.97d).</summary>
    public int PrimaryConnectServerPort => this.SeasonSixEnabled
        ? this.ConnectServerPort
        : this.SeasonNineEnabled
            ? this.SeasonNineConnectServerPort
            : this.ClassicEnabled
                ? this.ClassicConnectServerPort
                : this.ConnectServerPort;
}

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

internal sealed class GameLauncher(LauncherOptions options, string contentRoot, IHostApplicationLifetime lifetime, ILogger<GameLauncher> logger) : IHostedService
{
    // Season 6.3's database in the launcher's save game database (Season 9 and the Arena add _s9 / _arena).
    private const string MainDatabaseName = "hnmo";

    private static readonly TimeSpan DatabaseStartTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ServerStartTimeout = TimeSpan.FromMinutes(10);
    private static readonly HttpClient CrashWebhookClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private Process? _server;
    private static HostSettings? LoadLiveHostSettings(LauncherOptions options) =>
        string.IsNullOrWhiteSpace(options.SettingsFilePath) ? null : HostSettingsStore.TryLoad(options.SettingsFilePath);

    internal bool IsSeasonSixEnabled() => LoadLiveHostSettings(options)?.SeasonSixEnabled ?? options.SeasonSixEnabled;

    internal bool IsSeasonNineEnabled() => LoadLiveHostSettings(options)?.SeasonNineEnabled ?? options.SeasonNineEnabled;

    internal bool IsArenaEnabled() => (LoadLiveHostSettings(options)?.ArenaEnabled ?? options.ArenaEnabled)
        && this.IsSeasonSixEnabled()
        && this.IsSeasonNineEnabled();

    internal bool IsClassicEnabled() => LoadLiveHostSettings(options)?.ClassicEnabled ?? options.ClassicEnabled;

    internal int ActiveProgramCount() =>
        (this.IsSeasonSixEnabled() ? 1 : 0)
        + (this.IsSeasonNineEnabled() ? 1 : 0)
        + (this.IsArenaEnabled() ? 1 : 0)
        + (this.IsClassicEnabled() ? 1 : 0);

    internal static int ActiveProgramCount(LauncherOptions options) =>
        (options.SeasonSixEnabled ? 1 : 0)
        + (options.SeasonNineEnabled ? 1 : 0)
        + (options.ArenaEnabled && options.SeasonSixEnabled && options.SeasonNineEnabled ? 1 : 0)
        + (options.ClassicEnabled ? 1 : 0);

    internal string PrimaryAdminUrl
    {
        get
        {
            var primary = HnmoSeasonInstance.GetPrimarySeason(
                this.IsSeasonSixEnabled(),
                this.IsSeasonNineEnabled(),
                this.IsClassicEnabled());
            var offset = HnmoSeasonInstance.AdminPortOffsetFor(primary);
            return offset > 0
                ? SecondaryAdminUrl(options, offset)
                : (LoadLiveHostSettings(options)?.AdminPort is { } ap ? new UriBuilder(options.AdminUrl) { Port = ap }.Uri.ToString().TrimEnd('/') : options.AdminUrl);
        }
    }

    internal int PrimaryConnectServerPort
    {
        get
        {
            var live = LoadLiveHostSettings(options);
            var connectPort = live?.ConnectServerPort ?? options.ConnectServerPort;
            var primary = HnmoSeasonInstance.GetPrimarySeason(
                live?.SeasonSixEnabled ?? options.SeasonSixEnabled,
                live?.SeasonNineEnabled ?? options.SeasonNineEnabled,
                live?.ClassicEnabled ?? options.ClassicEnabled);
            return connectPort + HnmoSeasonInstance.PortOffsetFor(primary);
        }
    }

    private static string SecondaryAdminUrl(LauncherOptions options, int offset)
    {
        var adminPort = LoadLiveHostSettings(options)?.AdminPort ?? (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : 8095);
        return new UriBuilder(options.AdminUrl) { Port = adminPort + offset }.Uri.ToString().TrimEnd('/');
    }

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
                    && (live?.SeasonSixEnabled ?? options.SeasonSixEnabled)
                    && (live?.SeasonNineEnabled ?? options.SeasonNineEnabled);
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
    private bool _wasSeasonSixEnabled = options.SeasonSixEnabled;
    private int _primaryLaunchedProgramCount;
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
    private int _earlyOpenRequested;
    private Task<bool>? _earlyOpen;
    private int _stopped;
    private volatile bool _intentionalStop;
    private volatile bool _primaryIntentionalStop;
    private long _primaryGeneration;
    private string? _primaryShutdownToken;
    private CancellationTokenSource _primaryOperationCts = new();
    private volatile string? _downReason;
    private volatile bool _serverRestarting;
    private long _serverStartedAtTicks;
    private int _serverZeroExitCount;
    private PosixSignalRegistration? _closeWindow;
    private CancellationTokenSource _shutdownCts = new();
    private readonly Lock _operationSync = new();
    private readonly HashSet<string> _inFlightRealms = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, RealmOperationOutcome> _operations = new(StringComparer.Ordinal);
    private long _operationSeq;

    internal static TimeSpan GracefulShutdownTimeout { get; set; } = TimeSpan.FromSeconds(25);

    internal static TimeSpan ProcessKillWaitTimeout { get; set; } = TimeSpan.FromSeconds(5);

    internal static TimeSpan ControlSyncWaitTimeout { get; set; } = TimeSpan.FromSeconds(15);

    internal RealmOperationOutcome? GetOperationSnapshot(string operationId) =>
        this._operations.TryGetValue(operationId, out var snapshot) ? snapshot : null;

    /// <summary>Gets the progress bar of the start that is running now (null otherwise); the console logger writes around it.</summary>
    internal static LaunchProgressReporter? ActiveProgress { get; private set; }

    /// <summary>Gets a value indicating whether the output is a console (the bar is redrawn in place) and not a file or pipe.</summary>
    internal static bool InteractiveConsole => !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("HNMO_PLAIN_PROGRESS") is null;

    public bool IsLaunching { get; private set; }

    /// <summary>How long a start waits for Season 6.3's web readiness before it says the web game can't connect.</summary>
    internal static TimeSpan WebReadyTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>Gets or sets the web readiness of the Realms (set by Program.cs; none in tests).</summary>
    internal RealmReadiness? WebReadiness { get; set; }

    /// <summary>Gets why the web game couldn't connect at the end of the last start; <c>null</c> when it could.</summary>
    internal string? WebIssue { get; private set; }

    /// <summary>Gets where the start is (the "HNMO is starting" page and the redirect of the game's entry pages read it).</summary>
    internal StartupStage Stage => (StartupStage)this._stage;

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
        var firstRun = options.Enabled && !File.Exists(Path.Combine(this.SaveFullPath, "setup-complete.json"));
        return new StartupSnapshot(stage, percent, phase, text, elapsed, firstRun, stage == StartupStage.Failed ? this.LastError : null);
    }

    public string? LastError { get; private set; }

    public string? DownReason => this._downReason;

    internal IReadOnlyList<object> SecondaryStatusSnapshots() =>
        this._secondary.Select(s => (object)new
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

    internal IReadOnlyList<object> RealmStatusSnapshots()
    {
        var now = DateTimeOffset.UtcNow;
        var s6Enabled = this.IsSeasonSixEnabled();
        var s6Running = this._server is { HasExited: false };
        var s6Readiness = this.WebReadiness?.Get(HnmoSeasonInstance.SeasonSix);
        var s6WebReady = s6Readiness?.WebReady ?? false;
        var s6State = !s6Enabled
            ? "off"
            : this._serverRestarting
                ? "restarting"
                : s6Running && s6WebReady
                    ? "ready"
                    : s6Running || (this.IsLaunching && s6Enabled)
                        ? "starting"
                        : "stopped";
        var s6StartedTicks = Interlocked.Read(ref this._serverStartedAtTicks);
        var s6Elapsed = s6State is "starting" or "restarting" && s6StartedTicks > 0
            ? (int?)Math.Max(0, (int)(now - new DateTimeOffset(s6StartedTicks, TimeSpan.Zero)).TotalSeconds)
            : null;
        var s6ConnectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;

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
                elapsedSeconds = s6Elapsed,
                firstStartNote = false,
                downReason = s6Running ? null : this._downReason,
                webReason = s6Readiness?.Reason,
                connectServerPort = s6ConnectPort,
                adminUrl = SecondaryAdminUrl(options, 0),
            },
        };

        foreach (var s in this._secondary)
        {
            var enabled = s.Enabled();
            var running = s.Process is { HasExited: false };
            var readiness = this.WebReadiness?.Get(s.Season);
            var webReady = readiness?.WebReady ?? false;
            var state = !enabled
                ? "off"
                : s.Restarting
                    ? "restarting"
                    : running && webReady
                        ? "ready"
                        : running
                            ? "starting"
                            : "stopped";
            var startedTicks = Interlocked.Read(ref s.StartedAtTicks);
            var elapsed = state is "starting" or "restarting" && startedTicks > 0
                ? (int?)Math.Max(0, (int)(now - new DateTimeOffset(startedTicks, TimeSpan.Zero)).TotalSeconds)
                : null;
            list.Add(new
            {
                season = s.Season,
                name = s.Name,
                enabled,
                running,
                webReady,
                state,
                elapsedSeconds = elapsed,
                firstStartNote = s.Season is HnmoSeasonInstance.SeasonNine or HnmoSeasonInstance.Classic && state is "starting" or "restarting",
                downReason = running ? null : s.DownReason,
                webReason = readiness?.Reason,
                connectServerPort = s.ConnectPort(),
                adminUrl = s.AdminUrl(),
            });
        }

        return list;
    }

    internal (bool Allowed, string MessageKey, string MessageEn, string MessageVi) CheckStartRealm(string season)
    {
        var normalized = HnmoSeasonInstance.Parse(season);
        var s6Enabled = this.IsSeasonSixEnabled();
        var s9Enabled = this.IsSeasonNineEnabled();
        if (normalized == HnmoSeasonInstance.Arena && (!s6Enabled || !s9Enabled))
        {
            return (
                false,
                "arenaRequiresBoth",
                "Arena requires both Season 6.3 and Season 9 to be enabled.",
                "Đấu trường (Arena) yêu cầu bật cả Season 6.3 và Season 9.");
        }

        if (normalized == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            return (
                false,
                "s9DataMissing",
                "The Season 9 data pack (Data_S9) is missing from this build.",
                "Thiếu gói dữ liệu Season 9 (Data_S9) trong bản cài đặt này.");
        }

        if (normalized == HnmoSeasonInstance.SeasonSix && !s6Enabled)
        {
            return (
                false,
                "seasonDisabled",
                "Season 6.3 is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Season 6.3 đang tắt trong cài đặt máy chủ. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (normalized == HnmoSeasonInstance.SeasonNine && !s9Enabled)
        {
            return (
                false,
                "seasonDisabled",
                "Season 9 is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Season 9 đang tắt trong cài đặt máy chủ. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (normalized == HnmoSeasonInstance.Arena && !this.IsArenaEnabled())
        {
            return (
                false,
                "seasonDisabled",
                "Arena is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Đấu trường (Arena) đang tắt trong cài đặt máy chủ. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (normalized == HnmoSeasonInstance.Classic && !this.IsClassicEnabled())
        {
            return (
                false,
                "seasonDisabled",
                "Classic 0.97d is turned off in host settings. Enable it on the Seasons page in the Admin Panel first.",
                "Cổ điển 0.97d đang tắt trong cài đặt máy chủ. Hãy bật trên trang Các Season trong Admin Panel trước.");
        }

        if (this.PendingSaveRestore() is { } pendingRestore)
        {
            return (
                false,
                "saveRestorePending",
                $"Restore the backup {pendingRestore} (from before the update) on the control page first before starting or restarting.",
                $"Hãy khôi phục bản sao lưu {pendingRestore} (từ trước khi cập nhật) trên trang điều khiển trước khi bật hoặc khởi động lại.");
        }

        return (true, string.Empty, string.Empty, string.Empty);
    }

    private string? PendingSaveRestore()
        => UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(this.SaveFullPath, "..")))
            ?? UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(contentRoot, "..")));

    internal (bool Allowed, string MessageKey, string MessageEn, string MessageVi) CheckStopRealm(string season)
    {
        var normalized = HnmoSeasonInstance.Parse(season);
        var s6Active = this.IsSeasonSixEnabled() || this._server is { HasExited: false };
        var s9Active = this.IsSeasonNineEnabled() || (this._secondary.FirstOrDefault(s => s.Season == HnmoSeasonInstance.SeasonNine)?.Process is { HasExited: false });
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
            };
            if (HostSettingsValidator.ValidateRealmCombination(postStop).FirstOrDefault() is { } realmError)
            {
                return (false, realmError.Key, realmError.MessageEn, realmError.MessageVi);
            }
        }

        return (true, string.Empty, string.Empty, string.Empty);
    }

    public async Task<bool> RestartRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        var outcome = await this.RestartRealmOutcomeAsync(season, cancellationToken).ConfigureAwait(false);
        return outcome.State is RealmOperationState.Done or RealmOperationState.Accepted;
    }

    internal async Task<RealmOperationOutcome> RestartRealmOutcomeAsync(string season, CancellationToken cancellationToken = default)
    {
        var normalized = HnmoSeasonInstance.Parse(season);
        if (!this.TryAcquireOperationSlot(normalized, out var operationId, out var conflictOutcome))
        {
            return conflictOutcome!;
        }

        var releaseInFlightOnReturn = true;
        try
        {
            Process? spawnedProc = null;
            long spawnedGen = 0;
            int connectPort = 0;
            int adminPort = 0;
            CancellationToken opToken = CancellationToken.None;

            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var check = this.CheckStartRealm(normalized);
                if (!check.Allowed)
                {
                    logger.LogWarning("Refused restart for realm {Season}: {Reason}", normalized, check.MessageEn);
                    var status = check.MessageKey == "saveRestorePending" ? 409 : 400;
                    return this.CompleteFailure(operationId, normalized, status, check.MessageKey, check.MessageEn, check.MessageVi);
                }

                if (!this.HasServerBinary())
                {
                    return this.CompleteFailure(operationId, normalized, 400, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi máy chủ game trong thư mục server.");
                }

                this.CancelRealmWait(normalized);
                if (string.Equals(normalized, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
                {
                    if (!this.IsSeasonSixEnabled())
                    {
                        return this.CompleteFailure(operationId, normalized, 400, "seasonDisabled", "Season 6.3 is turned off in host settings.", "Season 6.3 đang tắt trong cài đặt máy chủ.");
                    }

                    this._serverRestarting = true;
                    try
                    {
                        logger.LogInformation("Restarting Season 6.3 (keeping any other running realms up)...");
                        this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "restarting");
                        this._primaryIntentionalStop = true;
                        var stopResult = await this.StopPrimaryLockedAsync(cancellationToken).ConfigureAwait(false);
                        if (stopResult == StopProcessOutcome.StillRunning)
                        {
                            this._downReason = "stop-failed";
                            return this.CompleteFailure(operationId, normalized, 409, "processStillRunning", "Season 6.3 process did not exit; aborting restart to avoid duplicate servers.", "Tiến trình Season 6.3 chưa thoát; hủy khởi động lại để tránh trùng lặp máy chủ.");
                        }

                        if (stopResult == StopProcessOutcome.TimedOutOrSaveFailed)
                        {
                            this._downReason = "save-failed";
                            return this.CompleteFailure(operationId, normalized, 500, "gracefulStopFailed", "Season 6.3 did not confirm player save and graceful exit before stopping.", "Season 6.3 chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
                        }

                        connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                        adminPort = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                        if (!await this.WaitForPortsClosedAfterStopAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteFailure(operationId, normalized, 409, "portInUse", $"Connect or admin port for Season 6.3 ({connectPort}/{adminPort}) is still in use.", $"Cổng kết nối hoặc quản trị của Season 6.3 ({connectPort}/{adminPort}) vẫn đang bận.");
                        }

                        await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                        this._primaryIntentionalStop = false;
                        this._downReason = null;
                        this._serverZeroExitCount = 0;
                        var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true);
                        (spawnedProc, spawnedGen, opToken) = this.StartServerProcessLocked(poolCount);
                    }
                    finally
                    {
                        this._serverRestarting = false;
                    }
                }
                else
                {
                    var secondary = this._secondary.FirstOrDefault(s => string.Equals(s.Season, normalized, StringComparison.OrdinalIgnoreCase));
                    if (secondary is null || !secondary.Enabled())
                    {
                        return this.CompleteFailure(operationId, normalized, 400, "seasonDisabled", $"{normalized} is turned off in host settings.", $"{normalized} đang tắt trong cài đặt máy chủ.");
                    }

                    secondary.Restarting = true;
                    try
                    {
                        logger.LogInformation("Restarting {Name} (keeping Season 6.3 and any other running realms up)...", secondary.Name);
                        var stopResult = await this.StopSecondaryLockedAsync(secondary, cancellationToken).ConfigureAwait(false);
                        if (stopResult == StopProcessOutcome.StillRunning)
                        {
                            secondary.DownReason = "stop-failed";
                            return this.CompleteFailure(operationId, normalized, 409, "processStillRunning", $"{secondary.Name} process did not exit; aborting restart.", $"Tiến trình {secondary.Name} chưa thoát; hủy khởi động lại.");
                        }

                        if (stopResult == StopProcessOutcome.TimedOutOrSaveFailed)
                        {
                            secondary.DownReason = "save-failed";
                            return this.CompleteFailure(operationId, normalized, 500, "gracefulStopFailed", $"{secondary.Name} did not confirm player save and graceful exit before stopping.", $"{secondary.Name} chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
                        }

                        connectPort = secondary.ConnectPort();
                        adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var sUri) ? sUri.Port : 0;
                        if (!await this.WaitForPortsClosedAfterStopAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteFailure(operationId, normalized, 409, "portInUse", $"Connect or admin port for {secondary.Name} ({connectPort}/{adminPort}) is still in use.", $"Cổng kết nối hoặc quản trị của {secondary.Name} ({connectPort}/{adminPort}) vẫn đang bận.");
                        }

                        await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                        await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(secondary.Season), cancellationToken).ConfigureAwait(false);
                        secondary.IntentionalStop = false;
                        secondary.ZeroExitCount = 0;
                        secondary.DownReason = null;
                        var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [secondary]);
                        (spawnedProc, spawnedGen, opToken) = this.StartSecondaryProcessLocked(secondary, poolCount);
                    }
                    finally
                    {
                        secondary.Restarting = false;
                    }
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }

            var waitOutcome = await this.WaitForRealmBootAsync(
                operationId,
                normalized,
                spawnedProc!,
                () => this.ReadGeneration(normalized),
                spawnedGen,
                () => this.ClearHandleIfGeneration(normalized, spawnedProc!, spawnedGen),
                connectPort,
                adminPort,
                opToken,
                cancellationToken,
                onBackgroundMonitorStarted: () => releaseInFlightOnReturn = false).ConfigureAwait(false);
            return waitOutcome;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            this._operations[operationId] = new RealmOperationOutcome(RealmOperationState.Failed, normalized, operationId, 499, "cancelled", "Restart was cancelled.", "Đã hủy yêu cầu khởi động lại.");
            throw;
        }
        catch (Exception ex)
        {
            return this.CompleteFailure(operationId, normalized, 500, "startupFailed", ex.Message, ex.Message);
        }
        finally
        {
            if (releaseInFlightOnReturn)
            {
                this.ReleaseOperationSlot(normalized, operationId);
            }
        }
    }

    public async Task<bool> StartRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        var outcome = await this.StartRealmOutcomeAsync(season, cancellationToken).ConfigureAwait(false);
        return outcome.State is RealmOperationState.Done or RealmOperationState.Accepted;
    }

    internal async Task<RealmOperationOutcome> StartRealmOutcomeAsync(string season, CancellationToken cancellationToken = default)
    {
        var normalized = HnmoSeasonInstance.Parse(season);
        if (!this.TryAcquireOperationSlot(normalized, out var operationId, out var conflictOutcome))
        {
            return conflictOutcome!;
        }

        var releaseInFlightOnReturn = true;
        try
        {
            Process? spawnedProc = null;
            long spawnedGen = 0;
            int connectPort = 0;
            int adminPort = 0;
            CancellationToken opToken = CancellationToken.None;

            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var check = this.CheckStartRealm(normalized);
                if (!check.Allowed)
                {
                    logger.LogWarning("Refused start for realm {Season}: {Reason}", normalized, check.MessageEn);
                    var status = check.MessageKey == "saveRestorePending" ? 409 : 400;
                    return this.CompleteFailure(operationId, normalized, status, check.MessageKey, check.MessageEn, check.MessageVi);
                }

                if (!this.HasServerBinary())
                {
                    return this.CompleteFailure(operationId, normalized, 400, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi máy chủ game trong thư mục server.");
                }

                if (string.Equals(normalized, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
                {
                    if (this._server is { HasExited: false } existingProc)
                    {
                        var curPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                        var curAdmin = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var ca) ? ca.Port : 0;
                        if (await IsPortOpenAsync(curPort, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteDone(operationId, normalized);
                        }

                        spawnedProc = existingProc;
                        spawnedGen = Interlocked.Read(ref this._primaryGeneration);
                        connectPort = curPort;
                        adminPort = curAdmin;
                        opToken = this._primaryOperationCts.Token;
                    }
                    else
                    {
                        connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                        adminPort = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                        if (await IsAnyPortOpenAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteFailure(operationId, normalized, 409, "portInUse", $"Another program uses Season 6.3 port ({connectPort}/{adminPort}).", $"Một chương trình khác đang dùng cổng Season 6.3 ({connectPort}/{adminPort}).");
                        }

                        var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true);
                        var (restartPrimarySiblings, restartedSiblings) = await this.RestartMismatchedPoolProfileRealmsLockedAsync(poolCount, cancellationToken, excludeSeason: normalized).ConfigureAwait(false);
                        try
                        {
                            await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                            foreach (var sibling in restartedSiblings)
                            {
                                await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(sibling.Season), cancellationToken).ConfigureAwait(false);
                                sibling.IntentionalStop = false;
                                sibling.ZeroExitCount = 0;
                                sibling.DownReason = null;
                                this.StartSecondaryProcessLocked(sibling, poolCount);
                            }

                            Interlocked.Exchange(ref this._stopped, 0);
                            this._intentionalStop = false;
                            this._primaryIntentionalStop = false;
                            this._downReason = null;
                            this._serverZeroExitCount = 0;
                            (spawnedProc, spawnedGen, opToken) = this.StartServerProcessLocked(poolCount);
                        }
                        finally
                        {
                            if (restartPrimarySiblings)
                            {
                                this._serverRestarting = false;
                            }

                            foreach (var sibling in restartedSiblings)
                            {
                                sibling.Restarting = false;
                            }
                        }
                    }
                }
                else
                {
                    var secondary = this._secondary.FirstOrDefault(s => string.Equals(s.Season, normalized, StringComparison.OrdinalIgnoreCase));
                    if (secondary is null || !secondary.Enabled())
                    {
                        return this.CompleteFailure(operationId, normalized, 400, "seasonDisabled", $"{normalized} is turned off in host settings.", $"{normalized} đang tắt trong cài đặt máy chủ.");
                    }

                    if (secondary.Process is { HasExited: false } existingSec)
                    {
                        connectPort = secondary.ConnectPort();
                        adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var sa) ? sa.Port : 0;
                        if (await IsPortOpenAsync(connectPort, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteDone(operationId, normalized);
                        }

                        spawnedProc = existingSec;
                        spawnedGen = Interlocked.Read(ref secondary.Generation);
                        opToken = secondary.StopCts.Token;
                    }
                    else
                    {
                        connectPort = secondary.ConnectPort();
                        adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var sUri) ? sUri.Port : 0;
                        if (await IsAnyPortOpenAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteFailure(operationId, normalized, 409, "portInUse", $"Another program uses {secondary.Name} port ({connectPort}/{adminPort}).", $"Một chương trình khác đang dùng cổng {secondary.Name} ({connectPort}/{adminPort}).");
                        }

                        var poolCount = this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [secondary]);
                        var (restartPrimarySibling, restartedSiblings) = await this.RestartMismatchedPoolProfileRealmsLockedAsync(poolCount, cancellationToken, excludeSeason: normalized).ConfigureAwait(false);
                        try
                        {
                            await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                            if (restartPrimarySibling)
                            {
                                this._primaryIntentionalStop = false;
                                this._downReason = null;
                                this._serverZeroExitCount = 0;
                                this.StartServerProcessLocked(poolCount);
                            }

                            foreach (var sibling in restartedSiblings)
                            {
                                await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(sibling.Season), cancellationToken).ConfigureAwait(false);
                                sibling.IntentionalStop = false;
                                sibling.ZeroExitCount = 0;
                                sibling.DownReason = null;
                                this.StartSecondaryProcessLocked(sibling, poolCount);
                            }

                            await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(secondary.Season), cancellationToken).ConfigureAwait(false);
                            Interlocked.Exchange(ref this._stopped, 0);
                            this._intentionalStop = false;
                            secondary.IntentionalStop = false;
                            secondary.ZeroExitCount = 0;
                            secondary.DownReason = null;
                            (spawnedProc, spawnedGen, opToken) = this.StartSecondaryProcessLocked(secondary, poolCount);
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
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }

            return await this.WaitForRealmBootAsync(
                operationId,
                normalized,
                spawnedProc!,
                () => this.ReadGeneration(normalized),
                spawnedGen,
                () => this.ClearHandleIfGeneration(normalized, spawnedProc!, spawnedGen),
                connectPort,
                adminPort,
                opToken,
                cancellationToken,
                onBackgroundMonitorStarted: () => releaseInFlightOnReturn = false).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            this._operations[operationId] = new RealmOperationOutcome(RealmOperationState.Failed, normalized, operationId, 499, "cancelled", "Start was cancelled.", "Đã hủy yêu cầu bật realm.");
            throw;
        }
        catch (Exception ex)
        {
            return this.CompleteFailure(operationId, normalized, 500, "startupFailed", ex.Message, ex.Message);
        }
        finally
        {
            if (releaseInFlightOnReturn)
            {
                this.ReleaseOperationSlot(normalized, operationId);
            }
        }
    }

    public async Task<bool> StopRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        var outcome = await this.StopRealmOutcomeAsync(season, cancellationToken).ConfigureAwait(false);
        return outcome.State == RealmOperationState.Done;
    }

    internal async Task<RealmOperationOutcome> StopRealmOutcomeAsync(string season, CancellationToken cancellationToken = default)
    {
        var normalized = HnmoSeasonInstance.Parse(season);
        var operationId = this.NextOperationId();

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var check = this.CheckStopRealm(normalized);
            if (!check.Allowed)
            {
                logger.LogWarning("Refused stop for realm {Season}: {Reason}", normalized, check.MessageEn);
                return this.CompleteFailure(operationId, normalized, 400, check.MessageKey, check.MessageEn, check.MessageVi);
            }

            var abortUnbootedAllowed = this.HasInFlightStart(normalized);
            // Cancel any in-flight startup port wait on this realm so stop during start interrupts cleanly.
            this.CancelRealmWait(normalized);
            if (string.Equals(normalized, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
            {
                this._primaryIntentionalStop = true;
                this._downReason = "stopped";
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "stopped");
                var stopResult = await this.StopPrimaryLockedAsync(cancellationToken, abortUnbootedAllowed).ConfigureAwait(false);
                if (stopResult == StopProcessOutcome.StillRunning)
                {
                    return this.CompleteFailure(operationId, normalized, 409, "processStillRunning", "Season 6.3 process did not exit.", "Tiến trình Season 6.3 chưa thoát.");
                }

                if (stopResult == StopProcessOutcome.TimedOutOrSaveFailed)
                {
                    return this.CompleteFailure(operationId, normalized, 500, "gracefulStopFailed", "Season 6.3 did not confirm player save and graceful exit before stopping.", "Season 6.3 chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
                }

                return this.CompleteDone(operationId, normalized);
            }

            var secondary = this._secondary.FirstOrDefault(s => string.Equals(s.Season, normalized, StringComparison.OrdinalIgnoreCase));
            if (secondary is null)
            {
                return this.CompleteFailure(operationId, normalized, 400, "unknownRealm", "Unknown realm.", "Không rõ realm.");
            }

            var secStop = await this.StopSecondaryLockedAsync(secondary, cancellationToken, abortUnbootedAllowed).ConfigureAwait(false);
            if (secStop == StopProcessOutcome.StillRunning)
            {
                return this.CompleteFailure(operationId, normalized, 409, "processStillRunning", $"{secondary.Name} process did not exit.", $"Tiến trình {secondary.Name} chưa thoát.");
            }

            if (secStop == StopProcessOutcome.TimedOutOrSaveFailed)
            {
                return this.CompleteFailure(operationId, normalized, 500, "gracefulStopFailed", $"{secondary.Name} did not confirm player save and graceful exit before stopping.", $"{secondary.Name} chưa xác nhận lưu người chơi và thoát an toàn trước khi dừng.");
            }

            return this.CompleteDone(operationId, normalized);
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task<(int Started, int Stopped)> SyncSecondaryProgramsAsync(CancellationToken cancellationToken = default)
    {
        var started = 0;
        var stopped = 0;
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var s6Enabled = this.IsSeasonSixEnabled();
            var s9Enabled = this.IsSeasonNineEnabled();
            var arenaEnabled = this.IsArenaEnabled();
            var classicEnabled = this.IsClassicEnabled();
            options.SeasonSixEnabled = s6Enabled;
            options.SeasonNineEnabled = s9Enabled;
            options.ArenaEnabled = arenaEnabled;
            options.ClassicEnabled = classicEnabled;

            if (!s6Enabled && this._server is { HasExited: false })
            {
                this._primaryIntentionalStop = true;
                this._downReason = "stopped";
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "off");
                var stopRes = await this.StopPrimaryLockedAsync(cancellationToken).ConfigureAwait(false);
                if (stopRes != StopProcessOutcome.StillRunning)
                {
                    stopped++;
                }
            }
            var startS6 = false;
            var root = Path.GetFullPath(Path.Combine(contentRoot, ".."));
            if (s6Enabled && (!this._wasSeasonSixEnabled || this._databaseStarted) && this._server is not { HasExited: false } && this.HasServerBinary() && UpdateApplier.IsSaveRestorePending(root) is null)
            {
                var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                startS6 = !await IsPortOpenAsync(connectPort, cancellationToken).ConfigureAwait(false);
            }

            this._wasSeasonSixEnabled = s6Enabled;

            var toStart = new List<SecondaryProgram>();
            foreach (var secondary in this._secondary)
            {
                if (secondary.Enabled())
                {
                    if (secondary.Process is not { HasExited: false })
                    {
                        if (await this.CanSecondaryStartInSyncLockedAsync(secondary, cancellationToken).ConfigureAwait(false))
                        {
                            toStart.Add(secondary);
                        }
                    }
                }
                else if (secondary.Process is { HasExited: false })
                {
                    var secStop = await this.StopSecondaryLockedAsync(secondary, cancellationToken).ConfigureAwait(false);
                    if (secStop != StopProcessOutcome.StillRunning)
                    {
                        stopped++;
                    }
                }
            }

            var targetPoolCount = this.ResolveRunningProgramCountForPoolsLocked(startS6, toStart);
            var (restartPrimary, restartedSecondaries) = await this.RestartMismatchedPoolProfileRealmsLockedAsync(targetPoolCount, cancellationToken).ConfigureAwait(false);
            if (restartPrimary && s6Enabled && this.HasServerBinary() && UpdateApplier.IsSaveRestorePending(root) is null)
            {
                startS6 = true;
            }

            foreach (var sec in restartedSecondaries)
            {
                if (!toStart.Contains(sec))
                {
                    toStart.Add(sec);
                }
            }

            try
            {
                if (startS6)
                {
                    try
                    {
                        await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                        this._primaryIntentionalStop = false;
                        this._downReason = null;
                        this._serverZeroExitCount = 0;
                        this.StartServerProcessLocked(targetPoolCount);
                        started++;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
                    {
                        logger.LogError(ex, "Season 6.3 couldn't start during realm sync.");
                    }
                }

                foreach (var secondary in toStart)
                {
                    if (await this.TryStartSecondaryInSyncLockedAsync(secondary, cancellationToken, targetPoolCount).ConfigureAwait(false))
                    {
                        started++;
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
        }
        finally
        {
            this._lifecycleLock.Release();
        }

        return (started, stopped);
    }

    public string SaveFullPath => this.Full(options.SavePath);

    public string PostgresToolPath(string name) => this.PostgresTool(name);

    public string LogFolderPath => this.LogDirectory;

    public async Task EnsureDatabaseRunningAsync(CancellationToken cancellationToken)
    {
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    private async Task EnsureDatabaseRunningLockedAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(this.LogDirectory);
        if (this._databaseStarted)
        {
            if (await this.DatabaseRunningAsync(cancellationToken).ConfigureAwait(false))
            {
                await this.EnsureDatabaseExistsAsync(MainDatabaseName, cancellationToken).ConfigureAwait(false);
                return;
            }

            logger.LogWarning("PostgreSQL was marked started, but pg_ctl status reports it is not running; restarting PostgreSQL...");
            this._databaseStarted = false;
        }

        await this.StartDatabaseAsync(cancellationToken).ConfigureAwait(false);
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
        await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, "hnmo", ["-v", "ON_ERROR_STOP=1", "-c", "VACUUM ANALYZE;"], cancellationToken).ConfigureAwait(false);
    }

    public async Task RestoreDatabaseSqlAsync(string sqlFilePath, CancellationToken cancellationToken)
    {
        await this.EnsureDatabaseRunningAsync(cancellationToken).ConfigureAwait(false);
        var psql = this.PostgresTool("psql");
        await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, "postgres", ["-v", "ON_ERROR_STOP=1", "-c", "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = 'hnmo' AND pid <> pg_backend_pid();", "-c", "DROP DATABASE IF EXISTS hnmo;", "-c", "CREATE DATABASE hnmo;"], cancellationToken).ConfigureAwait(false);
        await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, "hnmo", ["-v", "ON_ERROR_STOP=1", "-f", sqlFilePath], cancellationToken).ConfigureAwait(false);
    }

    // The game server's process of the last start (id and start time), so a server left running by a
    // window that was closed hard can be found and stopped at the next start.
    private string ServerPidFile => Path.Combine(this.Full(options.SavePath), "server.pid");

    private string Full(string path) => Path.GetFullPath(Path.Combine(contentRoot, path));

    private string DatabaseDirectory => Path.Combine(this.Full(options.SavePath), "database");

    private string LogDirectory => Path.Combine(this.Full(options.SavePath), "logs");

    private string? _postgresBin;

    private string PostgresTool(string name) => Path.Combine(this._postgresBin ??= this.FindPostgres(), OperatingSystem.IsWindows() ? name + ".exe" : name);

    // Use a configured PostgreSQL or the portable copy for this platform. Older
    // packages and saves from other PostgreSQL versions can use the system tools.
    private string FindPostgres()
    {
        var tool = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        var candidates = new List<string> { this.Full(options.PostgresPath) };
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

        // Closing the window (Windows) or the terminal (SIGHUP) ends this program at once, without the
        // usual shutdown: stop the game server and the database right here, or they stay behind.
        this._closeWindow = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => this.StopNow());
        AppDomain.CurrentDomain.ProcessExit += (_, _) => this.StopNow();

        // Start in the background, so the web part answers right away and shows the game/control page while the server comes up.
        this._shutdownCts = new CancellationTokenSource();
        var stopToken = this._shutdownCts.Token;
        if (UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(contentRoot, ".."))) is { } pendingRestore)
        {
            // M1: the files of an update are back but its save game from before isn't: this version's game server never runs
            // on the newer database. The installer (or the host, on the control page) restores it, then starts the server.
            logger.LogWarning("The game server waits until the save game from before the update ({Backup}) is restored.", pendingRestore);
        }
        else
        {
            _ = Task.Run(() => this.LaunchAsync(stopToken, openControlOnFailure: true), CancellationToken.None);
        }

        // The browser opens on the very first thing, as soon as the web part listens: the starting page shows the
        // progress and goes on to the game (or the first-run setup) by itself. Once only, so a browser the person
        // closed is not opened again; the end of the start opens a page only when this attempt found no browser.
        lifetime.ApplicationStarted.Register(this.OpenStartingPageOnce);
        return Task.CompletedTask;
    }

    private void OpenStartingPageOnce()
    {
        if (Interlocked.Exchange(ref this._earlyOpenRequested, 1) != 0)
        {
            return;
        }

        var url = this.WithHostSecret($"http://localhost:{options.WebPort}{StartingPage.PagePath}");
        this._earlyOpen = Task.Run(() => OpenBrowser(url, logger));
    }

    // The pages this program opens itself carry the host secret after the # (i072): it never reaches a server or a log, and
    // the page trades it for the host cookie (/api/control/claim), then removes it from the address and the history.
    // Nothing else hands the secret out, so a reverse proxy on this computer gives a visitor no way into the control page.
    private string? WithHostSecret(string? url)
        => url is { Length: > 0 } && options.HostSetupToken.Length > 0 ? $"{url}#host={options.HostSetupToken}" : url;

    private async Task<bool> EarlyOpenSucceededAsync()
    {
        return this._earlyOpen is { } attempt && await attempt.ConfigureAwait(false);
    }

    public async Task StartGameAsync(CancellationToken cancellationToken = default)
        => _ = await this.StartGameOutcomeAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<RealmOperationOutcome> StartGameOutcomeAsync(CancellationToken cancellationToken = default)
    {
        if (this.PendingSaveRestore() is { } pendingRestore)
        {
            this.LastError = $"Restore the backup {pendingRestore} (from before the update) on the control page first: this version's game server never runs on the newer version's database.";
            logger.LogWarning("{Message}", this.LastError);
            return this.RecordImmediateFailure(
                "host",
                409,
                "saveRestorePending",
                this.LastError,
                $"Hãy khôi phục bản sao lưu {pendingRestore} (từ trước khi cập nhật) trên trang điều khiển trước khi khởi động.");
        }

        if (!this.HasServerBinary())
        {
            return this.RecordImmediateFailure("host", 400, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi máy chủ game trong thư mục server.");
        }

        if (!this.TryAcquireOperationSlot("host", out var operationId, out var conflictOutcome))
        {
            return conflictOutcome!;
        }

        var releaseInFlightOnReturn = true;
        try
        {
            var waitTargets = new List<(string Season, Process Proc, long Gen, int ConnectPort, int AdminPort, CancellationToken OpToken)>();
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var s6Enabled = this.IsSeasonSixEnabled();
                var s9Enabled = this.IsSeasonNineEnabled();
                var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;

                if (s6Enabled && this._server is not { HasExited: false })
                {
                    var s6Admin = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                    if (await IsAnyPortOpenAsync(connectPort, s6Admin, cancellationToken).ConfigureAwait(false))
                    {
                        return this.CompleteFailure(operationId, "host", 409, "portInUse", $"Another program uses Season 6.3 port ({connectPort}/{s6Admin}).", $"Một chương trình khác đang dùng cổng Season 6.3 ({connectPort}/{s6Admin}).");
                    }
                }

                foreach (var sec in this._secondary.Where(s => s.Enabled() && s.Process is not { HasExited: false }))
                {
                    if (sec.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
                    {
                        continue;
                    }

                    var sp = sec.ConnectPort();
                    var sa = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var sau) ? sau.Port : 0;
                    if (await IsAnyPortOpenAsync(sp, sa, cancellationToken).ConfigureAwait(false))
                    {
                        return this.CompleteFailure(operationId, "host", 409, "portInUse", $"Another program uses {sec.Name} port ({sp}/{sa}).", $"Một chương trình khác đang dùng cổng {sec.Name} ({sp}/{sa}).");
                    }
                }

                var plannedSecondaries = this._secondary
                    .Where(s => s.Enabled() && s.Process is not { HasExited: false } && !(s.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable))
                    .ToList();
                var s6WillStart = s6Enabled && this._server is not { HasExited: false };
                var startPoolCount = this.ResolveRunningProgramCountForPoolsLocked(s6WillStart, plannedSecondaries);

                await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                Interlocked.Exchange(ref this._stopped, 0);
                this._intentionalStop = false;
                this._primaryIntentionalStop = false;
                this._downReason = null;
                this._shutdownCts.Dispose();
                this._shutdownCts = new CancellationTokenSource();

                if (s6WillStart && Volatile.Read(ref this._stopped) == 0 && !this._intentionalStop)
                {
                    var s6Admin = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                    var (p, g, t) = this.StartServerProcessLocked(startPoolCount);
                    waitTargets.Add((HnmoSeasonInstance.SeasonSix, p, g, connectPort, s6Admin, t));
                }

                foreach (var sec in this._secondary.Where(s => s.Enabled() && s.Process is not { HasExited: false }))
                {
                    if (Volatile.Read(ref this._stopped) != 0 || this._intentionalStop)
                    {
                        break;
                    }

                    if (sec.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
                    {
                        sec.DownReason = "missing-data";
                        continue;
                    }

                    await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(sec.Season), cancellationToken).ConfigureAwait(false);
                    sec.IntentionalStop = false;
                    sec.ZeroExitCount = 0;
                    sec.DownReason = null;
                    var sp = sec.ConnectPort();
                    var sa = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var sau) ? sau.Port : 0;
                    var (p, g, t) = this.StartSecondaryProcessLocked(sec, startPoolCount);
                    waitTargets.Add((sec.Season, p, g, sp, sa, t));
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }

            if (waitTargets.Count == 0)
            {
                return this.CompleteDone(operationId, "host");
            }

            var primaryTarget = waitTargets.FirstOrDefault(w => w.Season == HnmoSeasonInstance.SeasonSix);
            if (primaryTarget.Proc is null)
            {
                primaryTarget = waitTargets[0];
            }

            return await this.WaitForRealmBootAsync(
                operationId,
                "host",
                primaryTarget.Proc,
                () => this.ReadGeneration(primaryTarget.Season),
                primaryTarget.Gen,
                () => this.ClearHandleIfGeneration(primaryTarget.Season, primaryTarget.Proc, primaryTarget.Gen),
                primaryTarget.ConnectPort,
                primaryTarget.AdminPort,
                primaryTarget.OpToken,
                cancellationToken,
                onBackgroundMonitorStarted: () => releaseInFlightOnReturn = false,
                extraTargets: waitTargets).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            this._operations[operationId] = new RealmOperationOutcome(RealmOperationState.Failed, "host", operationId, 499, "cancelled", "Start was cancelled.", "Đã hủy yêu cầu khởi động.");
            throw;
        }
        catch (Exception ex)
        {
            return this.CompleteFailure(operationId, "host", 500, "startupFailed", ex.Message, ex.Message);
        }
        finally
        {
            if (releaseInFlightOnReturn)
            {
                this.ReleaseOperationSlot("host", operationId);
            }
        }
    }

    public async Task StopGameAsync(CancellationToken cancellationToken = default)
        => _ = await this.StopGameOutcomeAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<RealmOperationOutcome> StopGameOutcomeAsync(CancellationToken cancellationToken = default)
    {
        var operationId = this.NextOperationId();
        this.CancelAllRealmWaits();
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this._intentionalStop = true;
            this._primaryIntentionalStop = true;
            this._downReason = "stopped";
            try
            {
                this._shutdownCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            Interlocked.Exchange(ref this._stopped, 1);

            var failedMessageEn = new List<string>();
            var failedMessageVi = new List<string>();
            var primaryOutcome = await this.StopPrimaryLockedAsync(cancellationToken).ConfigureAwait(false);
            if (primaryOutcome != StopProcessOutcome.NotRunning && primaryOutcome != StopProcessOutcome.GracefulClean)
            {
                failedMessageEn.Add("Season 6.3 did not confirm save/exit cleanly.");
                failedMessageVi.Add("Season 6.3 chưa xác nhận lưu/thoát an toàn.");
            }

            foreach (var secondary in this._secondary)
            {
                var secOutcome = await this.StopSecondaryLockedAsync(secondary, cancellationToken).ConfigureAwait(false);
                if (secOutcome != StopProcessOutcome.NotRunning && secOutcome != StopProcessOutcome.GracefulClean)
                {
                    failedMessageEn.Add($"{secondary.Name} did not confirm save/exit cleanly.");
                    failedMessageVi.Add($"{secondary.Name} chưa xác nhận lưu/thoát an toàn.");
                }
            }

            if (this._databaseStarted)
            {
                var alivePrimary = this._server is { HasExited: false };
                var aliveSecondary = this._secondary.FirstOrDefault(s => s.Process is { HasExited: false });
                if (alivePrimary || aliveSecondary is not null)
                {
                    logger.LogWarning("Keeping PostgreSQL running because a game server process is still alive ({Process}).", alivePrimary ? "Season 6.3" : aliveSecondary!.Name);
                    failedMessageEn.Add("A game server process remained alive; PostgreSQL kept running.");
                    failedMessageVi.Add("Một tiến trình máy chủ vẫn còn chạy; giữ PostgreSQL hoạt động.");
                }
                else
                {
                    logger.LogInformation("Stopping the database...");
                    if (!this.StopDatabase("fast"))
                    {
                        failedMessageEn.Add("PostgreSQL did not stop cleanly.");
                        failedMessageVi.Add("PostgreSQL chưa dừng sạch sẽ.");
                    }
                }
            }

            this._closeWindow?.Dispose();
            if (failedMessageEn.Count > 0)
            {
                return this.CompleteFailure(operationId, "host", 500, "gracefulStopFailed", string.Join(" ", failedMessageEn), string.Join(" ", failedMessageVi));
            }

            return this.CompleteDone(operationId, "host");
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task RestartGameAsync(CancellationToken cancellationToken = default)
        => _ = await this.RestartGameOutcomeAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<RealmOperationOutcome> RestartGameOutcomeAsync(CancellationToken cancellationToken = default)
    {
        if (this.PendingSaveRestore() is { } pendingRestore)
        {
            return this.RecordImmediateFailure(
                "host",
                409,
                "saveRestorePending",
                $"Restore the backup {pendingRestore} (from before the update) on the control page first before restarting.",
                $"Hãy khôi phục bản sao lưu {pendingRestore} (từ trước khi cập nhật) trên trang điều khiển trước khi khởi động lại.");
        }

        if (!this.HasServerBinary())
        {
            return this.RecordImmediateFailure("host", 400, "serverProgramMissing", "The game server executable is missing in the server folder.", "Thiếu tệp thực thi máy chủ game trong thư mục server.");
        }

        if (!this.TryAcquireOperationSlot("host", out var operationId, out var conflictOutcome))
        {
            return conflictOutcome!;
        }

        var releaseInFlightOnReturn = true;
        try
        {
            this.CancelAllRealmWaits();
            var waitTargets = new List<(string Season, Process Proc, long Gen, int ConnectPort, int AdminPort, CancellationToken OpToken)>();
            // Single lock across Stop AND Start: never release _lifecycleLock between Stop and Start.
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                this._intentionalStop = true;
                this._primaryIntentionalStop = true;
                this._serverRestarting = true;
                foreach (var sec in this._secondary)
                {
                    sec.Restarting = true;
                }

                try
                {
                    var stopPrimary = await this.StopPrimaryLockedAsync(cancellationToken).ConfigureAwait(false);
                    if (stopPrimary is StopProcessOutcome.StillRunning or StopProcessOutcome.TimedOutOrSaveFailed)
                    {
                        this._downReason = stopPrimary == StopProcessOutcome.StillRunning ? "stop-failed" : "save-failed";
                        return this.CompleteFailure(
                            operationId,
                            "host",
                            stopPrimary == StopProcessOutcome.StillRunning ? 409 : 500,
                            stopPrimary == StopProcessOutcome.StillRunning ? "processStillRunning" : "gracefulStopFailed",
                            "Season 6.3 did not finish saving and exiting cleanly; aborting restart.",
                            "Season 6.3 chưa lưu và thoát an toàn; hủy khởi động lại.");
                    }

                    foreach (var sec in this._secondary)
                    {
                        var stopSec = await this.StopSecondaryLockedAsync(sec, cancellationToken).ConfigureAwait(false);
                        if (stopSec is StopProcessOutcome.StillRunning or StopProcessOutcome.TimedOutOrSaveFailed)
                        {
                            sec.DownReason = stopSec == StopProcessOutcome.StillRunning ? "stop-failed" : "save-failed";
                            return this.CompleteFailure(
                                operationId,
                                "host",
                                stopSec == StopProcessOutcome.StillRunning ? 409 : 500,
                                stopSec == StopProcessOutcome.StillRunning ? "processStillRunning" : "gracefulStopFailed",
                                $"{sec.Name} did not finish saving and exiting cleanly; aborting restart.",
                                $"{sec.Name} chưa lưu và thoát an toàn; hủy khởi động lại.");
                        }
                    }

                    var s6Enabled = this.IsSeasonSixEnabled();
                    var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                    if (s6Enabled)
                    {
                        var s6Admin = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                        if (!await this.WaitForPortsClosedAfterStopAsync(connectPort, s6Admin, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteFailure(operationId, "host", 409, "portInUse", $"Season 6.3 port ({connectPort}/{s6Admin}) is still in use.", $"Cổng Season 6.3 ({connectPort}/{s6Admin}) vẫn đang bận.");
                        }
                    }

                    foreach (var sec in this._secondary.Where(s => s.Enabled()))
                    {
                        if (sec.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
                        {
                            continue;
                        }

                        var sp = sec.ConnectPort();
                        var sa = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var sau) ? sau.Port : 0;
                        if (!await this.WaitForPortsClosedAfterStopAsync(sp, sa, cancellationToken).ConfigureAwait(false))
                        {
                            return this.CompleteFailure(operationId, "host", 409, "portInUse", $"{sec.Name} port ({sp}/{sa}) is still in use.", $"Cổng {sec.Name} ({sp}/{sa}) vẫn đang bận.");
                        }
                    }

                    await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
                    Interlocked.Exchange(ref this._stopped, 0);
                    this._intentionalStop = false;
                    this._primaryIntentionalStop = false;
                    this._downReason = null;
                    this._serverZeroExitCount = 0;
                    this._shutdownCts.Dispose();
                    this._shutdownCts = new CancellationTokenSource();

                    var plannedSecondaries = this._secondary
                        .Where(s => s.Enabled() && !(s.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable))
                        .ToList();
                    var restartPoolCount = Math.Max(1, (s6Enabled ? 1 : 0) + plannedSecondaries.Count);

                    if (s6Enabled)
                    {
                        var s6Admin = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                        var (p, g, t) = this.StartServerProcessLocked(restartPoolCount);
                        waitTargets.Add((HnmoSeasonInstance.SeasonSix, p, g, connectPort, s6Admin, t));
                    }

                    foreach (var sec in this._secondary.Where(s => s.Enabled()))
                    {
                        if (sec.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
                        {
                            sec.DownReason = "missing-data";
                            continue;
                        }

                        await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(sec.Season), cancellationToken).ConfigureAwait(false);
                        sec.IntentionalStop = false;
                        sec.ZeroExitCount = 0;
                        sec.DownReason = null;
                        var sp = sec.ConnectPort();
                        var sa = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var sau) ? sau.Port : 0;
                        var (p, g, t) = this.StartSecondaryProcessLocked(sec, restartPoolCount);
                        waitTargets.Add((sec.Season, p, g, sp, sa, t));
                    }
                }
                finally
                {
                    this._serverRestarting = false;
                    foreach (var sec in this._secondary)
                    {
                        sec.Restarting = false;
                    }
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }

            if (waitTargets.Count == 0)
            {
                return this.CompleteDone(operationId, "host");
            }

            var primaryTarget = waitTargets.FirstOrDefault(w => w.Season == HnmoSeasonInstance.SeasonSix);
            if (primaryTarget.Proc is null)
            {
                primaryTarget = waitTargets[0];
            }

            return await this.WaitForRealmBootAsync(
                operationId,
                "host",
                primaryTarget.Proc,
                () => this.ReadGeneration(primaryTarget.Season),
                primaryTarget.Gen,
                () => this.ClearHandleIfGeneration(primaryTarget.Season, primaryTarget.Proc, primaryTarget.Gen),
                primaryTarget.ConnectPort,
                primaryTarget.AdminPort,
                primaryTarget.OpToken,
                cancellationToken,
                onBackgroundMonitorStarted: () => releaseInFlightOnReturn = false,
                extraTargets: waitTargets).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            this._operations[operationId] = new RealmOperationOutcome(RealmOperationState.Failed, "host", operationId, 499, "cancelled", "Restart was cancelled.", "Đã hủy yêu cầu khởi động lại.");
            throw;
        }
        catch (Exception ex)
        {
            return this.CompleteFailure(operationId, "host", 500, "startupFailed", ex.Message, ex.Message);
        }
        finally
        {
            if (releaseInFlightOnReturn)
            {
                this.ReleaseOperationSlot("host", operationId);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        this.StopNow();
        return Task.CompletedTask;
    }

    public void RequestShutdownStop() => this.StopNow();

    // Stops the game server and the database (once; also from the window-close handler, which has only
    // a few seconds).
    private void StopNow()
    {
        this._intentionalStop = true;
        this._primaryIntentionalStop = true;
        this._downReason = "stopped";
        this.CancelAllRealmWaits();
        try
        {
            this._shutdownCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (Interlocked.Exchange(ref this._stopped, 1) == 1)
        {
            return;
        }

        try
        {
            this.StopPrimaryLockedAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning(ex, "The game server didn't stop cleanly.");
        }

        foreach (var secondary in this._secondary)
        {
            try
            {
                this.StopSecondaryLockedAsync(secondary, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                logger.LogWarning(ex, "{Name} didn't stop cleanly.", secondary.Name);
            }
        }

        if (this._databaseStarted)
        {
            var alivePrimary = this._server is { HasExited: false };
            var aliveSecondary = this._secondary.FirstOrDefault(s => s.Process is { HasExited: false });
            if (alivePrimary || aliveSecondary is not null)
            {
                logger.LogWarning("Keeping PostgreSQL running because a game server process is still alive ({Process}).", alivePrimary ? "Season 6.3" : aliveSecondary!.Name);
            }
            else
            {
                logger.LogInformation("Stopping the database...");
                this.StopDatabase("fast");
            }
        }

        this._closeWindow?.Dispose();
    }

    internal static int DatabaseStopTimeoutSeconds { get; set; } = 45;

    private bool StopDatabase(string mode)
    {
        try
        {
            var timeoutSeconds = Math.Max(5, DatabaseStopTimeoutSeconds);
            using var process = Process.Start(new ProcessStartInfo(this.PostgresTool("pg_ctl"), ["stop", "-D", this.DatabaseDirectory, "-m", mode, "-w", "-t", timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (process is null)
            {
                logger.LogError("Could not start pg_ctl stop.");
                return false;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((timeoutSeconds + 10) * 1000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                logger.LogError("PostgreSQL stop (pg_ctl stop) timed out after {Timeout}s.", timeoutSeconds + 10);
                return false;
            }

            if (process.ExitCode != 0)
            {
                var err = errorTask.Wait(1000) ? errorTask.Result.Trim() : string.Empty;
                var outText = outputTask.Wait(1000) ? outputTask.Result.Trim() : string.Empty;
                logger.LogError("PostgreSQL stop (pg_ctl stop) exited with code {ExitCode}: {Detail}", process.ExitCode, string.IsNullOrEmpty(err) ? outText : err);
                return false;
            }

            this._databaseStarted = false;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning(ex, "The database didn't stop cleanly.");
            return false;
        }
    }

    // A game server of this folder that's still running from an earlier start (its window was closed
    // hard, or the computer slept): stopped, so this start can go on.
    private async Task StopLeftoverServerAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(this.ServerPidFile))
            {
                return;
            }

            var parts = (await File.ReadAllTextAsync(this.ServerPidFile, cancellationToken).ConfigureAwait(false)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            File.Delete(this.ServerPidFile);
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

            logger.LogWarning("The game server of an earlier start is still running (process {Id}); stopping it.", id);
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < 15 && await IsPortOpenAsync(options.ConnectServerPort, cancellationToken).ConfigureAwait(false); i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            // Not running any more, or not ours: the port check below says what's left.
            logger.LogInformation("No game server left from an earlier start ({Reason}).", ex.Message);
        }
    }

    private async Task LaunchAsync(CancellationToken cancellationToken, bool openControlOnFailure = false)
    {
        LaunchProgressReporter? progress = null;
        try
        {
            this.IsLaunching = true;
            this.LastError = null;
            Interlocked.Exchange(ref this._launchStartedTicks, DateTime.UtcNow.Ticks);
            this._stage = (int)StartupStage.Starting;
            logger.LogInformation("HNMO is starting. Please wait; the first start can take several minutes.");
            Directory.CreateDirectory(this.LogDirectory);
            var firstStart = !File.Exists(Path.Combine(this.DatabaseDirectory, "PG_VERSION"));
            progress = new LaunchProgressReporter(Console.Out, InteractiveConsole, record: line => logger.LogInformation(LauncherConsoleLoggerProvider.ProgressEvent, "{Progress}", line));
            ActiveProgress = progress;
            progress.Begin(firstStart);
            this._progress = progress;
            var s6Enabled = this.IsSeasonSixEnabled();
            var s9Enabled = this.IsSeasonNineEnabled();
            var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
            progress.SetPhase(LaunchPhase.Preparing, "Preparing");
            if (s6Enabled)
            {
                await this.StopLeftoverServerAsync(cancellationToken).ConfigureAwait(false);
                if (await IsPortOpenAsync(connectPort, cancellationToken).ConfigureAwait(false))
                {
                    var owner = PortOwner.Describe(connectPort);
                    throw new InvalidOperationException(
                        $"Another program uses port {connectPort}"
                        + (owner is null ? " (another HNMO folder, or a game server started by hand)" : $": {owner}")
                        + ". Close it (Task Manager: \".NET Host\" / \"dotnet\" / \"HNMO\"), or restart the computer, then press Start on the control page. / "
                        + $"Một chương trình khác đang dùng cổng {connectPort}"
                        + (owner is null ? string.Empty : $": {owner}")
                        + ". Hãy tắt nó (Task Manager) hoặc khởi động lại máy, rồi bấm Start trên trang điều khiển.");
                }
            }

            await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._stopped) != 0)
            {
                this.StopNow();
                return;
            }

            var runnableSecondaries = new List<SecondaryProgram>();
            foreach (var sec in this._secondary.Where(s => s.Enabled()))
            {
                if (await this.CanSecondaryStartInSyncLockedAsync(sec, cancellationToken).ConfigureAwait(false))
                {
                    runnableSecondaries.Add(sec);
                }
            }

            var bootPoolCount = this.ResolveRunningProgramCountForPoolsLocked(s6Enabled && this.HasServerBinary(), runnableSecondaries);

            if (s6Enabled)
            {
                progress.SetPhase(LaunchPhase.StartingServer, "Setting up the game server");
                this._primaryIntentionalStop = false;
                this.StartServerProcessLocked(bootPoolCount);
                logger.LogInformation("The game server is starting. The first start sets up the save game and takes a few minutes; this window stays open.");
                await WithProgressAsync(logger, "Still starting the game server (the first start takes a few minutes)", () => WaitForPortAsync(connectPort, ServerStartTimeout, cancellationToken)).ConfigureAwait(false);
                if (Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var adminUri) && adminUri.Port > 0)
                {
                    await WaitForPortAsync(adminUri.Port, ServerStartTimeout, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "off");
                logger.LogInformation("Season 6.3 is disabled; starting enabled realms...");
            }

            progress.SetPhase(LaunchPhase.WaitingPorts, "Opening the connect server and the other ports");
            var enabledSecondaries = this._secondary.Where(s => s.Enabled()).ToList();
            if (enabledSecondaries.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._stopped) != 0)
                {
                    this.StopNow();
                    return;
                }

                foreach (var sec in enabledSecondaries)
                {
                    await this.TryStartSecondaryInSyncLockedAsync(sec, cancellationToken, bootPoolCount).ConfigureAwait(false);
                }
                if (!s6Enabled)
                {
                    var fallbackPrimary = s9Enabled
                        ? HnmoSeasonInstance.SeasonNine
                        : this.IsClassicEnabled()
                            ? HnmoSeasonInstance.Classic
                            : null;
                    if (fallbackPrimary is not null)
                    {
                        var desc = HnmoSeasonInstance.Describe(fallbackPrimary);
                        var fallbackConnectPort = connectPort + desc.PortOffset;
                        await WithProgressAsync(logger, $"Still starting {desc.DisplayName} (the first start takes a few minutes)", () => WaitForPortAsync(fallbackConnectPort, ServerStartTimeout, cancellationToken)).ConfigureAwait(false);
                        if (Uri.TryCreate(SecondaryAdminUrl(options, desc.AdminPortOffset), UriKind.Absolute, out var fallbackAdminUri) && fallbackAdminUri.Port > 0)
                        {
                            await WaitForPortAsync(fallbackAdminUri.Port, ServerStartTimeout, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }

            // "Ready" means a web player gets in: primary realm's server list and game servers' greetings through /relay
            // (RealmReadiness), with a deadline. When the web way still fails then, the start isn't "failed" (desktop
            // players can play, and a taken bridge port is bound again as soon as it is free), but it is said loudly
            // and /api/readiness, /api/control/status and the control page show which endpoint fails.
            var primarySeason = HnmoSeasonInstance.GetPrimarySeason(s6Enabled, s9Enabled, this.IsClassicEnabled());
            if (this.WebReadiness is { } readiness)
            {
                progress.SetPhase(LaunchPhase.WaitingPorts, "Checking that the web game can connect");
                var web = await readiness.WaitReadyAsync(primarySeason, WebReadyTimeout, cancellationToken).ConfigureAwait(false);
                this.WebIssue = web.WebReady ? null : web.Reason;
                if (!web.WebReady)
                {
                    logger.LogError("The game server runs, but web players can't connect yet ({State}): {Reason}. Desktop players can play. See /api/readiness.", web.State, web.Reason);
                }
            }

            var primaryAdminUrl = this.PrimaryAdminUrl;
            progress.Complete(this.WebIssue is null ? "HNMO is ready" : "HNMO is running; the web game can't connect yet");
            ActiveProgress = null;
            this._progress = null;
            this._stage = (int)StartupStage.Ready;
            logger.LogInformation("HNMO is ready. Play: {Play}  Control: http://localhost:{WebPort}/control  Admin panel: {Admin} (this computer only)", options.OpenBrowserUrl, options.WebPort, primaryAdminUrl);
            var controlUrl = $"http://localhost:{options.WebPort}/control";
            var firstRun = !File.Exists(Path.Combine(this.SaveFullPath, "setup-complete.json"));
            var target = firstRun ? controlUrl : options.OpenBrowserUrl;
            // The starting page is open already and goes on by itself (the first run to the control page): no second tab.
            // Only when the early attempt found no browser is another one tried here, with the final address.
            // A start the person asked for later (the control page's Start, a crash restart) opens nothing: they are in a browser already.
            var opened = !openControlOnFailure || await this.EarlyOpenSucceededAsync().ConfigureAwait(false) || OpenBrowser(firstRun ? this.WithHostSecret(target) : target, logger);
            // The last lines of the window: the exact addresses, whether or not a browser opened by itself.
            foreach (var line in ReadyLines(firstRun, controlUrl, options.OpenBrowserUrl, primaryAdminUrl, opened))
            {
                Console.WriteLine(line);
                logger.LogInformation(LauncherConsoleLoggerProvider.ProgressEvent, "{Line}", line);
            }
        }
        catch (OperationCanceledException) when (this._intentionalStop || this._primaryIntentionalStop || cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("HNMO launch cancelled because a stop was requested.");
            this._stage = (int)StartupStage.Idle;
            this.StopNow();
        }
        catch (Exception ex)
        {
            this.LastError = ex.Message;
            this._stage = (int)StartupStage.Failed;
            progress?.Abort();
            ActiveProgress = null;
            this._progress = null;
            logger.LogError(ex, "HNMO couldn't start. See the logs in {LogDirectory}.", this.LogDirectory);
            if (openControlOnFailure)
            {
                // This window stays and keeps the web port: the control page shows why and has the Start button,
                // so the host doesn't start the folder again (which only fails on the web port as well).
                // (The starting page, when it opened, shows the same error with a link to the control page.)
                if (!await this.EarlyOpenSucceededAsync().ConfigureAwait(false))
                {
                    OpenBrowser(this.WithHostSecret($"http://localhost:{options.WebPort}/control"));
                }
            }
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

    /// <summary>The last lines of the start window: where to go next (first run: the control page's setup).</summary>
    internal static IReadOnlyList<string> ReadyLines(bool firstRun, string controlUrl, string? playUrl, string adminUrl, bool browserOpened)
    {
        var lines = new List<string>();
        if (!browserOpened)
        {
            lines.Add("No browser opened by itself. Open the address below yourself (copy it into your browser).");
        }

        if (firstRun)
        {
            lines.Add($"Open {controlUrl} to finish the setup");
            lines.Add("(first run: the page asks for the owner account and the game name; the game opens after that)");
            lines.Add($"Play: {playUrl}   Admin panel: {adminUrl} (this computer only)");
        }
        else
        {
            lines.Add($"Play: {playUrl}");
            lines.Add($"Control: {controlUrl}   Admin panel: {adminUrl} (this computer only)");
        }

        return lines;
    }

    private async Task StartDatabaseAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(Path.Combine(this.DatabaseDirectory, "PG_VERSION")))
        {
            this._progress?.SetPhase(LaunchPhase.CreatingDatabase, "Creating the save game database");
            logger.LogInformation("Creating the save game database in {Directory}...", this.DatabaseDirectory);
            Directory.CreateDirectory(this.DatabaseDirectory);
            var passwordFile = Path.Combine(this.Full(options.SavePath), "db-password.tmp");
            await File.WriteAllTextAsync(passwordFile, options.DatabasePassword, cancellationToken).ConfigureAwait(false);
            try
            {
                await WithProgressAsync(logger, "Still creating the save game database (the first time can take a few minutes on Windows)", () => RunAsync(this.PostgresTool("initdb"), ["-D", this.DatabaseDirectory, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C"], cancellationToken)).ConfigureAwait(false);
                logger.LogInformation("The save game database is created.");
            }
            finally
            {
                File.Delete(passwordFile);
            }
        }

        if (File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid")) && await this.DatabaseRunningAsync(cancellationToken).ConfigureAwait(false))
        {
            // Still running from an earlier start whose window was closed hard: use it.
            logger.LogInformation("The database is still running from an earlier start; using it.");
            this._databaseStarted = true;
            this._databaseMaxConnections = await this.ReadMaxConnectionsAsync(cancellationToken).ConfigureAwait(false);
            await this.EnsureDatabaseExistsAsync(MainDatabaseName, cancellationToken).ConfigureAwait(false);
            return;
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
        Task StartAsync(int? maxConnections)
        {
            var settings = DatabaseStartSettings(options.DatabasePort, this.DatabaseDirectory, maxConnections);
            return WithProgressAsync(logger, "Still starting the database", () => RunAsync(this.PostgresTool("pg_ctl"), ["start", "-D", this.DatabaseDirectory, "-l", logFile, "-o", settings, "-w", "-t", ((int)DatabaseStartTimeout.TotalSeconds).ToString()], cancellationToken));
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
        await this.EnsureDatabaseExistsAsync(MainDatabaseName, cancellationToken).ConfigureAwait(false);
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
            var shown = await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, "postgres", ["-t", "-A", "-c", "SHOW max_connections;"], cancellationToken).ConfigureAwait(false);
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
    internal static string DatabaseStartSettings(int port, string databaseDirectory, int? maxConnections)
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

        if (!OperatingSystem.IsWindows())
        {
            // Linux and macOS: keep the database's socket file in the save folder, not in a system folder.
            settings += $" -c unix_socket_directories='{databaseDirectory}'";
        }

        return settings;
    }

    /// <summary>The database a season's program uses in the launcher's save game database: hnmo, hnmo_s9 or hnmo_arena.</summary>
    /// <param name="season">The season key (HnmoSeasonInstance).</param>
    /// <returns>The database name.</returns>
    internal static string SeasonDatabaseName(string season) => HnmoSeasonInstance.DatabaseNameFor(season, MainDatabaseName);

    // The launcher creates the empty database through the maintenance database, so the game server's first probes
    // find it (no 'FATAL: database "hnmo" does not exist' lines in PostgreSQL's log). The server keeps the empty
    // database and builds its tables in it; it drops a database only when it has tables or on -reinit.
    private async Task EnsureDatabaseExistsAsync(string database, CancellationToken cancellationToken)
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
                var found = await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, "postgres", ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT 1 FROM pg_database WHERE datname = '{database}';"], cancellationToken).ConfigureAwait(false);
                if (found.Trim() != "1")
                {
                    await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE {database};"], cancellationToken).ConfigureAwait(false);
                    logger.LogInformation("The {Database} database is created (empty; the game server builds its tables).", database);
                }

                return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                if (attempt == Tries)
                {
                    // Not needed for the game: the server creates it itself (and the database log shows a few harmless notes).
                    logger.LogWarning("Couldn't make sure the {Database} database exists before the game server starts ({Reason}); the database log may show a few harmless notes.", database, ex.Message);
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Runs a long step and says every 15 seconds that it is still going, so the window never looks stuck.
    private static async Task WithProgressAsync(ILogger log, string message, Func<Task> work)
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
            await work().ConfigureAwait(false);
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
            await RunAsync(this.PostgresTool("pg_ctl"), ["status", "-D", this.DatabaseDirectory], cancellationToken).ConfigureAwait(false);
            return true; // exit code 0: running
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private int ResolveRunningProgramCountForPoolsLocked(bool includePrimaryStart, IReadOnlyCollection<SecondaryProgram>? plannedSecondaries = null)
    {
        var count = (includePrimaryStart || this._server is { HasExited: false }) ? 1 : 0;
        foreach (var sec in this._secondary)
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

        if (secondary.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            return false;
        }

        if (!this.HasServerBinary())
        {
            return false;
        }

        var port = secondary.ConnectPort();
        var adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
        return !await IsAnyPortOpenAsync(port, adminPort, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(bool RestartPrimary, List<SecondaryProgram> RestartedSecondaries)> RestartMismatchedPoolProfileRealmsLockedAsync(
        int targetProgramCount,
        CancellationToken cancellationToken,
        string? excludeSeason = null)
    {
        var targetCompact = DatabaseConnectionLimits.IsCompactForProgramCount(targetProgramCount);
        var restartPrimary = false;
        var restartedSecondaries = new List<SecondaryProgram>();

        if (!string.Equals(excludeSeason, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)
            && this._server is { HasExited: false }
            && this._primaryLaunchedProgramCount > 0
            && DatabaseConnectionLimits.IsCompactForProgramCount(this._primaryLaunchedProgramCount) != targetCompact)
        {
            logger.LogWarning(
                "Recomputing PostgreSQL pools for {TargetCount} running realms (compact={Compact}); restarting Season 6.3 (was started for {PreviousCount}).",
                targetProgramCount,
                targetCompact,
                this._primaryLaunchedProgramCount);
            this._serverRestarting = true;
            this._primaryIntentionalStop = true;
            var stopRes = await this.StopPrimaryLockedAsync(cancellationToken).ConfigureAwait(false);
            if (stopRes != StopProcessOutcome.StillRunning)
            {
                var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                var adminPort = Uri.TryCreate(SecondaryAdminUrl(options, 0), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                _ = await this.WaitForPortsClosedAfterStopAsync(connectPort, adminPort, cancellationToken).ConfigureAwait(false);
                restartPrimary = true;
            }
        }

        foreach (var sec in this._secondary)
        {
            if (string.Equals(excludeSeason, sec.Season, StringComparison.OrdinalIgnoreCase)
                || !sec.Enabled()
                || sec.Process is not { HasExited: false }
                || sec.LaunchedProgramCount <= 0
                || DatabaseConnectionLimits.IsCompactForProgramCount(sec.LaunchedProgramCount) == targetCompact)
            {
                continue;
            }

            logger.LogWarning(
                "Recomputing PostgreSQL pools for {TargetCount} running realms (compact={Compact}); restarting {Name} (was started for {PreviousCount}).",
                targetProgramCount,
                targetCompact,
                sec.Name,
                sec.LaunchedProgramCount);
            sec.Restarting = true;
            var stopRes = await this.StopSecondaryLockedAsync(sec, cancellationToken).ConfigureAwait(false);
            if (stopRes != StopProcessOutcome.StillRunning)
            {
                var port = sec.ConnectPort();
                var adminPort = Uri.TryCreate(sec.AdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
                _ = await this.WaitForPortsClosedAfterStopAsync(port, adminPort, cancellationToken).ConfigureAwait(false);
                restartedSecondaries.Add(sec);
            }
        }

        return (restartPrimary, restartedSecondaries);
    }

    private (Process Process, long Generation, CancellationToken OperationToken) StartServerProcessLocked(int? programCount = null)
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

        start.Environment["ASPNETCORE_URLS"] = SecondaryAdminUrl(options, 0);
        start.Environment[HostSettingsStore.LauncherWebPortVariableName] = options.WebPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (this._databaseMaxConnections is { } maxConnections)
        {
            // The pools of the server program fit the connections PostgreSQL runs with (DatabaseConnectionLimits).
            start.Environment[DatabaseConnectionLimits.MaxConnectionsVariableName] = maxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var effectiveProgramCount = Math.Max(1, programCount ?? this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: true));
        this._primaryLaunchedProgramCount = effectiveProgramCount;
        start.Environment[DatabaseConnectionLimits.ProgramCountVariableName] = effectiveProgramCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        logger.LogInformation(
            "Starting Season 6.3 with {Var}={ProgramCount} (poolProfile={Profile}).",
            DatabaseConnectionLimits.ProgramCountVariableName,
            effectiveProgramCount,
            DatabaseConnectionLimits.IsCompactForProgramCount(effectiveProgramCount) ? "compact" : "standard");
        start.Environment["DB_ADMIN_PW"] = options.DatabasePassword;
        start.Environment["HNMO_S9_DATA_AVAILABLE"] = options.SeasonNineDataAvailable ? "1" : "0";
        var shutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        this._primaryShutdownToken = shutdownToken;
        start.Environment["HNMO_SHUTDOWN_TOKEN"] = shutdownToken;
        ServerStartArguments.ApplyEnvironment(start.Environment, gameAddress, refreshSeconds);
        if (ServerStartArguments.IsGatewayMode(gameAddress))
        {
            logger.LogInformation("Gateway mode: the game servers advertise {Address} to players from the internet.", gameAddress!.Trim());
        }
        if (options.HostSetupToken.Length > 0)
        {
            start.Environment[HostSetupSecret.EnvironmentVariableName] = options.HostSetupToken;
        }

        if (!string.IsNullOrWhiteSpace(options.SettingsFilePath))
        {
            start.Environment[HostSettingsStore.EnvironmentVariableName] = options.SettingsFilePath;
        }

        this._primaryOperationCts.Cancel();
        this._primaryOperationCts.Dispose();
        this._primaryOperationCts = new CancellationTokenSource();
        var opToken = this._primaryOperationCts.Token;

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
        var generation = Interlocked.Increment(ref this._primaryGeneration);
        var startedProc = Process.Start(start) ?? throw new InvalidOperationException("The game server didn't start.");
        this._server = startedProc;
        File.WriteAllText(this.ServerPidFile, $"{startedProc.Id} {startedProc.StartTime.ToUniversalTime().Ticks}");
        var launchProgress = this._progress;
        startedProc.OutputDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); launchProgress?.ObserveServerLine(e.Data); } };
        startedProc.ErrorDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); launchProgress?.ObserveServerLine(e.Data); } };
        startedProc.BeginOutputReadLine();
        startedProc.BeginErrorReadLine();
        startedProc.EnableRaisingEvents = true;
        startedProc.Exited += (_, _) =>
        {
            if (!ReferenceEquals(this._server, startedProc) || Interlocked.Read(ref this._primaryGeneration) != generation)
            {
                return;
            }

            var exitCode = startedProc.ExitCode;
            // Nothing listens any more: stop offering the Realm now, not at the next probe round.
            this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "the game server stopped");
            if (exitCode == HostSettingsStore.RestartExitCode && Volatile.Read(ref this._stopped) == 0 && !this._primaryIntentionalStop)
            {
                logger.LogInformation("Restarting HNMO...");
                this.RestartSelf();
                return;
            }

            if (this._intentionalStop || this._primaryIntentionalStop || Volatile.Read(ref this._stopped) != 0)
            {
                return;
            }

            logger.LogWarning("The game server crashed/stopped unexpectedly (exit code {ExitCode}). See {Log}.", exitCode, Path.Combine(this.LogDirectory, "server.log"));
            _ = Task.Run(() => this.HandleUnexpectedServerExitAsync(exitCode));
        };
        return (startedProc, generation, opToken);
    }

    // A program next to Season 6.3's: Season 9 (HostSettings.SeasonNineEnabled; its own database hnmo_s9, ports 100
    // higher, admin panel on the next port) or the Arena (HostSettings.ArenaEnabled; hnmo_arena, ports 200 higher, admin
    // panel two ports up). Logins and coins come from Season 6.3's database. Started after Season 6.3's is up.
    private async Task<bool> TryStartSecondaryInSyncLockedAsync(SecondaryProgram secondary, CancellationToken cancellationToken, int? poolProgramCount = null)
    {
        if (!secondary.Enabled() || secondary.Process is { HasExited: false })
        {
            return false;
        }

        if (secondary.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            secondary.DownReason = "missing-data";
            logger.LogWarning("Season 9 data pack (Data_S9) is not installed in this folder; Season 9 cannot start.");
            return false;
        }

        if (!this.HasServerBinary())
        {
            secondary.DownReason = "missing-binary";
            return false;
        }

        var port = secondary.ConnectPort();
        var adminPort = Uri.TryCreate(secondary.AdminUrl(), UriKind.Absolute, out var aUri) ? aUri.Port : 0;
        try
        {
            if (await IsAnyPortOpenAsync(port, adminPort, cancellationToken).ConfigureAwait(false))
            {
                logger.LogWarning("{Name} isn't started: another program uses port {Port}/{AdminPort}.", secondary.Name, port, adminPort);
                return false;
            }

            await this.EnsureDatabaseRunningLockedAsync(cancellationToken).ConfigureAwait(false);
            await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(secondary.Season), cancellationToken).ConfigureAwait(false);
            secondary.IntentionalStop = false;
            secondary.ZeroExitCount = 0;
            secondary.DownReason = null;
            this.StartSecondaryProcessLocked(secondary, poolProgramCount);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            logger.LogError(ex, "{Name} couldn't start; other enabled realms continue running.", secondary.Name);
            return false;
        }
    }

    private (Process Process, long Generation, CancellationToken OperationToken) StartSecondaryProcessLocked(SecondaryProgram secondary, int? programCount = null)
    {
        var port = secondary.ConnectPort();
        var adminUrl = secondary.AdminUrl();
        var (gameAddress, refreshSeconds) = this.CurrentGameAddress();
        var (program, arguments) = this.ServerCommand(gameAddress);
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = this.Full(options.ServerPath),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.Environment["ASPNETCORE_URLS"] = adminUrl;
        start.Environment[HostSettingsStore.LauncherWebPortVariableName] = options.WebPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (this._databaseMaxConnections is { } maxConnections)
        {
            // The pools of the server program fit the connections PostgreSQL runs with (DatabaseConnectionLimits).
            start.Environment[DatabaseConnectionLimits.MaxConnectionsVariableName] = maxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var effectiveProgramCount = Math.Max(1, programCount ?? this.ResolveRunningProgramCountForPoolsLocked(includePrimaryStart: false, [secondary]));
        secondary.LaunchedProgramCount = effectiveProgramCount;
        start.Environment[DatabaseConnectionLimits.ProgramCountVariableName] = effectiveProgramCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        logger.LogInformation(
            "Starting {Name} ({Season}) with {Var}={ProgramCount} (poolProfile={Profile}).",
            secondary.Name,
            secondary.Season,
            DatabaseConnectionLimits.ProgramCountVariableName,
            effectiveProgramCount,
            DatabaseConnectionLimits.IsCompactForProgramCount(effectiveProgramCount) ? "compact" : "standard");
        start.Environment["DB_ADMIN_PW"] = options.DatabasePassword;
        start.Environment[HnmoSeasonInstance.EnvironmentVariableName] = secondary.Season;
        ServerStartArguments.ApplyEnvironment(start.Environment, gameAddress, refreshSeconds);
        if (options.HostSetupToken.Length > 0)
        {
            start.Environment[HostSetupSecret.EnvironmentVariableName] = options.HostSetupToken;
        }

        if (!string.IsNullOrWhiteSpace(options.SettingsFilePath))
        {
            start.Environment[HostSettingsStore.EnvironmentVariableName] = options.SettingsFilePath;
        }

        secondary.StopCts.Cancel();
        secondary.StopCts.Dispose();
        secondary.StopCts = new CancellationTokenSource();
        var opToken = secondary.StopCts.Token;
        secondary.ShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        start.Environment["HNMO_SHUTDOWN_TOKEN"] = secondary.ShutdownToken;
        secondary.IntentionalStop = false;
        secondary.DownReason = null;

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
        var generation = Interlocked.Increment(ref secondary.Generation);
        var process = Process.Start(start) ?? throw new InvalidOperationException($"The {secondary.Name} game server didn't start.");
        secondary.Process = process;
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { logWriter.WriteLine(e.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) =>
        {
            if (!ReferenceEquals(secondary.Process, process) || Interlocked.Read(ref secondary.Generation) != generation)
            {
                return;
            }

            var exitCode = process.ExitCode;

            // Nothing listens any more: stop offering the Realm now, not at the next probe round.
            this.WebReadiness?.Reset(secondary.Season, "the game server stopped");
            if (this._intentionalStop || Volatile.Read(ref this._stopped) != 0 || secondary.IntentionalStop)
            {
                secondary.DownReason = "stopped";
                return;
            }

            if (exitCode == HostSettingsStore.RestartExitCode)
            {
                logger.LogInformation("Restarting {Name}...", secondary.Name);
                _ = Task.Run(() => this.RestartSecondaryAsync(secondary));
                return;
            }

            logger.LogWarning("The {Name} game server stopped (exit code {ExitCode}). See {Log}.", secondary.Name, exitCode, Path.Combine(this.LogDirectory, secondary.LogFile));
            _ = Task.Run(() => this.HandleUnexpectedSecondaryExitAsync(secondary, exitCode));
        };
        logger.LogInformation("{Name} is starting (connect server {Port}, admin panel {Admin}). Its first start sets up its save and takes a few minutes.", secondary.Name, port, adminUrl);
        return (process, generation, opToken);
    }

    private enum StopProcessOutcome
    {
        NotRunning = 0,
        GracefulClean = 1,
        TimedOutOrSaveFailed = 2,
        StillRunning = 3,
    }

    private static readonly HttpClient ShutdownClient = new() { Timeout = TimeSpan.FromSeconds(5) };

    private Task<StopProcessOutcome> StopPrimaryLockedAsync(CancellationToken cancellationToken, bool allowAbortUnbooted = false)
    {
        var adminUrl = SecondaryAdminUrl(options, 0);
        var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
        return this.StopProcessGracefullyAsync(
            this._server,
            "Season 6.3",
            adminUrl,
            this._primaryShutdownToken,
            () =>
            {
                try { File.Delete(this.ServerPidFile); } catch { }
                this._server = null;
                this._primaryShutdownToken = null;
                this._serverLogWriter?.Dispose();
                this._serverLogWriter = null;
            },
            cancellationToken,
            allowAbortUnbooted,
            connectPort);
    }

    private Task<StopProcessOutcome> StopSecondaryLockedAsync(SecondaryProgram secondary, CancellationToken cancellationToken, bool allowAbortUnbooted = false)
    {
        secondary.IntentionalStop = true;
        secondary.DownReason = "stopped";
        this.WebReadiness?.Reset(secondary.Season, "stopping");
        try
        {
            secondary.StopCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        return this.StopProcessGracefullyAsync(
            secondary.Process,
            secondary.Name,
            secondary.AdminUrl(),
            secondary.ShutdownToken,
            () =>
            {
                secondary.Process = null;
                secondary.ShutdownToken = null;
                secondary.Log?.Dispose();
                secondary.Log = null;
            },
            cancellationToken,
            allowAbortUnbooted,
            secondary.ConnectPort());
    }

    private async Task<StopProcessOutcome> StopProcessGracefullyAsync(
        Process? process,
        string realmName,
        string? adminUrl,
        string? shutdownToken,
        Action clearHandle,
        CancellationToken cancellationToken,
        bool allowAbortUnbooted = false,
        int connectPort = 0)
    {
        if (process is null)
        {
            clearHandle();
            return StopProcessOutcome.NotRunning;
        }

        if (IsProcessExitedSafely(process))
        {
            clearHandle();
            return StopProcessOutcome.NotRunning;
        }

        var adminPort = Uri.TryCreate(adminUrl, UriKind.Absolute, out var parsedAdminUrl) ? parsedAdminUrl.Port : 0;
        if (allowAbortUnbooted
            && !(adminPort > 0 && await IsPortOpenQuickAsync(adminPort, TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false))
            && !(connectPort > 0 && await IsPortOpenQuickAsync(connectPort, TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false)))
        {
            logger.LogInformation("Stopping unbooted {Name} process cleanly during startup abort...", realmName);
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using var killCts = new CancellationTokenSource(ProcessKillWaitTimeout);
                    try
                    {
                        await process.WaitForExitAsync(killCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                logger.LogWarning(ex, "Aborted {Name} process cleanup raised an exception.", realmName);
            }

            if (!IsProcessExitedSafely(process))
            {
                logger.LogError("{Name} process did not exit during startup abort; keeping handle.", realmName);
                return StopProcessOutcome.StillRunning;
            }

            clearHandle();
            return StopProcessOutcome.GracefulClean;
        }

        logger.LogInformation("Stopping the {Name} game server gracefully (saving players first)...", realmName);
        var gracefulClean = false;
        if (!string.IsNullOrEmpty(adminUrl) && !string.IsNullOrEmpty(shutdownToken))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{adminUrl.TrimEnd('/')}/api/internal/shutdown");
                req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", shutdownToken);
                using var resp = await ShutdownClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(GracefulShutdownTimeout);
                    try
                    {
                        await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                        gracefulClean = process.HasExited && process.ExitCode == 0;
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        logger.LogError("{Name} graceful shutdown timed out after {Timeout}s.", realmName, GracefulShutdownTimeout.TotalSeconds);
                    }
                }
                else
                {
                    logger.LogError("{Name} internal shutdown returned {StatusCode}.", realmName, (int)resp.StatusCode);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                logger.LogWarning(ex, "{Name} graceful shutdown request failed.", realmName);
            }
        }

        if (gracefulClean)
        {
            clearHandle();
            return StopProcessOutcome.GracefulClean;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                using var killCts = new CancellationTokenSource(ProcessKillWaitTimeout);
                try
                {
                    await process.WaitForExitAsync(killCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning(ex, "Fallback kill on {Name} raised an exception.", realmName);
        }

        var exitedNow = false;
        try
        {
            exitedNow = process.HasExited;
        }
        catch (InvalidOperationException)
        {
            exitedNow = true;
        }

        if (!exitedNow)
        {
            logger.LogError("{Name} process did not exit even after fallback kill; keeping handle.", realmName);
            return StopProcessOutcome.StillRunning;
        }

        clearHandle();
        return StopProcessOutcome.TimedOutOrSaveFailed;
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
                conflictOutcome = new RealmOperationOutcome(
                    RealmOperationState.Failed,
                    target,
                    rejectedId,
                    409,
                    "operationInProgress",
                    $"A start or restart operation for {target} is already in progress.",
                    $"Một thao tác bật hoặc khởi động lại cho {target} đang diễn ra.");
                this._operations[rejectedId] = conflictOutcome;
                operationId = rejectedId;
                return false;
            }

            operationId = this.NextOperationId();
            this._inFlightRealms.Add(realmKey);
            this._operations[operationId] = new RealmOperationOutcome(RealmOperationState.Accepted, realmKey, operationId, 202);
            conflictOutcome = null;
            return true;
        }
    }

    private void ReleaseOperationSlot(string realmKey, string expectedOperationId)
    {
        lock (this._operationSync)
        {
            this._inFlightRealms.Remove(realmKey);
        }
    }

    private RealmOperationOutcome CompleteDone(string operationId, string season)
    {
        var outcome = new RealmOperationOutcome(RealmOperationState.Done, season, operationId, 200);
        this._operations[operationId] = outcome;
        return outcome;
    }

    private RealmOperationOutcome CompleteFailure(string operationId, string season, int statusCode, string key, string en, string vi)
    {
        var outcome = new RealmOperationOutcome(RealmOperationState.Failed, season, operationId, statusCode, key, en, vi);
        this._operations[operationId] = outcome;
        return outcome;
    }

    private RealmOperationOutcome RecordImmediateFailure(string season, int statusCode, string key, string en, string vi)
    {
        var id = this.NextOperationId();
        return this.CompleteFailure(id, season, statusCode, key, en, vi);
    }

    private bool HasInFlightStart(string realmKey)
    {
        lock (this._operationSync)
        {
            return this._inFlightRealms.Contains(realmKey) || this._inFlightRealms.Contains("host");
        }
    }

    private static bool IsProcessExitedSafely(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private void CancelRealmWait(string season)
    {
        if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            try { this._primaryOperationCts.Cancel(); } catch (ObjectDisposedException) { }
            return;
        }

        var sec = this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        if (sec is not null)
        {
            try { sec.StopCts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private void CancelAllRealmWaits()
    {
        this.CancelRealmWait(HnmoSeasonInstance.SeasonSix);
        foreach (var sec in this._secondary)
        {
            try { sec.StopCts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private long ReadGeneration(string season)
    {
        if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return Interlocked.Read(ref this._primaryGeneration);
        }

        var sec = this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        return sec is null ? 0 : Interlocked.Read(ref sec.Generation);
    }

    private void ClearHandleIfGeneration(string season, Process proc, long generation)
    {
        if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            if (ReferenceEquals(this._server, proc) && Interlocked.Read(ref this._primaryGeneration) == generation)
            {
                this._server = null;
            }

            return;
        }

        var sec = this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        if (sec is not null && ReferenceEquals(sec.Process, proc) && Interlocked.Read(ref sec.Generation) == generation)
        {
            sec.Process = null;
        }
    }

    private bool HasServerBinary()
    {
        var serverDirectory = this.Full(options.ServerPath);
        var exe = Path.Combine(serverDirectory, OperatingSystem.IsWindows() ? options.ServerProgram + ".exe" : options.ServerProgram);
        var dll = Path.Combine(serverDirectory, options.ServerProgram + ".dll");
        return File.Exists(exe) || File.Exists(dll);
    }

    private static async Task<bool> IsAnyPortOpenAsync(int port1, int port2, CancellationToken cancellationToken)
    {
        if (port1 > 0 && await IsPortOpenQuickAsync(port1, TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        return port2 > 0 && await IsPortOpenQuickAsync(port2, TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false);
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

    private async Task<RealmOperationOutcome> WaitForRealmBootAsync(
        string operationId,
        string slotKey,
        Process proc,
        Func<long> readGeneration,
        long launchedGen,
        Action clearHandleIfSameGen,
        int connectPort,
        int adminPort,
        CancellationToken opToken,
        CancellationToken callerToken,
        Action onBackgroundMonitorStarted,
        List<(string Season, Process Proc, long Gen, int ConnectPort, int AdminPort, CancellationToken OpToken)>? extraTargets = null)
    {
        var deadline = DateTime.UtcNow + ControlSyncWaitTimeout;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(opToken, callerToken, this._shutdownCts.Token);

        while (true)
        {
            callerToken.ThrowIfCancellationRequested();

            if (opToken.IsCancellationRequested || this._shutdownCts.IsCancellationRequested || readGeneration() != launchedGen)
            {
                return this.CompleteFailure(operationId, slotKey, 409, "cancelled", $"{slotKey} start was stopped before becoming ready.", $"{slotKey} đã bị dừng trước khi sẵn sàng.");
            }

            if (extraTargets is { Count: > 0 })
            {
                foreach (var target in extraTargets)
                {
                    if (target.Proc.HasExited)
                    {
                        this.ClearHandleIfGeneration(target.Season, target.Proc, target.Gen);
                        return this.CompleteFailure(operationId, slotKey, 500, "processExitedEarly", $"{target.Season} exited before opening its ports (code {target.Proc.ExitCode}).", $"{target.Season} đã thoát trước khi mở cổng (mã {target.Proc.ExitCode}).");
                    }
                }

                var allPortsReady = true;
                foreach (var target in extraTargets)
                {
                    var cpOk = target.ConnectPort <= 0 || await IsPortOpenQuickAsync(target.ConnectPort, TimeSpan.FromMilliseconds(150), callerToken).ConfigureAwait(false);
                    var apOk = target.AdminPort <= 0 || await IsPortOpenQuickAsync(target.AdminPort, TimeSpan.FromMilliseconds(150), callerToken).ConfigureAwait(false);
                    if (!cpOk || !apOk)
                    {
                        allPortsReady = false;
                        break;
                    }
                }

                if (allPortsReady)
                {
                    return this.CompleteDone(operationId, slotKey);
                }
            }
            else
            {
                if (proc.HasExited)
                {
                    clearHandleIfSameGen();
                    return this.CompleteFailure(operationId, slotKey, 500, "processExitedEarly", $"{slotKey} exited before opening its ports (code {proc.ExitCode}).", $"{slotKey} đã thoát trước khi mở cổng (mã {proc.ExitCode}).");
                }

                var connectOpen = connectPort <= 0 || await IsPortOpenQuickAsync(connectPort, TimeSpan.FromMilliseconds(150), callerToken).ConfigureAwait(false);
                var adminOpen = adminPort <= 0 || await IsPortOpenQuickAsync(adminPort, TimeSpan.FromMilliseconds(150), callerToken).ConfigureAwait(false);
                if (connectOpen && adminOpen)
                {
                    return this.CompleteDone(operationId, slotKey);
                }
            }

            if (DateTime.UtcNow >= deadline)
            {
                onBackgroundMonitorStarted();
                _ = Task.Run(() => this.MonitorAcceptedOperationAsync(operationId, slotKey, proc, readGeneration, launchedGen, clearHandleIfSameGen, connectPort, adminPort, opToken, extraTargets));
                var accepted = new RealmOperationOutcome(RealmOperationState.Accepted, slotKey, operationId, 202);
                this._operations[operationId] = accepted;
                return accepted;
            }

            try
            {
                await Task.Delay(40, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task MonitorAcceptedOperationAsync(
        string operationId,
        string slotKey,
        Process proc,
        Func<long> readGeneration,
        long launchedGen,
        Action clearHandleIfSameGen,
        int connectPort,
        int adminPort,
        CancellationToken opToken,
        List<(string Season, Process Proc, long Gen, int ConnectPort, int AdminPort, CancellationToken OpToken)>? extraTargets)
    {
        try
        {
            var deadline = DateTime.UtcNow + ServerStartTimeout;
            while (DateTime.UtcNow < deadline)
            {
                if (opToken.IsCancellationRequested || this._shutdownCts.IsCancellationRequested || readGeneration() != launchedGen)
                {
                    this.CompleteFailure(operationId, slotKey, 409, "cancelled", $"{slotKey} start was stopped before becoming ready.", $"{slotKey} đã bị dừng trước khi sẵn sàng.");
                    return;
                }

                if (extraTargets is { Count: > 0 })
                {
                    foreach (var target in extraTargets)
                    {
                        if (target.Proc.HasExited)
                        {
                            this.ClearHandleIfGeneration(target.Season, target.Proc, target.Gen);
                            this.CompleteFailure(operationId, slotKey, 500, "processExitedEarly", $"{target.Season} exited before opening its ports (code {target.Proc.ExitCode}).", $"{target.Season} đã thoát trước khi mở cổng (mã {target.Proc.ExitCode}).");
                            return;
                        }
                    }

                    var allReady = true;
                    foreach (var target in extraTargets)
                    {
                        if ((target.ConnectPort > 0 && !await IsPortOpenQuickAsync(target.ConnectPort, TimeSpan.FromMilliseconds(150), CancellationToken.None).ConfigureAwait(false))
                            || (target.AdminPort > 0 && !await IsPortOpenQuickAsync(target.AdminPort, TimeSpan.FromMilliseconds(150), CancellationToken.None).ConfigureAwait(false)))
                        {
                            allReady = false;
                            break;
                        }
                    }

                    if (allReady)
                    {
                        this.CompleteDone(operationId, slotKey);
                        return;
                    }
                }
                else
                {
                    if (proc.HasExited)
                    {
                        clearHandleIfSameGen();
                        this.CompleteFailure(operationId, slotKey, 500, "processExitedEarly", $"{slotKey} exited before opening its ports (code {proc.ExitCode}).", $"{slotKey} đã thoát trước khi mở cổng (mã {proc.ExitCode}).");
                        return;
                    }

                    if ((connectPort <= 0 || await IsPortOpenQuickAsync(connectPort, TimeSpan.FromMilliseconds(150), CancellationToken.None).ConfigureAwait(false))
                        && (adminPort <= 0 || await IsPortOpenQuickAsync(adminPort, TimeSpan.FromMilliseconds(150), CancellationToken.None).ConfigureAwait(false)))
                    {
                        this.CompleteDone(operationId, slotKey);
                        return;
                    }
                }

                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
            }

            this.CompleteFailure(operationId, slotKey, 504, "startupTimedOut", $"{slotKey} timed out waiting for ports.", $"{slotKey} hết thời gian chờ mở cổng.");
        }
        finally
        {
            this.ReleaseOperationSlot(slotKey, operationId);
        }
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

    private (string Program, string[] Arguments) ServerCommand(string? gameAddress)
    {
        var serverDirectory = this.Full(options.ServerPath);
        var (program, arguments, _) = ResolveServerInvocation(serverDirectory, options.ServerProgram, gameAddress);
        return (program, arguments);
    }

    internal static (string Program, string[] Arguments, string? BundledRuntimeDir) ResolveServerInvocation(
        string serverDirectory,
        string serverProgram,
        string? gameAddress)
    {
        var dllPath = Path.Combine(serverDirectory, serverProgram + ".dll");
        var apphostPath = Path.Combine(serverDirectory, OperatingSystem.IsWindows() ? serverProgram + ".exe" : serverProgram);
        var bundledDotnet = FindBundledDotnet(serverDirectory);
        string[] arguments = ServerStartArguments.For(gameAddress);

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

    private async Task HandleUnexpectedServerExitAsync(int exitCode)
    {
        try
        {
            var saveDir = this.SaveFullPath;
            var settings = MaintenanceSettings.Load(saveDir);
            var existing = CrashWatchStore.ListIncidents(saveDir);
            var priorTimes = existing.Select(i => i.OccurredAtUtc).ToList();
            var now = DateTimeOffset.UtcNow;
            var tail = ControlOperations.ReadTailLines(Path.Combine(this.LogDirectory, "server.log"), 12);
            var why = SummarizeStopReason(tail, exitCode);
            logger.LogWarning("Season 6.3 stopped unexpectedly (exit code {ExitCode}; reason: {Why}).", exitCode, why);

            var decision = CrashWatchPolicy.Evaluate(settings, exitCode, intentionalStop: false, priorTimes, now);
            var shouldSelfHealZeroExit = false;
            var selfHealDelaySeconds = decision.DelaySeconds;
            if (!decision.IsCrash)
            {
                var attempt = Interlocked.Increment(ref this._serverZeroExitCount);
                var maxRestarts = Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60);
                shouldSelfHealZeroExit = !this._intentionalStop && !this._primaryIntentionalStop && Volatile.Read(ref this._stopped) == 0 && attempt <= maxRestarts;
                selfHealDelaySeconds = ComputeSelfHealBackoffSeconds(attempt);
                this._downReason = shouldSelfHealZeroExit ? "restarting" : "stopped";
                if (!shouldSelfHealZeroExit)
                {
                    return;
                }

                logger.LogWarning("Self-healing Season 6.3 in {DelaySeconds}s (attempt {Attempt}; last exit reason: {Why}).", selfHealDelaySeconds, attempt, why);
            }
            else
            {
                this._downReason = decision.ShouldRestart ? "crashed" : (decision.CrashesLastHour > Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60) ? "limit" : "crashed");
            }

            var incident = new CrashIncident
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                OccurredAtUtc = now,
                OccurredAtSydney = ControlOperations.FormatSydneyTime(now),
                ExitCode = exitCode,
                AutoRestarted = decision.ShouldRestart || shouldSelfHealZeroExit,
                DelaySeconds = selfHealDelaySeconds,
                SummaryEn = decision.IsCrash ? decision.SummaryEn : $"Season 6.3 stopped unexpectedly ({why}); restarting in {selfHealDelaySeconds}s.",
                SummaryVi = decision.IsCrash ? decision.SummaryVi : $"Season 6.3 tự dừng ({why}); đang khởi động lại sau {selfHealDelaySeconds} giây.",
                TailExcerpt = string.Join("\n", tail),
                Acknowledged = false,
            };
            CrashWatchStore.RecordIncident(saveDir, incident);
            this.LastError = incident.SummaryEn;

            if (!string.IsNullOrWhiteSpace(settings.CrashDiscordWebhookUrl)
                && Uri.TryCreate(settings.CrashDiscordWebhookUrl.Trim(), UriKind.Absolute, out var webhookUri)
                && string.Equals(webhookUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var text = $"[HNMO Crash Watch · {incident.OccurredAtSydney} Sydney] {incident.SummaryEn}\n{incident.SummaryVi}";
                    using var content = new StringContent(JsonSerializer.Serialize(new { content = text }), Encoding.UTF8, "application/json");
                    await CrashWebhookClient.PostAsync(webhookUri, content).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    logger.LogWarning("Crash watch Discord alert delivery failed ({Reason}).", ex.GetType().Name);
                }
            }

            if ((decision.ShouldRestart || shouldSelfHealZeroExit) && !this._intentionalStop && !this._primaryIntentionalStop && Volatile.Read(ref this._stopped) == 0)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(selfHealDelaySeconds), this._shutdownCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (!this._intentionalStop && !this._primaryIntentionalStop && Volatile.Read(ref this._stopped) == 0 && this._server is not { HasExited: false })
                    {
                        await this.LaunchAsync(this._shutdownCts.Token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    this._lifecycleLock.Release();
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception inside crash watch handler.");
        }
    }

    private async Task RestartSecondaryAsync(SecondaryProgram secondary)
    {
        try
        {
            await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (this._intentionalStop || Volatile.Read(ref this._stopped) != 0 || secondary.IntentionalStop || !secondary.Enabled())
                {
                    return;
                }

                await this.TryStartSecondaryInSyncLockedAsync(secondary, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                this._lifecycleLock.Release();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to restart {Name}.", secondary.Name);
        }
    }

    private async Task HandleUnexpectedSecondaryExitAsync(SecondaryProgram secondary, int exitCode)
    {
        try
        {
            var saveDir = this.SaveFullPath;
            var settings = MaintenanceSettings.Load(saveDir);
            var existing = CrashWatchStore.ListIncidents(saveDir);
            var priorTimes = existing.Select(i => i.OccurredAtUtc).ToList();
            var now = DateTimeOffset.UtcNow;
            var tail = ControlOperations.ReadTailLines(Path.Combine(this.LogDirectory, secondary.LogFile), 12);
            var why = SummarizeStopReason(tail, exitCode);
            logger.LogWarning("{Name} stopped unexpectedly (exit code {ExitCode}; reason: {Why}).", secondary.Name, exitCode, why);

            var decision = CrashWatchPolicy.Evaluate(settings, exitCode, intentionalStop: false, priorTimes, now);
            var shouldSelfHealZeroExit = false;
            var selfHealDelaySeconds = decision.DelaySeconds;
            if (!decision.IsCrash)
            {
                var attempt = Interlocked.Increment(ref secondary.ZeroExitCount);
                var maxRestarts = Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60);
                shouldSelfHealZeroExit = !this._intentionalStop && Volatile.Read(ref this._stopped) == 0 && !secondary.IntentionalStop && secondary.Enabled() && attempt <= maxRestarts;
                selfHealDelaySeconds = ComputeSelfHealBackoffSeconds(attempt);
                secondary.DownReason = shouldSelfHealZeroExit ? "restarting" : "stopped";
                if (!shouldSelfHealZeroExit)
                {
                    return;
                }

                logger.LogWarning("Self-healing {Name} in {DelaySeconds}s (attempt {Attempt}; last exit reason: {Why}).", secondary.Name, selfHealDelaySeconds, attempt, why);
            }
            else
            {
                secondary.DownReason = decision.ShouldRestart ? "crashed" : (decision.CrashesLastHour > Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60) ? "limit" : "crashed");
            }

            var incident = new CrashIncident
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                OccurredAtUtc = now,
                OccurredAtSydney = ControlOperations.FormatSydneyTime(now),
                ExitCode = exitCode,
                AutoRestarted = decision.ShouldRestart || shouldSelfHealZeroExit,
                DelaySeconds = selfHealDelaySeconds,
                SummaryEn = decision.IsCrash ? $"[{secondary.Name}] {decision.SummaryEn}" : $"[{secondary.Name}] stopped unexpectedly ({why}); restarting in {selfHealDelaySeconds}s.",
                SummaryVi = decision.IsCrash ? $"[{secondary.Name}] {decision.SummaryVi}" : $"[{secondary.Name}] tự dừng ({why}); đang khởi động lại sau {selfHealDelaySeconds} giây.",
                TailExcerpt = string.Join("\n", tail),
                Acknowledged = false,
            };
            CrashWatchStore.RecordIncident(saveDir, incident);

            if ((decision.ShouldRestart || shouldSelfHealZeroExit) && !this._intentionalStop && Volatile.Read(ref this._stopped) == 0 && !secondary.IntentionalStop)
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

                await this.RestartSecondaryAsync(secondary).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception inside crash watch handler for {Name}.", secondary.Name);
        }
    }

    private void RestartSelf()
    {
        this.StopNow();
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

    private static async Task<string> RunPsqlAsync(string psqlPath, int port, string password, string database, string[] args, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(psqlPath) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(database);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["PGPASSWORD"] = password;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("psql could not start.");
        var output = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = proc.StandardError.ReadToEndAsync(cancellationToken);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"psql failed: {await error.ConfigureAwait(false)}{await output.ConfigureAwait(false)}");
        }

        return await output.ConfigureAwait(false);
    }

    private static async Task RunAsync(string program, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(program)} failed: {await error.ConfigureAwait(false)}{await output.ConfigureAwait(false)}");
        }
    }

    internal static async Task<bool> IsPortOpenQuickAsync(int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port, probeCts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    internal static async Task<bool> IsPortOpenAsync(int port, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task WaitForPortAsync(int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException($"The game server didn't open port {port} in time.");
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

        foreach (var (name, start) in BrowserAttempts(url))
        {
            try
            {
                using var process = start();
                if (process is { } started && !name.StartsWith("shell", StringComparison.Ordinal) && started.WaitForExit(5000) && started.ExitCode != 0 && name != "explorer.exe")
                {
                    throw new InvalidOperationException($"{name} ended with exit code {started.ExitCode}");
                }

                Note(logger, $"Browser opened with {name}: {url}");
                return true;
            }
            catch (Exception ex)
            {
                Note(logger, $"The browser didn't open with {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Note(logger, $"No browser could be opened by HNMO. Open this address yourself: {url}");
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
internal sealed class SecondaryProgram(string season, string name, string logFile, Func<bool> enabled, Func<int> connectPort, Func<string> adminUrl)
{
    public string Season { get; } = season;

    public string Name { get; } = name;

    public string LogFile { get; } = logFile;

    public Func<bool> Enabled { get; } = enabled;

    public Func<int> ConnectPort { get; } = connectPort;

    public Func<string> AdminUrl { get; } = adminUrl;

    public Process? Process { get; set; }

    public RollingLogWriter? Log { get; set; }

    public long Generation;

    public volatile bool IntentionalStop;

    public volatile bool Restarting;

    public long StartedAtTicks;

    public int ZeroExitCount;

    public int LaunchedProgramCount;

    public volatile string? DownReason;

    public string? ShutdownToken { get; set; }

    public CancellationTokenSource StopCts { get; set; } = new();
}
