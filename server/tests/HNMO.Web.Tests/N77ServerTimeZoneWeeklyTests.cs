// <copyright file="N77ServerTimeZoneWeeklyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using HNMO.GameLogic.Engagement;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Regression tests for N77: weekly events and weekly rankings follow the host's configured time zone
/// (Vietnam vs Sydney, including DST spring-forward and fall-back), with no lost week and no double prize.
/// </summary>
[TestFixture]
public class N77ServerTimeZoneWeeklyTests
{
    private static readonly TimeZoneInfo VietnamZone = HnmoTime.ResolveZone("Asia/Ho_Chi_Minh");
    private static readonly TimeZoneInfo SydneyZone = HnmoTime.ResolveZone("Australia/Sydney");

    /// <summary>Verifies Vietnam and Sydney change weeks at their own Monday 00:00.</summary>
    [Test]
    public void WeekKey_VietnamAndSydney_ChangeAtOwnMondayMidnight()
    {
        // Sunday 2027-01-03 16:59 UTC:
        // - Vietnam (UTC+7): Sunday 2027-01-03 23:59 -> 2026-W53
        // - Sydney  (AEDT +11): Monday 2027-01-04 03:59 -> 2027-W01
        var vnLateSundayUtc = new DateTime(2027, 1, 3, 16, 59, 0, DateTimeKind.Utc);
        Assert.That(ArenaRanking.WeekKey(vnLateSundayUtc, VietnamZone), Is.EqualTo("2026-W53"));
        Assert.That(ArenaRanking.WeekKey(vnLateSundayUtc, SydneyZone), Is.EqualTo("2027-W01"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(vnLateSundayUtc, out var vnWeek, VietnamZone), Is.True);
        Assert.That(vnWeek, Is.EqualTo("2026-W53"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(vnLateSundayUtc, out var sydWeek, SydneyZone), Is.False);
        Assert.That(sydWeek, Is.EqualTo("2027-W01"));

        // Two minutes later (17:01 UTC), Vietnam rolls into 2027-W01.
        var vnEarlyMondayUtc = new DateTime(2027, 1, 3, 17, 1, 0, DateTimeKind.Utc);
        Assert.That(ArenaRanking.WeekKey(vnEarlyMondayUtc, VietnamZone), Is.EqualTo("2027-W01"));
        Assert.That(ArenaRanking.WeekKey(vnEarlyMondayUtc, SydneyZone), Is.EqualTo("2027-W01"));
        Assert.That(ArenaRanking.PreviousWeekKey(vnEarlyMondayUtc, VietnamZone), Is.EqualTo("2026-W53"));
    }

    /// <summary>Verifies Sydney DST spring-forward (Oct 2026, AEST -> AEDT) rolls week cleanly without skipping a week.</summary>
    [Test]
    public void SydneyDstSpringForward_PreviousWeekKeyDoesNotSkipWeek()
    {
        // Sunday 2026-10-04 is 23h in Sydney (02:00 AEST -> 03:00 AEDT).
        // 12:59 UTC = Sunday 23:59 AEDT (W40 cutover).
        var sunCutoverUtc = new DateTime(2026, 10, 4, 12, 59, 0, DateTimeKind.Utc);
        Assert.That(ArenaRanking.WeekKey(sunCutoverUtc, SydneyZone), Is.EqualTo("2026-W40"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(sunCutoverUtc, out var cutoverWeek, SydneyZone), Is.True);
        Assert.That(cutoverWeek, Is.EqualTo("2026-W40"));

        // 13:30 UTC = Monday 2026-10-05 00:30 AEDT (W41).
        // Naive AddDays(-7) UTC lands on Sunday 2026-09-27 23:30 AEST (W39), skipping W40!
        // PreviousWeekKey MUST return 2026-W40.
        var monAfterSpringForwardUtc = new DateTime(2026, 10, 4, 13, 30, 0, DateTimeKind.Utc);
        Assert.That(ArenaRanking.WeekKey(monAfterSpringForwardUtc, SydneyZone), Is.EqualTo("2026-W41"));
        Assert.That(ArenaRanking.PreviousWeekKey(monAfterSpringForwardUtc, SydneyZone), Is.EqualTo("2026-W40"));
    }

    /// <summary>Verifies Sydney DST fall-back (Apr 2027, AEDT -> AEST) rolls week cleanly without skipping a week.</summary>
    [Test]
    public void SydneyDstFallBack_PreviousWeekKeyDoesNotSkipWeek()
    {
        // Sunday 2027-04-04 is 25h in Sydney (03:00 AEDT -> 02:00 AEST).
        // 13:59 UTC = Sunday 23:59 AEST (W13 cutover).
        var sunCutoverUtc = new DateTime(2027, 4, 4, 13, 59, 0, DateTimeKind.Utc);
        Assert.That(ArenaRanking.WeekKey(sunCutoverUtc, SydneyZone), Is.EqualTo("2027-W13"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(sunCutoverUtc, out var cutoverWeek, SydneyZone), Is.True);
        Assert.That(cutoverWeek, Is.EqualTo("2027-W13"));

        // 14:30 UTC = Monday 2027-04-05 00:30 AEST (W14).
        var monAfterFallBackUtc = new DateTime(2027, 4, 4, 14, 30, 0, DateTimeKind.Utc);
        Assert.That(ArenaRanking.WeekKey(monAfterFallBackUtc, SydneyZone), Is.EqualTo("2027-W14"));
        Assert.That(ArenaRanking.PreviousWeekKey(monAfterFallBackUtc, SydneyZone), Is.EqualTo("2027-W13"));
    }

    /// <summary>Verifies ArenaRanking.Record scopes weekly wins by the host's own time zone.</summary>
    [Test]
    public void ArenaRankingRecord_UsesHostTimeZone_AndResetsAtHostMonday()
    {
        var vnStore = new ArenaStoreData();
        var sydStore = new ArenaStoreData();
        var t1 = new DateTime(2027, 1, 3, 16, 30, 0, DateTimeKind.Utc); // VN: Sun W53, SYD: Mon W01
        var t2 = new DateTime(2027, 1, 3, 17, 30, 0, DateTimeKind.Utc); // VN: Mon W01, SYD: Mon W01

        ArenaRanking.Record(vnStore, ("alice", "Alice", "DW"), ("bob", "Bob", "DK"), t1, VietnamZone);
        ArenaRanking.Record(sydStore, ("alice", "Alice", "DW"), ("bob", "Bob", "DK"), t1, SydneyZone);

        // At t2 (after VN midnight, same SYD morning):
        // - Vietnam Alice starts a fresh week W01 with 0 WeekWins (her W53 win was last week).
        // - Sydney Alice is still in week W01 with 1 WeekWin.
        Assert.That(ArenaRanking.Of(vnStore, "alice", t2, VietnamZone).WeekWins, Is.EqualTo(0));
        Assert.That(ArenaRanking.Of(sydStore, "alice", t2, SydneyZone).WeekWins, Is.EqualTo(1));
    }

    /// <summary>
    /// End-to-end caller test requested by Main: record a duel at Monday 00:30 Vietnam time,
    /// read <see cref="ArenaDuels.LeaderboardJson"/> with Vietnam time zone, and verify the player is present
    /// under the Vietnam week key.
    /// </summary>
    [Test]
    public void LeaderboardJson_VietnamMonday0030_ShowsRecordedDuelInThisWeek()
    {
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"n77-arena-{Guid.NewGuid():N}.json");
        try
        {
            var store = ArenaStore.Open(tempFile);
            var monVn0030Utc = new DateTime(2027, 1, 3, 17, 30, 0, DateTimeKind.Utc); // VN: Mon 2027-01-04 00:30 (2027-W01)
            store.Mutate(d =>
            {
                ArenaRanking.Record(d, ("vnhero", "VnHero", "DK"), ("vnfoe", "VnFoe", "DW"), monVn0030Utc, VietnamZone);
                return (true, 0);
            });

            var json = ArenaDuels.LeaderboardJson(store, VietnamZone, monVn0030Utc);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.That(doc.RootElement.GetProperty("week").GetString(), Is.EqualTo("2027-W01"));
            var thisWeek = doc.RootElement.GetProperty("thisWeek");
            Assert.That(thisWeek.GetArrayLength(), Is.EqualTo(2));
            Assert.That(thisWeek[0].GetProperty("name").GetString(), Is.EqualTo("VnHero"));
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }
}
