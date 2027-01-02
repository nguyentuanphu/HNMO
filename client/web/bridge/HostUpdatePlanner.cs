// The host update flow (owner's decisions, 12 Dec 2026; daily check since 1.1.0, 2 Jan 2027): a daily look at the static "latest" file on the download
// storage tells the host that a newer HNMO exists (admin panel banner and one-time popup, control page banner, tray
// balloon), and every update is then installed by itself at the host's quiet time (04:00 in the host's timezone unless
// the host set another time), at most three days after it was seen: when the quiet time keeps being missed (the computer
// was off), the update is installed at the next start after day 3. The order at the quiet time: first the update check
// (with the licence) and the download (half an hour before), and only once the update is downloaded and checked do the
// players get a notice 10, 5 and 1 minutes before; then they are saved and the existing updater backs up and installs.
// An update the host already started (Updates page) is watched, never counted as a try nor counted down again. This
// file only decides WHEN, from a state kept in save/updates/host-update.json so that a restart keeps the schedule.
// Everything here is pure (the time is given), so it is tested without a clock.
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

    /// <summary>
    /// Gets when the latest file is read again before the daily read: soon after a signature that didn't match (the
    /// storage's cache served a new file with an old signature), or 12 hours after the update check had no offer yet.
    /// </summary>
    public DateTime? NextCheckUtc { get; init; }

    /// <summary>Gets when the optional Hub trial-offer check was last performed (kept at most weekly).</summary>
    public DateTime? LastTrialCheckUtc { get; init; }

    /// <summary>Gets how many quick re-reads followed one another after signatures that didn't match.</summary>
    public int QuickRetries { get; init; }

    /// <summary>Gets when the preparation (the update check and the download) started.</summary>
    public DateTime? PrepareStartedUtc { get; init; }

    /// <summary>Gets a value indicating whether the offered version is a trial/test release.</summary>
    public bool TestVersion { get; init; }
}

/// <summary>The phases of <see cref="HostUpdateState.Phase"/>.</summary>
internal static class HostUpdatePhases
{
    /// <summary>Nothing newer is known.</summary>
    public const string None = "none";

    /// <summary>A newer version waits for the quiet time.</summary>
    public const string Scheduled = "scheduled";

    /// <summary>The update check and the download run, before any notice to the players.</summary>
    public const string Preparing = "preparing";

    /// <summary>Downloaded and checked: the countdown starts at its time.</summary>
    public const string Ready = "ready";

    /// <summary>The players are being told (10, 5, 1 minutes).</summary>
    public const string Countdown = "countdown";

    /// <summary>The updater was asked to install; HNMO restarts.</summary>
    public const string Installing = "installing";

    /// <summary>The update check refused (a withdrawn licence, an offer that fails its checks): shown, not tried again for this version.</summary>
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

    /// <summary>Ask the update check and download the update (no notice, nothing stops).</summary>
    public const string Prepare = "prepare";

    /// <summary>A line for the update log and the activity log.</summary>
    public const string Log = "log";

    public static HostUpdateAction NoticeOf(int minutes) => new(Notice, minutes);

    public static HostUpdateAction LogOf(string text) => new(Log, 0, text);
}

/// <summary>What came of a prepare or install action.</summary>
/// <param name="Kind">ok, refused (by the update check), not-yet (no newer offer yet), busy (an update already runs) or failed.</param>
/// <param name="Reason">Why, for anything but ok.</param>
internal sealed record HostUpdateOutcome(string Kind, string? Reason = null, bool IsCheckFailure = false)
{
    public const string OkKind = "ok";

    public const string RefusedKind = "refused";

    public const string NotYetKind = "not-yet";

    public const string BusyKind = "busy";

    public const string FailedKind = "failed";

    public const string PausedKind = "paused";

    public static readonly HostUpdateOutcome Ok = new(OkKind);

    public static HostUpdateOutcome Refused(string reason) => new(RefusedKind, reason);

    public static HostUpdateOutcome NotYet(string reason) => new(NotYetKind, reason);

