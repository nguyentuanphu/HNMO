// The host update flow (owner's decisions, 12 Dec 2026): a weekly look at the static "latest" file on the download
// storage tells the host that a newer HNMO exists (admin panel banner and one-time popup, control page banner, tray
// balloon), and every update is then installed by itself at the host's quiet time (04:00 in the host's timezone unless
// the host set another time), at most three days after it was seen: when the quiet time keeps being missed (the computer
// was off), the update is installed at the next start after day 3. Players in the game get a notice 10, 5 and 1 minutes
// before, and are saved. The install itself is the existing updater (update-check with the licence, download, backup,
// apply); this file only decides WHEN, from a state kept in save/updates/host-update.json so that a restart keeps the
// schedule. Everything here is pure (the time is given), so it is tested without a clock.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Interfaces;

/// <summary>The persisted state of the host update flow (save/updates/host-update.json).</summary>
internal sealed record HostUpdateState
{
    /// <summary>The state file's format.</summary>
    public const int CurrentFormat = 1;

    /// <summary>Gets the format of this state.</summary>
    public int Format { get; init; } = CurrentFormat;

    /// <summary>Gets the newest version the latest file named (and whose signature was checked).</summary>
    public string? LatestVersion { get; init; }

    /// <summary>Gets that version's release date (yyyy-MM-dd), as the latest file gave it.</summary>
    public string? ReleaseDate { get; init; }

    /// <summary>Gets the English notes of that version.</summary>
    public string? NotesEn { get; init; }

    /// <summary>Gets the Vietnamese notes of that version.</summary>
    public string? NotesVi { get; init; }

    /// <summary>Gets when this computer first saw that version.</summary>
    public DateTime? DetectedUtc { get; init; }

    /// <summary>Gets the latest time of the install: three days after it was seen.</summary>
    public DateTime? DeadlineUtc { get; init; }

    /// <summary>Gets when the install is planned (the end of the countdown).</summary>
    public DateTime? ScheduledUtc { get; init; }

    /// <summary>Gets the phase: none, scheduled, countdown, installing, refused, failed or done.</summary>
    public string Phase { get; init; } = HostUpdatePhases.None;

    /// <summary>Gets how many times the install of this version was started.</summary>
    public int Attempts { get; init; }

    /// <summary>Gets the last problem of the install (refused by the update check, failed, rolled back).</summary>
    public string? LastError { get; init; }

    /// <summary>Gets when <see cref="LastError"/> happened.</summary>
    public DateTime? LastErrorUtc { get; init; }

    /// <summary>Gets how many quiet times were missed for this version (the computer was off or asleep).</summary>
    public int MissedWindows { get; init; }

    /// <summary>Gets the countdown notices already sent for the current countdown (minutes left).</summary>
    public List<int> NoticesSent { get; init; } = [];

    /// <summary>Gets when the install was started (the updater asked).</summary>
    public DateTime? InstallStartedUtc { get; init; }

    /// <summary>Gets the version that was installed when the install started.</summary>
    public string? InstallFromVersion { get; init; }

    /// <summary>Gets the quiet time the schedule was made with (HH:mm).</summary>
    public string? PlannedQuietTime { get; init; }

    /// <summary>Gets the timezone the schedule was made with.</summary>
    public string? PlannedTimeZone { get; init; }

    /// <summary>Gets when the latest file was last read (successfully or not).</summary>
    public DateTime? LastCheckUtc { get; init; }

    /// <summary>Gets a value indicating whether the last read of the latest file worked.</summary>
    public bool LastCheckOk { get; init; }

    /// <summary>Gets why the last read of the latest file didn't work (offline, 404, bad JSON, bad signature).</summary>
    public string? LastCheckProblem { get; init; }

    /// <summary>Gets the version whose one-time popup the admin panel already showed.</summary>
    public string? PopupShownVersion { get; init; }
}

/// <summary>The phases of <see cref="HostUpdateState.Phase"/>.</summary>
internal static class HostUpdatePhases
{
    /// <summary>Nothing newer is known.</summary>
    public const string None = "none";

    /// <summary>A newer version waits for the quiet time.</summary>
    public const string Scheduled = "scheduled";

    /// <summary>The players are being told (10, 5, 1 minutes).</summary>
    public const string Countdown = "countdown";

