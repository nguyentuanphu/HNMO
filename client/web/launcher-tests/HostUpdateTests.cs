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

    /// <summary>One step; a preparation it starts succeeds at once (the update check offers it and it downloads), and the step runs again.</summary>
    private static HostUpdateState Run(HostUpdateState state, DateTime t, string current, TimeOnly quiet, TimeZoneInfo zone, bool atStart, string? last, List<HostUpdateAction> actions, bool busy = false, HostUpdateOutcome? prepared = null)
    {
        state = HostUpdatePlanner.Step(state, t, current, quiet, zone, atStart, last, busy, actions);
        if (state.Phase == HostUpdatePhases.Preparing && actions.Any(a => a.Kind == HostUpdateAction.Prepare))
        {
            state = HostUpdatePlanner.Outcome(state, t, false, prepared ?? HostUpdateOutcome.Ok, current, quiet, zone, actions);
            state = HostUpdatePlanner.Step(state, t, current, quiet, zone, false, last, busy, actions);
        }

        return state;
    }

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

        // An older version than the planned one (a signed withdrawal) drops the plan, said in the log; never a downgrade.
        var old = HostUpdatePlanner.Detected(state, new LatestRelease("1.0.5", "2026-12-01", "Old.", "Cũ."), "1.0.5", now.AddDays(1), Four, Sydney, actions);
        Assert.That(old.LatestVersion, Is.Null);
        Assert.That(old.Phase, Is.EqualTo(HostUpdatePhases.None));
        Assert.That(actions.Single().Text, Does.Contain("withdrawn"));
        actions.Clear();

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
    public void TheLatestFileIsReadDailyAndAFailedReadIsTriedAgainLaterQuietly()
    {
        var now = Utc("2026-12-12T00:00:00Z");
        Assert.That(HostUpdatePlanner.IsCheckDue(new HostUpdateState(), now), Is.True);

        var ok = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.6", now, Four, Sydney, []);
        Assert.That(HostUpdatePlanner.IsCheckDue(ok, now.AddHours(23)), Is.False);
        Assert.That(HostUpdatePlanner.IsCheckDue(ok, now.AddDays(1)), Is.True);

        var failed = HostUpdatePlanner.CheckFailed(ok, now, "offline");
        Assert.That(failed.Phase, Is.EqualTo(ok.Phase));
        Assert.That(failed.LastCheckProblem, Is.EqualTo("offline"));
        Assert.That(HostUpdatePlanner.IsCheckDue(failed, now.AddHours(11)), Is.False);
        Assert.That(HostUpdatePlanner.IsCheckDue(failed, now.AddHours(12)), Is.True);
    }

    [Test]
    public void DailyOffsetSpreadsServersAndOldSevenDayStateIsDueImmediately()
    {
        var offsetA = HostUpdatePlanner.DailyOffset("server-a");
        var offsetB = HostUpdatePlanner.DailyOffset("server-b");
        Assert.Multiple(() =>
        {
            Assert.That(offsetA, Is.GreaterThanOrEqualTo(TimeSpan.Zero).And.LessThan(TimeSpan.FromDays(1)));
            Assert.That(offsetB, Is.GreaterThanOrEqualTo(TimeSpan.Zero).And.LessThan(TimeSpan.FromDays(1)));
            Assert.That(offsetA, Is.Not.EqualTo(offsetB));
        });

        // A server whose saved state checked 2 days ago under the old 7-day rule must check immediately under the daily rule.
        var now = Utc("2027-01-02T12:00:00Z");
        var oldState = new HostUpdateState { LastCheckUtc = now.AddDays(-2), LastCheckOk = true };
        Assert.That(HostUpdatePlanner.IsCheckDue(oldState, now, offsetA), Is.True);

        // And the optional Hub trial-offer check stays weekly (not called on the daily check).
        var recentTrial = new HostUpdateState { LastTrialCheckUtc = now.AddDays(-1) };
        Assert.That(HostUpdatePlanner.IsTrialCheckDue(recentTrial, now), Is.False);
        Assert.That(HostUpdatePlanner.IsTrialCheckDue(recentTrial, now.AddDays(6)), Is.True);
    }

    [Test]
    public void FourteenDaysEveningOnlyComputer_QuietTime0400_ReportsDayByDay()
    {
        var startDay = new DateOnly(2027, 1, 1);
        var state = new HostUpdateState();
        var totalInstalls = 0;
        var totalPrepares = 0;
        var totalNotices = 0;
        DateOnly? installedOn = null;

        for (var day = 0; day < 14 && totalInstalls == 0; day++)
        {
            var date = startDay.AddDays(day);
            var dayActions = new List<HostUpdateAction>();
            var atStart = true;

            for (var minute = 18 * 60; minute <= 23 * 60 && totalInstalls == 0; minute++)
            {
                var localDt = date.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)));
                var nowUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDt, DateTimeKind.Unspecified), Sydney);
                if (HostUpdatePlanner.IsCheckDue(state, nowUtc))
                {
                    state = HostUpdatePlanner.Detected(state, Release106, "1.0.5", nowUtc, Four, Sydney, dayActions);
                }

                state = Run(state, nowUtc, "1.0.5", Four, Sydney, atStart, null, dayActions);
                if (state.Phase == HostUpdatePhases.Preparing)
                {
                    state = HostUpdatePlanner.Outcome(state, nowUtc, install: false, HostUpdateOutcome.Ok, "1.0.5", Four, Sydney, dayActions);
                }

                if (dayActions.Any(a => a.Kind == HostUpdateAction.Install))
                {
                    installedOn = date;
                    break;
                }

                atStart = false;
            }

            totalPrepares += dayActions.Count(a => a.Kind == HostUpdateAction.Prepare);
            totalNotices += dayActions.Count(a => a.Kind == HostUpdateAction.Notice);
            totalInstalls += dayActions.Count(a => a.Kind == HostUpdateAction.Install);
        }

        Assert.Multiple(() =>
        {
            Assert.That(installedOn, Is.EqualTo(new DateOnly(2027, 1, 4)), "Evening-only PC must install on day 4 (right after the 3-day deadline).");
            Assert.That(totalPrepares, Is.EqualTo(1));
            Assert.That(totalNotices, Is.EqualTo(3), "Players must receive 10, 5, and 1 minute notices before restart.");
            Assert.That(totalInstalls, Is.EqualTo(1));
            Assert.That(state.MissedWindows, Is.EqualTo(3));
        });
    }

    [Test]
    public void EverySecondEveningComputer_InstallsOnDay5()
    {
        // On days 1, 3, 5, 7... (18:00-23:00 Sydney). Seen day 1, deadline day 4, on again day 5 = 2nd miss -> installs day 5.
        var startDay = new DateOnly(2027, 1, 1);
        var state = new HostUpdateState();
        var totalInstalls = 0;
        var totalNotices = 0;
        DateOnly? installedOn = null;

        for (var day = 0; day < 14 && totalInstalls == 0; day += 2)
        {
            var date = startDay.AddDays(day);
            var atStart = true;
            for (var minute = 18 * 60; minute <= 23 * 60 && totalInstalls == 0; minute++)
            {
                var localDt = date.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)));
                var nowUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDt, DateTimeKind.Unspecified), Sydney);
                var actions = new List<HostUpdateAction>();
                if (HostUpdatePlanner.IsCheckDue(state, nowUtc))
                {
                    state = HostUpdatePlanner.Detected(state, Release106, "1.0.5", nowUtc, Four, Sydney, actions);
                }

                state = Run(state, nowUtc, "1.0.5", Four, Sydney, atStart, null, actions);
                if (state.Phase == HostUpdatePhases.Preparing)
                {
                    state = HostUpdatePlanner.Outcome(state, nowUtc, install: false, HostUpdateOutcome.Ok, "1.0.5", Four, Sydney, actions);
                }

                totalNotices += actions.Count(a => a.Kind == HostUpdateAction.Notice);
                if (actions.Any(a => a.Kind == HostUpdateAction.Install))
                {
                    totalInstalls++;
                    installedOn = date;
                    break;
                }

                atStart = false;
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(installedOn, Is.EqualTo(new DateOnly(2027, 1, 5)), "Every-second-evening PC must install on day 5.");
            Assert.That(totalInstalls, Is.EqualTo(1));
            Assert.That(totalNotices, Is.EqualTo(3));
        });
    }

    [Test]
    public void WeekendOnlyComputer_QuietTime0400_InstallsNextSaturday()
    {
        // Sat 2 Jan & Sun 3 Jan, then Sat 9 Jan. Must install on Sat 9 Jan (next Saturday), not later.
        var startDay = new DateOnly(2027, 1, 2); // Saturday
        var state = new HostUpdateState();
        var totalInstalls = 0;
        DateOnly? installedOn = null;

        for (var day = 0; day < 21 && totalInstalls == 0; day++)
        {
            var date = startDay.AddDays(day);
            if (date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                continue;
            }

            var atStart = true;
            for (var minute = 18 * 60; minute <= 23 * 60 && totalInstalls == 0; minute++)
            {
                var localDt = date.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)));
                var nowUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDt, DateTimeKind.Unspecified), Sydney);
                var actions = new List<HostUpdateAction>();
                if (HostUpdatePlanner.IsCheckDue(state, nowUtc))
                {
                    state = HostUpdatePlanner.Detected(state, Release106, "1.0.5", nowUtc, Four, Sydney, actions);
                }

                state = Run(state, nowUtc, "1.0.5", Four, Sydney, atStart, null, actions);
                if (state.Phase == HostUpdatePhases.Preparing)
                {
                    state = HostUpdatePlanner.Outcome(state, nowUtc, install: false, HostUpdateOutcome.Ok, "1.0.5", Four, Sydney, actions);
                }

                if (actions.Any(a => a.Kind == HostUpdateAction.Install))
                {
                    totalInstalls++;
                    installedOn = date;
                    break;
                }

                atStart = false;
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(installedOn, Is.EqualTo(new DateOnly(2027, 1, 9)), "Weekend-only PC must install on next Saturday.");
            Assert.That(totalInstalls, Is.EqualTo(1));
        });
    }

    [Test]
    public void FortyMinuteSessionComputer_InstallsOnDay4WithFullNotices()
    {
        // On 18:00-18:40 every day (40 min < Lead 60 min). Past deadline prepares immediately + 10 min countdown -> installs 18:10 on day 4.
        var startDay = new DateOnly(2027, 1, 1);
        var state = new HostUpdateState();
        var totalInstalls = 0;
        var totalNotices = 0;
        DateOnly? installedOn = null;

        for (var day = 0; day < 14 && totalInstalls == 0; day++)
        {
            var date = startDay.AddDays(day);
            var atStart = true;
            for (var minute = 18 * 60; minute <= 18 * 60 + 40 && totalInstalls == 0; minute++)
            {
                var localDt = date.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)));
                var nowUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDt, DateTimeKind.Unspecified), Sydney);
                var actions = new List<HostUpdateAction>();
                if (HostUpdatePlanner.IsCheckDue(state, nowUtc))
                {
                    state = HostUpdatePlanner.Detected(state, Release106, "1.0.5", nowUtc, Four, Sydney, actions);
                }

                state = Run(state, nowUtc, "1.0.5", Four, Sydney, atStart, null, actions);
                if (state.Phase == HostUpdatePhases.Preparing)
                {
                    state = HostUpdatePlanner.Outcome(state, nowUtc, install: false, HostUpdateOutcome.Ok, "1.0.5", Four, Sydney, actions);
                }

                totalNotices += actions.Count(a => a.Kind == HostUpdateAction.Notice);
                if (actions.Any(a => a.Kind == HostUpdateAction.Install))
                {
                    totalInstalls++;
                    installedOn = date;
                    break;
                }

                atStart = false;
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(installedOn, Is.EqualTo(new DateOnly(2027, 1, 4)), "40-minute-session PC must still install on day 4.");
            Assert.That(totalInstalls, Is.EqualTo(1));
            Assert.That(totalNotices, Is.EqualTo(3));
        });
    }

    [Test]
    public void DaylightSavingTransition_EveningOnlyComputer_InstallsCleanly()
    {
        // Sydney DST fall-back occurs Sunday 2027-04-04 (03:00 -> 02:00).
        var startDay = new DateOnly(2027, 4, 1);
        var state = new HostUpdateState();
        var totalInstalls = 0;

        for (var day = 0; day < 7 && totalInstalls == 0; day++)
        {
            var date = startDay.AddDays(day);
            var atStart = true;
            for (var minute = 18 * 60; minute <= 23 * 60 && totalInstalls == 0; minute++)
            {
                var localDt = date.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)));
                var nowUtc = HostSettings.ConvertToUtc(localDt, Sydney);
                var actions = new List<HostUpdateAction>();
                if (HostUpdatePlanner.IsCheckDue(state, nowUtc))
                {
                    state = HostUpdatePlanner.Detected(state, Release106, "1.0.5", nowUtc, Four, Sydney, actions);
                }

                state = Run(state, nowUtc, "1.0.5", Four, Sydney, atStart, null, actions);
                if (state.Phase == HostUpdatePhases.Preparing)
                {
                    state = HostUpdatePlanner.Outcome(state, nowUtc, install: false, HostUpdateOutcome.Ok, "1.0.5", Four, Sydney, actions);
                }

                totalInstalls += actions.Count(a => a.Kind == HostUpdateAction.Install);
                atStart = false;
            }
        }

        Assert.That(totalInstalls, Is.EqualTo(1), "Evening-only PC across DST fall-back must install cleanly.");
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
            state = Run(state, t, "1.0.5", Four, Sydney, false, null, actions);
            notices.AddRange(actions.Where(a => a.Kind == HostUpdateAction.Notice).Select(a => a.MinutesLeft));
            installs += actions.Count(a => a.Kind == HostUpdateAction.Install);
            if (t < restart.AddMinutes(-10))
            {
                Assert.That(state.Phase, Is.EqualTo(t < restart.AddMinutes(-30) ? HostUpdatePhases.Scheduled : HostUpdatePhases.Ready), $"no countdown yet at {t:O}");
                Assert.That(notices, Is.Empty);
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
        state = Run(state, Local("2026-12-13 09:00", Sydney), "1.0.5", Four, Sydney, true, null, actions);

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
        state = Run(state, Local("2026-12-14 06:00", Sydney), "1.0.5", quiet, Sydney, true, null, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-14 22:00", Sydney)));
        state = Run(state, Local("2026-12-15 06:00", Sydney), "1.0.5", quiet, Sydney, true, null, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(seen.AddDays(3)));
        Assert.That(state.ScheduledUtc, Is.LessThanOrEqualTo(state.DeadlineUtc));
    }

    [Test]
    public void OffPastTheDeadlineGetsAFreshWindowAtNextQuietTime_NeverAtOnce()
    {
        var seen = Local("2026-12-12 21:00", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", seen, Four, Sydney, []);

        // The computer was off for 30 days; HNMO starts at 14:00 on 2027-01-11.
        var start = Local("2027-01-11 14:00", Sydney);
        var actions = new List<HostUpdateAction>();
        state = Run(state, start, "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2027-01-12 04:00", Sydney)));
        Assert.That(state.DeadlineUtc, Is.EqualTo(start.AddDays(1)));
        Assert.That(actions.Any(a => a.Kind is HostUpdateAction.Install or HostUpdateAction.Prepare or HostUpdateAction.Notice), Is.False, "never installs or warns at once");
    }

    [Test]
    public void NetworkMissingAtStart_DoesNotUseUpAttempt_AndRetriesAtNextQuietTime()
    {
        var seen = Local("2026-12-12 21:00", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", seen, Four, Sydney, []);
        var prepareAt = Local("2026-12-13 03:35", Sydney);
        state = HostUpdatePlanner.Step(state, prepareAt, "1.0.5", Four, Sydney, false, null, false, []);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Preparing));

        state = HostUpdatePlanner.Outcome(state, prepareAt.AddMinutes(1), false, HostUpdateOutcome.Unreachable("offline"), "1.0.5", Four, Sydney, []);
        Assert.That(state.Attempts, Is.EqualTo(0));
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-14 04:00", Sydney)));
    }

    [Test]
    public void CountdownCutOffAfter30DaysOff_GetsFreshWindowToNextQuietTime()
    {
        var seen = Local("2026-12-12 21:00", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", seen, Four, Sydney, []);
        state = state with { Phase = HostUpdatePhases.Countdown, ScheduledUtc = Local("2026-12-13 04:00", Sydney), NoticesSent = [10] };

        var boot = Local("2027-01-11 15:00", Sydney);
        var actions = new List<HostUpdateAction>();
        state = Run(state, boot, "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2027-01-12 04:00", Sydney)));
        Assert.That(state.DeadlineUtc, Is.EqualTo(boot.AddDays(1)));
        Assert.That(actions.Any(a => a.Kind is HostUpdateAction.Install or HostUpdateAction.Notice), Is.False);
    }

    [Test]
    public void ALateStartInsideTheWindowStillCountsDownTenMinutes()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var late = Local("2026-12-13 04:20", Sydney);
        var actions = new List<HostUpdateAction>();
        state = Run(state, late, "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Countdown));
        Assert.That(state.ScheduledUtc, Is.EqualTo(late.AddMinutes(10)));
        Assert.That(actions.Any(a => a.Kind == HostUpdateAction.Install), Is.False);
    }

    [Test]
    public void ACountdownIsAlwaysTenMinutesEvenWhenPreparedLate()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var actions = new List<HostUpdateAction>();
        var late = state.ScheduledUtc!.Value.AddMinutes(-3);
        state = Run(state, late, "1.0.5", Four, Sydney, true, null, actions);
        Assert.That(actions.Where(a => a.Kind == HostUpdateAction.Notice).Select(a => a.MinutesLeft), Is.EqualTo(new[] { 10 }));
        Assert.That(state.ScheduledUtc, Is.EqualTo(late.AddMinutes(10)));
    }

    // ---------- the order: update check and download first, then the countdown ----------
    [Test]
    public void NothingIsSaidInTheGameBeforeTheUpdateIsDownloadedAndChecked()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var restart = state.ScheduledUtc!.Value;
        var log = new List<string>();

        // Half an hour before: the preparation starts (no notice).
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, restart.AddMinutes(-30), "1.0.5", Four, Sydney, false, null, false, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Preparing));
        Assert.That(actions.Select(a => a.Kind), Is.EqualTo(new[] { HostUpdateAction.Log, HostUpdateAction.Prepare }));

        // Still downloading at the countdown's time, and later: no notice, no install.
        foreach (var t in new[] { restart.AddMinutes(-10), restart, restart.AddMinutes(5) })
        {
            actions.Clear();
            state = HostUpdatePlanner.Step(state, t, "1.0.5", Four, Sydney, false, null, true, actions);
            Assert.That(actions, Is.Empty, $"at {t:O}");
            Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Preparing));
        }

        // Downloaded at restart + 6: a full countdown from then on.
        actions.Clear();
        var ready = restart.AddMinutes(6);
        state = HostUpdatePlanner.Outcome(state, ready, false, HostUpdateOutcome.Ok, "1.0.5", Four, Sydney, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Ready));
        state = HostUpdatePlanner.Step(state, ready, "1.0.5", Four, Sydney, false, null, false, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Countdown));
        Assert.That(state.ScheduledUtc, Is.EqualTo(ready.AddMinutes(10)));
        Assert.That(actions.Where(a => a.Kind == HostUpdateAction.Notice).Select(a => a.MinutesLeft), Is.EqualTo(new[] { 10 }));

        // An answer that comes when the phase moved on changes nothing.
        Assert.That(HostUpdatePlanner.Outcome(state, ready, false, HostUpdateOutcome.Refused("late"), "1.0.5", Four, Sydney, []), Is.SameAs(state));
    }

    [Test]
    public void ARestartDuringThePreparationOrWhileReadyAsksTheOfferAgain()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var restart = state.ScheduledUtc!.Value;
        foreach (var phase in new[] { HostUpdatePhases.Preparing, HostUpdatePhases.Ready })
        {
            var actions = new List<HostUpdateAction>();
            var next = HostUpdatePlanner.Step(state with { Phase = phase, PrepareStartedUtc = restart.AddMinutes(-30) }, restart.AddMinutes(-20), "1.0.5", Four, Sydney, true, null, false, actions);
            Assert.That(next.Phase, Is.EqualTo(HostUpdatePhases.Preparing), phase);
            Assert.That(actions.Count(a => a.Kind == HostUpdateAction.Prepare), Is.EqualTo(1), phase);
            Assert.That(actions.Any(a => a.Kind == HostUpdateAction.Notice), Is.False, phase);
        }
    }

    // ---------- no offer yet, an update already running, a rollback after it was done ----------
    [Test]
    public void NoNewerOfferYetIsTriedAgainLaterNotARefusal()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var at = state.ScheduledUtc!.Value.AddMinutes(-30);
        var actions = new List<HostUpdateAction>();
        state = Run(state, at, "1.0.5", Four, Sydney, false, null, actions, prepared: HostUpdateOutcome.NotYet("the update check offers no newer version for this server yet"));

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(state.Attempts, Is.EqualTo(0));
        Assert.That(state.LastError, Does.Contain("no newer version"));
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-14 04:00", Sydney)));
        Assert.That(state.DeadlineUtc, Is.GreaterThanOrEqualTo(state.ScheduledUtc));
        Assert.That(actions.Any(a => a.Kind == HostUpdateAction.Notice), Is.False);

        // The latest file is read again 12 hours later (not a week).
        Assert.That(HostUpdatePlanner.IsCheckDue(state with { LastCheckUtc = at.AddHours(-1), LastCheckOk = true }, at.AddHours(11)), Is.False);
        Assert.That(HostUpdatePlanner.IsCheckDue(state with { LastCheckUtc = at.AddHours(-1), LastCheckOk = true }, at.AddHours(12)), Is.True);

        // Negative control: a refusal is final.
        var refused = Run(HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []), at, "1.0.5", Four, Sydney, false, null, [], prepared: HostUpdateOutcome.Refused("HTTP 403 licence_withdrawn"));
        Assert.That(refused.Phase, Is.EqualTo(HostUpdatePhases.Refused));
    }

    [Test]
    public void AnUpdateAlreadyRunningIsWatchedNotCountedDownNorCountedAsATry()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var restart = state.ScheduledUtc!.Value;

        // The host started the update from the Updates page; the preparation's time comes.
        var actions = new List<HostUpdateAction>();
        state = HostUpdatePlanner.Step(state, restart.AddMinutes(-30), "1.0.5", Four, Sydney, false, null, true, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Installing));
        Assert.That(state.Attempts, Is.EqualTo(0));
        Assert.That(actions.Any(a => a.Kind is HostUpdateAction.Prepare or HostUpdateAction.Notice or HostUpdateAction.Install), Is.False);

        // It downloads for an hour: no timeout while the updater works.
        actions.Clear();
        state = HostUpdatePlanner.Step(state, restart.AddMinutes(40), "1.0.5", Four, Sydney, false, null, true, actions);
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Installing));
        Assert.That(actions, Is.Empty);

        // Negative control: the same time with the updater idle is a try that didn't finish.
        var idle = HostUpdatePlanner.Step(state, restart.AddMinutes(40), "1.0.5", Four, Sydney, false, null, false, actions);
        Assert.That(idle.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));

        // At the end of our own countdown an update already runs: watched, the try given back, no install action.
        var counting = Run(HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []), restart.AddMinutes(-10), "1.0.5", Four, Sydney, false, null, []);
        Assert.That(counting.Phase, Is.EqualTo(HostUpdatePhases.Countdown));
        actions.Clear();
        var watched = HostUpdatePlanner.Step(counting, restart, "1.0.5", Four, Sydney, false, null, true, actions);
        Assert.That(watched.Phase, Is.EqualTo(HostUpdatePhases.Installing));
        Assert.That(watched.Attempts, Is.EqualTo(0));
        Assert.That(actions.Any(a => a.Kind == HostUpdateAction.Install), Is.False);

        // Our install found one running (the updater said so): not a try either.
        var installing = HostUpdatePlanner.Step(counting, restart, "1.0.5", Four, Sydney, false, null, false, []);
        Assert.That(installing.Attempts, Is.EqualTo(1));
        var busy = HostUpdatePlanner.Outcome(installing, restart, true, HostUpdateOutcome.Busy("An update is already running."), "1.0.5", Four, Sydney, []);
        Assert.That(busy.Phase, Is.EqualTo(HostUpdatePhases.Installing));
        Assert.That(busy.Attempts, Is.EqualTo(0));
    }

    [Test]
    public void ARollbackAfterTheUpdateWasDoneIsAFailedTry()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        for (var attempt = 1; attempt <= HostUpdatePlanner.MaxAttempts; attempt++)
        {
            var restart = state.ScheduledUtc!.Value;
            state = Run(state, restart.AddMinutes(-10), "1.0.5", Four, Sydney, false, null, []);
            state = Run(state, restart, "1.0.5", Four, Sydney, false, null, []);
            Assert.That(state.Attempts, Is.EqualTo(attempt));

            // The new version starts: done.
            state = Run(state, restart.AddMinutes(3), "1.0.6", Four, Sydney, true, null, []);
            Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Done));

            // It was never confirmed running and a start put 1.0.5 back (or the updater rolled it back).
            var actions = new List<HostUpdateAction>();
            state = Run(state, restart.AddMinutes(9), "1.0.5", Four, Sydney, true, "The update to HNMO 1.0.6 was never confirmed running, so HNMO 1.0.5 is back.", actions);
            Assert.That(state.LastError, Does.Contain("never confirmed"));
            if (attempt < HostUpdatePlanner.MaxAttempts)
            {
                Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
                Assert.That(state.ScheduledUtc, Is.GreaterThan(restart.AddMinutes(9)));
                Assert.That(actions.Single(a => a.Kind == HostUpdateAction.Log).Text, Does.Contain($"try {attempt + 1} of"));
            }
        }

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Failed));

        // Negative control: done and still on the new version stays done.
        var done = HostUpdatePlanner.Step(state with { Phase = HostUpdatePhases.Done }, Local("2026-12-20 04:00", Sydney), "1.0.6", Four, Sydney, true, null, false, []);
        Assert.That(done.Phase, Is.EqualTo(HostUpdatePhases.Done));
    }

    // ---------- withdrawal and a signature that doesn't match ----------
    [Test]
    public void AWithdrawnReleaseDropsAPlanNotYetCountingDown()
    {
        var now = Local("2026-12-12 21:00", Sydney);
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), new LatestRelease("1.0.7", "2026-12-14", "N", "N"), "1.0.5", now, Four, Sydney, []);
        var actions = new List<HostUpdateAction>();

        // Withdrawn back to 1.0.6, still newer than this 1.0.5: 1.0.6 is planned instead.
        var back = HostUpdatePlanner.Detected(state, Release106, "1.0.5", now.AddHours(1), Four, Sydney, actions);
        Assert.That(back.LatestVersion, Is.EqualTo("1.0.6"));
        Assert.That(back.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        Assert.That(actions.First().Text, Does.Contain("withdrawn"));

        // A countdown already running is not stopped by the file (the update check decides at the install).
        var counting = state with { Phase = HostUpdatePhases.Countdown };
        Assert.That(HostUpdatePlanner.Detected(counting, Release106, "1.0.5", now.AddHours(1), Four, Sydney, []).LatestVersion, Is.EqualTo("1.0.7"));
    }

    [Test]
    public void ASignatureThatDoesNotMatchIsReadAgainSoonAFewTimes()
    {
        var now = Utc("2026-12-12T00:00:00Z");
        var ok = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.6", now, Four, Sydney, []);
        var mismatch = LatestReleaseFile.SignatureProblemPrefix + "the update manifest's signature is invalid (the manifest was changed)";
        var state = ok;
        var t = now;
        for (var i = 0; i < HostUpdatePlanner.MaxQuickRetries; i++)
        {
            state = HostUpdatePlanner.CheckFailed(state, t, mismatch);
            Assert.That(HostUpdatePlanner.IsCheckDue(state, t.AddMinutes(14)), Is.False);
            Assert.That(HostUpdatePlanner.IsCheckDue(state, t.AddMinutes(15)), Is.True);
            t = t.AddMinutes(15);
        }

        // Then the usual 12 hours.
        state = HostUpdatePlanner.CheckFailed(state, t, mismatch);
        Assert.That(HostUpdatePlanner.IsCheckDue(state, t.AddHours(11)), Is.False);

        // Negative control: another problem waits 12 hours from the first time; a good read resets the count.
        var offline = HostUpdatePlanner.CheckFailed(ok, now, "the latest file can't be read (offline)");
        Assert.That(HostUpdatePlanner.IsCheckDue(offline, now.AddMinutes(15)), Is.False);
        Assert.That(HostUpdatePlanner.Detected(state, Release106, "1.0.6", t, Four, Sydney, []).QuickRetries, Is.EqualTo(0));
    }

    [Test]
    public void ChangingTheQuietTimeMovesTheSchedule()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var actions = new List<HostUpdateAction>();
        state = Run(state, Local("2026-12-12 21:05", Sydney), "1.0.5", new TimeOnly(2, 0), Sydney, false, null, actions);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-13 02:00", Sydney)));
        Assert.That(state.PlannedQuietTime, Is.EqualTo("02:00"));
        Assert.That(actions.Single().Kind, Is.EqualTo(HostUpdateAction.Log));

        // Another timezone too.
        state = Run(state, Local("2026-12-12 21:10", Sydney), "1.0.5", new TimeOnly(2, 0), Saigon, false, null, []);
        Assert.That(state.ScheduledUtc, Is.EqualTo(Local("2026-12-13 02:00", Saigon)));
    }

    [Test]
    public void ARefusedUpdateIsShownAndNeverTriedAgainByItself()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        var actions = new List<HostUpdateAction>();
        state = Run(state, state.ScheduledUtc!.Value.AddMinutes(-30), "1.0.5", Four, Sydney, false, null, actions, prepared: HostUpdateOutcome.Refused("the update check refused this server (HTTP 403 licence withdrawn)"));
        Assert.That(actions.Any(a => a.Kind is HostUpdateAction.Notice or HostUpdateAction.Install), Is.False, "refused before anything is said in the game");
        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Refused));
        Assert.That(state.LastError, Does.Contain("403"));
        Assert.That(HostUpdatePlanner.ShowsBanner(state, "1.0.5"), Is.True);

        // Days pass, HNMO restarts: nothing more.
        for (var day = 0; day < 10; day++)
        {
            actions.Clear();
            state = Run(state, Local("2026-12-13 04:00", Sydney).AddDays(day), "1.0.5", Four, Sydney, day % 2 == 0, null, actions);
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
            state = Run(state, restart.AddMinutes(-10), "1.0.5", Four, Sydney, false, null, []);
            state = Run(state, restart, "1.0.5", Four, Sydney, false, null, []);
            Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Installing));
            Assert.That(state.Attempts, Is.EqualTo(attempt));

            // Still installing a few minutes later: wait.
            Assert.That(Run(state, restart.AddMinutes(5), "1.0.5", Four, Sydney, false, null, []).Phase, Is.EqualTo(HostUpdatePhases.Installing));

            // HNMO starts again on the old version: the updater rolled back.
            var actions = new List<HostUpdateAction>();
            state = Run(state, restart.AddMinutes(8), "1.0.5", Four, Sydney, true, "rolled back: a file check failed", actions);
            if (attempt < HostUpdatePlanner.MaxAttempts)
            {
                Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
                Assert.That(state.LastError, Does.Contain("rolled back"));
                Assert.That(state.ScheduledUtc, Is.GreaterThan(restart.AddMinutes(8)));
            }
        }

        Assert.That(state.Phase, Is.EqualTo(HostUpdatePhases.Failed));
        var none = new List<HostUpdateAction>();
        state = Run(state, state.LastErrorUtc!.Value.AddDays(2), "1.0.5", Four, Sydney, true, null, none);
        Assert.That(none, Is.Empty);
    }

    [Test]
    public void AnInstalledVersionEndsTheFlow()
    {
        var state = HostUpdatePlanner.Detected(new HostUpdateState(), Release106, "1.0.5", Local("2026-12-12 21:00", Sydney), Four, Sydney, []);
        state = Run(state, state.ScheduledUtc!.Value.AddMinutes(-10), "1.0.5", Four, Sydney, false, null, []);
        state = Run(state, state.ScheduledUtc!.Value, "1.0.5", Four, Sydney, false, null, []);
        var actions = new List<HostUpdateAction>();
        state = Run(state, state.ScheduledUtc!.Value.AddMinutes(4), "1.0.6", Four, Sydney, true, null, actions);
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
        var release = LatestReleaseFile.Check(bytes, key.LatestSignature(bytes), new UpdateTrust([key.PublicPem]), out var problem);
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
        var signature = key.LatestSignature(bytes);

        var tampered = LatestJson("9.9.9");
        Assert.That(LatestReleaseFile.Check(tampered, signature, trust, out var problem), Is.Null);
        Assert.That(problem, Does.Contain("signature"));

        Assert.That(LatestReleaseFile.Check(bytes, other.LatestSignature(bytes), trust, out problem), Is.Null, "a key not built in");
        Assert.That(problem, Does.Contain("signature"));

        Assert.That(LatestReleaseFile.Check(bytes, null, trust, out problem), Is.Null, "no signature");
        Assert.That(LatestReleaseFile.Check(bytes, key.LatestSignature(bytes), new UpdateTrust([key.PublicPem], [key.KeyId]), out problem), Is.Null, "a revoked key");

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
            Assert.That(LatestReleaseFile.Check(bytes, key.LatestSignature(bytes), trust, out problem), Is.Null, json);
            Assert.That(problem, Does.Contain(why), json);
        }

        var huge = new byte[LatestReleaseFile.MaxBytes + 1];
        Assert.That(LatestReleaseFile.Check(huge, key.LatestSignature(huge), trust, out problem), Is.Null);
        Assert.That(problem, Does.Contain("too large"));

        // A latest file is never a manifest either: the updater requires "files".
        var latest = LatestJson("1.0.6");
        Assert.That(UpdateManifestHasFiles(latest), Is.False);
    }

    [Test]
    public void SignaturesNeverCrossKinds()
    {
        var key = TestKey.Create();
        var trust = new UpdateTrust([key.PublicPem]);
        var bytes = LatestJson("1.0.6");

        // A signature over the bytes alone (an unprefixed kind, as 1.0.6's first draft signed it) is not a latest signature.
        Assert.That(LatestReleaseFile.Check(bytes, key.SignatureFile(bytes), trust, out var problem), Is.Null);
        Assert.That(problem, Does.StartWith(LatestReleaseFile.SignatureProblemPrefix));

        // A latest signature does not verify the stored file as an update manifest (the updater checks the raw bytes), and
        // the file is not a manifest anyway (no files).
        var latestSignature = key.LatestSignature(bytes);
        Assert.That(trust.CheckSignature(bytes, latestSignature), Does.Contain("invalid"));
        Assert.That(ParsedManifest.TryParse(bytes, out var manifestProblem), Is.Null);
        Assert.That(manifestProblem, Does.Contain("no files"));

        // A latest file that carries "files" is refused even when signed as a latest file.
        var withFiles = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6","releaseDate":"2026-12-14","files":[]}""");
        Assert.That(LatestReleaseFile.Check(withFiles, key.LatestSignature(withFiles), trust, out problem), Is.Null);
        Assert.That(problem, Does.Contain("artifactType"));

        // Negative control: the prefixed signature over the same bytes passes.
        Assert.That(LatestReleaseFile.Check(bytes, latestSignature, trust, out problem), Is.Not.Null, problem);
        Assert.That(LatestReleaseFile.SignedBytes(bytes).Take(15).ToArray(), Is.EqualTo(Encoding.UTF8.GetBytes(LatestReleaseFile.SignDomain)));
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

        var good = await Fetch(r => r.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? Ok(key.LatestSignature(bytes)) : Ok(bytes));
        Assert.That(good.Release?.Version, Is.EqualTo("1.0.6"), good.Problem);

        var missing = await Fetch(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        Assert.That(missing.Release, Is.Null);
        Assert.That(missing.Problem, Does.Contain("404"));

        var noSig = await Fetch(r => r.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.NotFound) : Ok(bytes));
        Assert.That(noSig.Problem, Does.Contain("no signature"));

        var offline = await Fetch(_ => throw new HttpRequestException("No such host is known."));
        Assert.That(offline.Release, Is.Null);
        Assert.That(offline.Problem, Does.Contain("can't be read"));

        var broken = await Fetch(r => r.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? Ok(key.LatestSignature(Encoding.UTF8.GetBytes("{oops"))) : Ok(Encoding.UTF8.GetBytes("{oops")));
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
            var actions = new FakeActions { PrepareResult = HostUpdateOutcome.Refused("the update check refused this server (HTTP 403 licence withdrawn)") };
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

            // Half an hour before: the update check refuses; nothing is said in the game, nothing is installed.
            for (clock.Now = Local("2026-12-14 03:25", Sydney); clock.Now <= Local("2026-12-14 04:01", Sydney); clock.Now = clock.Now.AddSeconds(30))
            {
                await service.TickAsync(false, CancellationToken.None);
            }

            Assert.That(actions.Prepares, Is.EqualTo(1));
            Assert.That(actions.Notices, Is.Empty);
            Assert.That(actions.Installs, Is.EqualTo(0));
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

            Assert.That(actions.Prepares, Is.EqualTo(1));
            Assert.That(actions.Installs, Is.EqualTo(0));
            Assert.That(actions.Logs.Any(l => l.Contains("refused", StringComparison.Ordinal)), Is.True);
            Assert.That(actions.Logs.Count(l => l.StartsWith("In-game notice", StringComparison.Ordinal)), Is.EqualTo(0));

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
            var actions = new FakeActions { PrepareResult = HostUpdateOutcome.Failed("HNMO can't update itself here (no manifest.json)") };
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

            // Before the quiet time the updater can't prepare: it counts as a try and moves to the next quiet time.
            var scheduled = service.View().ScheduledUtc!.Value;
            clock.Now = scheduled.AddMinutes(-30);
            await service.TickAsync(false, CancellationToken.None);
            clock.Now = scheduled;
            await service.TickAsync(false, CancellationToken.None);
            view = service.View();
            Assert.That(actions.Prepares, Is.EqualTo(1));
            Assert.That(actions.Installs, Is.EqualTo(0));
            Assert.That(actions.Notices, Is.Empty);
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

    [Test]
    public async Task TheServicePreparesThenCountsDownThenInstallsInThatOrder()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-hostupdate-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new ManualClock(Local("2026-12-12 21:00", Sydney));
            var actions = new FakeActions();
            var service = new HostUpdateService(save, actions, _ => Task.FromResult<(LatestRelease?, string?)>((Release106, null)), () => (Four, Sydney), clock, NullLogger.Instance);
            await service.TickAsync(true, CancellationToken.None);
            for (clock.Now = Local("2026-12-13 03:00", Sydney); clock.Now <= Local("2026-12-13 04:05", Sydney); clock.Now = clock.Now.AddSeconds(30))
            {
                await service.TickAsync(false, CancellationToken.None);
            }

            Assert.That(actions.Events, Is.EqualTo(new[] { "prepare", "notice 10", "notice 5", "notice 1", "install" }));
            Assert.That(service.View().Phase, Is.EqualTo(HostUpdatePhases.Installing));

            // The update log is stamped in the host's timezone, with its offset.
            Assert.That(LauncherHostUpdateActions.Stamp(new DateTimeOffset(2026, 12, 13, 17, 0, 0, TimeSpan.Zero), Saigon), Is.EqualTo("2026-12-14 00:00:00 +07:00"));
            Assert.That(LauncherHostUpdateActions.Stamp(new DateTimeOffset(2026, 12, 13, 17, 0, 0, TimeSpan.Zero), Sydney), Is.EqualTo("2026-12-14 04:00:00 +11:00"));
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
    public async Task PausedAutoUpdatesClearPendingBannerWithoutErrorAndResumeWhenReenabledAsync()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-hostupdate-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new ManualClock(Local("2026-12-12 21:00", Sydney));
            var actions = new FakeActions { PrepareResult = HostUpdateOutcome.Paused("auto-updates are paused by the hub") };
            var service = new HostUpdateService(save, actions, _ => Task.FromResult<(LatestRelease?, string?)>((Release106, null)), () => (Four, Sydney), clock, NullLogger.Instance);

            await service.TickAsync(true, CancellationToken.None);
            Assert.That(service.View().Banner, Is.True);
            Assert.That(service.View().Phase, Is.EqualTo(HostUpdatePhases.Scheduled));

            // Half an hour before quiet time: hub answers available:false -> clears pending offer & banner cleanly without error.
            clock.Now = service.View().ScheduledUtc!.Value.AddMinutes(-30);
            await service.TickAsync(false, CancellationToken.None);
            var pausedView = service.View();
            Assert.That(pausedView.Banner, Is.False);
            Assert.That(pausedView.Popup, Is.False);
            Assert.That(pausedView.Phase, Is.EqualTo(HostUpdatePhases.None));
            Assert.That(pausedView.Latest, Is.Null);
            Assert.That(pausedView.LastError, Is.Null);
            Assert.That(pausedView.Attempts, Is.EqualTo(0));
            Assert.That(actions.Notices, Is.Empty);

            // Explicit ClearPausedOfferAsync also clears a stale banner immediately.
            clock.Now = clock.Now.AddHours(12);
            await service.TickAsync(false, CancellationToken.None);
            Assert.That(service.View().Banner, Is.True);
            await service.ClearPausedOfferAsync(CancellationToken.None);
            Assert.That(service.View().Banner, Is.False);
            Assert.That(service.View().Phase, Is.EqualTo(HostUpdatePhases.None));

            // When re-enabled 12 hours later, the update is planned cleanly again.
            actions.PrepareResult = HostUpdateOutcome.Ok;
            clock.Now = clock.Now.AddHours(12);
            await service.TickAsync(false, CancellationToken.None);
            var resumedView = service.View();
            Assert.That(resumedView.Banner, Is.True);
            Assert.That(resumedView.Latest, Is.EqualTo("1.0.6"));
            Assert.That(resumedView.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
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

        public int Prepares { get; private set; }

        public List<string> Events { get; } = [];

        public HostUpdateOutcome PrepareResult { get; set; } = HostUpdateOutcome.Ok;

        public HostUpdateOutcome InstallResult { get; set; } = HostUpdateOutcome.Ok;

        public string CurrentVersion => "1.0.5";

        public bool UpdaterBusy => false;

        public string? LastInstallProblem() => null;

        public Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken)
        {
            this.Notices.Add((minutesLeft, savePlayers));
            this.Events.Add($"notice {minutesLeft}");
            return Task.CompletedTask;
        }

        public Task LogAsync(string text, CancellationToken cancellationToken)
        {
            this.Logs.Add(text);
            return Task.CompletedTask;
        }

        public Task<HostUpdateOutcome> PrepareAsync(CancellationToken cancellationToken)
        {
            this.Prepares++;
            this.Events.Add("prepare");
            return Task.FromResult(this.PrepareResult);
        }

        public Task<HostUpdateOutcome> InstallAsync(CancellationToken cancellationToken)
        {
            this.Installs++;
            this.Events.Add("install");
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

        public byte[] LatestSignature(byte[] data) => this.SignatureFile(LatestReleaseFile.SignedBytes(data));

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
