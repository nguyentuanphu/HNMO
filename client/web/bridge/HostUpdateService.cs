// The host update flow's runner in the launcher (decisions: HostUpdatePlanner.cs). It reads the static latest file once
// a day (spread per server, N134), keeps the schedule in save/updates/host-update.json (left out of save backups, like all of save/updates, so a
// rollback's restore keeps it), asks the update check (with the licence) and downloads the update before anything is
// said in the game, then sends the in-game countdown through the admin panel of each game server program, and at its
// end saves the players and starts the existing updater (backup, apply). Each step is written to save/logs/update.log
// (stamped in the host's timezone), the launcher log and the admin panel's activity log.
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>What the host update flow does outside its state (the updater, the game servers, the logs).</summary>
internal interface IHostUpdateActions
{
    /// <summary>Gets the installed version.</summary>
    string CurrentVersion { get; }

    /// <summary>Gets a value indicating whether the updater is downloading or installing right now.</summary>
    bool UpdaterBusy { get; }

    /// <summary>Gets the updater's last result when it was a failure or a rollback (save/updates/last.json).</summary>
    /// <returns>The message, or <c>null</c>.</returns>
    string? LastInstallProblem();

    /// <summary>Tells the players in every game server program; optionally saves them.</summary>
    /// <param name="minutesLeft">The minutes left; 0 = now.</param>
    /// <param name="savePlayers">Whether to save every player.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>A task.</returns>
    Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken);

    /// <summary>Writes a step to the update log, the launcher log and the admin panel's activity log.</summary>
    /// <param name="text">The line.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>A task.</returns>
    Task LogAsync(string text, CancellationToken cancellationToken);

    /// <summary>Asks the update check (with the licence) and downloads the update; nothing stops, nothing is said in the game.</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>ok (downloaded and checked), refused, not-yet, busy or failed.</returns>
    Task<HostUpdateOutcome> PrepareAsync(CancellationToken cancellationToken);

    /// <summary>Saves the players and starts the updater (backup, then the install; HNMO stops).</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>ok (started), refused, not-yet, busy or failed.</returns>
    Task<HostUpdateOutcome> InstallAsync(CancellationToken cancellationToken);
}

/// <summary>What the banners, the popup and the tray show (GET /api/control/host-update).</summary>
internal sealed record HostUpdateView(
    string Current,
    string? Latest,
    string? ReleaseDate,
    string? NotesEn,
    string? NotesVi,
    string Phase,
    bool Banner,
    bool Popup,
    DateTime? ScheduledUtc,
    string? ScheduledLocal,
    string? DeadlineLocal,
    string TimeZone,
    string QuietTime,
    int Attempts,
    int MaxAttempts,
    string? LastError,
    DateTime? LastCheckUtc,
    string? LastCheckProblem,
    bool StandaloneSharedHostMode = false,
    bool IsZeroSeasonSharedHost = false,
    bool TestVersion = false);

/// <summary>Runs the host update flow in the launcher.</summary>
internal sealed class HostUpdateService
{
    /// <summary>The state file, inside save/updates.</summary>
    public const string StateFileName = "host-update.json";

    private readonly string _saveDir;
    private readonly IHostUpdateActions _actions;
    private readonly Func<CancellationToken, Task<(LatestRelease? Release, string? Problem)>> _readLatest;
    private readonly Func<(TimeOnly Quiet, TimeZoneInfo Zone)> _settings;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Func<(bool StandaloneSharedHostMode, bool HasPlayableRealms)>? _topology;
    private readonly Func<CancellationToken, Task<(LatestRelease? Release, string? Problem, bool HubAnswered)>>? _readTrial;
    private readonly TimeSpan _dailyOffset;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _started;