    /// <summary>The updater was asked to install; HNMO restarts.</summary>
    public const string Installing = "installing";

    /// <summary>The update check refused (a withdrawn licence, no offer): shown, not tried again for this version.</summary>
    public const string Refused = "refused";

    /// <summary>The install failed too often for this version: shown, not tried again for it.</summary>
    public const string Failed = "failed";

    /// <summary>The version is installed.</summary>
    public const string Done = "done";
}

/// <summary>What the service does after a step of the planner.</summary>
/// <param name="Kind">notice (in-game countdown, <paramref name="MinutesLeft"/>), install (save, back up, update) or log.</param>
/// <param name="MinutesLeft">The minutes left for a notice.</param>
/// <param name="Text">The log line.</param>
internal sealed record HostUpdateAction(string Kind, int MinutesLeft = 0, string? Text = null)
{
    /// <summary>An in-game notice.</summary>
    public const string Notice = "notice";

    /// <summary>Save the players and start the updater.</summary>
    public const string Install = "install";

    /// <summary>A line for the update log and the activity log.</summary>
    public const string Log = "log";

    public static HostUpdateAction NoticeOf(int minutes) => new(Notice, minutes);

    public static HostUpdateAction LogOf(string text) => new(Log, 0, text);
}

/// <summary>The decisions of the host update flow (pure).</summary>
internal static class HostUpdatePlanner
{
    /// <summary>The default quiet time (owner, 12 Dec 2026).</summary>
    public const string DefaultQuietTime = "04:00";

    /// <summary>The longest wait from the detection: three days (owner, 12 Dec 2026).</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromDays(3);

    /// <summary>The countdown before the restart; notices at 10, 5 and 1 minutes.</summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromMinutes(10);

    /// <summary>A quiet time reached this late (the computer woke up) is still used; later it counts as missed.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(2);

    /// <summary>The least time between the detection and the first quiet time (the host sees the banner first).</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromHours(1);

    /// <summary>The latest file is read once a week (owner, 12 Dec 2026).</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(7);

    /// <summary>After a failed read (offline, 404, bad file) it is tried again after this, quietly.</summary>
    public static readonly TimeSpan RetryCheckAfter = TimeSpan.FromHours(12);

    /// <summary>An install that hasn't brought the new version after this long counts as failed.</summary>
    public static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(30);

    /// <summary>Installs of one version tried at most this often; then the banner says so and it waits for the host.</summary>
    public const int MaxAttempts = 3;

    /// <summary>The countdown notices (minutes left).</summary>
    public static readonly int[] NoticeMinutes = [10, 5, 1];

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Reads a quiet time (HH:mm, 24 h); <c>null</c> for anything else.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The time of day.</returns>
    public static TimeOnly? ParseQuietTime(string? text) =>
        TimeOnly.TryParseExact((text ?? string.Empty).Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    /// <summary>The quiet time to use: the host's setting when valid, else 04:00.</summary>
    /// <param name="setting">The host's setting.</param>
    /// <returns>The time of day.</returns>
    public static TimeOnly QuietTimeOrDefault(string? setting) => ParseQuietTime(setting) ?? new TimeOnly(4, 0);

    /// <summary>
    /// The first quiet time strictly after <paramref name="afterUtc"/>, in the host's timezone. A quiet time that doesn't
    /// exist that day (the clocks go forward over it) is moved to the first minute after the gap; one that happens twice
    /// (the clocks go back) is the first of the two (<see cref="HostSettings.ConvertToUtc"/>).
    /// </summary>
    /// <param name="afterUtc">The instant.</param>
    /// <param name="quiet">The quiet time.</param>
    /// <param name="zone">The host's timezone.</param>
    /// <returns>The instant (UTC).</returns>
    public static DateTime NextQuietTime(DateTime afterUtc, TimeOnly quiet, TimeZoneInfo zone)
    {
        var after = DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc);
        var localDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(after, zone));
        for (var day = -1; day < 4; day++)
        {
            var candidate = HostSettings.ConvertToUtc(localDay.AddDays(day).ToDateTime(quiet), zone);
            if (candidate > after)
            {
                return candidate;
            }
        }

