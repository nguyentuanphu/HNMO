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
using HNMO.Interfaces;
using HNMO.Web;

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
}

internal sealed class GameLauncher(LauncherOptions options, string contentRoot, IHostApplicationLifetime lifetime, ILogger<GameLauncher> logger) : IHostedService
{
    // Season 6.3's database in the launcher's save game database (Season 9 and the Arena add _s9 / _arena).
    private const string MainDatabaseName = "hnmo";
    internal const string LastShutdownFileName = "last-shutdown.json";

    private static readonly TimeSpan DatabaseStartTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ServerStartTimeout = TimeSpan.FromMinutes(10);
    private static readonly HttpClient CrashWebhookClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly HttpClient GracefulShutdownClient = new() { Timeout = TimeSpan.FromSeconds(4) };

    internal static TimeSpan GracefulStopTimeout { get; set; } = TimeSpan.FromSeconds(5);
    internal static TimeSpan SecondaryStartTimeout { get; set; } = TimeSpan.FromMinutes(10);
    internal static TimeSpan EndpointWaitWindow { get; set; } = TimeSpan.FromMilliseconds(150);
    internal Func<Process, bool>? KillProcessForTests { get; set; }

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _databaseStartLock = new(1, 1);
    private readonly object _cancelGate = new();
    private readonly ConcurrentDictionary<string, ControlOperationState> _operations = new(StringComparer.Ordinal);
    private int _restoreInProgressCount;
    private string? _activeRestoreRunId;
    private Process? _server;
    private long _serverGeneration;
    private string? _serverShutdownToken;
    private string? _lastPrimaryError;
    private static HostSettings? LoadLiveHostSettings(LauncherOptions options) =>
        string.IsNullOrWhiteSpace(options.SettingsFilePath) ? null : HostSettingsStore.TryLoad(options.SettingsFilePath);

    private string PrimaryAdminUrl()
    {
        var adminPort = LoadLiveHostSettings(options)?.AdminPort ?? (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : 8095);
        return new UriBuilder(options.AdminUrl) { Port = adminPort }.Uri.ToString().TrimEnd('/');
    }

    private static string SecondaryAdminUrl(LauncherOptions options, int offset)
    {
        var adminPort = LoadLiveHostSettings(options)?.AdminPort ?? (Uri.TryCreate(options.AdminUrl, UriKind.Absolute, out var u) ? u.Port : 8095);
        return new UriBuilder(options.AdminUrl) { Port = adminPort + offset }.Uri.ToString().TrimEnd('/');
    }

