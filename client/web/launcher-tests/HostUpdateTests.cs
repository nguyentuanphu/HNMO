// The host update flow (owner, 12 Dec 2026; bridge/HostUpdatePlanner.cs, LatestReleaseFile.cs, HostUpdateService.cs):
// when a newer version installs (the quiet time in the host's timezone, DST gaps and overlaps, the three-day deadline,
// missed quiet times, the computer off past the deadline), the countdown notices, the refused update that is never
// tried again by itself, the one-time popup and tray balloon, and the signed latest file (good, tampered, other key,
// old copy, not JSON, not a latest file, 404, offline). Every key is made here.
using System.Globalization;
using System.Net;
using System.Text;
using HNMO.Interfaces;
using HNMO.Tray;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class HostUpdateTests
{
    private static readonly TimeZoneInfo Sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly TimeZoneInfo Saigon = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    private static readonly TimeOnly Four = new(4, 0);
    private static readonly LatestRelease Release106 = new("1.0.6", "2026-12-14", "Fixes.", "Sửa lỗi.");

    private static DateTime Utc(string text) => DateTime.SpecifyKind(DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal), DateTimeKind.Utc);

    private static DateTime Local(string text, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(text, CultureInfo.InvariantCulture), zone);

    // ---------- quiet time ----------
    [Test]
    public void QuietTimeIsTheNextFourOClockInTheHostTimezone()
    {
        // 21:00 Sydney (AEDT, UTC+11) on 12 Dec: the next 04:00 Sydney is 13 Dec 04:00 = 12 Dec 17:00 UTC.
        Assert.That(HostUpdatePlanner.NextQuietTime(Utc("2026-12-12T10:00:00Z"), Four, Sydney), Is.EqualTo(Utc("2026-12-12T17:00:00Z")));

        // Exactly at the quiet time: the next one (strictly after).
        Assert.That(HostUpdatePlanner.NextQuietTime(Utc("2026-12-12T17:00:00Z"), Four, Sydney), Is.EqualTo(Utc("2026-12-13T17:00:00Z")));

        // Another timezone: 04:00 in Ho Chi Minh City (UTC+7).
        Assert.That(HostUpdatePlanner.NextQuietTime(Utc("2026-12-12T10:00:00Z"), Four, Saigon), Is.EqualTo(Utc("2026-12-12T21:00:00Z")));
    }

    [Test]
    public void QuietTimeInsideTheSpringForwardGapMovesToTheFirstMinuteAfterIt()
    {
        // New York, 8 Mar 2026: 02:00 EST jumps to 03:00 EDT, so 02:30 doesn't exist; it becomes 03:00 EDT = 07:00 UTC.
        var quiet = new TimeOnly(2, 30);
        var next = HostUpdatePlanner.NextQuietTime(Utc("2026-03-07T12:00:00Z"), quiet, NewYork);
        Assert.That(next, Is.EqualTo(Utc("2026-03-08T07:00:00Z")));

        // Sydney, 4 Oct 2026: 02:00 AEST jumps to 03:00 AEDT; 02:30 becomes 03:00 AEDT = 3 Oct 16:00 UTC.
        Assert.That(HostUpdatePlanner.NextQuietTime(Utc("2026-10-03T00:00:00Z"), quiet, Sydney), Is.EqualTo(Utc("2026-10-03T16:00:00Z")));

        // The day after the gap is a normal 02:30 again (EDT, UTC-4).
        Assert.That(HostUpdatePlanner.NextQuietTime(next, quiet, NewYork), Is.EqualTo(Utc("2026-03-09T06:30:00Z")));
    }

    [Test]
    public void QuietTimeThatHappensTwiceIsTheFirstOne()
    {
        // New York, 1 Nov 2026: 01:30 happens twice (EDT, then EST); the first is 05:30 UTC, the second 06:30 UTC.
        var next = HostUpdatePlanner.NextQuietTime(Utc("2026-10-31T12:00:00Z"), new TimeOnly(1, 30), NewYork);
        Assert.That(next, Is.EqualTo(Utc("2026-11-01T05:30:00Z")));

        // Sydney, 5 Apr 2026: 02:30 happens twice (AEDT then AEST): the first is 4 Apr 15:30 UTC.
        Assert.That(HostUpdatePlanner.NextQuietTime(Utc("2026-04-04T00:00:00Z"), new TimeOnly(2, 30), Sydney), Is.EqualTo(Utc("2026-04-04T15:30:00Z")));
    }

    [Test]
    public void QuietTimeSettingIsReadOrDefaultsToFour()
    {
        Assert.That(HostUpdatePlanner.QuietTimeOrDefault("03:15"), Is.EqualTo(new TimeOnly(3, 15)));
        Assert.That(HostUpdatePlanner.QuietTimeOrDefault("3:15"), Is.EqualTo(new TimeOnly(3, 15)));
        Assert.That(HostUpdatePlanner.QuietTimeOrDefault(null), Is.EqualTo(Four));
        Assert.That(HostUpdatePlanner.QuietTimeOrDefault("25:00"), Is.EqualTo(Four));
        Assert.That(HostUpdatePlanner.QuietTimeOrDefault("4am"), Is.EqualTo(Four));
        Assert.That(HostSettings.IsValidQuietTime("04:00"), Is.True);
        Assert.That(HostSettings.IsValidQuietTime(string.Empty), Is.True);
        Assert.That(HostSettings.IsValidQuietTime("24:00"), Is.False);
        Assert.That(HostSettingsValidator.Validate(new HostSettings { HostUpdateQuietTime = "nope" }).Any(e => e.Contains("HostUpdateQuietTime", StringComparison.Ordinal)), Is.True);
        Assert.That(HostSettingsValidator.Validate(new HostSettings { HostUpdateQuietTime = "05:30" }).Any(e => e.Contains("HostUpdateQuietTime", StringComparison.Ordinal)), Is.False);
    }

    // ---------- detection ----------
    [Test]
    public void ANewerVersionIsScheduledAtTheNextQuietTimeWithAThreeDayDeadline()
    {
        var now = Local("2026-12-12 21:00", Sydney);
        var actions = new List<HostUpdateAction>();
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", now, Four, Sydney, actions);

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.LatestVersion, Is.EqualTo("1.0.6"));
        Assert.That(state.DetectedUtc, Is.EqualTo(now));
        Assert.That(state.DeadlineUtc, Is.EqualTo(now.AddDays(3)));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-13 04:00", Sydney)));
        Assert.That(state.LastCheckOk, Is.True);
        Assert.That(actions.Single().Kind, Is.EqualTo(HostUpdateAction.Log));
    }

    [Test]
    public void DetectedShortlyBeforeTheQuietTimeWaitsForTheNextDay()
    {
        // Seen at 03:30: less than an hour before 04:00, so the host gets a day's warning (04:00 tomorrow).
        var now = Local("2026-12-13 03:30", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", now, Four, Sydney, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-14 04:00", Sydney)));
    }

    [Test]
    public void TheSameOrAnOlderLatestFileKeepsTheSchedule()
    {
        var now = Local("2026-12-12 21:00", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", now, Four, Sydney, []);

        var actions = new List<HostUpdateAction>();
        var again = HostUpdatePlanner.Detected(state, Release106 with { NotesEn = "Fixes, corrected." }, "1.0.5", now.AddDays(1), Four, Sydney, actions);
        Assert.That(again.DetectedUtc, Is.EqualTo(state.DetectedUtc));
        Assert.That(again.ScheduledUtc, Is.EqualTo(state.ScheduledUtc));
        Assert.That(again.NotesEn, Is.EqualTo("Fixes, corrected."));
        Assert.That(actions, Is.Empty);

        // An old copy (a cache or a replayed file) never moves back.
        var old = HostUpdatePlanner.Detected(state, new LatestRelease("1.0.5", "2026-12-01", "Old.", "Cũ."), "1.0.5", now.AddDays(1), Four, Sydney, actions);
        Assert.That(old.LatestVersion, Is.EqualTo("1.0.6"));
        Assert.That(old.NotesEn, Is.EqualTo("Fixes."));

        // Not newer than this HNMO: nothing.
        var installed = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.6", now, Four, Sydney, actions);
        Assert.That(installed.Phase, Is.EqualTo(HostUpdatePhases.None));
        Assert.That(actions, Is.Empty);

        // A newer one starts again.
        var newer = HostUpdatePlanner.Detected(state with { Attempts = 2, PopupShownVersion = "1.0.6" }, new LatestRelease("1.0.7", "2026-12-20", "N", "N"), "1.0.5", now.AddDays(2), Four, Sydney, actions);
        Assert.That(newer.LatestVersion, Is.EqualTo("1.0.7"));
        Assert.That(newer.Attempts, Is.EqualTo(0));
        Assert.That(newer.DeadlineUtc, Is.EqualTo(now.AddDays(5)));
        Assert.That(HostUpdatePlanner.ShouldShowPopup(newer, "1.0.5"), Is.True);
    }

    [Test]
    public void TheLatestFileIsReadWeeklyAndAFailedReadIsTriedAgainLaterQuietly()
    {
        var now = Utc("2026-12-12T00:00:00Z");
        Assert.That(HostUpdatePlanner.IsCheckDue(new HostUpdateState(), now), Is.True);

        var ok = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.6", now, Four, Sydney, []);
        Assert.That(HostUpdatePlanner.IsCheckDue(ok, now.AddDays(6)), Is.False);
        Assert.That(HostUpdatePlanner.IsCheckDue(ok, now.AddDays(7)), Is.True);

        var failed = HostUpdatePlanner.CheckFailed(ok, now, "offline");
        Assert.That(failed.Phase, Is.EqualTo(ok.Phase));
        Assert.That(failed.LastCheckProblem, Is.EqualTo("offline"));
        Assert.That(HostUpdatePlanner.IsCheckDue(failed, now.AddHours(11)), Is.False);
        Assert.That(HostUpdatePlanner.IsCheckDue(failed, now.AddHours(12)), Is.True);
    }

    // ---------- countdown and install ----------
    [Test]
    public void TheCountdownSendsTenFiveAndOneMinuteNoticesThenInstallsOnce()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var restart = state.ScheduledUtc!.Value;
        var notices = new List<int>();
        var installs = 0;
        for (var t = restart.AddMinutes(-30); t <= restart.AddMinutes(2); t = t.AddSeconds(30))
        {
            var actions = new List<HostUpdateAction>();
            state = HostUpdatePlanner.Step(state, t, "1.0.5", Four, Sydney, false, null, actions);
            notices.AddRange(actions.Where(a => a.Kind == HostUpdateAction.Notice).Select(a => a.MinutesLeft));
            installs += actions.Count(a => a.Kind == HostUpdateAction.Install);
            if (t < restart.AddMinutes(-10))
            {
                Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled), $"no countdown yet at {t:O}");
            }
        }

        Assert.That(notices, Is.EqualTo(new[] { 10, 5, 1 }));
        Assert.That(installs, Is.EqualTo(1));
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Installing));
        Assert.That(state.Attempts, Is.EqualTo(1));
        Assert.That(state.InstallFromVersion, Is.EqualTo("1.0.5"));
    }

    [Test]
    public void AMissedQuietTimeBeforeTheDeadlineMovesToTheNextQuietTime()
    {
        // Seen 12 Dec 21:00; 13 Dec 04:00 is missed (the computer was off); HNMO starts at 09:00.
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, Local("2026-12-13 09:00", Sydney), "1.0.5", Four, Sydney, true, null, actions);

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-14 04:00", Sydney)));
        Assert.That(state.MissedWindows, Is.EqualTo(1));
        Assert.That(actions.Any(a => a.Kind is HostUpdateAction.Install or HostUpdateAction.Notice), Is.False, "nothing happens during the day");
    }

    [Test]
    public void TheQuietTimeNeverFallsAfterTheDeadline()
    {
        // Quiet time 22:00, seen at 21:30 (inside the hour of warning): each day's 22:00 is missed; the last plan is the deadline.
        var quiet = new TimeOnly(22, 0);
        var seen = Local("2026-12-12 21:30", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", seen, quiet, Sydney, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-13 22:00", Sydney)));

        // Missed on the 13th and 14th; on the 15th at 06:00 the next 22:00 is after the deadline (21:30): the deadline.
        state = HostUpdatePlanner.Step(state, Local("2026-12-14 06:00", Sydney), "1.0.5", quiet, Sydney, true, null, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-14 22:00", Sydney)));
        state = HostUpdatePlanner.Step(state, Local("2026-12-15 06:00", Sydney), "1.0.5", quiet, Sydney, true, null, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(seen.AddDays(3)));
        Assert.That(state.ScheduledUtc, Is.LessThanOrEqualTo(state.DeadlineUtc));
    }

    [Test]
    public void OffPastTheDeadlineInstallsAtTheNextStartAfterACountdown()
    {
        var seen = Local("2026-12-12 21:00", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", seen, Four, Sydney, []);

        // The computer was off for five days; HNMO starts at 14:00 on the 17th.
        var start = Local("2026-12-17 14:00", Sydney);
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, start, "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Countdown));
        Assert.That(state.ScheduledUtc, Is.EqualTo(start.AddMinutes(10)));
        Assert.That(actions.Where(a => a.Kind == HostUpdateAction.Notice).Select(a => a.MinutesLeft), Is.EqualTo(new[] { 10 }));

        actions.Clear();
        state = HostUpdatePlanner.Step(state, start.AddMinutes(10), "1.0.5", Four, Sydney, false, null, actions);
        Assert.That(actions.Count(a => a.Kind == HostUpdateAction.Install), Is.EqualTo(1));
    }

    [Test]
    public void ALateStartInsideTheWindowStillCountsDownTenMinutes()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var late = Local("2026-12-13 04:20", Sydney);
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, late, "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Countdown));
        Assert.That(state.ScheduledUtc, Is.EqualTo(late.AddMinutes(10)));
        Assert.That(actions.Any(a => a.Kind == HostUpdateAction.Install), Is.False);
    }

    [Test]
    public void ACountdownStartedLateSaysTheRealMinutesLeft()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var actions = new List<HostUpdateAction>();
        HostUpdatePlanner.Step(state, state.ScheduledUtc!.Value.AddMinutes(-3), "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(actions.Where(a => a.Kind == HostUpdateAction.Notice).Select(a => a.MinutesLeft), Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void ChangingTheQuietTimeMovesTheSchedule()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, Local("2026-12-12 21:05", Sydney), "1.0.5", new TimeOnly(2, 0), Sydney, false, null, actions);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-13 02:00", Sydney)));
        Assert.That(state.PlannedQuietTime, Is.EqualTo("02:00"));
        Assert.That(actions.Single().Kind, Is.EqualTo(HostUpdateAction.Log));

        // Another timezone too.
        state = HostUpdatePlanner.Step(state, Local("2026-12-12 21:10", Sydney), "1.0.5", new TimeOnly(2, 0), Saigon, false, null, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-13 02:00", Saigon)));
    }

    [Test]
    public void ARefusedUpdateIsShownAndNeverTriedAgainByItself()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        state = HostUpdatePlanner.Step(state, state.ScheduledUtc!.Value, "1.0.5", Four, Sydney, false, null, []);
        state = HostUpdatePlanner.Step(state, state.ScheduledUtc!.Value, "1.0.5", Four, Sydney, false, null, []);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Installing));

        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Refused(state, state.ScheduledUtc!.Value, "the update check refused this server (HTTP 403 licence withdrawn)", actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Refused));
        Assert.That(state.LastError, Does.Contain("403"));
        Assert.That(HostUpdatePlanner.ShowsBanner(state, "1.0.5"), Is.True);

        // Days pass, HNMO restarts: nothing more.
        for (var day = 0; day < 10; day++)
        {
            actions.Clear();
            state = HostUpdatePlanner.Step(state, Local("2026-12-13 04:00", Sydney).AddDays(day), "1.0.5", Four, Sydney, day % 2 == 0, null, actions);
            Assert.That(actions, Is.Empty);
        }

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Refused));

        // The same latest file read again keeps it refused (no loop through detection either).
        state = HostUpdatePlanner.Detected(state, Release106, "1.0.5", Local("2026-12-20 04:00", Sydney), Four, Sydney, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Refused));

        // The host's Try again plans it at the next quiet time.
        state = HostUpdatePlanner.Retry(state, Local("2026-12-20 12:00", Sydney), Four, Sydney, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-21 04:00", Sydney)));
        Assert.That(state.Attempts, Is.EqualTo(0));
    }

    [Test]
    public void AnInstallThatDidNotFinishIsTriedAtTheNextQuietTimeThenGivesUpAfterThreeTries()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        for (var attempt = 1; attempt <= HostUpdatePlanner.MaxAttempts; attempt++)
        {
            // Count down to the quiet time and install.
            var restart = state.ScheduledUtc!.Value;
            state = HostUpdatePlanner.Step(state, restart.AddMinutes(-10), "1.0.5", Four, Sydney, false, null, []);
            state = HostUpdatePlanner.Step(state, restart, "1.0.5", Four, Sydney, false, null, []);
            Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Installing));
            Assert.That(state.Attempts, Is.EqualTo(attempt));

            // Still installing a few minutes later: wait.
            Assert.That(HostUpdatePlanner.Step(state, restart.AddMinutes(5), "1.0.5", Four, Sydney, false, null, []).Phase, Is.EqualTo(HostUpdatePhases.Installing));

            // HNMO starts again on the old version: the updater rolled back.
            var actions = new List<HostUpdateAction>();
            state = HostUpdatePlanner.Step(state, restart.AddMinutes(8), "1.0.5", Four, Sydney, true, "rolled back: a file check failed", actions);
            if (attempt < HostUpdatePlanner.MaxAttempts)
            {
                Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
                Assert.That(state.LastError, Does.Contain("rolled back"));
                Assert.That(state.ScheduledUtc, Is.GreaterThan(restart.AddMinutes(8)));
            }
        }

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Failed));
        var none = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, state.LastErrorUtc!.Value.AddDays(2), "1.0.5", Four, Sydney, true, null, none);
        Assert.That(none, Is.Empty);
    }

    [Test]
    public void AnInstalledVersionEndsTheFlow()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        state = HostUpdatePlanner.Step(state, state.ScheduledUtc!.Value.AddMinutes(-10), "1.0.5", Four, Sydney, false, null, []);
        state = HostUpdatePlanner.Step(state, state.ScheduledUtc!.Value, "1.0.5", Four, Sydney, false, null, []);
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, state.ScheduledUtc!.Value.AddMinutes(4), "1.0.6", Four, Sydney, true, null, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Done));
        Assert.That(HostUpdatePlanner.ShowsBanner(state, "1.0.6"), Is.False);
        Assert.That(HostUpdatePlanner.ShouldShowPopup(state, "1.0.6"), Is.False);
        Assert.That(actions.Single().Text, Does.Contain("1.0.6 is installed"));
    }

    // ---------- popup once ----------
    [Test]
    public void ThePopupShowsOncePerVersion()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        Assert.That(HostUpdatePlanner.ShouldShowPopup(state, "1.0.5"), Is.True);

        // An older version's call changes nothing.
        Assert.That(HostUpdatePlanner.PopupShown(state, "1.0.4"), Is.SameAs(state));
        Assert.That(HostUpdatePlanner.PopupShown(state, null), Is.SameAs(state));

        state = HostUpdatePlanner.PopupShown(state, "1.0.6");
        Assert.That(HostUpdatePlanner.ShouldShowPopup(state, "1.0.5"), Is.False);
        Assert.That(HostUpdatePlanner.ShowsBanner(state, "1.0.5"), Is.True, "the banner stays");

        // Nothing known, nothing shown.
        Assert.That(HostUpdatePlanner.ShouldShowPopup(new HostUpdateState(), "1.0.5"), Is.False);
    }

    [Test]
    public void TheTrayBalloonShowsOncePerVersion()
    {
        var culture = CultureInfo.GetCultureInfo("en");
        var json = """{"Format":1,"LatestVersion":"1.0.6","Phase":"scheduled"}""";
        var balloon = TrayState.HostUpdateBalloon(json, null, culture);
        Assert.That(balloon, Is.Not.Null);
        Assert.That(balloon!.Value.Version, Is.EqualTo("1.0.6"));
        Assert.That(balloon.Value.Text, Does.Contain("1.0.6"));
        Assert.That(TrayState.HostUpdateBalloon(json, "1.0.6", culture), Is.Null);
        Assert.That(TrayState.HostUpdateBalloon(json, "1.0.6\r\n", culture), Is.Null);
        Assert.That(TrayState.HostUpdateBalloon("""{"Format":1,"LatestVersion":"1.0.7","Phase":"refused"}""", "1.0.6", culture)!.Value.Text, Does.Contain("can't be installed"));
        Assert.That(TrayState.HostUpdateBalloon(json, null, CultureInfo.GetCultureInfo("vi"))!.Value.Text, Does.Contain("Đã có HNMO 1.0.6"));
        Assert.That(TrayState.HostUpdateBalloon("""{"Format":1,"LatestVersion":"1.0.6","Phase":"done"}""", null, culture), Is.Null);
        Assert.That(TrayState.HostUpdateBalloon("{bad", null, culture), Is.Null);
        Assert.That(TrayState.HostUpdateBalloon(null, null, culture), Is.Null);
    }

    // ---------- the latest file ----------
    [Test]
    public void ASignedLatestFileIsRead()
    {
        var key = TestKey.Create();
        var bytes = LatestJson("1.0.6");
        var release = LatestReleaseFile.Check(bytes, key.SignatureFile(bytes), new UpdateTrust([key.PublicPem]), out var problem);
        Assert.That(problem, Is.Null);
        Assert.That(release, Is.EqualTo(new LatestRelease("1.0.6", "2026-12-14", "Fixes and the host update flow.", "Sửa lỗi và tự cập nhật.")));
    }

    [Test]
    public void ATamperedOrForeignLatestFileIsRefused()
    {
        var key = TestKey.Create();
        var other = TestKey.Create();
        var trust = new UpdateTrust([key.PublicPem]);
        var bytes = LatestJson("1.0.6");
        var signature = key.SignatureFile(bytes);

        var tampered = LatestJson("9.9.9");
        Assert.That(LatestReleaseFile.Check(tampered, signature, trust, out var problem), Is.Null);
        Assert.That(problem, Does.Contain("signature"));

        Assert.That(LatestReleaseFile.Check(bytes, other.SignatureFile(bytes), trust, out problem), Is.Null, "a key not built in");
        Assert.That(problem, Does.Contain("signature"));

        Assert.That(LatestReleaseFile.Check(bytes, null, trust, out problem), Is.Null, "no signature");
        Assert.That(LatestReleaseFile.Check(bytes, key.SignatureFile(bytes), new UpdateTrust([key.PublicPem], [key.KeyId]), out problem), Is.Null, "a revoked key");

        // Negative control: the same bytes and signature with the right trust pass.
        Assert.That(LatestReleaseFile.Check(bytes, signature, trust, out problem), Is.Not.Null);
    }

    [Test]
    public void ASignedFileThatIsNotALatestFileIsRefused()
    {
        var key = TestKey.Create();
        var trust = new UpdateTrust([key.PublicPem]);
        string? problem;
        foreach (var (json, why) in new[]
        {
            ("""{"schemaVersion":1,"version":"1.0.6","channel":"official","files":[]}""", "artifactType"),
            ("""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"beta","version":"1.0.6","releaseDate":"2026-12-14"}""", "official"),
            ("""{"schemaVersion":2,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6","releaseDate":"2026-12-14"}""", "schemaVersion"),
            ("""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6-beta","releaseDate":"2026-12-14"}""", "version"),
            ("""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6","releaseDate":"14/12/2026"}""", "releaseDate"),
            ("""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6","releaseDate":"2026-12-14","notes":"x"}""", "notes"),
            ("""not json""", "JSON"),
            ("""[1]""", "object"),
        })
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            Assert.That(LatestReleaseFile.Check(bytes, key.SignatureFile(bytes), trust, out problem), Is.Null, json);
            Assert.That(problem, Does.Contain(why), json);
        }

        var huge = new byte[LatestReleaseFile.MaxBytes + 1];
        Assert.That(LatestReleaseFile.Check(huge, key.SignatureFile(huge), trust, out problem), Is.Null);
        Assert.That(problem, Does.Contain("too large"));

        // A latest file is never a manifest either: the updater requires "files".
        var latest = LatestJson("1.0.6");
        Assert.That(UpdateManifestHasFiles(latest), Is.False);
    }

    [Test]
    public void LongNotesAreClipped()
    {
        var long_ = new string('a', LatestReleaseFile.MaxNotesLength + 50);
        var bytes = Encoding.UTF8.GetBytes($$$"""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6","releaseDate":"2026-12-14","notes":{"en":"{{{long_}}}"}}""");
        var release = LatestReleaseFile.Parse(bytes, out _);
        Assert.That(release!.NotesEn, Has.Length.EqualTo(LatestReleaseFile.MaxNotesLength));
        Assert.That(release.NotesVi, Is.Empty);
    }

    [Test]
    public async Task FetchingIsQuietWhenOfflineMissingOrBroken()
    {
        var key = TestKey.Create();
        var trust = new UpdateTrust([key.PublicPem]);
        var bytes = LatestJson("1.0.6");
        const string url = "https://download.example.test/latest.json";

        async Task<(LatestRelease? Release, string? Problem)> Fetch(Func<HttpRequestMessage, HttpResponseMessage> answer)
        {
            using var http = new HttpClient(new Stub(answer));
            return await LatestReleaseFile.FetchAsync(http, url, trust, CancellationToken.None);
        }

        var good = await Fetch(r => r.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? Ok(key.SignatureFile(bytes)) : Ok(bytes));
        Assert.That(good.Release?.Version, Is.EqualTo("1.0.6"), good.Problem);

        var missing = await Fetch(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        Assert.That(missing.Release, Is.Null);
        Assert.That(missing.Problem, Does.Contain("404"));

        var noSig = await Fetch(r => r.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.NotFound) : Ok(bytes));
        Assert.That(noSig.Problem, Does.Contain("no signature"));

        var offline = await Fetch(_ => throw new HttpRequestException("No such host is known."));
        Assert.That(offline.Release, Is.Null);
        Assert.That(offline.Problem, Does.Contain("can't be read"));

        var broken = await Fetch(r => r.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? Ok(key.SignatureFile(Encoding.UTF8.GetBytes("{oops"))) : Ok(Encoding.UTF8.GetBytes("{oops")));
        Assert.That(broken.Problem, Does.Contain("JSON"));

        var tooBig = await Fetch(_ => Ok(new byte[LatestReleaseFile.MaxBytes + 10]));
        Assert.That(tooBig.Problem, Does.Contain("too large"));

        using var plain = new HttpClient(new Stub(_ => Ok(bytes)));
        var http = await LatestReleaseFile.FetchAsync(plain, "http://download.example.test/latest.json", trust, CancellationToken.None);
        Assert.That(http.Problem, Does.Contain("HTTPS"));
    }

    // ---------- the service (state file, actions) ----------
    [Test]
    public async Task TheServiceDetectsSchedulesCountsDownAndInstallsOnceThenStopsWhenRefused()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-hostupdate-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new ManualClock(Local("2026-12-13 03:00", Sydney));
            var actions = new FakeActions { InstallResult = (false, true, "the update check refused this server (HTTP 403 licence withdrawn)") };
            var reads = 0;
            var service = new HostUpdateService(
                save,
                actions,
                _ =>
                {
                    reads++;
                    return Task.FromResult<(LatestRelease?, string?)>((Release106, null));
                },
                () => (Four, Sydney),
                clock,
                NullLogger.Instance);

            // 03:00: seen; 04:00 is less than an hour away, so it is planned for 04:00 the next day.
            await service.TickAsync(true, CancellationToken.None);
            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.6"));
            Assert.That(view.Banner, Is.True);
            Assert.That(view.Popup, Is.True);
            Assert.That(view.ScheduledLocal, Is.EqualTo("2026-12-14 04:00"));
            Assert.That(File.Exists(service.StatePath), Is.True);
            Assert.That(actions.Logs.Single(), Does.Contain("1.0.6 is available"));

            // The popup once.
            Assert.That(await service.PopupShownAsync("1.0.6", CancellationToken.None), Is.True);
            Assert.That(await service.PopupShownAsync("1.0.6", CancellationToken.None), Is.False);
            Assert.That(service.View().Popup, Is.False);

            // A restart in between keeps the schedule (state on disk) and doesn't read the latest file again within the week.
            clock.Now = Local("2026-12-13 12:00", Sydney);
            await service.TickAsync(true, CancellationToken.None);
            Assert.That(reads, Is.EqualTo(1));
            Assert.That(service.View().ScheduledLocal, Is.EqualTo("2026-12-14 04:00"));

            // The countdown and the install.
            for (clock.Now = Local("2026-12-14 03:45", Sydney); clock.Now <= Local("2026-12-14 04:01", Sydney); clock.Now = clock.Now.AddSeconds(30))
            {
                await service.TickAsync(false, CancellationToken.None);
            }

            Assert.That(actions.Notices, Is.EqualTo(new[] { (10, false), (5, false), (1, true) }));
            Assert.That(actions.Installs, Is.EqualTo(1));
            view = service.View();
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.Refused));
            Assert.That(view.LastError, Does.Contain("403"));
            Assert.That(view.Banner, Is.True);

            // Refused: no loop, not even after restarts and days.
            for (var day = 0; day < 4; day++)
            {
                clock.Now = Local("2026-12-15 04:00", Sydney).AddDays(day);
                await service.TickAsync(day % 2 == 0, CancellationToken.None);
            }

            Assert.That(actions.Installs, Is.EqualTo(1));
            Assert.That(actions.Logs.Any(l => l.Contains("refused", StringComparison.Ordinal)), Is.True);
            Assert.That(actions.Logs.Count(l => l.StartsWith("In-game notice", StringComparison.Ordinal)), Is.EqualTo(3));

            // A broken state file is a new state, not a crash.
            File.WriteAllText(service.StatePath, "{broken");
            Assert.That(HostUpdateService.Load(service.StatePath).Phase, Is.EqualTo(HostUpdatePhases.None));
        }
        finally
        {
            if (Directory.Exists(save))
            {
                Directory.Delete(save, true);
            }
        }
    }

    [Test]
    public async Task TheServiceNotesAFailedReadAndAnUpdaterThatDidNotStart()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-hostupdate-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new ManualClock(Local("2026-12-13 10:00", Sydney));
            var actions = new FakeActions { InstallResult = (false, false, "HNMO can't update itself here (no manifest.json)") };
            (LatestRelease?, string?) answer = (null, "no latest file is published (404)");
            var service = new HostUpdateService(save, actions, _ => Task.FromResult(answer), () => (Four, Sydney), clock, NullLogger.Instance);

            await service.TickAsync(true, CancellationToken.None);
            var view = service.View();
            Assert.That(view.Banner, Is.False);
            Assert.That(view.LastCheckProblem, Does.Contain("404"));
            Assert.That(actions.Logs, Is.Empty, "a failed read is quiet");

            // 12 hours later it is read again and found.
            answer = (Release106, null);
            clock.Now = clock.Now.AddHours(12);
            await service.TickAsync(false, CancellationToken.None);
            Assert.That(service.View().Latest, Is.EqualTo("1.0.6"));

            // At the quiet time the updater can't start: it counts as a try and moves to the next quiet time.
            var scheduled = service.View().ScheduledUtc!.Value;
            clock.Now = scheduled.AddMinutes(-10);
            await service.TickAsync(false, CancellationToken.None);
            clock.Now = scheduled;
            await service.TickAsync(false, CancellationToken.None);
            view = service.View();
            Assert.That(actions.Installs, Is.EqualTo(1));
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
            Assert.That(view.Attempts, Is.EqualTo(1));
            Assert.That(view.LastError, Does.Contain("manifest.json"));
            Assert.That(view.ScheduledUtc, Is.GreaterThan(scheduled));
        }
        finally
        {
            if (Directory.Exists(save))
            {
                Directory.Delete(save, true);
            }
        }
    }

    private static bool UpdateManifestHasFiles(byte[] bytes)
    {
        using var document = System.Text.Json.JsonDocument.Parse(bytes);
        return document.RootElement.TryGetProperty("files", out _);
    }

    private static byte[] LatestJson(string version) => Encoding.UTF8.GetBytes(
        $$$"""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"{{{version}}}","releaseDate":"2026-12-14","notes":{"en":"Fixes and the host update flow.","vi":"Sửa lỗi và tự cập nhật."}}""" + "\n");

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }

    private sealed class ManualClock(DateTime start) : TimeProvider
    {
        public DateTime Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(this.Now, DateTimeKind.Utc));
    }

    private sealed class FakeActions : IHostUpdateActions
    {
        public List<(int Minutes, bool Save)> Notices { get; } = [];

        public List<string> Logs { get; } = [];

        public int Installs { get; private set; }

        public (bool Started, bool Refused, string? Reason) InstallResult { get; set; }

        public string CurrentVersion => "1.0.5";

        public string? LastInstallProblem() => null;

        public Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken)
        {
            this.Notices.Add((minutesLeft, savePlayers));
            return Task.CompletedTask;
        }

        public Task LogAsync(string text, CancellationToken cancellationToken)
        {
            this.Logs.Add(text);
            return Task.CompletedTask;
        }

        public Task<(bool Started, bool Refused, string? Reason)> InstallAsync(CancellationToken cancellationToken)
        {
            this.Installs++;
            return Task.FromResult(this.InstallResult);
        }
    }

    private sealed class TestKey
    {
        private Ed25519PrivateKeyParameters _private = null!;

        public byte[] PublicPem { get; private set; } = [];

        public string KeyId => UpdateTrust.KeyIdOf(this.PublicPem)!;

        public static TestKey Create()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var pair = generator.GenerateKeyPair();
            using var text = new StringWriter();
            var writer = new PemWriter(text);
            writer.WriteObject(pair.Public);
            writer.Writer.Flush();
            return new TestKey { _private = (Ed25519PrivateKeyParameters)pair.Private, PublicPem = Encoding.ASCII.GetBytes(text.ToString()) };
        }

        public byte[] SignatureFile(byte[] data)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, this._private);
            signer.BlockUpdate(data, 0, data.Length);
            var signature = Convert.ToBase64String(signer.GenerateSignature());
            return Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"algorithm":"Ed25519","keyId":"{{this.KeyId}}","signature":"{{signature}}"}""" + "\n");
        }
    }
}