    /// <summary>Initializes a new instance of the <see cref="HostUpdateService"/> class.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="actions">The updater, the game servers and the logs.</param>
    /// <param name="readLatest">Reads and checks the latest file.</param>
    /// <param name="settings">The host's quiet time and timezone, read at each step (the host may change them).</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="topology">Optional resolver for Shared Host mode and whether any playable realm is enabled.</param>
    public HostUpdateService(
        string saveDir,
        IHostUpdateActions actions,
        Func<CancellationToken, Task<(LatestRelease? Release, string? Problem)>> readLatest,
        Func<(TimeOnly Quiet, TimeZoneInfo Zone)> settings,
        TimeProvider time,
        ILogger logger,
        Func<(bool StandaloneSharedHostMode, bool HasPlayableRealms)>? topology = null,
        Func<CancellationToken, Task<(LatestRelease? Release, string? Problem, bool HubAnswered)>>? readTrial = null)
    {
        this._saveDir = saveDir;
        this._actions = actions;
        this._readLatest = readLatest;
        this._settings = settings;
        this._time = time;
        this._logger = logger;
        this._topology = topology;
        this._readTrial = readTrial;
        this._dailyOffset = HostUpdatePlanner.DailyOffset($"{Path.GetFullPath(saveDir)}|{Environment.MachineName}");
    }

    /// <summary>Gets the state file's path.</summary>
    public string StatePath => Path.Combine(this._saveDir, "updates", StateFileName);

    /// <summary>Reads a state file; a missing or broken one is a new state.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The state.</returns>
    public static HostUpdateState Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var state = JsonSerializer.Deserialize<HostUpdateState>(File.ReadAllBytes(path), HostUpdatePlanner.Json);
                if (state is { Format: HostUpdateState.CurrentFormat })
                {
                    return state;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // a broken file starts again: the next check finds the version again
        }