    public static HostUpdateOutcome Busy(string reason) => new(BusyKind, reason);

    public static HostUpdateOutcome Failed(string reason) => new(FailedKind, reason);

    public static HostUpdateOutcome Paused(string reason) => new(PausedKind, reason);

    public static HostUpdateOutcome Unreachable(string reason) => new(FailedKind, reason, IsCheckFailure: true);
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

    /// <summary>The latest file is read once a day (1.1.0, owner decision 2 Jan 2027).</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    /// <summary>The optional Hub trial-offer check stays at most once a week so the daily look only reads the static file.</summary>
    public static readonly TimeSpan TrialCheckEvery = TimeSpan.FromDays(7);

    /// <summary>Minimum spacing before the next daily time-of-day slot after a successful read.</summary>
    private static readonly TimeSpan MinDailySpacing = TimeSpan.FromHours(12);

    /// <summary>After a failed read (offline, 404, bad file) it is tried again after this, quietly.</summary>
    public static readonly TimeSpan RetryCheckAfter = TimeSpan.FromHours(12);

    /// <summary>After a signature that didn't match its file (a cache between two uploads), read again this soon.</summary>
    public static readonly TimeSpan QuickRetryCheckAfter = TimeSpan.FromMinutes(15);

    /// <summary>Quick re-reads in a row at most; then the 12-hour wait.</summary>
    public const int MaxQuickRetries = 4;

    /// <summary>When the update check has no newer offer yet, the latest file is read again and the update planned after this.</summary>
    public static readonly TimeSpan OfferRetryAfter = TimeSpan.FromHours(12);

    /// <summary>The update check and the download start this long before the restart.</summary>
    public static readonly TimeSpan PrepareLead = TimeSpan.FromMinutes(30);

    /// <summary>A preparation that gave no answer after this long (the launcher was stopped) starts again.</summary>
    public static readonly TimeSpan PrepareTimeout = TimeSpan.FromHours(2);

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