        return after.AddDays(1); // not reached: one of five days always has the time after 'after'
    }

    /// <summary>When the latest file is read next.</summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <returns>Whether it is due.</returns>
    public static bool IsCheckDue(HostUpdateState state, DateTime nowUtc) =>
        state.LastCheckUtc is not { } last
        || nowUtc >= last + (state.LastCheckOk ? CheckEvery : RetryCheckAfter)
        || nowUtc < last - TimeSpan.FromDays(1); // the clock went back a lot: read again

    /// <summary>Notes a read of the latest file that didn't work (offline, 404, bad JSON, bad signature): nothing else changes.</summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="problem">Why.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState CheckFailed(HostUpdateState state, DateTime nowUtc, string problem) =>
        state with { LastCheckUtc = nowUtc, LastCheckOk = false, LastCheckProblem = problem };

    /// <summary>
    /// Takes a checked latest file. A version newer than the installed one and than the one already known starts a new
    /// schedule; the same version keeps its schedule; an older one (an old copy of the file) changes nothing.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="latest">The checked latest file.</param>
    /// <param name="currentVersion">The installed version.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="quiet">The quiet time.</param>
    /// <param name="zone">The host's timezone.</param>
    /// <param name="actions">The log lines.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState Detected(HostUpdateState state, LatestRelease latest, string currentVersion, DateTime nowUtc, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        state = state with { LastCheckUtc = nowUtc, LastCheckOk = true, LastCheckProblem = null };
        if (!HnmoUpdater.IsNewer(latest.Version, currentVersion))
        {
            return state;
        }

        if (state.LatestVersion is { } known && !HnmoUpdater.IsNewer(latest.Version, known))
        {
            // The same version (keep its schedule; the notes may have been corrected) or an older copy of the file.
            return latest.Version == known ? state with { ReleaseDate = latest.ReleaseDate, NotesEn = latest.NotesEn, NotesVi = latest.NotesVi } : state;
        }

        var deadline = nowUtc + MaxWait;
        var scheduled = Min(NextQuietTime(nowUtc + Lead, quiet, zone), deadline);
        actions.Add(HostUpdateAction.LogOf($"HNMO {latest.Version} is available (released {latest.ReleaseDate}); this HNMO is {currentVersion}. It installs by itself at the quiet time {FormatLocal(scheduled, zone)} ({ZoneName(zone)}), at the latest {FormatLocal(deadline, zone)}."));
        return state with
        {
            LatestVersion = latest.Version,
            ReleaseDate = latest.ReleaseDate,
            NotesEn = latest.NotesEn,
            NotesVi = latest.NotesVi,
            DetectedUtc = nowUtc,
            DeadlineUtc = deadline,
            ScheduledUtc = scheduled,
            Phase = HostUpdatePhases.Scheduled,
            Attempts = 0,
            LastError = null,
            LastErrorUtc = null,
            MissedWindows = 0,
            NoticesSent = [],
            InstallStartedUtc = null,
            InstallFromVersion = null,
            PlannedQuietTime = quiet.ToString("HH:mm", CultureInfo.InvariantCulture),
            PlannedTimeZone = zone.Id,
        };
    }

    /// <summary>
    /// One step of the flow: what to do now. Called every few seconds while HNMO runs, and once right after it starts
    /// (<paramref name="atStart"/>).
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="currentVersion">The installed version.</param>
    /// <param name="quiet">The host's quiet time now.</param>
    /// <param name="zone">The host's timezone now.</param>
    /// <param name="atStart">Whether HNMO has just started (an install in progress ended with this start).</param>
    /// <param name="lastInstallResult">The updater's last result message (save/updates/last.json), for a failed install.</param>
    /// <param name="actions">What to do.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState Step(HostUpdateState state, DateTime nowUtc, string currentVersion, TimeOnly quiet, TimeZoneInfo zone, bool atStart, string? lastInstallResult, List<HostUpdateAction> actions)
    {
        if (state.LatestVersion is not { } latest || state.Phase == HostUpdatePhases.None)
        {
            return state;
        }

        if (!HnmoUpdater.IsNewer(latest, currentVersion))
        {
            if (state.Phase != HostUpdatePhases.Done)
            {
                actions.Add(HostUpdateAction.LogOf($"HNMO {currentVersion} is installed; the update to {latest} is done."));
                return state with { Phase = HostUpdatePhases.Done, NoticesSent = [], LastError = null, LastErrorUtc = null };
            }

            return state;
        }

        switch (state.Phase)
        {
            case HostUpdatePhases.Refused:
            case HostUpdatePhases.Failed:
            case HostUpdatePhases.Done:
                return state; // shown in the banner; never tried again for this version by itself (no loop)
            case HostUpdatePhases.Installing:
                if (!atStart && state.InstallStartedUtc is { } started && nowUtc < started + InstallTimeout)
                {
                    return state; // the updater is still working
                }

                var why = string.IsNullOrWhiteSpace(lastInstallResult) ? "HNMO started again on the old version." : lastInstallResult.Trim();
                if (state.Attempts >= MaxAttempts)
                {
                    actions.Add(HostUpdateAction.LogOf($"The update to {latest} failed {state.Attempts} times ({why}); it is not tried again by itself. Update from the admin panel's Updates page, or wait for the next version."));
                    return state with { Phase = HostUpdatePhases.Failed, LastError = why, LastErrorUtc = nowUtc, NoticesSent = [] };
                }

                var retry = Min(NextQuietTime(nowUtc + Lead, quiet, zone), Later(state.DeadlineUtc ?? nowUtc, nowUtc + Lead));
                actions.Add(HostUpdateAction.LogOf($"The update to {latest} did not finish ({why}); try {state.Attempts + 1} of {MaxAttempts} at {FormatLocal(retry, zone)}."));
                return Plan(state with { LastError = why, LastErrorUtc = nowUtc }, retry, quiet, zone);
        }

        // Scheduled or countdown. The host changed the quiet time or the timezone: a schedule not yet counting down follows.
        var quietText = quiet.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (state.Phase == HostUpdatePhases.Scheduled && (state.PlannedQuietTime != quietText || state.PlannedTimeZone != zone.Id))
        {
            var from = Later(nowUtc, (state.DetectedUtc ?? nowUtc) + Lead);
            var moved = Min(NextQuietTime(from, quiet, zone), Later(state.DeadlineUtc ?? from, nowUtc));
            actions.Add(HostUpdateAction.LogOf($"The quiet time is now {quietText} ({ZoneName(zone)}): the update to {latest} moves to {FormatLocal(moved, zone)}."));
            state = Plan(state, moved, quiet, zone);
        }

        var scheduled = state.ScheduledUtc ?? nowUtc;
        var deadline = state.DeadlineUtc ?? scheduled;

        if (state.Phase == HostUpdatePhases.Scheduled)
        {
            if (nowUtc >= deadline && nowUtc >= scheduled + Window)
            {
                // Past the three days and the quiet time was missed (the computer was off or asleep): now, after the countdown.
                actions.Add(HostUpdateAction.LogOf($"The quiet time for the update to {latest} was missed and its three days are over: it installs in {Countdown.TotalMinutes:0} minutes{(atStart ? " (right after this start)" : string.Empty)}."));
                return StartCountdown(state with { MissedWindows = state.MissedWindows + 1 }, nowUtc + Countdown, nowUtc, actions);
            }

            if (nowUtc >= scheduled + Window)
            {
                // Missed (the computer was off or asleep at the quiet time): the next quiet time, never after the three days.
                var next = Min(NextQuietTime(nowUtc + TimeSpan.FromMinutes(15), quiet, zone), Later(deadline, nowUtc + Countdown));
                actions.Add(HostUpdateAction.LogOf($"The quiet time {FormatLocal(scheduled, zone)} for the update to {latest} was missed (HNMO was not running); next: {FormatLocal(next, zone)}."));
                return Plan(state with { MissedWindows = state.MissedWindows + 1 }, next, quiet, zone);
            }

            if (nowUtc >= scheduled)
            {
                // The quiet time came while no countdown ran (HNMO started late, or woke up): a full countdown first.
                actions.Add(HostUpdateAction.LogOf($"The quiet time for the update to {latest} is here: the players get {Countdown.TotalMinutes:0} minutes' notice."));
                return StartCountdown(state, nowUtc + Countdown, nowUtc, actions);
            }

            if (nowUtc >= scheduled - Countdown)
            {
                actions.Add(HostUpdateAction.LogOf($"The countdown to the update to {latest} started: HNMO restarts at {FormatLocal(scheduled, zone)}."));
                return StartCountdown(state, scheduled, nowUtc, actions);
            }

            return state;
        }

        // Countdown.
        if (nowUtc >= scheduled)
        {
            if (nowUtc >= scheduled + Window)
            {
                // HNMO was off during the countdown and starts much later: count down again (players may be back).
                var restart = deadline <= nowUtc ? nowUtc + Countdown : Min(NextQuietTime(nowUtc + TimeSpan.FromMinutes(15), quiet, zone), Later(deadline, nowUtc + Countdown));
                actions.Add(HostUpdateAction.LogOf($"The countdown to the update to {latest} was cut off (HNMO was not running); next: {FormatLocal(restart, zone)}."));
                state = state with { MissedWindows = state.MissedWindows + 1 };
                return restart - nowUtc <= Countdown ? StartCountdown(state, restart, nowUtc, actions) : Plan(state, restart, quiet, zone);
            }

            actions.Add(HostUpdateAction.LogOf($"Installing the update to {latest} (try {state.Attempts + 1} of {MaxAttempts}): the players are saved, the save game is backed up, then HNMO restarts."));
            actions.Add(new HostUpdateAction(HostUpdateAction.Install));
            return state with
            {
                Phase = HostUpdatePhases.Installing,
                Attempts = state.Attempts + 1,
                InstallStartedUtc = nowUtc,
                InstallFromVersion = currentVersion,
            };
        }

        return SendDueNotices(state, scheduled, nowUtc, actions);
    }

    /// <summary>Notes that the update check refused this version (a withdrawn licence, no offer): shown, not tried again.</summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="reason">Why.</param>
    /// <param name="actions">The log line.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState Refused(HostUpdateState state, DateTime nowUtc, string reason, List<HostUpdateAction> actions)
    {
        actions.Add(HostUpdateAction.LogOf($"The update check refused the update to {state.LatestVersion}: {reason}. It is not tried again by itself; HNMO stays on this version."));
        return state with { Phase = HostUpdatePhases.Refused, LastError = reason, LastErrorUtc = nowUtc, NoticesSent = [], InstallStartedUtc = null };
    }

    /// <summary>Notes that the install could not start (the updater said why); it counts as a try.</summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="reason">Why.</param>
    /// <param name="quiet">The quiet time.</param>
    /// <param name="zone">The timezone.</param>
    /// <param name="actions">The log line.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState InstallDidNotStart(HostUpdateState state, DateTime nowUtc, string reason, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        if (state.Attempts >= MaxAttempts)
        {
            actions.Add(HostUpdateAction.LogOf($"The update to {state.LatestVersion} could not start ({reason}) {state.Attempts} times; it is not tried again by itself."));
            return state with { Phase = HostUpdatePhases.Failed, LastError = reason, LastErrorUtc = nowUtc, NoticesSent = [], InstallStartedUtc = null };
        }

        var retry = Min(NextQuietTime(nowUtc + Lead, quiet, zone), Later(state.DeadlineUtc ?? nowUtc, nowUtc + Lead));
        actions.Add(HostUpdateAction.LogOf($"The update to {state.LatestVersion} could not start ({reason}); try {state.Attempts + 1} of {MaxAttempts} at {FormatLocal(retry, zone)}."));
        return Plan(state with { LastError = reason, LastErrorUtc = nowUtc, InstallStartedUtc = null }, retry, quiet, zone);
    }

    /// <summary>The host asked to try a refused or failed update again: it is planned at the next quiet time.</summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="quiet">The quiet time.</param>
    /// <param name="zone">The timezone.</param>
    /// <param name="actions">The log line.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState Retry(HostUpdateState state, DateTime nowUtc, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        if (state.Phase is not (HostUpdatePhases.Refused or HostUpdatePhases.Failed) || state.LatestVersion is null)
        {
            return state;
        }

        var next = NextQuietTime(nowUtc + Lead, quiet, zone);
        actions.Add(HostUpdateAction.LogOf($"The host asked to try the update to {state.LatestVersion} again: at {FormatLocal(next, zone)}."));
        return Plan(state with { Attempts = 0, DeadlineUtc = nowUtc + MaxWait }, next, quiet, zone);
    }

    /// <summary>
    /// Whether the admin panel shows its one-time popup now: a newer version is known (not installed yet) and the popup
    /// wasn't shown for it.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="currentVersion">The installed version.</param>
    /// <returns><c>true</c> to show it (once).</returns>
    public static bool ShouldShowPopup(HostUpdateState state, string currentVersion) =>
        state.LatestVersion is { } latest
        && HnmoUpdater.IsNewer(latest, currentVersion)
        && state.Phase != HostUpdatePhases.None
        && !string.Equals(state.PopupShownVersion, latest, StringComparison.Ordinal);

    /// <summary>Notes that the popup was shown for a version (only the known one; an older call changes nothing).</summary>
    /// <param name="state">The state.</param>
    /// <param name="version">The version shown.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState PopupShown(HostUpdateState state, string? version) =>
        version is not null && string.Equals(version, state.LatestVersion, StringComparison.Ordinal) ? state with { PopupShownVersion = version } : state;

    /// <summary>Whether a banner shows (a newer version is known, or the last update failed or was refused).</summary>
    /// <param name="state">The state.</param>
    /// <param name="currentVersion">The installed version.</param>
    /// <returns><c>true</c> to show it.</returns>
    public static bool ShowsBanner(HostUpdateState state, string currentVersion) =>
        state.LatestVersion is { } latest && HnmoUpdater.IsNewer(latest, currentVersion) && state.Phase != HostUpdatePhases.None;

    /// <summary>
    /// The timezone's name as hosts know it: the IANA name (Australia/Sydney); on Windows, where the launcher runs without
    /// ICU (InvariantGlobalization) and has only the Windows id, the name the system shows ("(UTC+10:00) Canberra,
    /// Melbourne, Sydney"), as the host settings' timezone list does.
    /// </summary>
    /// <param name="zone">The timezone.</param>
    /// <returns>The name.</returns>
    public static string ZoneName(TimeZoneInfo zone)
    {
        if (zone.HasIanaId)
        {
            return zone.Id;
        }

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana))
        {
            return iana;
        }

        return string.IsNullOrWhiteSpace(zone.DisplayName) ? zone.Id : zone.DisplayName;
    }

    /// <summary>A UTC instant as host time, e.g. "2026-12-14 04:00".</summary>
    /// <param name="utc">The instant.</param>
    /// <param name="zone">The host's timezone.</param>
    /// <returns>The text.</returns>
    public static string FormatLocal(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static HostUpdateState Plan(HostUpdateState state, DateTime scheduledUtc, TimeOnly quiet, TimeZoneInfo zone) => state with
    {
        Phase = HostUpdatePhases.Scheduled,
        ScheduledUtc = scheduledUtc,
        NoticesSent = [],
        InstallStartedUtc = null,
        PlannedQuietTime = quiet.ToString("HH:mm", CultureInfo.InvariantCulture),
        PlannedTimeZone = zone.Id,
    };

    private static HostUpdateState StartCountdown(HostUpdateState state, DateTime restartUtc, DateTime nowUtc, List<HostUpdateAction> actions) =>
        SendDueNotices(state with { Phase = HostUpdatePhases.Countdown, ScheduledUtc = restartUtc, NoticesSent = [] }, restartUtc, nowUtc, actions);

    /// <summary>
    /// The notices due now: the first one says how many minutes are left (rounded up); then one at each of 10, 5 and 1
    /// minutes once that point is reached, each once.
    /// </summary>
    private static HostUpdateState SendDueNotices(HostUpdateState state, DateTime restartUtc, DateTime nowUtc, List<HostUpdateAction> actions)
    {
        var left = restartUtc - nowUtc;
        var minutesLeft = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes - 1e-9));
        var sent = state.NoticesSent.ToList();
        var lowestSent = sent.Count == 0 ? int.MaxValue : sent.Min();
        int? due = null;
        if (sent.Count == 0)
        {
            due = minutesLeft;
        }
        else
        {
            foreach (var mark in NoticeMinutes)
            {
                if (minutesLeft <= mark && mark < lowestSent)
                {
                    due = Math.Min(due ?? int.MaxValue, mark);
                }
            }
        }

        if (due is not { } minutes)
        {
            return state;
        }

        sent.Add(minutes);
        actions.Add(HostUpdateAction.NoticeOf(minutes));
        return state with { NoticesSent = sent };
    }

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;

    private static DateTime Later(DateTime a, DateTime b) => a >= b ? a : b;
}
