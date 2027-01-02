// <copyright file="MissionClockTimeChangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Missions;

/// <summary>
/// Verifies daily sign-in, daily coins, and daily missions stay monotonic across DST transitions and host timezone changes
/// (never paid twice for a backward jump, never losing a calendar day).
/// </summary>
[TestFixture]
public sealed class MissionClockTimeChangeTests
{
    /// <summary>Sydney DST spring-forward (2027-10-03 02:00 -> 03:00): same day before and after jump, next day advances by 1.</summary>
    [Test]
    public void SydneySpringForward_DoesNotSkipDayOrDoubleClaim()
    {
        var clock = new MissionClock("Australia/Sydney", 0);
        var beforeJump = new DateTime(2027, 10, 2, 15, 55, 0, DateTimeKind.Utc); // 01:55 AEST 2027-10-03
        var afterJump = new DateTime(2027, 10, 2, 16, 5, 0, DateTimeKind.Utc);   // 03:05 AEDT 2027-10-03
        var nextDay = new DateTime(2027, 10, 3, 13, 5, 0, DateTimeKind.Utc);     // 00:05 AEDT 2027-10-04

        Assert.That(clock.DayKey(beforeJump), Is.EqualTo("2027-10-03"));
        Assert.That(clock.DayKey(afterJump), Is.EqualTo("2027-10-03"));
        Assert.That(clock.DayKey(nextDay), Is.EqualTo("2027-10-04"));

        var engine = NewEngine("Australia/Sydney");
        Assert.That(engine.ClaimCalendar("syd_spring", beforeJump, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(engine.ClaimCalendar("syd_spring", afterJump, out _), Is.EqualTo(MissionClaimResult.AlreadyClaimed));
        Assert.That(engine.ClaimCalendar("syd_spring", nextDay, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(engine.GetCalendar("syd_spring", nextDay).ClaimedDays, Is.EqualTo(2));
    }

    /// <summary>Sydney DST fall-back (2027-04-04 03:00 -> 02:00): repeated hour stays on the same day and never resets EarnedToday.</summary>
    [Test]
    public void SydneyFallBack_DoesNotDoubleClaimOrResetCap()
    {
        var engine = NewEngine("Australia/Sydney");
        var firstPass = new DateTime(2027, 4, 3, 15, 30, 0, DateTimeKind.Utc);  // 02:30 AEDT 2027-04-04
        var secondPass = new DateTime(2027, 4, 3, 16, 30, 0, DateTimeKind.Utc); // 02:30 AEST 2027-04-04

        Assert.That(engine.ClaimCalendar("syd_fall", firstPass, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(engine.ReserveOrOwe(new CoinGrant("syd_fall", CashShopCoinType.GoblinPoints, 80, "t", "r1"), firstPass), Is.True);

        Assert.That(engine.ClaimCalendar("syd_fall", secondPass, out _), Is.EqualTo(MissionClaimResult.AlreadyClaimed));
        Assert.That(engine.ReserveOrOwe(new CoinGrant("syd_fall", CashShopCoinType.GoblinPoints, 30, "t", "r2"), secondPass), Is.False);
    }

    /// <summary>Switching the host timezone backward (Sydney -> UTC) refuses double sign-in, keeps EarnedToday, and keeps daily mission claims.</summary>
    [Test]
    public void BackwardTimezoneChange_NeverDoubleClaimsOrResetsProgress()
    {
        var store = new MissionStore();
        var sydneyEngine = NewEngine("Australia/Sydney", store);
        var sydneyTime = new DateTime(2027, 1, 1, 14, 0, 0, DateTimeKind.Utc); // 2027-01-02 01:00 AEDT

        Assert.That(sydneyEngine.ClaimCalendar("tz_user", sydneyTime, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(sydneyEngine.ReserveOrOwe(new CoinGrant("tz_user", CashShopCoinType.GoblinPoints, 90, "t", "tz:1"), sydneyTime), Is.True);
        sydneyEngine.AddProgress("c1", MissionKind.KillMonsters, 1, null, sydneyTime);
        Assert.That(sydneyEngine.MarkClaimed("c1", "daily-kill", sydneyTime, out _), Is.True);

        // Host changes timezone from Australia/Sydney (2027-01-02) back to UTC (2027-01-01).
        var utcEngine = NewEngine("UTC", store);
        var utcTime = new DateTime(2027, 1, 1, 15, 0, 0, DateTimeKind.Utc); // 2027-01-01 15:00 UTC

        // 1. Daily sign-in cannot be claimed twice.
        Assert.That(utcEngine.ClaimCalendar("tz_user", utcTime, out _), Is.EqualTo(MissionClaimResult.AlreadyClaimed));

        // 2. Daily coin cap is NOT wiped (90 + 20 > 100).
        Assert.That(utcEngine.ReserveOrOwe(new CoinGrant("tz_user", CashShopCoinType.GoblinPoints, 20, "t", "tz:2"), utcTime), Is.False);

        // 3. Daily mission stays claimed and is NOT wiped.
        Assert.That(utcEngine.CheckClaim("c1", "daily-kill", utcTime, out _), Is.EqualTo(MissionClaimResult.AlreadyClaimed));

        // 4. When UTC reaches 2027-01-03, everything advances cleanly and no calendar day is lost.
        var laterUtc = new DateTime(2027, 1, 3, 1, 0, 0, DateTimeKind.Utc);
        Assert.That(utcEngine.ClaimCalendar("tz_user", laterUtc, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(utcEngine.GetCalendar("tz_user", laterUtc).ClaimedDays, Is.EqualTo(2));
    }

    /// <summary>A wrong PC clock far ahead (year 2030) then corrected back to 2027 resets the stored day/week to today without paying sign-in twice.</summary>
    [Test]
    public void WrongFutureClock2030_ResetsBackToTodayWithoutDoubleSignIn()
    {
        var store = new MissionStore();
        var engine = NewEngine("Australia/Sydney", store);
        var year2030 = new DateTime(2030, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        var backTo2027 = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        var nextDay2027 = new DateTime(2027, 1, 3, 12, 0, 0, DateTimeKind.Utc);

        // PC clock was in 2030: player claimed calendar, hit daily cap, and completed daily mission.
        Assert.That(engine.ClaimCalendar("clock_user", year2030, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(engine.ReserveOrOwe(new CoinGrant("clock_user", CashShopCoinType.GoblinPoints, 90, "t", "c:2030"), year2030), Is.True);
        engine.AddProgress("c2030", MissionKind.KillMonsters, 1, null, year2030);
        Assert.That(engine.MarkClaimed("c2030", "daily-kill", year2030, out _), Is.True);

        // Clock is corrected back to 2027-01-02:
        // - Sign-in is reset to today (2027-01-02) and does NOT pay twice today.
        Assert.That(engine.ClaimCalendar("clock_user", backTo2027, out _), Is.EqualTo(MissionClaimResult.AlreadyClaimed));
        // - Daily cap and daily mission are unlocked back to today (not frozen until 2030).
        Assert.That(engine.ReserveOrOwe(new CoinGrant("clock_user", CashShopCoinType.GoblinPoints, 50, "t", "c:2027"), backTo2027), Is.True);
        Assert.That(engine.CheckClaim("c2030", "daily-kill", backTo2027, out _), Is.EqualTo(MissionClaimResult.NotFinished));

        // - Next day (2027-01-03) sign-in works normally again (fresh month 2027-01 starts at day 1).
        Assert.That(engine.ClaimCalendar("clock_user", nextDay2027, out _), Is.EqualTo(MissionClaimResult.Ok));
        Assert.That(engine.GetCalendar("clock_user", nextDay2027).ClaimedDays, Is.EqualTo(1));
    }

    private static MissionEngine NewEngine(string timeZone, MissionStore? store = null) => new(
        new MissionsConfiguration
        {
            FileName = string.Empty,
            TimeZone = timeZone,
            ResetHour = 0,
            EarnedDailyCap = 100,
            LoginCalendar = new LoginCalendarConfiguration { Enabled = true, DefaultCoins = 10 },
            Missions =
            [
                new MissionDefinition
                {
                    Id = "daily-kill",
                    Period = MissionPeriod.Daily,
                    Kind = MissionKind.KillMonsters,
                    Target = 1,
                    TitleEn = "Daily Kill",
                    Reward = new MissionReward { Zen = 1000 },
                },
            ],
        },
        store ?? new MissionStore());
}