        return new HostUpdateState();
    }

    /// <summary>Writes the state file whole (temporary file, flush, move).</summary>
    /// <param name="path">The path.</param>
    /// <param name="state">The state.</param>
    public static void Save(string path, HostUpdateState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state, HostUpdatePlanner.Json);
            stream.Flush(true);
        }

        File.Move(temp, path, true);
    }

    /// <summary>The view for the banners, the popup and the tray.</summary>
    /// <returns>The view.</returns>
    public HostUpdateView View()
    {
        this._gate.Wait();
        HostUpdateState state;
        try
        {
            state = Load(this.StatePath);
        }
        finally
        {
            this._gate.Release();
        }

        var (quiet, zone) = this._settings();
        var (sharedMode, hasPlayableRealms) = this.ResolveTopology();
        var current = this._actions.CurrentVersion;
        string? Local(DateTime? utc) => utc is { } value ? HostUpdatePlanner.FormatLocal(value, zone) : null;
        return new HostUpdateView(
            current,
            state.LatestVersion,
            state.ReleaseDate,
            state.NotesEn,
            state.NotesVi,
            state.Phase,
            HostUpdatePlanner.ShowsBanner(state, current),
            HostUpdatePlanner.ShouldShowPopup(state, current),
            state.ScheduledUtc,
            Local(state.ScheduledUtc),
            Local(state.DeadlineUtc),
            HostUpdatePlanner.ZoneName(zone),
            quiet.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            state.Attempts,
            HostUpdatePlanner.MaxAttempts,
            state.LastError,
            state.LastCheckUtc,
            state.LastCheckProblem,
            sharedMode,
            sharedMode && !hasPlayableRealms,
            state.TestVersion);
    }

    private (bool StandaloneSharedHostMode, bool HasPlayableRealms) ResolveTopology()
        => this._topology?.Invoke() ?? (false, true);

    /// <summary>Notes that the admin panel showed its one-time popup for a version.</summary>
    /// <param name="version">The version shown.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>Whether it was noted.</returns>
    public async Task<bool> PopupShownAsync(string? version, CancellationToken cancellationToken)
    {
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = Load(this.StatePath);
            var next = HostUpdatePlanner.PopupShown(state, version);
            if (next == state)
            {
                return false;
            }

            Save(this.StatePath, next);
            return true;
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>The host asks to try a refused or failed update again (at the next quiet time).</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>A task.</returns>
    public async Task RetryAsync(CancellationToken cancellationToken)
    {
        await this.MutateAsync((state, now, quiet, zone, actions) => HostUpdatePlanner.Retry(state, now, quiet, zone, actions), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Clears any pending update offer/banner when the hub pauses auto-updates (<c>available: false</c>).</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>A task.</returns>
    public async Task ClearPausedOfferAsync(CancellationToken cancellationToken)
    {
        await this.MutateAsync((state, now, _, _, actions) => HostUpdatePlanner.ClearIfPaused(state, now, actions), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts the loop in the background (once).</summary>
    /// <param name="interval">The time between two steps.</param>
    /// <param name="stopping">Ends the loop.</param>
    public void Start(TimeSpan interval, CancellationToken stopping)
    {
        if (Interlocked.Exchange(ref this._started, 1) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            var atStart = true;
            while (!stopping.IsCancellationRequested)
            {
                try
                {
                    await this.TickAsync(atStart, stopping).ConfigureAwait(false);
                    atStart = false;
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    this._logger.LogWarning(ex, "Host update: a step failed; it is tried again.");
                }

                try
                {
                    await Task.Delay(interval, stopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
    }

    /// <summary>One step: read the latest file when due, then do what the planner says.</summary>
    /// <param name="atStart">Whether HNMO has just started.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>A task.</returns>
    public async Task TickAsync(bool atStart, CancellationToken cancellationToken)
    {
        var state = Load(this.StatePath);
        var checkNowUtc = this._time.GetUtcNow().UtcDateTime;
        if (HostUpdatePlanner.IsCheckDue(state, checkNowUtc, this._dailyOffset))
        {
            // Daily check reads ONLY the static latest file (outside the lock; no Hub call).
            var (release, problem) = await this._readLatest(cancellationToken).ConfigureAwait(false);
            var dropWithdrawnTrial = false;
            var trialChecked = false;
            string? trialProblem = null;
            if (this._readTrial is not null
                && HostUpdatePlanner.IsTrialCheckDue(state, checkNowUtc)
                && TunnelEndpoints.ReadSignedHostReceipt(this._saveDir) is not null)
            {
                trialChecked = true;
                var (trialRelease, tProblem, hubAnswered) = await this._readTrial(cancellationToken).ConfigureAwait(false);
                if (tProblem is not null)
                {
                    // Keep the public release that was just read; only log the trial problem.
                    trialProblem = tProblem;
                    this._logger.LogWarning("Host update: the trial offer was refused ({Problem}); keeping the public release check.", tProblem);
                }
                else if (trialRelease is not null)
                {
                    release = trialRelease;
                    problem = null;
                }
                else if (hubAnswered)
                {
                    dropWithdrawnTrial = true;
                }
            }

            await this.MutateAsync(
                (s, now, quiet, zone, actions) =>
                {
                    if (trialChecked)
                    {
                        s = s with { LastTrialCheckUtc = now };
                    }

                    if (dropWithdrawnTrial)
                    {
                        s = HostUpdatePlanner.DropWithdrawnTrial(s, actions);
                    }

                    if (release is null)
                    {
                        var effectiveProblem = problem ?? trialProblem ?? "unknown";
                        this._logger.LogInformation("Host update: the latest file was not read ({Problem}); tried again later.", effectiveProblem);
                        return HostUpdatePlanner.CheckFailed(s, now, effectiveProblem);
                    }

                    return HostUpdatePlanner.Detected(s, release, this._actions.CurrentVersion, now, quiet, zone, actions);
                },
                cancellationToken).ConfigureAwait(false);
        }

        string? run = null;
        var (_, hasPlayableRealms) = this.ResolveTopology();
        await this.MutateAsync(
            (s, now, quiet, zone, actions) =>
            {
                var lastResult = s.Phase is HostUpdatePhases.Installing or HostUpdatePhases.Done ? this._actions.LastInstallProblem() : null;
                var next = HostUpdatePlanner.Step(s, now, this._actions.CurrentVersion, quiet, zone, atStart, lastResult, this._actions.UpdaterBusy, actions, hasPlayableRealms);
                run = actions.FirstOrDefault(a => a.Kind is HostUpdateAction.Install or HostUpdateAction.Prepare)?.Kind;
                return next;
            },
            cancellationToken).ConfigureAwait(false);

        if (run is null)
        {
            return;
        }

        // The state already says "preparing" or "installing" (saved), so a crash here is handled at the next start.
        var install = run == HostUpdateAction.Install;
        if (!install
            && this._readTrial is not null
            && TunnelEndpoints.ReadSignedHostReceipt(this._saveDir) is not null)
        {
            var beforePrepare = Load(this.StatePath);
            var nowBeforePrepare = this._time.GetUtcNow().UtcDateTime;
            if (beforePrepare.TestVersion
                && (beforePrepare.LastTrialCheckUtc is not { } lastTrial || nowBeforePrepare >= lastTrial + HostUpdatePlanner.CheckEvery))
            {
                var (trialRelease, tProblem, _) = await this._readTrial(cancellationToken).ConfigureAwait(false);
                var trialStillOffered = tProblem is null && trialRelease is not null;
                await this.MutateAsync(
                    (s, now, _, _, actions) =>
                    {
                        s = s with { LastTrialCheckUtc = now };
                        return trialStillOffered ? s : HostUpdatePlanner.DropWithdrawnTrial(s, actions);
                    },
                    cancellationToken).ConfigureAwait(false);
                if (!trialStillOffered)
                {
                    this._logger.LogWarning("Host update: scheduled trial was withdrawn or Hub did not answer before prepare ({Problem}); schedule dropped.", tProblem ?? "no-offer");
                    return;
                }
            }
        }

        HostUpdateOutcome result;
        try
        {
            result = install
                ? await this._actions.InstallAsync(cancellationToken).ConfigureAwait(false)
                : await this._actions.PrepareAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = HostUpdateOutcome.Failed(ex.Message);
        }

        await this.MutateAsync(
            (s, now, quiet, zone, actions) => HostUpdatePlanner.Outcome(s, now, install, result, this._actions.CurrentVersion, quiet, zone, actions),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task MutateAsync(Func<HostUpdateState, DateTime, TimeOnly, TimeZoneInfo, List<HostUpdateAction>, HostUpdateState> change, CancellationToken cancellationToken)
    {
        var actions = new List<HostUpdateAction>();
        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = Load(this.StatePath);
            var (quiet, zone) = this._settings();
            var next = change(state, this._time.GetUtcNow().UtcDateTime, quiet, zone, actions);
            if (next != state || !next.NoticesSent.SequenceEqual(state.NoticesSent))
            {
                Save(this.StatePath, next);
            }
        }
        finally
        {
            this._gate.Release();
        }

        foreach (var action in actions)
        {
            switch (action.Kind)
            {
                case HostUpdateAction.Log:
                    await this._actions.LogAsync(action.Text ?? string.Empty, cancellationToken).ConfigureAwait(false);
                    break;
                case HostUpdateAction.Notice:
                    await this._actions.LogAsync($"In-game notice: HNMO restarts for the update in {action.MinutesLeft} minute(s).", cancellationToken).ConfigureAwait(false);
                    await this._actions.NoticeAsync(action.MinutesLeft, savePlayers: action.MinutesLeft <= 1, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }
}

/// <summary>The real actions: the updater, the admin panels of the game server programs, the logs.</summary>
internal sealed class LauncherHostUpdateActions : IHostUpdateActions
{
    /// <summary>The admin panel endpoint of the in-game notice (HostSetupEndpoints.UpdateNoticePath).</summary>
    public const string NoticePath = "/api/host-setup/update-notice";

    private readonly HnmoUpdater _updater;
    private readonly string _saveDir;
    private readonly Func<IReadOnlyList<string>> _adminUrls;
    private readonly string _hostToken;
    private readonly HttpClient _http;
    private readonly Func<(bool Ok, string Message)> _startUpdate;
    private readonly Func<TimeZoneInfo> _zone;
    private readonly ILogger _logger;
    private readonly Func<IReadOnlyList<string>>? _realmNoticeUrls;
    private readonly Func<string?>? _primaryLogUrl;

    /// <summary>Initializes a new instance of the <see cref="LauncherHostUpdateActions"/> class.</summary>
    /// <param name="updater">The updater.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="adminUrls">The admin panels of the host stack (Shared Host or primary first).</param>
    /// <param name="hostToken">The host secret the admin panels check.</param>
    /// <param name="http">An HTTP client.</param>
    /// <param name="startUpdate">Starts the updater (the same as the Update button).</param>
    /// <param name="zone">The host's timezone (the update log's stamps).</param>
    /// <param name="logger">The logger.</param>
    /// <param name="realmNoticeUrls">Optional resolver returning only playable realm admin URLs in notice/save order.</param>
    /// <param name="primaryLogUrl">Optional resolver returning the primary/Shared Host admin URL for activity logging.</param>
    public LauncherHostUpdateActions(
        HnmoUpdater updater,
        string saveDir,
        Func<IReadOnlyList<string>> adminUrls,
        string hostToken,
        HttpClient http,
        Func<(bool Ok, string Message)> startUpdate,
        Func<TimeZoneInfo> zone,
        ILogger logger,
        Func<IReadOnlyList<string>>? realmNoticeUrls = null,
        Func<string?>? primaryLogUrl = null)
    {
        this._updater = updater;
        this._saveDir = saveDir;
        this._adminUrls = adminUrls;
        this._hostToken = hostToken;
        this._http = http;
        this._startUpdate = startUpdate;
        this._zone = zone;
        this._logger = logger;
        this._realmNoticeUrls = realmNoticeUrls;
        this._primaryLogUrl = primaryLogUrl;
    }

    /// <inheritdoc />
    public string CurrentVersion => this._updater.CurrentVersion;

    /// <inheritdoc />
    public bool UpdaterBusy => this._updater.IsBusy;

    /// <inheritdoc />
    public string? LastInstallProblem()
    {
        try
        {
            var updatesDir = Path.Combine(this._saveDir, "updates");
            var file = Path.Combine(updatesDir, "last.json");
            if (!File.Exists(file))
            {
                var journal = HNMO.Web.HostUpdateJournal.ReadJournal(updatesDir);
                return journal is not null && journal.Phase is HNMO.Web.HostUpdateJournalPhases.FailedPreSwap or HNMO.Web.HostUpdateJournalPhases.RolledBack or HNMO.Web.HostUpdateJournalPhases.PreSwap or HNMO.Web.HostUpdateJournalPhases.Verifying
                    ? journal.LastError ?? journal.Phase
                    : null;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            var root = document.RootElement;
            var state = root.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            return state is "failed" or "rolled-back" or "rolled_back" ? message ?? state : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken)
    {
        var targets = this._realmNoticeUrls?.Invoke() ?? this._adminUrls();
        foreach (var url in targets)
        {
            var (players, saved) = await this.PostAsync(url, new { minutesLeft, savePlayers }, cancellationToken).ConfigureAwait(false);
            if (players is not null)
            {
                this._logger.LogInformation("Host update: notice ({Minutes} min) sent to {Players} player(s) at {Url}{Saved}.", minutesLeft, players, url, savePlayers ? $", {saved} saved" : string.Empty);
            }
        }
    }

    /// <inheritdoc />
    public async Task LogAsync(string text, CancellationToken cancellationToken)
    {
        this._logger.LogInformation("Host update: {Text}", text);
        try
        {
            var log = Path.Combine(this._saveDir, "logs", "update.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            await File.AppendAllTextAsync(log, $"{Stamp(DateTimeOffset.UtcNow, this._zone())} Host update: {text}{Environment.NewLine}", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "Host update: could not write the update log.");
        }

        // The activity log of the pinned Shared Host (or of the primary season) admin panel; not reachable: the update log has it.
        var primary = this._primaryLogUrl?.Invoke() ?? this._adminUrls().FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(primary))
        {
            await this.PostAsync(primary, new { log = text }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A line's stamp in the update log: the host's time, with its offset (2026-12-14 04:00:00 +11:00).</summary>
    /// <param name="utc">The instant.</param>
    /// <param name="zone">The host's timezone.</param>
    /// <returns>The stamp.</returns>
    public static string Stamp(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("yyyy-MM-dd HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public async Task<HostUpdateOutcome> PrepareAsync(CancellationToken cancellationToken)
    {
        if (this._updater.IsBusy)
        {
            return HostUpdateOutcome.Busy("an update is already running");
        }

        if (await this.CheckOfferAsync(cancellationToken).ConfigureAwait(false) is { } problem)
        {
            return problem;
        }

        var (ok, message) = await this._updater.PrefetchAsync(cancellationToken).ConfigureAwait(false);
        return ok ? HostUpdateOutcome.Ok : this._updater.IsBusy ? HostUpdateOutcome.Busy(message) : HostUpdateOutcome.Failed(message);
    }

    /// <inheritdoc />
    public async Task<HostUpdateOutcome> InstallAsync(CancellationToken cancellationToken)
    {
        // The players are saved again (the 1-minute notice saved them too); the updater then backs the save game up
        // (database included) before it changes a file, and stopping HNMO saves every player once more.
        await this.NoticeAsync(0, savePlayers: true, cancellationToken).ConfigureAwait(false);
        if (this._updater.IsBusy)
        {
            return HostUpdateOutcome.Busy("an update is already running");
        }

        // The offer of the preparation is used; after a restart in the countdown it is asked again (the download stays).
        if (!this._updater.HasOffer && await this.CheckOfferAsync(cancellationToken).ConfigureAwait(false) is { } problem)
        {
            return problem;
        }

        var (ok, message) = this._startUpdate();
        return ok ? HostUpdateOutcome.Ok : this._updater.IsBusy ? HostUpdateOutcome.Busy(message) : HostUpdateOutcome.Failed(message);
    }

    /// <summary>Asks the update check; <c>null</c> when it offers the update, else what to make of it.</summary>
    private async Task<HostUpdateOutcome?> CheckOfferAsync(CancellationToken cancellationToken)
    {
        var status = await this._updater.StatusAsync(true, cancellationToken).ConfigureAwait(false);
        if (status.Available && this._updater.HasOffer)
        {
            return null;
        }

        var (kind, detail) = this._updater.LastCheck;
        return kind switch
        {
            "unreachable" => HostUpdateOutcome.Unreachable($"the update check can't be reached ({detail})"),
            "invalid" => HostUpdateOutcome.Refused(status.OfferProblem ?? detail ?? "the offered update was refused"),
            "refused" => HostUpdateOutcome.Refused(detail ?? "refused"),
            "paused" => HostUpdateOutcome.Paused(detail ?? "auto-updates are paused by the hub"),
            _ => HostUpdateOutcome.NotYet("the update check offers no newer version for this server yet"),
        };
    }

    private async Task<(int? Players, int? Saved)> PostAsync(string adminUrl, object body, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Post, adminUrl.TrimEnd('/') + NoticePath) { Content = JsonContent.Create(body) };
            if (this._hostToken.Length > 0)
            {
                request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, this._hostToken);
            }

            using var response = await this._http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (null, null);
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            var root = document.RootElement;
            int? Number(string name) => root.TryGetProperty(name, out var value) && value.TryGetInt32(out var n) ? n : null;
            return (Number("players"), Number("saved"));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return (null, null); // that program doesn't run (Season 9 or the Arena off, or still starting)
        }
    }
}