    /// <summary>Computes a deterministic daily time-of-day offset in <c>[0, 24h)</c> for spreading servers across the day.</summary>
    /// <param name="serverKey">Stable per-server identifier.</param>
    /// <returns>The offset from UTC midnight.</returns>
    public static TimeSpan DailyOffset(string? serverKey)
    {
        if (string.IsNullOrEmpty(serverKey))
        {
            return TimeSpan.Zero;
        }

        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(serverKey));
        var minuteOfDay = BitConverter.ToUInt32(hash, 0) % (24u * 60u);
        return TimeSpan.FromMinutes(minuteOfDay);
    }

    /// <summary>Computes the next daily check slot at <paramref name="dailyOffset"/> at least 12 hours after <paramref name="lastCheckUtc"/>.</summary>
    public static DateTime NextDailyCheckUtc(DateTime lastCheckUtc, TimeSpan dailyOffset)
    {
        var last = DateTime.SpecifyKind(lastCheckUtc, DateTimeKind.Utc);
        var normalizedOffset = TimeSpan.FromMinutes(((int)dailyOffset.TotalMinutes % (24 * 60) + (24 * 60)) % (24 * 60));
        var candidate = last.Date.Add(normalizedOffset);
        while (candidate < last + MinDailySpacing)
        {
            candidate = candidate.AddDays(1);
        }

        return candidate;
    }

    /// <summary>When the latest file is read next.</summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="dailyOffset">Optional per-server UTC time-of-day offset to spread daily checks across 24 hours.</param>
    /// <returns>Whether it is due.</returns>
    public static bool IsCheckDue(HostUpdateState state, DateTime nowUtc, TimeSpan? dailyOffset = null)
    {
        if (state.LastCheckUtc is not { } last
            || (state.NextCheckUtc is { } next && nowUtc >= next)
            || nowUtc < last - TimeSpan.FromDays(1)) // the clock went back a lot: read again
        {
            return true;
        }

        if (!state.LastCheckOk)
        {
            return nowUtc >= last + RetryCheckAfter;
        }

        if (dailyOffset is { } offset)
        {
            // Spread checks to the server's daily slot, while never exceeding the 1-day max for old 7-day saved states.
            return nowUtc >= NextDailyCheckUtc(last, offset) || nowUtc >= last + CheckEvery;
        }

        return nowUtc >= last + CheckEvery;
    }

    /// <summary>
    /// Whether the optional Hub trial-offer check is due. Normal hosts check at most once every
    /// <see cref="TrialCheckEvery"/> (7 days); hosts with a scheduled/ready/countdown trial re-check
    /// at most once a day (<see cref="CheckEvery"/>) so a withdrawn trial is caught before install.
    /// </summary>
    public static bool IsTrialCheckDue(HostUpdateState state, DateTime nowUtc) =>
        state.LastTrialCheckUtc is not { } last
        || nowUtc >= last + (state.TestVersion && state.Phase is HostUpdatePhases.Scheduled or HostUpdatePhases.Ready or HostUpdatePhases.Countdown
            ? CheckEvery
            : TrialCheckEvery)
        || nowUtc < last - TimeSpan.FromDays(1);

    /// <summary>
    /// Notes a read of the latest file that didn't work (offline, 404, bad JSON, bad signature): nothing else changes. A
    /// signature that doesn't match its file is read again in 15 minutes (the storage's cache can serve a new file with
    /// the old signature for a few minutes), up to <see cref="MaxQuickRetries"/> times in a row; anything else in 12 hours.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="problem">Why.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState CheckFailed(HostUpdateState state, DateTime nowUtc, string problem)
    {
        var mismatch = problem.StartsWith(LatestReleaseFile.SignatureProblemPrefix, StringComparison.Ordinal) && problem.Contains("invalid", StringComparison.Ordinal);
        var quick = mismatch && state.QuickRetries < MaxQuickRetries;
        return state with
        {
            LastCheckUtc = nowUtc,
            LastCheckOk = false,
            LastCheckProblem = problem,
            NextCheckUtc = quick ? nowUtc + QuickRetryCheckAfter : null,
            QuickRetries = quick ? state.QuickRetries + 1 : state.QuickRetries,
        };
    }

    /// <summary>
    /// Takes a checked latest file. A version newer than the installed one and than the one already known starts a new
    /// schedule; the same version keeps its schedule. An older version than the one planned means the release was
    /// withdrawn (publish-latest-file.sh --withdraw, signed): a plan not yet counting down or installing is dropped, and
    /// the older version is planned when it is still newer than this HNMO.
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
        state = state with { LastCheckUtc = nowUtc, LastCheckOk = true, LastCheckProblem = null, NextCheckUtc = null, QuickRetries = 0 };
        if (!state.TestVersion
            && state.LatestVersion is { } planned
            && HnmoUpdater.IsNewer(planned, latest.Version)
            && HnmoUpdater.IsNewer(planned, currentVersion)
            && state.Phase is HostUpdatePhases.Scheduled or HostUpdatePhases.Preparing or HostUpdatePhases.Ready or HostUpdatePhases.Refused or HostUpdatePhases.Failed)
        {
            actions.Add(HostUpdateAction.LogOf($"The latest file now names HNMO {latest.Version}: the update to {planned} was withdrawn and is not installed."));
            state = state with
            {
                LatestVersion = null,
                TestVersion = false,
                Phase = HostUpdatePhases.None,
                ScheduledUtc = null,
                DeadlineUtc = null,
                NoticesSent = [],
                LastError = null,
                LastErrorUtc = null,
                PrepareStartedUtc = null,
                Attempts = 0,
            };
        }

        if (!HnmoUpdater.IsNewer(latest.Version, currentVersion))
        {
            return state;
        }

        if (state.LatestVersion is { } known && !HnmoUpdater.IsNewer(latest.Version, known))
        {
            // The same version (keep its schedule; the notes may have been corrected) or an older copy of the file.
            return latest.Version == known ? state with { ReleaseDate = latest.ReleaseDate, NotesEn = latest.NotesEn, NotesVi = latest.NotesVi, TestVersion = latest.TestVersion } : state;
        }

        var deadline = nowUtc + MaxWait;
        var scheduled = Min(NextQuietTime(nowUtc + Lead, quiet, zone), deadline);
        actions.Add(HostUpdateAction.LogOf($"HNMO {latest.Version} is available (released {latest.ReleaseDate}); this HNMO is {currentVersion}. It installs by itself at the quiet time {FormatLocal(scheduled, zone)} ({ZoneName(zone)}), at the latest {FormatLocal(deadline, zone)}."));
        return state with
        {
            LatestVersion = latest.Version,
            TestVersion = latest.TestVersion,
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
            PrepareStartedUtc = null,
            PlannedQuietTime = quiet.ToString("HH:mm", CultureInfo.InvariantCulture),
            PlannedTimeZone = zone.Id,
        };
    }

    /// <summary>
    /// Drops a pending trial update when a successful Hub check no longer offers a trial.
    /// Never touches a state that is already past the countdown (<see cref="HostUpdatePhases.Installing"/> or <see cref="HostUpdatePhases.Done"/>).
    /// </summary>
    public static HostUpdateState DropWithdrawnTrial(HostUpdateState state, List<HostUpdateAction> actions)
    {
        if (!state.TestVersion || state.Phase is HostUpdatePhases.None or HostUpdatePhases.Installing or HostUpdatePhases.Done)
        {
            return state;
        }

        actions.Add(HostUpdateAction.LogOf($"The trial update to {state.LatestVersion} is no longer offered; its schedule was dropped."));
        return state with
        {
            LatestVersion = null,
            TestVersion = false,
            ReleaseDate = null,
            NotesEn = null,
            NotesVi = null,
            DetectedUtc = null,
            DeadlineUtc = null,
            ScheduledUtc = null,
            Phase = HostUpdatePhases.None,
            Attempts = 0,
            LastError = null,
            LastErrorUtc = null,
            MissedWindows = 0,
            NoticesSent = [],
            InstallStartedUtc = null,
            InstallFromVersion = null,
            PrepareStartedUtc = null,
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
    /// <param name="updaterBusy">Whether the updater is downloading or installing right now (ours, or one the host started).</param>
    /// <param name="actions">What to do.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState Step(HostUpdateState state, DateTime nowUtc, string currentVersion, TimeOnly quiet, TimeZoneInfo zone, bool atStart, string? lastInstallResult, bool updaterBusy, List<HostUpdateAction> actions)
        => Step(state, nowUtc, currentVersion, quiet, zone, atStart, lastInstallResult, updaterBusy, actions, hasPlayableRealms: true);

    /// <summary>
    /// One step of the flow with explicit playable-realm awareness (0-season Shared Host skips in-game player countdown notices).
    /// </summary>
    public static HostUpdateState Step(HostUpdateState state, DateTime nowUtc, string currentVersion, TimeOnly quiet, TimeZoneInfo zone, bool atStart, string? lastInstallResult, bool updaterBusy, List<HostUpdateAction> actions, bool hasPlayableRealms)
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
                return state; // shown in the banner; never tried again for this version by itself (no loop)
            case HostUpdatePhases.Done:
                // It was installed, and HNMO is back on an older version: the updater rolled it back, or the new version
                // was never confirmed running and a start put the old one back. That try failed (it was counted when it
                // started; a try is always counted).
                return TryFailed(
                    state with { Attempts = Math.Max(1, state.Attempts) },
                    nowUtc,
                    string.IsNullOrWhiteSpace(lastInstallResult) ? $"HNMO is back on {currentVersion} after the update to {latest} (it was rolled back)" : lastInstallResult.Trim(),
                    quiet,
                    zone,
                    actions);
            case HostUpdatePhases.Installing:
                if (!atStart && updaterBusy)
                {
                    return state; // the updater is downloading or installing: no timeout while it works
                }

                if (!atStart && state.InstallStartedUtc is { } started && nowUtc < started + InstallTimeout)
                {
                    return state; // HNMO is about to stop for the install
                }

                return TryFailed(state, nowUtc, string.IsNullOrWhiteSpace(lastInstallResult) ? "HNMO started again on the old version." : lastInstallResult.Trim(), quiet, zone, actions);
            case HostUpdatePhases.Preparing:
            case HostUpdatePhases.Ready:
                if (atStart || (state.Phase == HostUpdatePhases.Preparing && nowUtc >= (state.PrepareStartedUtc ?? nowUtc) + PrepareTimeout))
                {
                    // The launcher was stopped in between: the offer is asked again (what was downloaded stays on disk).
                    state = state with { Phase = HostUpdatePhases.Scheduled, PrepareStartedUtc = null };
                    break;
                }

                if (state.Phase == HostUpdatePhases.Preparing)
                {
                    return state; // the service is preparing
                }

                break;
        }

        // Scheduled, ready or countdown. The host changed the quiet time or the timezone: a schedule not yet counting down follows.
        var quietText = quiet.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (state.Phase is HostUpdatePhases.Scheduled or HostUpdatePhases.Ready && (state.PlannedQuietTime != quietText || state.PlannedTimeZone != zone.Id))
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
            DateTime restartAt;
            string text;
            if (nowUtc >= deadline && nowUtc >= scheduled + Window)
            {
                var missed = state.MissedWindows + 1;
                if (missed >= 2)
                {
                    if (updaterBusy)
                    {
                        return WatchRunning(state, nowUtc, currentVersion, actions);
                    }

                    // Two or more quiet times were missed (counting the one that just passed) and the deadline passed:
                    // prepare immediately, then run the normal 10-minute countdown so even short sessions still install.
                    restartAt = nowUtc + Countdown;
                    actions.Add(HostUpdateAction.LogOf($"The quiet time {FormatLocal(scheduled, zone)} for the update to {latest} was missed {missed} times and its deadline passed; preparing now with {Countdown.TotalMinutes:0} minutes' notice."));
                    actions.Add(new HostUpdateAction(HostUpdateAction.Prepare));
                    return state with
                    {
                        MissedWindows = missed,
                        DeadlineUtc = restartAt,
                        ScheduledUtc = restartAt,
                        Phase = HostUpdatePhases.Preparing,
                        PrepareStartedUtc = nowUtc,
                        NoticesSent = [],
                    };
                }

                // Past the deadline and no quiet time was missed before (the computer was off the whole time):
                // give one fresh window (at most one day) to the next quiet time after the normal lead notice, never at once.
                var freshDeadline = nowUtc + TimeSpan.FromDays(1);
                var next = Min(NextQuietTime(nowUtc + Lead, quiet, zone), freshDeadline);
                actions.Add(HostUpdateAction.LogOf($"The quiet time {FormatLocal(scheduled, zone)} for the update to {latest} was missed and its deadline passed (HNMO was not running); fresh window: {FormatLocal(next, zone)} (deadline {FormatLocal(freshDeadline, zone)})."));
                return Plan(state with { MissedWindows = missed, DeadlineUtc = freshDeadline }, next, quiet, zone);
            }
            else if (nowUtc >= scheduled + Window)
            {
                // Missed (the computer was off or asleep at the quiet time): the next quiet time, never after the three days.
                var next = Min(NextQuietTime(nowUtc + TimeSpan.FromMinutes(15), quiet, zone), Later(deadline, nowUtc + Countdown));
                actions.Add(HostUpdateAction.LogOf($"The quiet time {FormatLocal(scheduled, zone)} for the update to {latest} was missed (HNMO was not running); next: {FormatLocal(next, zone)}."));
                return Plan(state with { MissedWindows = state.MissedWindows + 1 }, next, quiet, zone);
            }
            else if (nowUtc >= scheduled)
            {
                // The quiet time came while nothing was prepared (HNMO started late, or woke up): prepare, then a full countdown.
                restartAt = nowUtc + Countdown;
                text = $"The quiet time for the update to {latest} is here: it is prepared first, then the players get {Countdown.TotalMinutes:0} minutes' notice.";
            }
            else if (nowUtc >= scheduled - PrepareLead)
            {
                restartAt = scheduled;
                text = $"Preparing the update to {latest} (the update check, then the download); the players are told only once it is ready.";
            }
            else
            {
                return state;
            }

            if (updaterBusy)
            {
                return WatchRunning(state, nowUtc, currentVersion, actions);
            }

            actions.Add(HostUpdateAction.LogOf(text));
            actions.Add(new HostUpdateAction(HostUpdateAction.Prepare));
            return state with { Phase = HostUpdatePhases.Preparing, ScheduledUtc = restartAt, PrepareStartedUtc = nowUtc, NoticesSent = [] };
        }

        if (state.Phase == HostUpdatePhases.Ready)
        {
            if (updaterBusy)
            {
                return WatchRunning(state, nowUtc, currentVersion, actions);
            }

            if (!hasPlayableRealms)
            {
                if (nowUtc < scheduled)
                {
                    return state;
                }

                actions.Add(HostUpdateAction.LogOf($"Installing the update to {latest} on Shared Host (0 playable seasons; try {state.Attempts + 1} of {MaxAttempts}): backing up the save game, then HNMO restarts."));
                actions.Add(new HostUpdateAction(HostUpdateAction.Install));
                return state with
                {
                    Phase = HostUpdatePhases.Installing,
                    Attempts = state.Attempts + 1,
                    InstallStartedUtc = nowUtc,
                    InstallFromVersion = currentVersion,
                    NoticesSent = [],
                };
            }

            if (nowUtc < scheduled - Countdown)
            {
                return state;
            }

            // Always a full countdown, even when the download ended late.
            var restart = Later(scheduled, nowUtc + Countdown);
            actions.Add(HostUpdateAction.LogOf($"The countdown to the update to {latest} started: HNMO restarts at {FormatLocal(restart, zone)}."));
            return StartCountdown(state, restart, nowUtc, actions);
        }

        // Countdown.
        if (nowUtc >= scheduled)
        {
            if (nowUtc >= scheduled + Window)
            {
                // HNMO was off during the countdown and starts much later: give a fresh window to the next quiet time (never at once).
                var freshDeadline = deadline <= nowUtc ? nowUtc + TimeSpan.FromDays(1) : Later(deadline, nowUtc + TimeSpan.FromDays(1));
                var restart = Min(NextQuietTime(nowUtc + Lead, quiet, zone), freshDeadline);
                actions.Add(HostUpdateAction.LogOf($"The countdown to the update to {latest} was cut off (HNMO was not running); next: {FormatLocal(restart, zone)}."));
                return Plan(state with { MissedWindows = state.MissedWindows + 1, DeadlineUtc = freshDeadline }, restart, quiet, zone);
            }

            if (updaterBusy)
            {
                return WatchRunning(state, nowUtc, currentVersion, actions);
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
        return state with { Phase = HostUpdatePhases.Refused, LastError = reason, LastErrorUtc = nowUtc, NoticesSent = [], InstallStartedUtc = null, PrepareStartedUtc = null };
    }

    /// <summary>
    /// Takes what came of a prepare or install action. Only the phase that asked for it takes it (a late answer after a
    /// restart changes nothing).
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="install">Whether the action was the install (else the preparation).</param>
    /// <param name="outcome">What came of it.</param>
    /// <param name="currentVersion">The installed version.</param>
    /// <param name="quiet">The quiet time.</param>
    /// <param name="zone">The timezone.</param>
    /// <param name="actions">The log lines.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState Outcome(HostUpdateState state, DateTime nowUtc, bool install, HostUpdateOutcome outcome, string currentVersion, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        if (state.Phase != (install ? HostUpdatePhases.Installing : HostUpdatePhases.Preparing))
        {
            return state;
        }

        var reason = outcome.Reason ?? "unknown";
        switch (outcome.Kind)
        {
            case HostUpdateOutcome.OkKind when install:
                return state;
            case HostUpdateOutcome.OkKind:
                var countdownAt = Later((state.ScheduledUtc ?? nowUtc) - Countdown, nowUtc);
                actions.Add(HostUpdateAction.LogOf($"The update to {state.LatestVersion} is downloaded and checked; the countdown starts at {FormatLocal(countdownAt, zone)}."));
                return state with { Phase = HostUpdatePhases.Ready, PrepareStartedUtc = null };
            case HostUpdateOutcome.RefusedKind:
                return Refused(state, nowUtc, reason, actions);
            case HostUpdateOutcome.NotYetKind:
                return NotYet(state, nowUtc, reason, quiet, zone, actions);
            case HostUpdateOutcome.PausedKind:
                return Paused(state, nowUtc, actions);
            case HostUpdateOutcome.BusyKind:
                return WatchRunning(install ? state with { Attempts = Math.Max(0, state.Attempts - 1) } : state, nowUtc, currentVersion, actions);
            default:
                if (outcome.IsCheckFailure)
                {
                    return CheckUnreachable(state, nowUtc, reason, quiet, zone, actions);
                }

                return install
                    ? InstallDidNotStart(state, nowUtc, reason, quiet, zone, actions)
                    : InstallDidNotStart(state with { Attempts = state.Attempts + 1 }, nowUtc, reason, quiet, zone, actions);
        }
    }

    /// <summary>
    /// The update check has no newer offer for this server yet (the release isn't offered to it yet, or it was
    /// withdrawn): not a refusal and not a try. The latest file is read again and the update planned 12 hours later.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="reason">Why.</param>
    /// <param name="quiet">The quiet time.</param>
    /// <param name="zone">The timezone.</param>
    /// <param name="actions">The log line.</param>
    /// <returns>The new state.</returns>
    public static HostUpdateState NotYet(HostUpdateState state, DateTime nowUtc, string reason, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        var next = NextQuietTime(nowUtc + OfferRetryAfter, quiet, zone);
        actions.Add(HostUpdateAction.LogOf($"The update check has no update to {state.LatestVersion} for this server yet ({reason}); the latest file is read again in {OfferRetryAfter.TotalHours:0} hours and the update is planned for {FormatLocal(next, zone)}."));
        return Plan(
            state with
            {
                LastError = reason,
                LastErrorUtc = nowUtc,
                NextCheckUtc = nowUtc + OfferRetryAfter,
                DeadlineUtc = Later(state.DeadlineUtc ?? next, next),
                InstallStartedUtc = null,
            },
            next,
            quiet,
            zone);
    }

    /// <summary>
    /// Auto-updates are paused by the hub (<c>available: false</c>): clears any pending offer and banner without
    /// recording an error or counting an attempt, and checks again after <see cref="OfferRetryAfter"/>.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="actions">The log lines.</param>
    /// <returns>The cleared state.</returns>
    public static HostUpdateState Paused(HostUpdateState state, DateTime nowUtc, List<HostUpdateAction> actions)
    {
        if (state.LatestVersion is { } planned && state.Phase != HostUpdatePhases.None)
        {
            actions.Add(HostUpdateAction.LogOf($"Auto-updates are paused by the hub; the pending update to {planned} was cleared."));
        }

        return state with
        {
            LatestVersion = null,
            ReleaseDate = null,
            NotesEn = null,
            NotesVi = null,
            DetectedUtc = null,
            DeadlineUtc = null,
            ScheduledUtc = null,
            Phase = HostUpdatePhases.None,
            Attempts = 0,
            LastError = null,
            LastErrorUtc = null,
            MissedWindows = 0,
            NoticesSent = [],
            InstallStartedUtc = null,
            InstallFromVersion = null,
            PrepareStartedUtc = null,
            NextCheckUtc = nowUtc + OfferRetryAfter,
        };
    }

    /// <summary>
    /// Clears a pending non-installing update plan when an explicit update check sees that hub auto-updates are paused.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="nowUtc">Now.</param>
    /// <param name="actions">The log lines.</param>
    /// <returns>The cleared state, or <paramref name="state"/> when nothing pending can be cleared.</returns>
    public static HostUpdateState ClearIfPaused(HostUpdateState state, DateTime nowUtc, List<HostUpdateAction> actions) =>
        state.Phase is HostUpdatePhases.None or HostUpdatePhases.Installing or HostUpdatePhases.Done
            ? state
            : Paused(state, nowUtc, actions);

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
            return state with { Phase = HostUpdatePhases.Failed, LastError = reason, LastErrorUtc = nowUtc, NoticesSent = [], InstallStartedUtc = null, PrepareStartedUtc = null };
        }

        var retry = NextQuietTime(nowUtc + Lead, quiet, zone);
        var nextDeadline = Later(state.DeadlineUtc ?? retry, retry);
        actions.Add(HostUpdateAction.LogOf($"The update to {state.LatestVersion} could not start ({reason}); try {state.Attempts + 1} of {MaxAttempts} at {FormatLocal(retry, zone)}."));
        return Plan(state with { LastError = reason, LastErrorUtc = nowUtc, InstallStartedUtc = null, DeadlineUtc = nextDeadline }, retry, quiet, zone);
    }

    /// <summary>Notes that the update check could not be reached (no network): retries at the next quiet time without using an attempt.</summary>
    private static HostUpdateState CheckUnreachable(HostUpdateState state, DateTime nowUtc, string reason, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        var retry = NextQuietTime(nowUtc + Lead, quiet, zone);
        var nextDeadline = Later(state.DeadlineUtc ?? retry, retry);
        actions.Add(HostUpdateAction.LogOf($"The update check for {state.LatestVersion} could not be reached ({reason}); trying again at {FormatLocal(retry, zone)} (attempt not counted)."));
        return Plan(state with { LastError = reason, LastErrorUtc = nowUtc, InstallStartedUtc = null, DeadlineUtc = nextDeadline }, retry, quiet, zone);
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

    /// <summary>A try that didn't bring the new version: planned again, or given up after <see cref="MaxAttempts"/> tries.</summary>
    private static HostUpdateState TryFailed(HostUpdateState state, DateTime nowUtc, string why, TimeOnly quiet, TimeZoneInfo zone, List<HostUpdateAction> actions)
    {
        var latest = state.LatestVersion;
        if (state.Attempts >= MaxAttempts)
        {
            actions.Add(HostUpdateAction.LogOf($"The update to {latest} failed {state.Attempts} times ({why}); it is not tried again by itself. Update from the admin panel's Updates page, or wait for the next version."));
            return state with { Phase = HostUpdatePhases.Failed, LastError = why, LastErrorUtc = nowUtc, NoticesSent = [], InstallStartedUtc = null };
        }

        var retry = NextQuietTime(nowUtc + Lead, quiet, zone);
        var nextDeadline = Later(state.DeadlineUtc ?? retry, retry);
        actions.Add(HostUpdateAction.LogOf($"The update to {latest} did not finish ({why}); try {state.Attempts + 1} of {MaxAttempts} at {FormatLocal(retry, zone)}."));
        return Plan(state with { LastError = why, LastErrorUtc = nowUtc, DeadlineUtc = nextDeadline }, retry, quiet, zone);
    }

    /// <summary>An update already runs (the host started it from the Updates page): watched, no countdown, not a try.</summary>
    private static HostUpdateState WatchRunning(HostUpdateState state, DateTime nowUtc, string currentVersion, List<HostUpdateAction> actions)
    {
        actions.Add(HostUpdateAction.LogOf($"An update is already running (started from the Updates page): it is watched; no countdown, and it is not counted as a try of the update to {state.LatestVersion}."));
        return state with
        {
            Phase = HostUpdatePhases.Installing,
            InstallStartedUtc = nowUtc,
            InstallFromVersion = currentVersion,
            NoticesSent = [],
            PrepareStartedUtc = null,
        };
    }

    private static HostUpdateState Plan(HostUpdateState state, DateTime scheduledUtc, TimeOnly quiet, TimeZoneInfo zone) => state with
    {
        Phase = HostUpdatePhases.Scheduled,
        ScheduledUtc = scheduledUtc,
        NoticesSent = [],
        InstallStartedUtc = null,
        PrepareStartedUtc = null,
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
