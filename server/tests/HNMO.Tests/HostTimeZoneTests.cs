// <copyright file="HostTimeZoneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.Interfaces;
using HNMO.Persistence.Worlds;

/// <summary>
/// Regression tests for i178: host timezone resolution keeps Sydney when unset/unknown.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HostTimeZoneTests
{
    /// <summary>
    /// Null, whitespace, or unknown timezone IDs keep Sydney (existing server schedules do not shift on upgrade).
    /// </summary>
    [Test]
    public void ResolveTimeZone_UnsetOrUnknown_KeepsSydney()
    {
        var sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        Assert.That(HnmoStateStore.ResolveTimeZone(null).Id, Is.EqualTo(sydney.Id));
        Assert.That(HnmoStateStore.ResolveTimeZone("   ").Id, Is.EqualTo(sydney.Id));
        Assert.That(HnmoStateStore.ResolveTimeZone("NoSuch/TimeZone_Test").Id, Is.EqualTo(sydney.Id));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone(null).Id, Is.EqualTo(sydney.Id));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("   ").Id, Is.EqualTo(sydney.Id));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("NoSuch/TimeZone_Test").Id, Is.EqualTo(sydney.Id));
    }

    /// <summary>
    /// An explicit valid timezone ID resolves directly.
    /// </summary>
    [Test]
    public void ResolveTimeZone_ExplicitValid_ResolvesDirect()
    {
        var utc = HnmoStateStore.ResolveTimeZone("UTC");
        Assert.That(utc.Id, Is.EqualTo(TimeZoneInfo.Utc.Id));
    }

    /// <summary>
    /// An id of the other kind resolves to its zone, not to Sydney: IANA ids on Windows (the launcher runs without ICU
    /// there: the list of common zones covers it), Windows ids elsewhere. Negative control: an unknown id is still Sydney.
    /// </summary>
    [Test]
    public void ResolveTimeZone_OtherKindOfId_IsConvertedNotSydney()
    {
        var when = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(7)));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("SE Asia Standard Time").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(7)));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("Australia/Perth").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(8)));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("NoSuch/TimeZone_Test").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(10)));
    }

    /// <summary>
    /// Every zone of the built-in IANA to Windows list exists on this system under its Windows id (or its IANA id
    /// elsewhere) and has the same offsets as the IANA zone, in winter and in summer.
    /// </summary>
    [Test]
    public void CommonIanaToWindowsList_MatchesTheSystemZones()
    {
        // Legacy link names: a system with the slim tzdata package (Ubuntu CI) has no file for them. They stay in the list for
        // a host who typed one; the canonical zone of each is in the list too and is checked below.
        var legacyLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Asia/Saigon", "Australia/Canberra" };
        var skipped = 0;
        foreach (var (iana, windows) in HNMO.Interfaces.HostSettings.CommonIanaToWindows)
        {
            TimeZoneInfo byIana;
            try
            {
                byIana = TimeZoneInfo.FindSystemTimeZoneById(iana);
            }
            catch (TimeZoneNotFoundException) when (legacyLinks.Contains(iana))
            {
                skipped++;
                continue;
            }

            var byWindows = OperatingSystem.IsWindows() ? TimeZoneInfo.FindSystemTimeZoneById(windows) : byIana;
            foreach (var when in new[] { new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc), new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc) })
            {
                Assert.That(byWindows.GetUtcOffset(when), Is.EqualTo(byIana.GetUtcOffset(when)), $"{iana} -> {windows} at {when:yyyy-MM-dd}");
            }
        }

        Assert.That(skipped, Is.LessThanOrEqualTo(legacyLinks.Count));
        Assert.That(HNMO.Interfaces.HostSettings.CommonIanaToWindows.Keys, Does.Contain("Asia/Ho_Chi_Minh").And.Contain("Australia/Sydney"), "the canonical zones are checked, not skipped");
    }

    /// <summary>
    /// When system timezone lookup throws <see cref="TimeZoneNotFoundException"/> for both Sydney IDs,
    /// <see cref="HnmoTime.ResolveZone"/> never throws, logs one EN/VI warning per process, and returns
    /// <see cref="HnmoTime.BuiltInSydneyFallbackZone"/>. Also exercises configured lookup order.
    /// </summary>
    [Test]
    public void ResolveZone_MissingTzdataStub_FallsBackToBuiltInSydneyAndWarnsOnceEnVi()
    {
        var warnings = new List<string>();
        var probedIds = new List<string>();
        var utc = TimeZoneInfo.Utc;

        TimeZoneInfo MissingSydneyLookup(string id)
        {
            probedIds.Add(id);
            if (string.Equals(id, "UTC", StringComparison.OrdinalIgnoreCase))
            {
                return utc;
            }

            throw new TimeZoneNotFoundException($"Missing tzdata for {id}");
        }

        try
        {
            HnmoTime.ResetFallbackWarningForTests(warnings.Add);

            Assert.That(HnmoTime.ResolveZone("UTC", MissingSydneyLookup), Is.SameAs(utc));
            Assert.That(warnings, Is.Empty);

            probedIds.Clear();
            var fallback = HnmoTime.ResolveZone("NoSuch/Zone", MissingSydneyLookup);
            Assert.That(fallback, Is.SameAs(HnmoTime.BuiltInSydneyFallbackZone));
            Assert.That(probedIds, Is.EqualTo(new[] { "NoSuch/Zone", "Australia/Sydney", "AUS Eastern Standard Time" }));

            _ = HnmoTime.ResolveZone(null, MissingSydneyLookup);
            _ = HnmoTime.ResolveZone("Australia/Sydney", MissingSydneyLookup);
            Assert.That(warnings, Has.Count.EqualTo(1));
            Assert.That(warnings[0], Does.Contain("tzdata").And.Contain("Australia/Sydney").And.Contain("AEST/AEDT"));
            Assert.That(warnings[0], Does.Contain("Thiếu dữ liệu múi giờ hệ thống"));
        }
        finally
        {
            HnmoTime.ResetFallbackWarningForTests();
        }
    }

    /// <summary>
    /// Verifies the built-in custom Sydney DST rule matches real <c>Australia/Sydney</c> across
    /// first Sunday of April (fall-back) and first Sunday of October (spring-forward) boundaries.
    /// </summary>
    [Test]
    public void BuiltInSydneyFallbackZone_MatchesRealSydneyDstBoundariesAprilAndOctober()
    {
        var realSydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        var fallback = HnmoTime.BuiltInSydneyFallbackZone;

        // First Sunday of April and first Sunday of October across 2025..2028.
        var aprilSundays = new[]
        {
            new DateTime(2025, 4, 6),
            new DateTime(2026, 4, 5),
            new DateTime(2027, 4, 4),
            new DateTime(2028, 4, 2),
        };
        var octoberSundays = new[]
        {
            new DateTime(2025, 10, 5),
            new DateTime(2026, 10, 4),
            new DateTime(2027, 10, 3),
            new DateTime(2028, 10, 1),
        };

        foreach (var aprilSunday in aprilSundays)
        {
            Assert.That(aprilSunday.DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));
            Assert.That(aprilSunday.Day, Is.InRange(1, 7));

            // 03:00 AEDT (+11) == 16:00 UTC previous day.
            var transitionUtc = DateTime.SpecifyKind(aprilSunday.AddDays(-1).AddHours(16), DateTimeKind.Utc);
            var beforeUtc = transitionUtc.AddSeconds(-1);
            Assert.That(fallback.GetUtcOffset(beforeUtc), Is.EqualTo(TimeSpan.FromHours(11)));
            Assert.That(fallback.GetUtcOffset(beforeUtc), Is.EqualTo(realSydney.GetUtcOffset(beforeUtc)), $"Before April transition {beforeUtc:O}");
            Assert.That(fallback.GetUtcOffset(transitionUtc), Is.EqualTo(TimeSpan.FromHours(10)));
            Assert.That(fallback.GetUtcOffset(transitionUtc), Is.EqualTo(realSydney.GetUtcOffset(transitionUtc)), $"At April transition {transitionUtc:O}");

            var ambiguous = new DateTime(aprilSunday.Year, aprilSunday.Month, aprilSunday.Day, 2, 30, 0, DateTimeKind.Unspecified);
            Assert.That(fallback.IsAmbiguousTime(ambiguous), Is.True);
            Assert.That(fallback.GetAmbiguousTimeOffsets(ambiguous), Is.EquivalentTo(realSydney.GetAmbiguousTimeOffsets(ambiguous)));
            Assert.That(HostSettings.ConvertToUtc(ambiguous, fallback), Is.EqualTo(HostSettings.ConvertToUtc(ambiguous, realSydney)));
        }

        foreach (var octoberSunday in octoberSundays)
        {
            Assert.That(octoberSunday.DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));
            Assert.That(octoberSunday.Day, Is.InRange(1, 7));

            // 02:00 AEST (+10) == 16:00 UTC previous day.
            var transitionUtc = DateTime.SpecifyKind(octoberSunday.AddDays(-1).AddHours(16), DateTimeKind.Utc);
            var beforeUtc = transitionUtc.AddSeconds(-1);
            Assert.That(fallback.GetUtcOffset(beforeUtc), Is.EqualTo(TimeSpan.FromHours(10)));
            Assert.That(fallback.GetUtcOffset(beforeUtc), Is.EqualTo(realSydney.GetUtcOffset(beforeUtc)), $"Before October transition {beforeUtc:O}");
            Assert.That(fallback.GetUtcOffset(transitionUtc), Is.EqualTo(TimeSpan.FromHours(11)));
            Assert.That(fallback.GetUtcOffset(transitionUtc), Is.EqualTo(realSydney.GetUtcOffset(transitionUtc)), $"At October transition {transitionUtc:O}");

            var invalidGap = new DateTime(octoberSunday.Year, octoberSunday.Month, octoberSunday.Day, 2, 30, 0, DateTimeKind.Unspecified);
            Assert.That(fallback.IsInvalidTime(invalidGap), Is.True);
            Assert.That(HostSettings.ConvertToUtc(invalidGap, fallback), Is.EqualTo(HostSettings.ConvertToUtc(invalidGap, realSydney)));
        }
    }

    /// <summary>
    /// Verifies schedulers across S6, S9, Arena, and Classic realms (Arena, Economy, BonusEvents, LuckyNumber,
    /// EventAlerts, Timetable, and formatting helpers) operate cleanly using <see cref="HnmoTime.BuiltInSydneyFallbackZone"/>.
    /// </summary>
    [Test]
    public void SchedulersAcrossAllFourRealms_OperateCleanlyWithBuiltInSydneyFallback()
    {
        var fallback = HnmoTime.BuiltInSydneyFallbackZone;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-sched-fallback-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // DST summer instant: 2026-11-16 09:05 UTC = 2026-11-16 20:05 AEDT (UTC+11)
            var aedtUtc = new DateTime(2026, 11, 16, 9, 5, 0, DateTimeKind.Utc);
            // Winter AEST instant: 2026-07-15 10:05 UTC = 2026-07-15 20:05 AEST (UTC+10)
            var aestUtc = new DateTime(2026, 7, 15, 10, 5, 0, DateTimeKind.Utc);

            // 1. Arena realm & ArenaRanking
            var sundayLateUtc = new DateTime(2026, 11, 22, 12, 30, 0, DateTimeKind.Utc); // 23:30 AEDT Sun
            var mondayEarlyUtc = new DateTime(2026, 11, 22, 13, 30, 0, DateTimeKind.Utc); // 00:30 AEDT Mon
            Assert.That(TimeZoneInfo.ConvertTimeFromUtc(sundayLateUtc, fallback).DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));
            Assert.That(TimeZoneInfo.ConvertTimeFromUtc(mondayEarlyUtc, fallback).DayOfWeek, Is.EqualTo(DayOfWeek.Monday));
            Assert.That(ArenaRanking.WeekKey(sundayLateUtc), Is.EqualTo("2026-W47"));
            Assert.That(ArenaRanking.WeekKey(mondayEarlyUtc), Is.EqualTo("2026-W48"));
            Assert.That(ArenaRanking.SydneyDay(aedtUtc), Is.EqualTo("2026-11-16"));

            // 2. Economy
            Assert.That(EconomyStore.DateKey(new DateTime(2026, 11, 15, 14, 30, 0, DateTimeKind.Utc), fallback), Is.EqualTo("2026-11-16"));
            Assert.That(EconomyStore.DateKey(new DateTime(2026, 7, 15, 13, 30, 0, DateTimeKind.Utc), fallback), Is.EqualTo("2026-07-15"));

            // 3. BonusEvents
            var bonusEntry = new BonusEventEntry { Id = "hh-fallback", Enabled = true, StartTimeSydney = "20:00", DurationMinutes = 60 };
            Assert.That(BonusEventsPlugIn.IsWindowActive(bonusEntry, aedtUtc, zone: fallback), Is.True);
            Assert.That(BonusEventsPlugIn.IsWindowActive(bonusEntry, aestUtc, zone: fallback), Is.True);
            var nextBonus = BonusEventsPlugIn.NextStartUtc(bonusEntry, new DateTime(2026, 10, 3, 15, 0, 0, DateTimeKind.Utc), fallback);
            Assert.That(nextBonus, Is.EqualTo(new DateTime(2026, 10, 4, 9, 0, 0, DateTimeKind.Utc))); // 20:00 AEDT on Oct 4

            // 4. LuckyNumber across S6 / Classic / S9
            var luckyFile = Path.Combine(tempDir, "lucky.json");
            var luckyCfg = new LuckyNumberConfiguration { FileName = luckyFile, TimeZoneId = fallback.Id, DrawTime = "20:00" };
            var lucky = new LuckyNumberEngine(luckyCfg, LuckyNumberStore.Open(luckyFile), enabled: true);
            var (roundKey, nextDrawUtc) = lucky.ResolveActiveRound(aedtUtc);
            Assert.That(roundKey, Is.EqualTo("2026-11-17"));
            Assert.That(nextDrawUtc, Is.EqualTo(new DateTime(2026, 11, 17, 9, 0, 0, DateTimeKind.Utc)));

            // 5. EventAlerts + Timetable across all 4 realms (S6, S9, Arena, Classic)
            var alertsFile = Path.Combine(tempDir, "alerts.json");
            var alertStore = EventAlertStore.Open(alertsFile);
            var alertCfg = new EventAlertsConfiguration { Enabled = true, FileName = alertsFile, LeadTimeMinutes = 5, RemindAtStart = true };
            var timetableCfg = new TimetableConfiguration
            {
                TimeZoneId = fallback.Id,
                CustomEntries =
                [
                    new TimetableCustomEntry { Id = "s6-blood-castle", Category = "event", NameEn = "S6 Blood Castle", ScheduleTimes = "20:10", DurationMinutes = 15, Enabled = true },
                    new TimetableCustomEntry { Id = "s9-arca", Category = "event", NameEn = "S9 Arca War", ScheduleTimes = "20:10", DurationMinutes = 30, Enabled = true },
                    new TimetableCustomEntry { Id = "arena-guildwar", Category = "arena", NameEn = "Arena Guild War", ScheduleTimes = "20:10", DurationMinutes = 30, Enabled = true },
                    new TimetableCustomEntry { Id = "classic-devil-square", Category = "event", NameEn = "Classic Devil Square", ScheduleTimes = "20:10", DurationMinutes = 20, Enabled = true },
                ],
            };
            var snapshot = TimetableEngine.BuildSnapshot(timetableCfg, true, aedtUtc, [], [], fallback);
            Assert.That(snapshot.Entries.Select(e => e.Id), Is.EquivalentTo(new[] { "s6-blood-castle", "s9-arca", "arena-guildwar", "classic-devil-square" }));
            var dueAlerts = EventAlertsEngine.CollectDueAlerts(alertCfg, alertStore, snapshot, aedtUtc);
            Assert.That(dueAlerts, Has.Count.EqualTo(4));
            Assert.That(dueAlerts.Select(a => a.CategoryKey), Does.Contain("arena").And.Contain("blood_castle").And.Contain("devil_square"));

            // S6, S9, Classic, and World/Control helpers under fallback zone scope
            Assert.That(S6EventsEngine.ResolveDueScheduleSlot(["20:05"], fallback.Id, aedtUtc), Is.EqualTo("2026-11-16 20:05"));
            Assert.That(SeasonNineEventsEngine.ResolveDueScheduleSlot(["20:05"], fallback.Id, aedtUtc), Is.EqualTo("2026-11-16 20:05"));
            var classicClock = new MissionClock(fallback.Id, 0);
            Assert.That(classicClock.NextDayStart(classicClock.StartOf(new DateOnly(2026, 10, 4))) - classicClock.StartOf(new DateOnly(2026, 10, 4)), Is.EqualTo(TimeSpan.FromHours(23)));

            var world = new WorldDefinition { Season = WorldSeason.Season6, OpeningDateUtc = aedtUtc };
            Assert.That(world.FormatOpeningSydney(), Is.EqualTo("2026-11-16 20:05 Sydney"));
            Assert.That(ControlOperations.FormatSydneyTime(new DateTimeOffset(aedtUtc)), Is.EqualTo("2026-11-16 20:05:00"));
            Assert.That(BanManagerService.FormatSydneyExpiry(aedtUtc, vietnamese: false), Is.Not.Empty);
            Assert.That(NewsStore.FormatSydney(aedtUtc), Is.EqualTo("2026-11-16 20:05"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