    // The programs next to Season 6.3's: Season 9 and the Arena.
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
            () => LoadLiveHostSettings(options)?.ArenaEnabled ?? options.ArenaEnabled,
            () => (LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort) + HnmoSeasonInstance.ArenaPortOffset,
            () => SecondaryAdminUrl(options, 2)),
    ];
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

    internal ShutdownOutcome? LastShutdown => this._lastShutdown ?? TryReadLastShutdown(this.SaveFullPath);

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
        var s6Running = this._server is { HasExited: false };
        var s6Readiness = this.WebReadiness?.Get(HnmoSeasonInstance.SeasonSix);
        var s6WebReady = s6Readiness?.WebReady ?? false;
        var s6State = this._serverRestarting
            ? "restarting"
            : s6Running && s6WebReady
                ? "ready"
                : s6Running || this.IsLaunching
                    ? "starting"
                    : this._lastPrimaryError is not null || this._stage == (int)StartupStage.Failed
                        ? "failed"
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
                enabled = true,
                running = s6Running,
                webReady = s6WebReady,
                state = s6State,
                elapsedSeconds = s6Elapsed,
                firstStartNote = false,
                downReason = s6Running ? null : this._downReason,
                lastError = s6Running ? null : (this._lastPrimaryError ?? this.LastError),
                webReason = s6Readiness?.Reason,
                connectServerPort = s6ConnectPort,
                adminUrl = this.PrimaryAdminUrl(),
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
                            : s.LastError is not null
                                ? "failed"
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
                firstStartNote = s.Season == HnmoSeasonInstance.SeasonNine && state is "starting" or "restarting",
                downReason = running ? null : s.DownReason,
                lastError = running ? null : s.LastError,
                webReason = readiness?.Reason,
                connectServerPort = s.ConnectPort(),
                adminUrl = s.AdminUrl(),
            });
        }

        return list;
    }

    internal bool HasRealm(string season) =>
        string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)
        || this._secondary.Any(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));

    internal ControlOperationResult? TryGetOperation(string operationId) =>
        this._operations.TryGetValue(operationId, out var op) ? op.ToResult() : null;

    internal IReadOnlyList<ControlOperationResult> RecentOperations() =>
        this._operations.Values
            .OrderByDescending(o => o.StartedUtc)
            .Take(10)
            .Select(o => o.ToResult())
            .ToList();

    internal async Task<ControlOperationResult> BeginControlOperationAsync(
        string action,
        string? season,
        Func<CancellationToken, Task<(bool Ok, string? Error)>> work,
        CancellationToken waitToken = default,
        CancellationToken operationToken = default)
    {
        var opId = $"{action}-{(string.IsNullOrEmpty(season) ? "all" : season)}-{Guid.NewGuid():N}"[..24];
        var state = new ControlOperationState(opId, action, season);
        this._operations[opId] = state;
        this.PruneOldOperations();

        var workTask = Task.Run(async () =>
        {
            try
            {
                var (ok, error) = await work(operationToken).ConfigureAwait(false);
                state.Complete(ok, ok ? null : (error ?? "Operation failed."));
            }
            catch (OperationCanceledException)
            {
                state.Complete(false, "Operation was cancelled.");
            }
            catch (Exception ex)
            {
                state.Complete(false, ex.Message);
            }
        }, CancellationToken.None);

        try
        {
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(waitToken);
            var completed = await Task.WhenAny(workTask, Task.Delay(EndpointWaitWindow, waitCts.Token)).ConfigureAwait(false);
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

    internal string? ActiveRestoreRunId => Volatile.Read(ref this._activeRestoreRunId);

    internal IReadOnlyList<RestoreSnapshotInfo> PruneAndListPendingSnapshots() =>
        ControlOperations.PruneAndListPendingRestoreSnapshots(
            this.SaveFullPath,
            this.ActiveRestoreRunId,
            pruneTempStreams: !this.IsRestoreInProgress && DatabaseRestoreLock.CurrentCount > 0);

    private string? CheckPendingRestoreError()
    {
        var root = Path.GetFullPath(Path.Combine(contentRoot, ".."));
        if (UpdateApplier.IsSaveRestorePending(root) is { } pendingRestore)
        {
            return $"Restore the backup {pendingRestore} (from before the update) on the control page first: this version's game server never runs on the newer version's database.";
        }

        return null;
    }

    private string? CheckStartBlockedError()
    {
        if (this.IsRestoreInProgress)
        {
            return "A backup restore is currently in progress; wait until restore completes before starting any realm. / Quá trình khôi phục sao lưu đang chạy; vui lòng đợi hoàn tất trước khi bật máy chủ.";
        }

        return this.CheckPendingRestoreError();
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

        foreach (var secondary in this._secondary)
        {
            BeginSecondaryStopWait(secondary);
        }
    }

    private void EndAllStopWait()
    {
        foreach (var secondary in this._secondary)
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
        foreach (var secondary in this._secondary)
        {
            CancelSecondaryStart(secondary);
        }
    }

    public async Task<bool> RestartRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        var (ok, _) = await this.RestartRealmDetailedAsync(season, cancellationToken).ConfigureAwait(false);
        return ok;
    }

    internal async Task<(bool Ok, string? Error)> RestartRealmDetailedAsync(string season, CancellationToken cancellationToken = default)
    {
        if (this.IsRestoreInProgress)
        {
            var err = this.CheckStartBlockedError()!;
            this.LastError = err;
            logger.LogWarning("{Message}", err);
            return (false, err);
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.CheckStartBlockedError() is { } pendingMsg)
            {
                this.LastError = pendingMsg;
                logger.LogWarning("{Message}", pendingMsg);
                return (false, pendingMsg);
            }

            if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
            {
                this._serverRestarting = true;
                try
                {
                    logger.LogInformation("Restarting Season 6.3 (keeping any other running realms and database up)...");
                    this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "restarting");
                    var stopOutcome = await this.StopPrimaryUnlockedAsync(forRestart: true, cancellationToken).ConfigureAwait(false);
                    if (!stopOutcome.ProcessExited || !stopOutcome.GracefulSaveCommitted)
                    {
                        var err = stopOutcome.FailureReason ?? "Season 6.3 did not exit cleanly; keeping handle and database untouched.";
                        this._lastPrimaryError = err;
                        this.LastError = err;
                        return (false, err);
                    }

                    await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                    var (started, startErr) = await this.StartPrimaryUnlockedAsync(cancellationToken).ConfigureAwait(false);
                    this._lastPrimaryError = started ? null : startErr;
                    if (!started)
                    {
                        this.LastError = startErr;
                    }

                    return (started, startErr);
                }
                finally
                {
                    this._serverRestarting = false;
                }
            }

            var secondary = this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
            if (secondary is null || !secondary.Enabled())
            {
                return (false, $"Realm '{season}' is disabled or not registered.");
            }

            secondary.Restarting = true;
            try
            {
                logger.LogInformation("Restarting {Name} (keeping Season 6.3, other realms, and database up)...", secondary.Name);
                var stopOutcome = await this.StopSecondaryUnlockedAsync(secondary, forRestart: true, cancellationToken).ConfigureAwait(false);
                if (!stopOutcome.ProcessExited || !stopOutcome.GracefulSaveCommitted)
                {
                    var err = stopOutcome.FailureReason ?? $"{secondary.Name} did not exit cleanly; keeping handle and database untouched.";
                    secondary.LastError = err;
                    return (false, err);
                }

                secondary.ZeroExitCount = 0;
                return await this.StartSecondaryUnlockedAsync(secondary, cancellationToken).ConfigureAwait(false);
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
            return (false, ex.Message);
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task<bool> StartRealmAsync(string season, CancellationToken cancellationToken = default)
    {
        var (ok, _) = await this.StartRealmDetailedAsync(season, cancellationToken).ConfigureAwait(false);
        return ok;
    }

    internal async Task<(bool Ok, string? Error)> StartRealmDetailedAsync(string season, CancellationToken cancellationToken = default)
    {
        if (this.IsRestoreInProgress)
        {
            var err = this.CheckStartBlockedError()!;
            this.LastError = err;
            logger.LogWarning("{Message}", err);
            return (false, err);
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.CheckStartBlockedError() is { } pendingMsg)
            {
                this.LastError = pendingMsg;
                logger.LogWarning("{Message}", pendingMsg);
                return (false, pendingMsg);
            }

            if (string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
            {
                if (this._server is { HasExited: false })
                {
                    return (true, null);
                }

                await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
                var (started, err) = await this.StartPrimaryUnlockedAsync(cancellationToken).ConfigureAwait(false);
                this._lastPrimaryError = started ? null : err;
                if (!started)
                {
                    this.LastError = err;
                }

                return (started, err);
            }

            var secondary = this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
            if (secondary is null || !secondary.Enabled())
            {
                return (false, $"Realm '{season}' is disabled or not registered.");
            }

            if (secondary.Process is { HasExited: false })
            {
                return (true, null);
            }

            secondary.ZeroExitCount = 0;
            return await this.StartSecondaryUnlockedAsync(secondary, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed starting realm {Season}.", season);
            return (false, ex.Message);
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
        var isS6 = string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase);
        var targetSecondary = isS6 ? null : this._secondary.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        if (isS6)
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
            if (isS6)
            {
                var outcome = await this.StopPrimaryUnlockedAsync(forRestart: false, cancellationToken).ConfigureAwait(false);
                return outcome.ProcessExited && outcome.GracefulSaveCommitted
                    ? (true, null)
                    : (false, outcome.FailureReason ?? "Season 6.3 did not exit cleanly; keeping process handle and database running.");
            }

            if (targetSecondary is null)
            {
                return (false, $"Unknown realm '{season}'.");
            }

            var secOutcome = await this.StopSecondaryUnlockedAsync(targetSecondary, forRestart: false, cancellationToken).ConfigureAwait(false);
            return secOutcome.ProcessExited && secOutcome.GracefulSaveCommitted
                ? (true, null)
                : (false, secOutcome.FailureReason ?? $"{targetSecondary.Name} did not exit cleanly; keeping process handle and database running.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed stopping realm {Season}.", season);
            return (false, ex.Message);
        }
        finally
        {
            if (isS6)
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

    public async Task<(int Started, int Stopped)> SyncSecondaryProgramsAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsRestoreInProgress)
        {
            logger.LogWarning("Skipping secondary realm sync because a backup restore is in progress.");
            return (0, 0);
        }

        var started = 0;
        var stopped = 0;
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var toStart = new List<SecondaryProgram>();
            foreach (var secondary in this._secondary)
            {
                if (secondary.Enabled())
                {
                    if (secondary.Process is not { HasExited: false })
                    {
                        toStart.Add(secondary);
                    }
                }
                else if (secondary.Process is { HasExited: false })
                {
                    var outcome = await this.StopSecondaryUnlockedAsync(secondary, forRestart: false, cancellationToken).ConfigureAwait(false);
                    if (outcome.ProcessExited)
                    {
                        stopped++;
                    }
                }
            }

            if (toStart.Count > 0)
            {
                if (this.CheckStartBlockedError() is { } pendingMsg)
                {
                    this.LastError = pendingMsg;
                    logger.LogWarning("{Message}", pendingMsg);
                    return (started, stopped);
                }

                var results = await Task.WhenAll(toStart.Select(s => this.StartSecondaryUnlockedAsync(s, cancellationToken))).ConfigureAwait(false);
                started = results.Count(r => r.Success);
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
                var pgCtl = this.PostgresTool("pg_ctl");
                var alive = File.Exists(pgCtl)
                    ? await this.DatabaseRunningAsync(cancellationToken).ConfigureAwait(false)
                    : await IsPortOpenAsync(options.DatabasePort, cancellationToken).ConfigureAwait(false);
                if (alive)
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
        var databases = await DiscoverHnmoDatabasesAsync(psql, options.DatabasePort, options.DatabasePassword, cancellationToken).ConfigureAwait(false);
        foreach (var db in databases)
        {
            await RunPsqlAsync(psql, options.DatabasePort, options.DatabasePassword, db, ["-v", "ON_ERROR_STOP=1", "-c", "VACUUM ANALYZE;"], cancellationToken).ConfigureAwait(false);
        }
    }

    private static readonly SemaphoreSlim DatabaseRestoreLock = new(1, 1);

    private static readonly HashSet<string> AllowedDatabaseNames = new(StringComparer.Ordinal)
    {
        MainDatabaseName,
        "hnmo_s9",
        "hnmo_arena",
        "hnmo_classic",
        "classic",
    };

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

        if (this._secondary.Any(s => s.Process is { HasExited: false }))
        {
            return true;
        }

        if (IsLivePidFile(this.ServerPidFile))
        {
            return true;
        }

        return this._secondary.Any(s => IsLivePidFile(this.SecondaryPidFile(s.Season)));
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

    internal async Task<RestoreExecutionOutcome> ExecuteBackupRestoreAsync(
        string saveDirectory,
        string fileName,
        InstallIdChoice choice,
        bool allowDatabaseRestore,
        CancellationToken cancellationToken = default)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        Interlocked.Increment(ref this._restoreInProgressCount);
        var lifecycleHeld = false;
        var restoreHeld = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lifecycleHeld = true;
            await DatabaseRestoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            restoreHeld = true;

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

            var stopReport = await this.StopNowWithReportUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
            if (!stopReport.AllRealmsExited || this.AnyRealmProcessRunning())
            {
                var err = stopReport.Error
                    ?? "Cannot restore while a game realm is still running and could not be stopped. / Không thể khôi phục khi một cụm máy chủ vẫn đang chạy và chưa thể dừng.";
                logger.LogError("Aborted backup restore of {File}: realms remained running ({Error}).", fileName, err);
                return new RestoreExecutionOutcome(false, false, StatusCodes.Status409Conflict, "restoreRealmsStillRunning", err);
            }

            if (!stopReport.DatabaseStoppedOk)
            {
                var err = $"Cannot restore because stopping the server failed ({stopReport.Error}). / Không thể khôi phục vì tắt máy chủ thất bại ({stopReport.Error}).";
                logger.LogError("Aborted backup restore of {File}: database stop failed ({Error}).", fileName, stopReport.Error);
                return new RestoreExecutionOutcome(false, false, StatusCodes.Status409Conflict, "restoreStopFailed", err);
            }

            var hasDatabaseSql = allowDatabaseRestore && ControlOperations.BackupArchiveContainsDatabaseSql(fullSaveDir, fileName);
            var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(
                fullSaveDir,
                out var runId,
                p => OwnerOnlyPermissions.RestrictDirectory(p, logger));
            Volatile.Write(ref this._activeRestoreRunId, runId);

            ControlOperations.SnapshotLiveSaveFiles(
                fullSaveDir,
                runDir,
                p => OwnerOnlyPermissions.RestrictDirectory(p, logger),
                p => OwnerOnlyPermissions.RestrictFile(p, logger));

            string? psql = null;
            IReadOnlyList<string> targets = [];
            IReadOnlyList<string> existingDbs = [];
            var toSnapshot = new List<string>();
            var snapshotPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            var existingSet = new HashSet<string>(StringComparer.Ordinal);
            var isMultiSection = false;

            if (hasDatabaseSql)
            {
                await this.EnsureDatabaseRunningUnlockedAsync(CancellationToken.None).ConfigureAwait(false);
                psql = this.PostgresTool("psql");
                var pgDump = this.PostgresTool("pg_dump");
                IReadOnlyList<string>? sectionDatabases = null;
                await ControlOperations.InspectBackupDatabaseSqlAsync(
                    fullSaveDir,
                    fileName,
                    async open =>
                    {
                        await using var s = open();
                        sectionDatabases = await InspectDumpSectionsAsync(s, CancellationToken.None).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                isMultiSection = sectionDatabases is not null;
                targets = sectionDatabases ?? [MainDatabaseName];
                existingDbs = await DiscoverExistingAllowlistedDatabasesAsync(psql, options.DatabasePort, options.DatabasePassword, CancellationToken.None).ConfigureAwait(false);
                existingSet = new HashSet<string>(existingDbs, StringComparer.Ordinal);
                toSnapshot = targets.Where(existingSet.Contains).Distinct(StringComparer.Ordinal).ToList();

                if (toSnapshot.Count > 0)
                {
                    var dbSnapDir = Path.Combine(runDir, "db");
                    Directory.CreateDirectory(dbSnapDir);
                    OwnerOnlyPermissions.RestrictDirectory(dbSnapDir, logger);
                    foreach (var db in toSnapshot)
                    {
                        var snapPath = Path.Combine(dbSnapDir, $"{db}.sql.gz");
                        await RunPgDumpCompressedToFileAsync(pgDump, options.DatabasePort, options.DatabasePassword, db, snapPath, CancellationToken.None).ConfigureAwait(false);
                        snapshotPaths[db] = snapPath;
                    }
                }
            }

            ControlOperations.WriteRestoreSnapshotManifest(
                runDir,
                new RestoreSnapshotManifest
                {
                    RunId = runId,
                    State = "in-progress",
                    BackupFileName = fileName,
                    CreatedUtc = DateTimeOffset.UtcNow,
                    HasSaveFiles = true,
                    Databases = toSnapshot,
                    PreExistingDatabases = existingDbs,
                    TargetDatabases = targets,
                },
                p => OwnerOnlyPermissions.RestrictFile(p, logger));

            var mutatedExisting = new List<string>();
            var createdNew = new List<string>();
            var dbRestored = false;
            var restoreSucceeded = false;
            var rollbackSucceeded = false;
            try
            {
                await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
                    fullSaveDir,
                    fileName,
                    choice,
                    hasDatabaseSql
                        ? async openSqlStream =>
                        {
                            await ExecuteDatabaseStreamRestoreUnlockedAsync(
                                openSqlStream,
                                isMultiSection,
                                psql!,
                                options.DatabasePort,
                                options.DatabasePassword,
                                existingSet,
                                mutatedExisting,
                                createdNew,
                                CancellationToken.None).ConfigureAwait(false);
                            dbRestored = true;
                        }
                        : null,
                    externalSnapshotRunDirectory: runDir).ConfigureAwait(false);

                restoreSucceeded = true;
                ControlOperations.WriteRestoreSnapshotManifest(
                    runDir,
                    new RestoreSnapshotManifest
                    {
                        RunId = runId,
                        State = "completed",
                        BackupFileName = fileName,
                        CreatedUtc = DateTimeOffset.UtcNow,
                        HasSaveFiles = true,
                        Databases = toSnapshot,
                        PreExistingDatabases = existingDbs,
                        TargetDatabases = targets,
                    },
                    p => OwnerOnlyPermissions.RestrictFile(p, logger));
                return new RestoreExecutionOutcome(true, dbRestored, StatusCodes.Status200OK, null, null);
            }
            catch (Exception restoreEx)
            {
                var rollbackErrors = new List<Exception>();
                if (hasDatabaseSql && psql is not null)
                {
                    for (var i = createdNew.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            await DropDatabaseIfExistsAsync(psql, options.DatabasePort, options.DatabasePassword, createdNew[i], CancellationToken.None).ConfigureAwait(false);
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
                            continue;
                        }

                        try
                        {
                            await RestoreSingleDatabaseFromCompressedFileAsync(psql, options.DatabasePort, options.DatabasePassword, db, snapPath, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            rollbackErrors.Add(ex);
                        }
                    }
                }

                try
                {
                    ControlOperations.RollbackLiveSaveFilesFromSnapshot(fullSaveDir, runDir);
                }
                catch (Exception ex)
                {
                    rollbackErrors.Add(ex);
                }

                if (rollbackErrors.Count > 0)
                {
                    throw new AggregateException(
                        "Backup restore failed and atomic save/database rollback encountered errors; recovery snapshot preserved on disk. / Khôi phục thất bại và hoàn tác gặp lỗi; bản chụp khôi phục được giữ lại trên ổ đĩa.",
                        [restoreEx, .. rollbackErrors]);
                }

                rollbackSucceeded = true;
                throw;
            }
            finally
            {
                Volatile.Write(ref this._activeRestoreRunId, null);
                if (restoreSucceeded || rollbackSucceeded)
                {
                    try
                    {
                        Directory.Delete(runDir, recursive: true);
                    }
                    catch
                    {
                    }
                }

                if (restoreSucceeded || rollbackSucceeded)
                {
                    ControlOperations.PruneAndListPendingRestoreSnapshots(fullSaveDir, activeRunId: null, pruneTempStreams: false);
                }
            }
        }
        finally
        {
            if (restoreHeld)
            {
                DatabaseRestoreLock.Release();
            }

            if (lifecycleHeld)
            {
                this._lifecycleLock.Release();
            }

            Interlocked.Decrement(ref this._restoreInProgressCount);
        }
    }

    internal async Task<RestoreExecutionOutcome> RollbackPendingSnapshotAsync(
        string saveDirectory,
        string snapshotId,
        bool allowDatabaseRestore,
        CancellationToken cancellationToken = default)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        Interlocked.Increment(ref this._restoreInProgressCount);
        var lifecycleHeld = false;
        var restoreHeld = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lifecycleHeld = true;
            await DatabaseRestoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            restoreHeld = true;

            var runDir = ControlOperations.ResolveRestoreSnapshotDirectory(fullSaveDir, snapshotId);
            if (runDir is null)
            {
                return new RestoreExecutionOutcome(false, false, StatusCodes.Status404NotFound, "snapshotNotFound", "Snapshot not found. / Không tìm thấy bản chụp khôi phục.");
            }

            var stopReport = await this.StopNowWithReportUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
            if (!stopReport.AllRealmsExited || this.AnyRealmProcessRunning())
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "restoreRealmsStillRunning",
                    stopReport.Error ?? "Cannot roll back snapshot while a realm is running. / Không thể hoàn tác khi cụm máy chủ đang chạy.");
            }

            if (!stopReport.DatabaseStoppedOk)
            {
                return new RestoreExecutionOutcome(
                    false,
                    false,
                    StatusCodes.Status409Conflict,
                    "restoreStopFailed",
                    $"Cannot roll back snapshot because stopping the server failed ({stopReport.Error}). / Không thể hoàn tác vì tắt máy chủ thất bại ({stopReport.Error}).");
            }

            Volatile.Write(ref this._activeRestoreRunId, snapshotId);
            var manifest = ControlOperations.TryReadRestoreSnapshotManifest(runDir);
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
                    if (IsSafeDatabaseIdentifier(db) && !dbFiles.Any(x => x.Db == db))
                    {
                        dbFiles.Add((db, file));
                    }
                }
            }

            var preExisting = new HashSet<string>(manifest?.PreExistingDatabases ?? dbFiles.Select(x => x.Db), StringComparer.Ordinal);
            var newlyCreatedDbs = (manifest?.TargetDatabases ?? [])
                .Where(db => IsSafeDatabaseIdentifier(db) && !preExisting.Contains(db))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var dbRestored = false;
            if (allowDatabaseRestore && (dbFiles.Count > 0 || newlyCreatedDbs.Count > 0))
            {
                await this.EnsureDatabaseRunningUnlockedAsync(CancellationToken.None).ConfigureAwait(false);
                var psql = this.PostgresTool("psql");
                foreach (var created in newlyCreatedDbs)
                {
                    await DropDatabaseIfExistsAsync(psql, options.DatabasePort, options.DatabasePassword, created, CancellationToken.None).ConfigureAwait(false);
                }

                foreach (var (db, file) in dbFiles)
                {
                    await RestoreSingleDatabaseFromCompressedFileAsync(psql, options.DatabasePort, options.DatabasePassword, db, file, CancellationToken.None).ConfigureAwait(false);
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
        }
    }

    public async Task RestoreDatabaseSqlAsync(Func<Stream> openSqlStream, CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? sectionDatabases;
        await using (var scanStream = openSqlStream())
        {
            sectionDatabases = await InspectDumpSectionsAsync(scanStream, cancellationToken).ConfigureAwait(false);
        }

        var targets = sectionDatabases ?? [MainDatabaseName];
        var isMultiSection = sectionDatabases is not null;

        await DatabaseRestoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EnsureDatabaseRunningAsync(cancellationToken).ConfigureAwait(false);
            var psql = this.PostgresTool("psql");
            var pgDump = this.PostgresTool("pg_dump");

            var existingDbs = await DiscoverExistingAllowlistedDatabasesAsync(psql, options.DatabasePort, options.DatabasePassword, cancellationToken).ConfigureAwait(false);
            var existingSet = new HashSet<string>(existingDbs, StringComparer.Ordinal);

            var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(
                this.Full(options.SavePath),
                out var runId,
                p => OwnerOnlyPermissions.RestrictDirectory(p, logger));
            var snapshotPaths = new Dictionary<string, string>(StringComparer.Ordinal);

            var mutatedExisting = new List<string>();
            var createdNew = new List<string>();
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
                        await RunPgDumpCompressedToFileAsync(pgDump, options.DatabasePort, options.DatabasePassword, db, snapPath, cancellationToken).ConfigureAwait(false);
                        snapshotPaths[db] = snapPath;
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
                }

                await ExecuteDatabaseStreamRestoreUnlockedAsync(
                    openSqlStream,
                    isMultiSection,
                    psql,
                    options.DatabasePort,
                    options.DatabasePassword,
                    existingSet,
                    mutatedExisting,
                    createdNew,
                    cancellationToken).ConfigureAwait(false);

                restoreSucceeded = true;
            }
            catch (Exception restoreEx)
            {
                var rollbackErrors = new List<Exception>();
                for (var i = createdNew.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        await DropDatabaseIfExistsAsync(psql, options.DatabasePort, options.DatabasePassword, createdNew[i], CancellationToken.None).ConfigureAwait(false);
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
                        continue;
                    }

                    try
                    {
                        await RestoreSingleDatabaseFromCompressedFileAsync(psql, options.DatabasePort, options.DatabasePassword, db, snapPath, CancellationToken.None).ConfigureAwait(false);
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
                if (restoreSucceeded || rollbackSucceeded)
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
            DatabaseRestoreLock.Release();
        }
    }

    private static async Task ExecuteDatabaseStreamRestoreUnlockedAsync(
        Func<Stream> openSqlStream,
        bool isMultiSection,
        string psql,
        int port,
        string password,
        HashSet<string> existingSet,
        List<string> mutatedExisting,
        List<string> createdNew,
        CancellationToken cancellationToken)
    {
        await using var restoreStream = openSqlStream();
        if (!isMultiSection)
        {
            if (existingSet.Contains(MainDatabaseName))
            {
                mutatedExisting.Add(MainDatabaseName);
            }
            else
            {
                createdNew.Add(MainDatabaseName);
            }

            await RestoreSingleDatabaseFromPipeAsync(
                psql,
                port,
                password,
                MainDatabaseName,
                (stdin, ct) => CopyStreamStrippingBomAsync(restoreStream, stdin, ct),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await StreamMultiSectionRestoreAsync(
                restoreStream,
                psql,
                port,
                password,
                existingSet,
                mutatedExisting,
                createdNew,
                cancellationToken).ConfigureAwait(false);
        }
    }

    internal static async Task<IReadOnlyList<string>> DiscoverHnmoDatabasesAsync(string psqlPath, int port, string password, CancellationToken cancellationToken)
    {
        if (!File.Exists(psqlPath))
        {
            return [MainDatabaseName];
        }

        try
        {
            var list = await DiscoverExistingAllowlistedDatabasesAsync(psqlPath, port, password, cancellationToken).ConfigureAwait(false);
            return list.Count > 0 ? list : [MainDatabaseName];
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return [MainDatabaseName];
        }
    }

    private static async Task<IReadOnlyList<string>> DiscoverExistingAllowlistedDatabasesAsync(string psqlPath, int port, string password, CancellationToken cancellationToken)
    {
        var raw = await RunPsqlAsync(
            psqlPath,
            port,
            password,
            "postgres",
            ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", "SELECT datname FROM pg_database WHERE datistemplate = false AND datname IN ('hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic', 'classic') ORDER BY CASE WHEN datname = 'hnmo' THEN 0 ELSE 1 END, datname;"],
            cancellationToken).ConfigureAwait(false);
        return raw
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(IsSafeDatabaseIdentifier)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    internal static IReadOnlyList<(string Database, string Sql)>? SplitDatabaseDumpSections(string sqlContent)
    {
        var sections = new List<(string Database, string Sql)>();
        var seenDatabases = new HashSet<string>(StringComparer.Ordinal);
        string? currentDb = null;
        var currentSql = new StringBuilder();
        using var reader = new StringReader(sqlContent);
        while (reader.ReadLine() is { } line)
        {
            if (TryHandleDumpMarkerLine(line, seenDatabases, ref currentDb, out var closedDb))
            {
                if (closedDb is not null)
                {
                    sections.Add((closedDb, currentSql.ToString()));
                    currentSql.Clear();
                }

                continue;
            }

            if (currentDb is not null)
            {
                currentSql.AppendLine(line);
            }
        }

        if (currentDb is not null)
        {
            throw new InvalidDataException($"Unterminated database dump section '{currentDb}'.");
        }

        return sections.Count > 0 ? sections : null;
    }

    private static bool TryHandleDumpMarkerLine(string line, HashSet<string> seenDatabases, ref string? currentDb, out string? closedDb)
    {
        closedDb = null;
        if (line.StartsWith("-- HNMO_DB_BEGIN ", StringComparison.Ordinal))
        {
            if (currentDb is not null)
            {
                throw new InvalidDataException($"Nested database dump header while inside '{currentDb}'.");
            }

            var db = line["-- HNMO_DB_BEGIN ".Length..].Trim();
            if (!IsSafeDatabaseIdentifier(db))
            {
                throw new InvalidDataException($"Database identifier '{db}' is not in the HNMO allowlist.");
            }

            if (!seenDatabases.Add(db))
            {
                throw new InvalidDataException($"Duplicate database dump section for '{db}'.");
            }

            currentDb = db;
            return true;
        }

        if (line.StartsWith("-- HNMO_DB_END ", StringComparison.Ordinal))
        {
            var db = line["-- HNMO_DB_END ".Length..].Trim();
            if (currentDb is null || !IsSafeDatabaseIdentifier(db) || !string.Equals(currentDb, db, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Mismatched database dump footer '{db}' (expected '{currentDb ?? "<none>"}').");
            }

            closedDb = currentDb;
            currentDb = null;
            return true;
        }

        return false;
    }

    internal static bool IsSafeDatabaseIdentifier(string name)
    {
        return !string.IsNullOrEmpty(name) && AllowedDatabaseNames.Contains(name);
    }

    private enum LineScanState
    {
        CheckingPrefix,
        BufferingMarker,
        Passthrough,
    }

    private static async Task<IReadOnlyList<string>?> InspectDumpSectionsAsync(Stream stream, CancellationToken cancellationToken)
    {
        var targets = new List<string>();
        var seenDatabases = new HashSet<string>(StringComparer.Ordinal);
        string? currentDb = null;

        await ScanStreamBySectionAsync(
            stream,
            onBeginSection: db =>
            {
                if (currentDb is not null)
                {
                    throw new InvalidDataException($"Nested database dump header while inside '{currentDb}'.");
                }

                if (!IsSafeDatabaseIdentifier(db))
                {
                    throw new InvalidDataException($"Database identifier '{db}' is not in the HNMO allowlist.");
                }

                if (!seenDatabases.Add(db))
                {
                    throw new InvalidDataException($"Duplicate database dump section for '{db}'.");
                }

                currentDb = db;
                targets.Add(db);
                return ValueTask.CompletedTask;
            },
            onEndSection: db =>
            {
                if (currentDb is null || !IsSafeDatabaseIdentifier(db) || !string.Equals(currentDb, db, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Mismatched database dump footer '{db}' (expected '{currentDb ?? "<none>"}').");
                }

                currentDb = null;
                return ValueTask.CompletedTask;
            },
            onSqlSlice: static (_, _) => ValueTask.CompletedTask,
            cancellationToken).ConfigureAwait(false);

        if (currentDb is not null)
        {
            throw new InvalidDataException($"Unterminated database dump section '{currentDb}'.");
        }

        return targets.Count > 0 ? targets : null;
    }

    private static async Task StreamMultiSectionRestoreAsync(
        Stream stream,
        string psqlPath,
        int port,
        string password,
        HashSet<string> existingSet,
        List<string> mutatedExisting,
        List<string> createdNew,
        CancellationToken cancellationToken)
    {
        ActivePsqlSession? activeSession = null;
        try
        {
            await ScanStreamBySectionAsync(
                stream,
                onBeginSection: async db =>
                {
                    if (!IsSafeDatabaseIdentifier(db))
                    {
                        throw new InvalidOperationException($"Refused non-allowlisted database name '{db}'.");
                    }

                    if (existingSet.Contains(db))
                    {
                        mutatedExisting.Add(db);
                    }
                    else
                    {
                        createdNew.Add(db);
                    }

                    await DropDatabaseIfExistsAsync(psqlPath, port, password, db, cancellationToken).ConfigureAwait(false);
                    await RunPsqlAsync(psqlPath, port, password, "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE \"{db}\";"], cancellationToken).ConfigureAwait(false);
                    activeSession = ActivePsqlSession.Start(psqlPath, port, password, db, cancellationToken);
                },
                onEndSection: async db =>
                {
                    if (activeSession is not null)
                    {
                        var finished = activeSession;
                        activeSession = null;
                        await finished.CompleteAsync(cancellationToken).ConfigureAwait(false);
                    }
                },
                onSqlSlice: async (slice, ct) =>
                {
                    if (activeSession is not null && !slice.IsEmpty)
                    {
                        await activeSession.WriteAsync(slice, ct).ConfigureAwait(false);
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (activeSession is not null)
            {
                await activeSession.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task ScanStreamBySectionAsync(
        Stream stream,
        Func<string, ValueTask> onBeginSection,
        Func<string, ValueTask> onEndSection,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> onSqlSlice,
        CancellationToken cancellationToken)
    {
        byte[] markerPrefix = "-- HNMO_DB_"u8.ToArray();
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var markerBuf = new byte[256];
        var markerLen = 0;
        var state = LineScanState.CheckingPrefix;
        var bomChecked = false;
        var bomBuf = new byte[3];
        var bomCount = 0;

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (!bomChecked && bomCount > 0)
                    {
                        bomChecked = true;
                        await ProcessChunkAsync(bomBuf.AsMemory(0, bomCount)).ConfigureAwait(false);
                    }

                    break;
                }

                var chunk = buffer.AsMemory(0, read);
                if (!bomChecked)
                {
                    var take = Math.Min(3 - bomCount, chunk.Length);
                    chunk[..take].Span.CopyTo(bomBuf.AsSpan(bomCount));
                    bomCount += take;
                    chunk = chunk[take..];

                    if (bomCount < 3)
                    {
                        continue;
                    }

                    bomChecked = true;
                    if (!(bomBuf[0] == 0xEF && bomBuf[1] == 0xBB && bomBuf[2] == 0xBF))
                    {
                        await ProcessChunkAsync(bomBuf.AsMemory(0, bomCount)).ConfigureAwait(false);
                    }
                }

                if (!chunk.IsEmpty)
                {
                    await ProcessChunkAsync(chunk).ConfigureAwait(false);
                }
            }

            if (state != LineScanState.Passthrough && markerLen > 0)
            {
                await DispatchFinalLineAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        async ValueTask ProcessChunkAsync(ReadOnlyMemory<byte> chunk)
        {
            var offset = 0;
            while (offset < chunk.Length)
            {
                if (state == LineScanState.Passthrough)
                {
                    var span = chunk.Span[offset..];
                    var nl = span.IndexOf((byte)'\n');
                    if (nl >= 0)
                    {
                        var slice = chunk.Slice(offset, nl + 1);
                        await onSqlSlice(slice, cancellationToken).ConfigureAwait(false);
                        offset += nl + 1;
                        state = LineScanState.CheckingPrefix;
                        markerLen = 0;
                    }
                    else
                    {
                        await onSqlSlice(chunk[offset..], cancellationToken).ConfigureAwait(false);
                        break;
                    }
                }
                else if (state == LineScanState.CheckingPrefix)
                {
                    var b = chunk.Span[offset++];
                    markerBuf[markerLen++] = b;
                    if (b == (byte)'\n')
                    {
                        await onSqlSlice(markerBuf.AsMemory(0, markerLen), cancellationToken).ConfigureAwait(false);
                        markerLen = 0;
                        state = LineScanState.CheckingPrefix;
                    }
                    else if (b != markerPrefix[markerLen - 1])
                    {
                        await onSqlSlice(markerBuf.AsMemory(0, markerLen), cancellationToken).ConfigureAwait(false);
                        markerLen = 0;
                        state = LineScanState.Passthrough;
                    }
                    else if (markerLen == markerPrefix.Length)
                    {
                        state = LineScanState.BufferingMarker;
                    }
                }
                else // BufferingMarker
                {
                    var span = chunk.Span[offset..];
                    var nl = span.IndexOf((byte)'\n');
                    var copyCount = nl >= 0 ? nl : span.Length;
                    if (markerLen + copyCount > markerBuf.Length)
                    {
                        throw new InvalidDataException("Database dump section header exceeds maximum allowed length.");
                    }

                    span[..copyCount].CopyTo(markerBuf.AsSpan(markerLen));
                    markerLen += copyCount;
                    offset += copyCount;
                    if (nl >= 0)
                    {
                        offset++; // consume '\n'
                        var lineText = Encoding.UTF8.GetString(markerBuf, 0, markerLen).TrimEnd('\r');
                        if (lineText.StartsWith("-- HNMO_DB_BEGIN ", StringComparison.Ordinal))
                        {
                            await onBeginSection(lineText["-- HNMO_DB_BEGIN ".Length..].Trim()).ConfigureAwait(false);
                        }
                        else if (lineText.StartsWith("-- HNMO_DB_END ", StringComparison.Ordinal))
                        {
                            await onEndSection(lineText["-- HNMO_DB_END ".Length..].Trim()).ConfigureAwait(false);
                        }
                        else
                        {
                            markerBuf[markerLen] = (byte)'\n';
                            await onSqlSlice(markerBuf.AsMemory(0, markerLen + 1), cancellationToken).ConfigureAwait(false);
                        }

                        markerLen = 0;
                        state = LineScanState.CheckingPrefix;
                    }
                }
            }
        }

        async ValueTask DispatchFinalLineAsync()
        {
            if (state == LineScanState.BufferingMarker)
            {
                var lineText = Encoding.UTF8.GetString(markerBuf, 0, markerLen).TrimEnd('\r');
                if (lineText.StartsWith("-- HNMO_DB_BEGIN ", StringComparison.Ordinal))
                {
                    await onBeginSection(lineText["-- HNMO_DB_BEGIN ".Length..].Trim()).ConfigureAwait(false);
                    return;
                }

                if (lineText.StartsWith("-- HNMO_DB_END ", StringComparison.Ordinal))
                {
                    await onEndSection(lineText["-- HNMO_DB_END ".Length..].Trim()).ConfigureAwait(false);
                    return;
                }
            }

            await onSqlSlice(markerBuf.AsMemory(0, markerLen), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task CopyStreamStrippingBomAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var bom = new byte[3];
        var bomCount = 0;
        var bomChecked = false;
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (!bomChecked && bomCount > 0)
                    {
                        await destination.WriteAsync(bom.AsMemory(0, bomCount), cancellationToken).ConfigureAwait(false);
                    }

                    break;
                }

                var slice = buffer.AsMemory(0, read);
                if (!bomChecked)
                {
                    var take = Math.Min(3 - bomCount, slice.Length);
                    slice[..take].Span.CopyTo(bom.AsSpan(bomCount));
                    bomCount += take;
                    slice = slice[take..];
                    if (bomCount < 3)
                    {
                        continue;
                    }

                    bomChecked = true;
                    if (!(bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF))
                    {
                        await destination.WriteAsync(bom.AsMemory(0, bomCount), cancellationToken).ConfigureAwait(false);
                    }
                }

                if (!slice.IsEmpty)
                {
                    await destination.WriteAsync(slice, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static Task RestoreSingleDatabaseFromCompressedFileAsync(string psqlPath, int port, string password, string database, string compressedSnapPath, CancellationToken cancellationToken)
    {
        return RestoreSingleDatabaseFromPipeAsync(
            psqlPath,
            port,
            password,
            database,
            async (stdin, ct) =>
            {
                await using var source = new FileStream(compressedSnapPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
                await using var gzip = new GZipStream(source, CompressionMode.Decompress);
                await gzip.CopyToAsync(stdin, 64 * 1024, ct).ConfigureAwait(false);
            },
            cancellationToken);
    }

    private static async Task RestoreSingleDatabaseFromPipeAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        Func<Stream, CancellationToken, Task> writeSqlAsync,
        CancellationToken cancellationToken)
    {
        if (!IsSafeDatabaseIdentifier(database))
        {
            throw new InvalidOperationException($"Refused non-allowlisted database name '{database}'.");
        }

        await DropDatabaseIfExistsAsync(psqlPath, port, password, database, cancellationToken).ConfigureAwait(false);
        await RunPsqlAsync(psqlPath, port, password, "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE \"{database}\";"], cancellationToken).ConfigureAwait(false);
        await RunPsqlWithStdinAsync(psqlPath, port, password, database, writeSqlAsync, cancellationToken).ConfigureAwait(false);
    }

    private static Task DropDatabaseIfExistsAsync(string psqlPath, int port, string password, string database, CancellationToken cancellationToken)
    {
        if (!IsSafeDatabaseIdentifier(database))
        {
            throw new InvalidOperationException($"Refused non-allowlisted database name '{database}'.");
        }

        return RunPsqlAsync(
            psqlPath,
            port,
            password,
            "postgres",
            ["-v", "ON_ERROR_STOP=1", "-c", $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{database}' AND pid <> pg_backend_pid();", "-c", $"DROP DATABASE IF EXISTS \"{database}\";"],
            cancellationToken);
    }

    private static async Task RunPgDumpCompressedToFileAsync(
        string pgDumpPath,
        int port,
        string password,
        string database,
        string snapshotFilePath,
        CancellationToken cancellationToken,
        ILogger? opLogger = null)
    {
        if (!IsSafeDatabaseIdentifier(database))
        {
            throw new InvalidOperationException($"Refused non-allowlisted database name '{database}'.");
        }

        var psi = new ProcessStartInfo(pgDumpPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add(database);
        psi.Environment["PGPASSWORD"] = password;

        using (File.Create(snapshotFilePath))
        {
        }

        OwnerOnlyPermissions.RestrictFile(snapshotFilePath, opLogger);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("pg_dump could not start.");
        var errorTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        var copyTask = Task.Run(async () =>
        {
            await using var fileOut = new FileStream(snapshotFilePath, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
            await using var gzip = new GZipStream(fileOut, CompressionLevel.Fastest);
            await proc.StandardOutput.BaseStream.CopyToAsync(gzip, 64 * 1024, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
        await Task.WhenAll(copyTask, errorTask, proc.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            try { File.Delete(snapshotFilePath); } catch { }
            throw new InvalidOperationException($"pg_dump failed ({database}): {await errorTask.ConfigureAwait(false)}");
        }
    }

    private sealed class ActivePsqlSession : IAsyncDisposable
    {
        private readonly Process _proc;
        private readonly Task<string> _outputTask;
        private readonly Task<string> _errorTask;
        private bool _brokenPipe;
        private bool _completed;

        private ActivePsqlSession(Process proc, Task<string> outputTask, Task<string> errorTask)
        {
            this._proc = proc;
            this._outputTask = outputTask;
            this._errorTask = errorTask;
        }

        public static ActivePsqlSession Start(string psqlPath, int port, string password, string database, CancellationToken cancellationToken)
        {
            var psi = CreatePsqlStartInfo(psqlPath, port, password, database, redirectStdin: true);
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("ON_ERROR_STOP=1");
            var proc = Process.Start(psi) ?? throw new InvalidOperationException("psql could not start.");
            return new ActivePsqlSession(
                proc,
                proc.StandardOutput.ReadToEndAsync(cancellationToken),
                proc.StandardError.ReadToEndAsync(cancellationToken));
        }

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> slice, CancellationToken cancellationToken)
        {
            if (this._brokenPipe)
            {
                return;
            }

            try
            {
                await this._proc.StandardInput.BaseStream.WriteAsync(slice, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                this._brokenPipe = true;
            }
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            this._completed = true;
            if (!this._brokenPipe)
            {
                try
                {
                    await this._proc.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                }
            }

            try { this._proc.StandardInput.Close(); } catch { }
            await this._proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var outText = await this._outputTask.ConfigureAwait(false);
            var errText = await this._errorTask.ConfigureAwait(false);
            if (this._proc.ExitCode != 0)
            {
                throw new InvalidOperationException($"psql failed: {errText}{outText}");
            }

            this._proc.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            if (this._completed)
            {
                return;
            }

            this._completed = true;
            try
            {
                try { this._proc.StandardInput.Close(); } catch { }
                if (!this._proc.HasExited)
                {
                    this._proc.Kill(entireProcessTree: true);
                    await this._proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch
            {
            }
            finally
            {
                this._proc.Dispose();
            }
        }
    }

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

        if (UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(contentRoot, ".."))) is { } pendingRestore)
        {
            // M1: the files of an update are back but its save game from before isn't: this version's game server never runs
            // on the newer database. The installer (or the host, on the control page) restores it, then starts the server.
            logger.LogWarning("The game server waits until the save game from before the update ({Backup}) is restored.", pendingRestore);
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

    public async Task StartGameAsync(CancellationToken cancellationToken = default) =>
        await this.StartGameDetailedAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<(bool Ok, string? Error)> StartGameDetailedAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsRestoreInProgress)
        {
            var err = this.CheckStartBlockedError()!;
            this.LastError = err;
            logger.LogWarning("{Message}", err);
            return (false, err);
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._server is { HasExited: false })
            {
                return (true, null);
            }

            if (this.CheckStartBlockedError() is { } pendingMsg)
            {
                // M1: never this version's game server on the database of the newer one it went back from, an installer's
                // Start either (nit a): the restore marks the save as back first (UpdateApplier.SaveRestored).
                this.LastError = pendingMsg;
                logger.LogWarning("{Message}", pendingMsg);
                return (false, pendingMsg);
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
                if (this._allCancelWaiters > 0)
                {
                    return (false, "Cancelled because a stop was requested.");
                }

                this._shutdownCts.Dispose();
                this._shutdownCts = new CancellationTokenSource();
                linked = CancellationTokenSource.CreateLinkedTokenSource(this._shutdownCts.Token, cancellationToken);
            }

            using (linked)
            {
                return await this.LaunchUnlockedAsync(linked.Token).ConfigureAwait(false);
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
        this.BeginAllStopWait();
        var acquired = false;
        try
        {
            await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            return await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, cancellationToken).ConfigureAwait(false);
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
        if (this.IsRestoreInProgress)
        {
            var err = this.CheckStartBlockedError()!;
            this.LastError = err;
            logger.LogWarning("{Message}", err);
            return (false, err);
        }

        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.CheckStartBlockedError() is { } pendingMsg)
            {
                this.LastError = pendingMsg;
                logger.LogWarning("{Message}", pendingMsg);
                return (false, pendingMsg);
            }

            var (stoppedOk, stopErr) = await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: true, cancellationToken).ConfigureAwait(false);
            if (!stoppedOk)
            {
                return (false, stopErr);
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
                return await this.LaunchUnlockedAsync(linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var outcome = await this.RequestShutdownStopAsync(cancellationToken).ConfigureAwait(false);
        if (!outcome.Ok)
        {
            logger.LogWarning("Shutdown completed with errors: {Error}", outcome.Error);
        }
    }

    public void RequestShutdownStop() => this.StopNowSync();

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
    private void StopNowSync()
    {
        var epoch = Interlocked.Read(ref this._lifecycleEpoch);
        this.BeginAllStopWait();
        var acquired = false;
        try
        {
            acquired = this._lifecycleLock.Wait(GracefulStopTimeout + TimeSpan.FromSeconds(2));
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
            var forceKilledRealms = new List<string>();
            var failures = new List<string>();

            try
            {
                if (this._server is { HasExited: false } proc)
                {
                    logger.LogInformation("Stopping the game server...");
                    forceKilledRealms.Add("Season 6.3");
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(5000);
                    if (!proc.HasExited)
                    {
                        allRealmsExited = false;
                        failures.Add("Season 6.3 remained running during emergency stop.");
                    }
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
                failures.Add($"Season 6.3 stop failed: {ex.Message}");
                logger.LogWarning(ex, "The game server didn't stop cleanly.");
            }

            foreach (var secondary in this._secondary)
            {
                secondary.IntentionalStop = true;
                secondary.DownReason = "stopped";
                CancelSecondaryStart(secondary);
                try
                {
                    if (secondary.Process is { HasExited: false } secProc)
                    {
                        forceKilledRealms.Add(secondary.Name);
                        secProc.Kill(entireProcessTree: true);
                        secProc.WaitForExit(5000);
                        if (!secProc.HasExited)
                        {
                            allRealmsExited = false;
                            failures.Add($"{secondary.Name} remained running during emergency stop.");
                        }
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
                var aliveSecondary = this._secondary.FirstOrDefault(s => s.Process is { HasExited: false });
                if (alivePrimary || aliveSecondary is not null)
                {
                    allRealmsExited = false;
                    databaseStoppedOk = false;
                    var who = alivePrimary ? "Season 6.3" : aliveSecondary!.Name;
                    logger.LogWarning("Keeping PostgreSQL running because a game server process is still alive ({Process}).", who);
                    failures.Add($"Kept PostgreSQL running because {who} remained alive. / Vẫn giữ PostgreSQL chạy vì {who} chưa dừng.");
                }
                else if (File.Exists(this.PostgresTool("pg_ctl")))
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
                failures.Insert(0, $"Force-killed realm(s) ({killedNames}) — unsaved player progress may have been lost. / Đã buộc dừng cụm ({killedNames}) — dữ liệu người chơi chưa lưu có thể bị mất.");
            }

            var combinedError = failures.Count > 0 ? string.Join(" ", failures) : null;
            if (combinedError is not null)
            {
                this.LastError = combinedError;
            }

            var realmsSaved = allRealmsExited && forceKilledRealms.Count == 0;
            this.RecordShutdownOutcome(
                new StopAllReport(
                    failures.Count == 0,
                    allRealmsExited,
                    databaseStoppedOk,
                    forceKilledRealms,
                    combinedError,
                    realmsSaved),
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
        var report = await this.StopNowWithReportUnlockedAsync(stopDatabase, forRestart, cancellationToken).ConfigureAwait(false);
        return (report.Ok, report.Error);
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
        var allRealmsExited = true;
        var realmsSaved = true;
        var databaseStoppedOk = true;

        var primaryTask = this.StopPrimaryUnlockedAsync(forRestart, cancellationToken);
        var secondaryTasks = this._secondary
            .Select(async secondary => (Secondary: secondary, Outcome: await this.StopSecondaryUnlockedAsync(secondary, forRestart, cancellationToken).ConfigureAwait(false)))
            .ToArray();

        var primaryOutcome = await primaryTask.ConfigureAwait(false);
        var secondaryOutcomes = await Task.WhenAll(secondaryTasks).ConfigureAwait(false);

        if (!primaryOutcome.ProcessExited)
        {
            allRealmsExited = false;
        }

        if (primaryOutcome.WasForceKilled)
        {
            forceKilledRealms.Add("Season 6.3");
        }

        if (!primaryOutcome.ProcessExited || !primaryOutcome.GracefulSaveCommitted)
        {
            realmsSaved = false;
            failures.Add(primaryOutcome.FailureReason ?? "Season 6.3 did not stop gracefully.");
        }

        foreach (var (secondary, secOutcome) in secondaryOutcomes)
        {
            if (!secOutcome.ProcessExited)
            {
                allRealmsExited = false;
            }

            if (secOutcome.WasForceKilled)
            {
                forceKilledRealms.Add(secondary.Name);
            }

            if (!secOutcome.ProcessExited || !secOutcome.GracefulSaveCommitted)
            {
                realmsSaved = false;
                failures.Add(secOutcome.FailureReason ?? $"{secondary.Name} did not stop gracefully.");
            }
        }

        if (stopDatabase && (this._databaseStarted || File.Exists(Path.Combine(this.DatabaseDirectory, "postmaster.pid"))))
        {
            var alivePrimary = this._server is { HasExited: false };
            var aliveSecondary = this._secondary.FirstOrDefault(s => s.Process is { HasExited: false });
            if (alivePrimary || aliveSecondary is not null)
            {
                allRealmsExited = false;
                databaseStoppedOk = false;
                var who = alivePrimary ? "Season 6.3" : aliveSecondary!.Name;
                logger.LogWarning("Keeping PostgreSQL running because a game server process is still alive ({Process}).", who);
                failures.Add($"Kept PostgreSQL running because {who} remained alive. / Vẫn giữ PostgreSQL chạy vì {who} chưa dừng.");
            }
            else if (File.Exists(this.PostgresTool("pg_ctl")))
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
            var killedNames = string.Join(", ", forceKilledRealms);
            failures.Insert(
                0,
                $"Force-killed realm(s) ({killedNames}) — unsaved player progress may have been lost. / Đã buộc dừng cụm ({killedNames}) — dữ liệu người chơi chưa lưu có thể bị mất.");
        }

        if (failures.Count > 0)
        {
            var combined = string.Join(" ", failures);
            this.LastError = combined;
            return new StopAllReport(false, allRealmsExited, databaseStoppedOk, forceKilledRealms, combined, realmsSaved);
        }

        return new StopAllReport(true, allRealmsExited, databaseStoppedOk, forceKilledRealms, null, realmsSaved);
    }

    private ShutdownOutcome RecordShutdownOutcome(StopAllReport report, long epoch)
    {
        var outcome = BuildShutdownOutcome(report);
        this._lastShutdown = outcome;
        this._lastShutdownEpoch = epoch;
        WriteLastShutdownFile(this.SaveFullPath, outcome, logger);
        return outcome;
    }

    internal static ShutdownOutcome CreateNoLauncherShutdownOutcome() =>
        BuildShutdownOutcome(new StopAllReport(true, true, true, [], null, RealmsSaved: true));

    internal static ShutdownOutcome BuildShutdownOutcome(StopAllReport report)
    {
        if (report.Ok)
        {
            return new ShutdownOutcome(
                Ok: true,
                State: "done",
                RealmsSaved: true,
                AllRealmsExited: true,
                DatabaseStopped: true,
                ForceKilledRealms: report.ForceKilledRealms,
                Error: null,
                SummaryEn: "HNMO stopped cleanly: all realms saved players and PostgreSQL stopped.",
                SummaryVi: "HNMO đã tắt an toàn: tất cả cụm đã lưu người chơi và PostgreSQL đã dừng.",
                CompletedUtc: DateTimeOffset.UtcNow);
        }

        var enParts = new List<string>();
        var viParts = new List<string>();
        if (!report.AllRealmsExited)
        {
            enParts.Add("One or more realms stayed running during shutdown.");
            viParts.Add("Một hoặc nhiều cụm máy chủ vẫn đang chạy khi tắt.");
        }
        else if (report.ForceKilledRealms.Count > 0)
        {
            var killed = string.Join(", ", report.ForceKilledRealms);
            enParts.Add($"Force-killed realm(s) ({killed}) — unsaved player progress may have been lost.");
            viParts.Add($"Đã buộc dừng cụm ({killed}) — dữ liệu người chơi chưa lưu có thể bị mất.");
        }
        else if (!report.RealmsSaved)
        {
            enParts.Add("One or more realms exited without confirming saved player progress.");
            viParts.Add("Một hoặc nhiều cụm đã thoát nhưng chưa xác nhận lưu người chơi.");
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
            RealmsSaved: report.RealmsSaved && report.AllRealmsExited && report.ForceKilledRealms.Count == 0,
            AllRealmsExited: report.AllRealmsExited,
            DatabaseStopped: report.DatabaseStoppedOk,
            ForceKilledRealms: report.ForceKilledRealms,
            Error: report.Error,
            SummaryEn: string.Join(" ", enParts),
            SummaryVi: string.Join(" ", viParts),
            CompletedUtc: DateTimeOffset.UtcNow);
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

    private async Task<StopOutcome> StopPrimaryUnlockedAsync(bool forRestart, CancellationToken cancellationToken)
    {
        this._primaryIntentionalStop = true;
        this._downReason = forRestart ? "restarting" : "stopped";
        this.CancelPrimaryStart();

        var outcome = await this.StopProcessGracefullyAsync(
            this._server,
            "Season 6.3",
            this.PrimaryAdminUrl(),
            this._serverShutdownToken,
            () => this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, forRestart ? "restarting" : "stopping"),
            cancellationToken).ConfigureAwait(false);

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
            this._lastPrimaryError = outcome.FailureReason;
            this.LastError = outcome.FailureReason;
        }

        return outcome;
    }

    private async Task<StopOutcome> StopSecondaryUnlockedAsync(SecondaryProgram secondary, bool forRestart, CancellationToken cancellationToken)
    {
        secondary.IntentionalStop = true;
        secondary.DownReason = forRestart ? "restarting" : "stopped";
        CancelSecondaryStart(secondary);

        var outcome = await this.StopProcessGracefullyAsync(
            secondary.Process,
            secondary.Name,
            secondary.AdminUrl(),
            secondary.ShutdownToken,
            () => this.WebReadiness?.Reset(secondary.Season, forRestart ? "restarting" : "stopping"),
            cancellationToken).ConfigureAwait(false);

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
            secondary.LastError = outcome.FailureReason;
        }

        return outcome;
    }

    private async Task<StopOutcome> StopProcessGracefullyAsync(
        Process? process,
        string name,
        string adminUrl,
        string? shutdownToken,
        Action resetReadiness,
        CancellationToken cancellationToken)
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

            return new StopOutcome(ProcessExited: true, GracefulSaveCommitted: true, FailureReason: null);
        }

        logger.LogInformation("Saving players and stopping {Name} gracefully...", name);
        var adminBase = adminUrl.TrimEnd('/');
        string? failureReason = null;
        var shutdownAccepted = false;

        if (options.HostSetupToken.Length > 0)
        {
            try
            {
                using var noticeReq = new HttpRequestMessage(HttpMethod.Post, $"{adminBase}{LauncherHostUpdateActions.NoticePath}")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { minutesLeft = 0, savePlayers = true }), Encoding.UTF8, "application/json"),
                };
                noticeReq.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
                using var noticeResp = await GracefulShutdownClient.SendAsync(noticeReq, cancellationToken).ConfigureAwait(false);
                if (!noticeResp.IsSuccessStatusCode)
                {
                    failureReason = $"{name} save-players request returned HTTP {(int)noticeResp.StatusCode}.";
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                failureReason = $"{name} save-players request failed ({ex.Message}).";
            }
        }

        if (!string.IsNullOrEmpty(shutdownToken))
        {
            try
            {
                using var shutdownReq = new HttpRequestMessage(HttpMethod.Post, $"{adminBase}/api/internal/shutdown");
                shutdownReq.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", shutdownToken);
                using var shutdownResp = await GracefulShutdownClient.SendAsync(shutdownReq, cancellationToken).ConfigureAwait(false);
                if (shutdownResp.IsSuccessStatusCode)
                {
                    shutdownAccepted = true;
                }
                else
                {
                    failureReason ??= $"{name} shutdown request returned HTTP {(int)shutdownResp.StatusCode}.";
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                failureReason ??= $"{name} shutdown request failed ({ex.Message}).";
            }
        }
        else
        {
            failureReason ??= $"{name} has no internal shutdown token to verify graceful save.";
        }

        var exitedGracefully = false;
        if (shutdownAccepted)
        {
            try
            {
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(GracefulStopTimeout, cancellationToken).ConfigureAwait(false);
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

        if (exitedGracefully && failureReason is null)
        {
            return new StopOutcome(ProcessExited: true, GracefulSaveCommitted: true, FailureReason: null);
        }

        var cause = failureReason ?? $"{name} did not stop gracefully within {GracefulStopTimeout.TotalSeconds:0.#}s.";
        logger.LogWarning("{Reason} Terminating {Name} process.", cause, name);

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

                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(GracefulStopTimeout, CancellationToken.None).ConfigureAwait(false);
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
                WasForceKilled: false);
        }

        var honestMessage = ranForceKill
            ? $"{name} was force-killed after graceful save failed/timed out and may have lost unsaved progress ({cause}) / {name} đã bị buộc dừng sau khi lưu người chơi thất bại/hết giờ và có thể đã mất dữ liệu chưa lưu."
            : $"{name} exited without confirming saved progress ({cause}) / {name} đã thoát nhưng không xác nhận được việc lưu dữ liệu.";
        return new StopOutcome(ProcessExited: true, GracefulSaveCommitted: false, FailureReason: honestMessage, WasForceKilled: ranForceKill);
    }

    private (bool Ok, string? Error) StopDatabase(string mode)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(this.PostgresTool("pg_ctl"), ["stop", "-D", this.DatabaseDirectory, "-m", mode, "-w", "-t", "10"])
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

            if (!process.WaitForExit(15_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                var msg = "pg_ctl stop timed out after 15s while stopping PostgreSQL.";
                this.LastError = msg;
                logger.LogWarning("{Message}", msg);
                return (false, msg);
            }

            var stdout = process.StandardOutput.ReadToEnd().Trim();
            var stderr = process.StandardError.ReadToEnd().Trim();
            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrEmpty(stderr) ? stdout : stderr;
                var msg = string.IsNullOrEmpty(detail)
                    ? $"pg_ctl stop failed with exit code {process.ExitCode}."
                    : $"pg_ctl stop failed with exit code {process.ExitCode}: {detail}";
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

    // A game server of this folder that's still running from an earlier start (its window was closed
    // hard, or the computer slept): stopped, so this start can go on.
    private async Task StopLeftoverServerAsync(CancellationToken cancellationToken)
    {
        await this.StopLeftoverPidFileAsync(this.ServerPidFile, options.ConnectServerPort, "Season 6.3", cancellationToken).ConfigureAwait(false);
        foreach (var secondary in this._secondary)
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
        LaunchProgressReporter? progress = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (this.CheckStartBlockedError() is { } blockedErr)
            {
                this.LastError = blockedErr;
                logger.LogWarning("{Message}", blockedErr);
                return (false, blockedErr);
            }

            this.MarkLifecycleActive();
            this.IsLaunching = true;
            this.LastError = null;
            this._lastPrimaryError = null;
            Interlocked.Exchange(ref this._launchStartedTicks, DateTime.UtcNow.Ticks);
            this._stage = (int)StartupStage.Starting;
            logger.LogInformation("HNMO is starting. Please wait; the first start can take several minutes.");
            Directory.CreateDirectory(this.LogDirectory);
            var firstStart = !File.Exists(Path.Combine(this.DatabaseDirectory, "PG_VERSION"));
            progress = new LaunchProgressReporter(Console.Out, InteractiveConsole, record: line => logger.LogInformation(LauncherConsoleLoggerProvider.ProgressEvent, "{Progress}", line));
            ActiveProgress = progress;
            progress.Begin(firstStart);
            this._progress = progress;
            progress.SetPhase(LaunchPhase.Preparing, "Preparing");
            await this.StopLeftoverServerAsync(cancellationToken).ConfigureAwait(false);
            var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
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

            await this.EnsureDatabaseRunningUnlockedAsync(cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._stopped) != 0)
            {
                await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                return (false, "Cancelled because a stop was requested.");
            }

            progress.SetPhase(LaunchPhase.StartingServer, "Setting up the game server");
            logger.LogInformation("The game server is starting. The first start sets up the save game and takes a few minutes; this window stays open.");
            var (primaryStarted, primaryErr) = await this.StartPrimaryUnlockedAsync(cancellationToken, progress).ConfigureAwait(false);
            if (!primaryStarted)
            {
                if (cancellationToken.IsCancellationRequested || this._intentionalStop || Volatile.Read(ref this._stopped) != 0)
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    return (false, primaryErr ?? "Cancelled because a stop was requested.");
                }

                throw new InvalidOperationException(primaryErr ?? "Season 6.3 failed to start.");
            }

            progress.SetPhase(LaunchPhase.WaitingPorts, "Opening the connect server and the other ports");
            var enabledSecondaries = this._secondary.Where(s => s.Enabled()).ToList();
            if (enabledSecondaries.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref this._stopped) != 0)
                {
                    await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
                    return (false, "Cancelled because a stop was requested.");
                }

                await Task.WhenAll(enabledSecondaries.Select(s => this.StartSecondaryUnlockedAsync(s, cancellationToken))).ConfigureAwait(false);
            }

            // "Ready" means a web player gets in: Season 6.3's server list and game servers' greetings through /relay
            // (RealmReadiness), with a deadline. When the web way still fails then, the start isn't "failed" (desktop
            // players can play, and a taken bridge port is bound again as soon as it is free), but it is said loudly
            // and /api/readiness, /api/control/status and the control page show which endpoint fails.
            if (this.WebReadiness is { } readiness)
            {
                progress.SetPhase(LaunchPhase.WaitingPorts, "Checking that the web game can connect");
                var web = await readiness.WaitReadyAsync(HnmoSeasonInstance.SeasonSix, WebReadyTimeout, cancellationToken).ConfigureAwait(false);
                this.WebIssue = web.WebReady ? null : web.Reason;
                if (!web.WebReady)
                {
                    logger.LogError("The game server runs, but web players can't connect yet ({State}): {Reason}. Desktop players can play. See /api/readiness.", web.State, web.Reason);
                }
            }

            progress.Complete(this.WebIssue is null ? "HNMO is ready" : "HNMO is running; the web game can't connect yet");
            ActiveProgress = null;
            this._progress = null;
            this._stage = (int)StartupStage.Ready;
            logger.LogInformation("HNMO is ready. Play: {Play}  Control: http://localhost:{WebPort}/control  Admin panel: {Admin} (this computer only)", options.OpenBrowserUrl, options.WebPort, this.PrimaryAdminUrl());
            var controlUrl = $"http://localhost:{options.WebPort}/control";
            var firstRun = !File.Exists(Path.Combine(this.SaveFullPath, "setup-complete.json"));
            var target = firstRun ? controlUrl : options.OpenBrowserUrl;
            // The starting page is open already and goes on by itself (the first run to the control page): no second tab.
            // Only when the early attempt found no browser is another one tried here, with the final address.
            // A start the person asked for later (the control page's Start, a crash restart) opens nothing: they are in a browser already.
            var opened = !openControlOnFailure || await this.EarlyOpenSucceededAsync().ConfigureAwait(false) || OpenBrowser(firstRun ? this.WithHostSecret(target) : target, logger);
            // The last lines of the window: the exact addresses, whether or not a browser opened by itself.
            foreach (var line in ReadyLines(firstRun, controlUrl, options.OpenBrowserUrl, this.PrimaryAdminUrl(), opened))
            {
                Console.WriteLine(line);
                logger.LogInformation(LauncherConsoleLoggerProvider.ProgressEvent, "{Line}", line);
            }

            return (true, null);
        }
        catch (OperationCanceledException) when (this._intentionalStop || cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("HNMO launch cancelled because a stop was requested.");
            this._stage = (int)StartupStage.Idle;
            await this.StopNowUnlockedAsync(stopDatabase: true, forRestart: false, CancellationToken.None).ConfigureAwait(false);
            return (false, "Cancelled because a stop was requested.");
        }
        catch (Exception ex)
        {
            this.LastError = ex.Message;
            this._lastPrimaryError = ex.Message;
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

            return (false, ex.Message);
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

    private async Task<(bool Ok, string? Error)> StartPrimaryUnlockedAsync(CancellationToken cancellationToken, LaunchProgressReporter? progress = null)
    {
        if (this._server is { HasExited: false })
        {
            return (true, null);
        }

        if (this.CheckStartBlockedError() is { } blockedErr)
        {
            this._lastPrimaryError = blockedErr;
            this.LastError = blockedErr;
            logger.LogWarning("{Message}", blockedErr);
            return (false, blockedErr);
        }

        CancellationTokenSource linked;
        lock (this._cancelGate)
        {
            if (this._allCancelWaiters > 0 || this._primaryCancelWaiters > 0)
            {
                const string CancelledMsg = "Season 6.3 start cancelled because a stop was requested.";
                this._downReason = "stopped";
                this._lastPrimaryError = CancelledMsg;
                return (false, CancelledMsg);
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
                var connectPort = LoadLiveHostSettings(options)?.ConnectServerPort ?? options.ConnectServerPort;
                await this.StopLeftoverPidFileAsync(this.ServerPidFile, connectPort, "Season 6.3", linked.Token).ConfigureAwait(false);
                if (await IsPortOpenAsync(connectPort, linked.Token).ConfigureAwait(false))
                {
                    var owner = PortOwner.Describe(connectPort);
                    var msg =
                        $"Another program uses port {connectPort}"
                        + (owner is null ? " (another HNMO folder, or a game server started by hand)" : $": {owner}")
                        + ". Close it (Task Manager: \".NET Host\" / \"dotnet\" / \"HNMO\"), or restart the computer, then press Start on the control page.";
                    this._lastPrimaryError = msg;
                    this._downReason = "port-in-use";
                    return (false, msg);
                }

                var adminUrl = this.PrimaryAdminUrl();
                var adminPort = Uri.TryCreate(adminUrl, UriKind.Absolute, out var adminUri) ? adminUri.Port : 0;
                if (adminPort > 0 && await IsPortOpenAsync(adminPort, linked.Token).ConfigureAwait(false))
                {
                    var owner = PortOwner.Describe(adminPort);
                    var msg = $"Another program uses port {adminPort}{(owner is null ? string.Empty : $": {owner}")} (Season 6.3 admin panel).";
                    this._lastPrimaryError = msg;
                    this._downReason = "port-in-use";
                    return (false, msg);
                }

                this._primaryIntentionalStop = false;
                this._serverZeroExitCount = 0;
                this._downReason = null;
                this._lastPrimaryError = null;
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "starting");

                generation = Interlocked.Increment(ref this._serverGeneration);
                startedProc = this.StartServerUnlocked(generation, adminUrl, progress);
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
                    throw new InvalidOperationException($"Season 6.3 exited unexpectedly during startup (exit code {startedProc.ExitCode}).");
                }

                return (true, null);
            }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
            {
                if (generation != 0)
                {
                    this.CleanupAbortedPrimaryStart(startedProc, generation);
                }

                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                var cancelledByStop = ex is OperationCanceledException;
                var msg = cancelledByStop
                    ? "Season 6.3 start cancelled because a stop was requested."
                    : ex.Message;
                this._downReason = cancelledByStop ? "stopped" : "failed";
                this._lastPrimaryError = msg;
                this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, cancelledByStop ? "stopped" : "failed");
                logger.LogWarning("Season 6.3 didn't start cleanly: {Message}", msg);
                return (false, msg);
            }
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

    private Process StartServerUnlocked(long generation, string adminUrl, LaunchProgressReporter? launchProgress)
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

        start.Environment["ASPNETCORE_URLS"] = adminUrl;
        start.Environment[HostSettingsStore.LauncherWebPortVariableName] = options.WebPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (this._databaseMaxConnections is { } maxConnections)
        {
            // The pools of the server program fit the connections PostgreSQL runs with (DatabaseConnectionLimits).
            start.Environment[DatabaseConnectionLimits.MaxConnectionsVariableName] = maxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        start.Environment["DB_ADMIN_PW"] = options.DatabasePassword;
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

        if (!string.IsNullOrWhiteSpace(options.SettingsFilePath))
        {
            start.Environment[HostSettingsStore.EnvironmentVariableName] = options.SettingsFilePath;
        }

        this._serverShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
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
            this.WebReadiness?.Reset(HnmoSeasonInstance.SeasonSix, "the game server stopped");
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
        if (!secondary.Enabled())
        {
            return (false, $"{secondary.Name} is disabled.");
        }

        if (secondary.Process is { HasExited: false })
        {
            return (true, null);
        }

        if (this.CheckStartBlockedError() is { } blockedErr)
        {
            secondary.LastError = blockedErr;
            logger.LogWarning("{Message}", blockedErr);
            return (false, blockedErr);
        }

        if (secondary.Season == HnmoSeasonInstance.SeasonNine && !options.SeasonNineDataAvailable)
        {
            var err = "Season 9 data pack (Data_S9) is not installed in this folder; Season 9 cannot start.";
            secondary.DownReason = "missing-data";
            secondary.LastError = err;
            logger.LogWarning("{Message}", err);
            return (false, err);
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
                return (false, errMsg);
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
                await this.StopLeftoverPidFileAsync(this.SecondaryPidFile(secondary.Season), port, secondary.Name, linked.Token).ConfigureAwait(false);
                if (await IsPortOpenAsync(port, linked.Token).ConfigureAwait(false))
                {
                    var msg = $"{secondary.Name} isn't started: another program uses port {port}.";
                    secondary.DownReason = "port-in-use";
                    secondary.LastError = msg;
                    logger.LogWarning("{Message}", msg);
                    return (false, msg);
                }

                if (adminPort > 0 && await IsPortOpenAsync(adminPort, linked.Token).ConfigureAwait(false))
                {
                    var msg = $"{secondary.Name} isn't started: another program uses port {adminPort}.";
                    secondary.DownReason = "port-in-use";
                    secondary.LastError = msg;
                    logger.LogWarning("{Message}", msg);
                    return (false, msg);
                }

                await this.EnsureDatabaseRunningUnlockedAsync(linked.Token).ConfigureAwait(false);
                if (this._databaseStarted)
                {
                    // A fresh save folder has only Season 6.3's database: make the season's own (hnmo_s9, hnmo_arena) too,
                    // so its first probes find it. The server would create it as well (PostgresBootstrap).
                    await this.EnsureDatabaseExistsAsync(SeasonDatabaseName(secondary.Season), linked.Token).ConfigureAwait(false);
                }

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

                secondary.ShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                start.Environment["HNMO_SHUTDOWN_TOKEN"] = secondary.ShutdownToken;
                secondary.IntentionalStop = false;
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
                await WaitForPortAsync(port, SecondaryStartTimeout, linked.Token, secExited).ConfigureAwait(false);
                if (adminPort > 0)
                {
                    await WaitForPortAsync(adminPort, SecondaryStartTimeout, linked.Token, secExited).ConfigureAwait(false);
                }

                if (procRef.HasExited)
                {
                    throw new InvalidOperationException($"{secondary.Name} exited unexpectedly during startup (exit code {procRef.ExitCode}).");
                }

                logger.LogInformation("{Name} is starting (connect server {Port}, admin panel {Admin}). Its first start sets up its save and takes a few minutes.", secondary.Name, port, adminUrl);
                return (true, null);
            }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
            {
                this.CleanupAbortedSecondaryStart(secondary, spawnedProcess, generation);
                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                var cancelledByStop = ex is OperationCanceledException;
                var errMsg = cancelledByStop
                    ? $"{secondary.Name} start cancelled because a stop was requested."
                    : ex.Message;
                secondary.DownReason = cancelledByStop ? "stopped" : "failed";
                secondary.LastError = errMsg;
                this.WebReadiness?.Reset(secondary.Season, cancelledByStop ? "stopped" : "failed");
                logger.LogError(ex, "{Name} couldn't start; Season 6.3 runs on.", secondary.Name);
                return (false, errMsg);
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

    private async Task HandleUnexpectedServerExitAsync(Process exitedProcess, long generation, int exitCode)
    {
        try
        {
            if (Volatile.Read(ref this._serverGeneration) != generation || !ReferenceEquals(this._server, exitedProcess))
            {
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
            logger.LogWarning("Season 6.3 stopped unexpectedly (exit code {ExitCode}; reason: {Why}).", exitCode, why);

            var decision = CrashWatchPolicy.Evaluate(settings, exitCode, intentionalStop: false, priorTimes, now);
            var shouldSelfHealZeroExit = false;
            var selfHealDelaySeconds = decision.DelaySeconds;
            if (!decision.IsCrash)
            {
                var attempt = Interlocked.Increment(ref this._serverZeroExitCount);
                var maxRestarts = Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60);
                shouldSelfHealZeroExit = !this._intentionalStop && !this._primaryIntentionalStop && !this._serverRestarting && Volatile.Read(ref this._stopped) == 0 && attempt <= maxRestarts;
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
            this._lastPrimaryError = incident.SummaryEn;
            await this.SendCrashWebhookAsync(settings, incident).ConfigureAwait(false);

            if ((decision.ShouldRestart || shouldSelfHealZeroExit) && !this.IsRestoreInProgress && !this._intentionalStop && !this._primaryIntentionalStop && !this._serverRestarting && Volatile.Read(ref this._stopped) == 0)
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

                await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (this.CheckStartBlockedError() is null
                        && Volatile.Read(ref this._serverGeneration) == generation
                        && ReferenceEquals(this._server, exitedProcess)
                        && !this._intentionalStop
                        && !this._primaryIntentionalStop
                        && !this._serverRestarting
                        && Volatile.Read(ref this._stopped) == 0
                        && this._server is not { HasExited: false })
                    {
                        await this.LaunchUnlockedAsync(this._shutdownCts.Token).ConfigureAwait(false);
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

    private async Task RestartSecondaryAsync(SecondaryProgram secondary, Process exitedProcess, long generation)
    {
        if (this.IsRestoreInProgress)
        {
            return;
        }

        try
        {
            await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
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

                await this.StartSecondaryUnlockedAsync(secondary, CancellationToken.None).ConfigureAwait(false);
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

    private async Task HandleUnexpectedSecondaryExitAsync(SecondaryProgram secondary, Process exitedProcess, long generation, int exitCode)
    {
        try
        {
            if (Interlocked.Read(ref secondary.Generation) != generation || !ReferenceEquals(secondary.Process, exitedProcess))
            {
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

            var decision = CrashWatchPolicy.Evaluate(settings, exitCode, intentionalStop: false, priorTimes, now);
            var shouldSelfHealZeroExit = false;
            var selfHealDelaySeconds = decision.DelaySeconds;
            if (!decision.IsCrash)
            {
                var attempt = Interlocked.Increment(ref secondary.ZeroExitCount);
                var maxRestarts = Math.Clamp(settings.MaxCrashRestartsPerHour, 1, 60);
                shouldSelfHealZeroExit = !this._intentionalStop && Volatile.Read(ref this._stopped) == 0 && !secondary.IntentionalStop && !secondary.Restarting && secondary.Enabled() && attempt <= maxRestarts;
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
            secondary.LastError = incident.SummaryEn;
            await this.SendCrashWebhookAsync(settings, incident).ConfigureAwait(false);

            if ((decision.ShouldRestart || shouldSelfHealZeroExit) && !this.IsRestoreInProgress && !this._intentionalStop && Volatile.Read(ref this._stopped) == 0 && !secondary.IntentionalStop && !secondary.Restarting)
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

                await this.RestartSecondaryAsync(secondary, exitedProcess, generation).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception inside crash watch handler for {Name}.", secondary.Name);
        }
    }

    private async Task SendCrashWebhookAsync(MaintenanceSettings settings, CrashIncident incident)
    {
        if (string.IsNullOrWhiteSpace(settings.CrashDiscordWebhookUrl)
            || !Uri.TryCreate(settings.CrashDiscordWebhookUrl.Trim(), UriKind.Absolute, out var webhookUri)
            || !string.Equals(webhookUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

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

    private static async Task<string> RunPsqlAsync(string psqlPath, int port, string password, string database, string[] args, CancellationToken cancellationToken)
    {
        var psi = CreatePsqlStartInfo(psqlPath, port, password, database, redirectStdin: false);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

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

    private static async Task RunPsqlWithStdinAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        Func<Stream, CancellationToken, Task> writeInputAsync,
        CancellationToken cancellationToken)
    {
        var psi = CreatePsqlStartInfo(psqlPath, port, password, database, redirectStdin: true);
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("ON_ERROR_STOP=1");
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("psql could not start.");
        var output = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = proc.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await writeInputAsync(proc.StandardInput.BaseStream, cancellationToken).ConfigureAwait(false);
            await proc.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // psql may exit early on syntax/connection error; ExitCode handling below surfaces stderr.
        }
        finally
        {
            try { proc.StandardInput.Close(); } catch { }
        }

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var outText = await output.ConfigureAwait(false);
        var errText = await error.ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"psql failed: {errText}{outText}");
        }
    }

    private static ProcessStartInfo CreatePsqlStartInfo(string psqlPath, int port, string password, string database, bool redirectStdin)
    {
        var psi = new ProcessStartInfo(psqlPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = redirectStdin,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(database);
        psi.Environment["PGPASSWORD"] = password;
        return psi;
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

    internal static async Task<bool> IsPortOpenAsync(int port, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(TimeSpan.FromMilliseconds(500));
            await client.ConnectAsync("127.0.0.1", port, attemptCts.Token).ConfigureAwait(false);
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

            try
            {
                using var client = new TcpClient();
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptCts.CancelAfter(TimeSpan.FromMilliseconds(500));
                await client.ConnectAsync("127.0.0.1", port, attemptCts.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken).ConfigureAwait(false);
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

    public long Generation;

    public RollingLogWriter? Log { get; set; }

    public volatile bool IntentionalStop;

    public volatile bool Restarting;

    public long StartedAtTicks;

    public int ZeroExitCount;

    public volatile string? DownReason;

    public volatile string? LastError;

    public string? ShutdownToken { get; set; }

    public object CancelGate { get; } = new();

    public int CancelWaiters;

    public CancellationTokenSource StopCts { get; set; } = new();
}

internal readonly record struct StopOutcome(bool ProcessExited, bool GracefulSaveCommitted, string? FailureReason, bool WasForceKilled = false);

internal sealed record StopAllReport(
    bool Ok,
    bool AllRealmsExited,
    bool DatabaseStoppedOk,
    IReadOnlyList<string> ForceKilledRealms,
    string? Error,
    bool RealmsSaved = true);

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
    DateTimeOffset CompletedUtc);

internal sealed record RestoreExecutionOutcome(
    bool Ok,
    bool DbRestored,
    int StatusCode,
    string? ErrorKey,
    string? Error);

internal sealed record ControlOperationResult(
    string OperationId,
    string Action,
    string? Season,
    string State,
    bool Ok,
    string? Error,
    DateTimeOffset StartedUtc,
    DateTimeOffset? CompletedUtc);

internal sealed class ControlOperationState(string operationId, string action, string? season)
{
    private readonly object _gate = new();
    private string _state = "accepted";
    private bool _ok;
    private string? _error;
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

    public void Complete(bool ok, string? error)
    {
        lock (this._gate)
        {
            var now = DateTimeOffset.UtcNow;
            this._state = ok ? "done" : "failed";
            this._ok = ok;
            this._error = ok ? null : error;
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
                this._completedUtc);
        }
    }
}
