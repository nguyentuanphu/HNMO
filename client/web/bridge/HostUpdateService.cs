// The host update flow's runner in the launcher (decisions: HostUpdatePlanner.cs). It reads the static latest file once
// a week, keeps the schedule in save/updates/host-update.json (left out of save backups, like all of save/updates, so a
// rollback's restore keeps it), sends the in-game countdown through the admin panel of each game server program, and at
// the quiet time saves the players and asks the existing updater (update-check with the licence, download, backup,
// apply). Each step is written to save/logs/update.log, the launcher log and the admin panel's activity log.
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>What the host update flow does outside its state (the updater, the game servers, the logs).</summary>
internal interface IHostUpdateActions
{
    /// <summary>Gets the installed version.</summary>
    string CurrentVersion { get; }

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

    /// <summary>Asks the update check (with the licence) and starts the updater.</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>Started; or refused by the update check (and why); or not started (and why).</returns>
    Task<(bool Started, bool Refused, string? Reason)> InstallAsync(CancellationToken cancellationToken);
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
    string? LastCheckProblem);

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
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _started;

    /// <summary>Initializes a new instance of the <see cref="HostUpdateService"/> class.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="actions">The updater, the game servers and the logs.</param>
    /// <param name="readLatest">Reads and checks the latest file.</param>
    /// <param name="settings">The host's quiet time and timezone, read at each step (the host may change them).</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public HostUpdateService(
        string saveDir,
        IHostUpdateActions actions,
        Func<CancellationToken, Task<(LatestRelease? Release, string? Problem)>> readLatest,
        Func<(TimeOnly Quiet, TimeZoneInfo Zone)> settings,
        TimeProvider time,
        ILogger logger)
    {
        this._saveDir = saveDir;
        this._actions = actions;
        this._readLatest = readLatest;
        this._settings = settings;
        this._time = time;
        this._logger = logger;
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
        var state = Load(this.StatePath);
        var (quiet, zone) = this._settings();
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
            state.LastCheckProblem);
    }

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

    /// <summary>Starts the loop in the background (once).</summary>
    /// <param name="interval">The time between two steps.</param>
    /// <param name="stopping">Ends the loop.</param>
    public void Start(TimeSpan interval, CancellationToken stopping)
    {
        if (this._started)
        {
            return;
        }

        this._started = true;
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
        if (HostUpdatePlanner.IsCheckDue(state, this._time.GetUtcNow().UtcDateTime))
        {
            // Read outside the lock (a slow network never holds the endpoints).
            var (release, problem) = await this._readLatest(cancellationToken).ConfigureAwait(false);
            await this.MutateAsync(
                (s, now, quiet, zone, actions) =>
                {
                    if (release is null)
                    {
                        this._logger.LogInformation("Host update: the latest file was not read ({Problem}); tried again later.", problem);
                        return HostUpdatePlanner.CheckFailed(s, now, problem ?? "unknown");
                    }

                    return HostUpdatePlanner.Detected(s, release, this._actions.CurrentVersion, now, quiet, zone, actions);
                },
                cancellationToken).ConfigureAwait(false);
        }

        var install = false;
        await this.MutateAsync(
            (s, now, quiet, zone, actions) =>
            {
                var next = HostUpdatePlanner.Step(s, now, this._actions.CurrentVersion, quiet, zone, atStart, s.Phase == HostUpdatePhases.Installing ? this._actions.LastInstallProblem() : null, actions);
                install = actions.Any(a => a.Kind == HostUpdateAction.Install);
                return next;
            },
            cancellationToken).ConfigureAwait(false);

        if (!install)
        {
            return;
        }

        // The install: the state already says "installing" (saved), so a crash here is a failed try at the next start.
        (bool Started, bool Refused, string? Reason) result;
        try
        {
            result = await this._actions.InstallAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = (false, false, ex.Message);
        }

        if (result.Started)
        {
            return;
        }

        await this.MutateAsync(
            (s, now, quiet, zone, actions) => result.Refused
                ? HostUpdatePlanner.Refused(s, now, result.Reason ?? "refused", actions)
                : HostUpdatePlanner.InstallDidNotStart(s, now, result.Reason ?? "unknown", quiet, zone, actions),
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
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="LauncherHostUpdateActions"/> class.</summary>
    /// <param name="updater">The updater.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="adminUrls">The admin panels of the game server programs (Season 6.3 first).</param>
    /// <param name="hostToken">The host secret the admin panels check.</param>
    /// <param name="http">An HTTP client.</param>
    /// <param name="startUpdate">Starts the updater (the same as the Update button).</param>
    /// <param name="logger">The logger.</param>
    public LauncherHostUpdateActions(HnmoUpdater updater, string saveDir, Func<IReadOnlyList<string>> adminUrls, string hostToken, HttpClient http, Func<(bool Ok, string Message)> startUpdate, ILogger logger)
    {
        this._updater = updater;
        this._saveDir = saveDir;
        this._adminUrls = adminUrls;
        this._hostToken = hostToken;
        this._http = http;
        this._startUpdate = startUpdate;
        this._logger = logger;
    }

    /// <inheritdoc />
    public string CurrentVersion => this._updater.CurrentVersion;

    /// <inheritdoc />
    public string? LastInstallProblem()
    {
        try
        {
            var file = Path.Combine(this._saveDir, "updates", "last.json");
            if (!File.Exists(file))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            var root = document.RootElement;
            var state = root.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            return state is "failed" or "rolled-back" ? message ?? state : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken)
    {
        foreach (var url in this._adminUrls())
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
            await File.AppendAllTextAsync(log, $"{ControlOperations.FormatSydneyTime(DateTimeOffset.UtcNow)} Host update: {text}{Environment.NewLine}", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "Host update: could not write the update log.");
        }

        // The activity log of the Season 6.3 admin panel (the host's main one); not reachable: the update log has it.
        if (this._adminUrls().FirstOrDefault() is { } primary)
        {
            await this.PostAsync(primary, new { log = text }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Started, bool Refused, string? Reason)> InstallAsync(CancellationToken cancellationToken)
    {
        // The players are saved again (the 1-minute notice saved them too); the updater then backs the save game up
        // (database included) before it changes a file, and stopping HNMO saves every player once more.
        await this.NoticeAsync(0, savePlayers: true, cancellationToken).ConfigureAwait(false);
        var status = await this._updater.StatusAsync(true, cancellationToken).ConfigureAwait(false);
        if (!status.Available)
        {
            var (kind, detail) = this._updater.LastCheck;
            return kind switch
            {
                "unreachable" => (false, false, $"the update check can't be reached ({detail})"),
                "invalid" => (false, true, status.OfferProblem ?? detail ?? "the offered update was refused"),
                "refused" => (false, true, detail ?? "refused"),
                _ => (false, true, "the update check offers no newer version for this server"),
            };
        }

        var (ok, message) = this._startUpdate();
        return ok ? (true, false, null) : (false, false, message);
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
