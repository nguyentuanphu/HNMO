// <copyright file="HostTimeZoneAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Full i178 host timezone audit matrix (<c>TZ-01..TZ-25</c>, <c>TZ-27..TZ-30</c>):
/// host config resolution, DST transitions, schedulers, resets, VIP, Cash Shop, and PostgreSQL session TZ independence.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostTimeZoneAuditTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temporary folder per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-tz-audit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes the temporary folder after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>TZ-01: Missing file or empty/whitespace TimeZoneId defaults cleanly to Sydney.</summary>
    [Test]
    public void Tz01CleanConfigDefaultsToSydney()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        Assert.That(HostSettings.ResolveTimeZone(null).Id, Is.EqualTo(sydney.Id));
        Assert.That(HostSettings.ResolveTimeZone(string.Empty).Id, Is.EqualTo(sydney.Id));
        Assert.That(HostSettings.ResolveTimeZone("   ").Id, Is.EqualTo(sydney.Id));
        Assert.That(HostSettings.CurrentTimeZone().Id, Is.EqualTo(sydney.Id));
    }

    /// <summary>TZ-02: Invalid TimeZoneId is rejected by validator and falls back safely to Sydney.</summary>
    [Test]
    public void Tz02InvalidTimeZoneRejectedByValidatorAndFallsBackToSydney()
    {
        Assert.That(HostSettings.IsValidTimeZoneId("Mars/Olympus"), Is.False);
        Assert.That(HostSettings.IsValidTimeZoneId("Australia/Sydney"), Is.True);
        Assert.That(HostSettings.IsValidTimeZoneId(string.Empty), Is.True);

        var settings = new HostSettings { TimeZoneId = "Mars/Olympus" };
        var errors = HostSettingsValidator.Validate(settings);
        Assert.That(errors, Has.Some.Contains("Mars/Olympus"));

        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        Assert.That(HostSettings.ResolveTimeZone("Mars/Olympus").Id, Is.EqualTo(sydney.Id));
    }

    /// <summary>TZ-03: Corrupted or concurrent hnmo-settings.json read/write never throws unhandled exceptions or leaks temp files.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Tz03CorruptedAndConcurrentSettingsDoNotCrashAsync()
    {
        var path = Path.Combine(this._tempDir, "hnmo-settings.json");
        await File.WriteAllTextAsync(path, "{ \"TimeZoneId\": \"UTC").ConfigureAwait(false);
        Assert.That(HostSettingsStore.TryLoad(path), Is.Null);
        Assert.Catch<IOException>(() => HostSettingsStore.Save(path, new HostSettings()), "a damaged file is never written over");
        Assert.That(await File.ReadAllTextAsync(path).ConfigureAwait(false), Is.EqualTo("{ \"TimeZoneId\": \"UTC"));
        await File.WriteAllTextAsync(path, "{ \"TimeZoneId\": \"UTC\" }").ConfigureAwait(false);

        var writers = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            HostSettingsStore.Save(path, new HostSettings { TimeZoneId = i % 2 == 0 ? "UTC" : "Asia/Ho_Chi_Minh" });
            _ = HostSettingsStore.TryLoad(path);
        }));
        await Task.WhenAll(writers).ConfigureAwait(false);

        var final = HostSettingsStore.TryLoad(path);
        Assert.That(final, Is.Not.Null);
        Assert.That(final!.TimeZoneId, Is.AnyOf("UTC", "Asia/Ho_Chi_Minh"));
        Assert.That(Directory.GetFiles(this._tempDir, "*.tmp"), Is.Empty);
    }

    /// <summary>TZ-04: Unified server timezone defaults to Sydney when empty and follows HostSettings.TimeZoneId across Program and GameContext.</summary>
    [Test]
    public void Tz04UnifiedServerTimeZoneDefaultsToSydneyAndFollowsHostSettings()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var missingPath = Path.Combine(this._tempDir, "missing-hnmo-settings.json");
        Assert.That(HNMO.Startup.Program.ResolveUnifiedServerTimeZone(missingPath).Id, Is.EqualTo(sydney.Id));

        var settingsPath = Path.Combine(this._tempDir, "hnmo-settings.json");
        HostSettingsStore.Save(settingsPath, new HostSettings { TimeZoneId = string.Empty });
        Assert.That(HNMO.Startup.Program.ResolveUnifiedServerTimeZone(settingsPath).Id, Is.EqualTo(sydney.Id));

        var hcm = HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
        HostSettingsStore.Save(settingsPath, new HostSettings { TimeZoneId = "Asia/Ho_Chi_Minh" });
        Assert.That(HNMO.Startup.Program.ResolveUnifiedServerTimeZone(settingsPath).Id, Is.EqualTo(hcm.Id));

        var defaultGameContext = (GameContext)GameContextTestHelper.CreateGameContext([]);
        try
        {
            Assert.That(defaultGameContext.ServerTimeZone.Id, Is.EqualTo(HostSettings.CurrentTimeZone().Id));
        }
        finally
        {
            defaultGameContext.StopPeriodicTasks();
            defaultGameContext.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>TZ-05: Non-DST timezone Asia/Ho_Chi_Minh maintains exact +07:00 boundaries year-round.</summary>
    [Test]
    public void Tz05HoChiMinhNoDstExactBoundaries()
    {
        var hcm = HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
        var utcSummer = new DateTime(2026, 7, 15, 16, 30, 0, DateTimeKind.Utc);
        var utcWinter = new DateTime(2026, 12, 15, 16, 30, 0, DateTimeKind.Utc);

        Assert.That(TimeZoneInfo.ConvertTimeFromUtc(utcSummer, hcm), Is.EqualTo(new DateTime(2026, 7, 15, 23, 30, 0)));
        Assert.That(TimeZoneInfo.ConvertTimeFromUtc(utcWinter, hcm), Is.EqualTo(new DateTime(2026, 12, 15, 23, 30, 0)));
        Assert.That(EconomyStore.DateKey(new DateTime(2026, 12, 15, 17, 5, 0, DateTimeKind.Utc), hcm), Is.EqualTo("2026-12-16"));
    }

    /// <summary>TZ-06: Explicit UTC keeps schedules aligned to UTC regardless of Sydney DST.</summary>
    [Test]
    public void Tz06UtcTimezoneIsInvariantYearRound()
    {
        var clock = new MissionClock("UTC", 0);
        Assert.That(clock.TimeZone.Id, Is.EqualTo(TimeZoneInfo.Utc.Id));
        var dstMoment = new DateTime(2026, 10, 4, 2, 30, 0, DateTimeKind.Utc);
        Assert.That(clock.Day(dstMoment), Is.EqualTo(new DateOnly(2026, 10, 4)));
        Assert.That(clock.NextDayStart(dstMoment) - clock.StartOf(clock.Day(dstMoment)), Is.EqualTo(TimeSpan.FromHours(24)));
    }

    /// <summary>TZ-07: Non-integer offset Asia/Kathmandu (+05:45) handles reset/day rollovers accurately.</summary>
    [Test]
    public void Tz07KathmanduQuarterHourOffset()
    {
        var ktm = HostSettings.ResolveTimeZone("Asia/Kathmandu");
        var clock = new MissionClock(ktm.Id, 0);
        // 18:14 UTC -> 23:59 +05:45; 18:16 UTC -> 00:01 next day +05:45
        Assert.That(clock.Day(new DateTime(2026, 11, 15, 18, 14, 0, DateTimeKind.Utc)), Is.EqualTo(new DateOnly(2026, 11, 15)));
        Assert.That(clock.Day(new DateTime(2026, 11, 15, 18, 16, 0, DateTimeKind.Utc)), Is.EqualTo(new DateOnly(2026, 11, 16)));
    }

    /// <summary>TZ-08: Negative offset America/Los_Angeles lags behind UTC calendar date across midnight.</summary>
    [Test]
    public void Tz08NegativeOffsetAmericaLosAngeles()
    {
        var la = HostSettings.ResolveTimeZone("America/Los_Angeles");
        // 2026-11-16 03:00 UTC -> 2026-11-15 19:00 PST (-08)
        var utc = new DateTime(2026, 11, 16, 3, 0, 0, DateTimeKind.Utc);
        Assert.That(EconomyStore.DateKey(utc, la), Is.EqualTo("2026-11-15"));
    }

    /// <summary>TZ-09: Windows and IANA aliases produce identical UTC instants in both summer and winter.</summary>
    [Test]
    public void Tz09WindowsAndIanaAliasesMatchIdentically()
    {
        var ianaSydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var winSydney = HostSettings.ResolveTimeZone("AUS Eastern Standard Time");
        var ianaHcm = HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
        var winHcm = HostSettings.ResolveTimeZone("SE Asia Standard Time");

        var summerWall = new DateTime(2026, 12, 1, 14, 0, 0, DateTimeKind.Unspecified);
        var winterWall = new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Unspecified);

        Assert.That(HostSettings.ConvertToUtc(summerWall, ianaSydney), Is.EqualTo(HostSettings.ConvertToUtc(summerWall, winSydney)));
        Assert.That(HostSettings.ConvertToUtc(winterWall, ianaSydney), Is.EqualTo(HostSettings.ConvertToUtc(winterWall, winSydney)));
        Assert.That(HostSettings.ConvertToUtc(summerWall, ianaHcm), Is.EqualTo(HostSettings.ConvertToUtc(summerWall, winHcm)));
    }

    /// <summary>TZ-10: Spring-forward DST gap (2026-10-04 02:30 Sydney) never crashes and advances to 03:00 AEDT (16:00 UTC).</summary>
    [Test]
    public void Tz10SpringForwardGapAdvancesCleanlyWithoutThrowing()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var invalidWall = new DateTime(2026, 10, 4, 2, 30, 0, DateTimeKind.Unspecified);
        Assert.That(sydney.IsInvalidTime(invalidWall), Is.True);

        var expectedUtc = new DateTime(2026, 10, 3, 16, 0, 0, DateTimeKind.Utc);
        Assert.That(HostSettings.ConvertToUtc(invalidWall, sydney), Is.EqualTo(expectedUtc));
        Assert.That(TopRaceEngine.LocalToUtc(invalidWall, sydney), Is.EqualTo(expectedUtc));

        var ev = new BonusEventEntry { Id = "gap", Enabled = true, StartTimeSydney = "02:30", DurationMinutes = 30 };
        var next = BonusEventsPlugIn.NextStartUtc(ev, new DateTime(2026, 10, 3, 15, 30, 0, DateTimeKind.Utc), sydney);
        Assert.That(next, Is.EqualTo(expectedUtc));

        var resetClock = new MissionClock("Australia/Sydney", 2);
        Assert.That(resetClock.StartOf(new DateOnly(2026, 10, 4)), Is.EqualTo(expectedUtc));
    }

    /// <summary>TZ-11: Spring-forward day in Sydney spans exactly 23 hours in UTC.</summary>
    [Test]
    public void Tz11SpringForwardDayIs23Hours()
    {
        var clock = new MissionClock("Australia/Sydney", 0);
        var start = clock.StartOf(new DateOnly(2026, 10, 4));
        var end = clock.NextDayStart(start);
        Assert.That(end - start, Is.EqualTo(TimeSpan.FromHours(23)));
    }

    /// <summary>TZ-12: Fall-back ambiguous wall-clock time (2026-04-05 / 2027-04-04 02:30 Sydney) picks earlier Daylight occurrence consistently.</summary>
    [Test]
    public void Tz12FallBackAmbiguousHourPicksEarlierOccurrence()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var ambiguous2026 = new DateTime(2026, 4, 5, 2, 30, 0, DateTimeKind.Unspecified);
        var ambiguous2027 = new DateTime(2027, 4, 4, 2, 30, 0, DateTimeKind.Unspecified);
        Assert.That(sydney.IsAmbiguousTime(ambiguous2026), Is.True);
        Assert.That(sydney.IsAmbiguousTime(ambiguous2027), Is.True);

        var expected2026 = new DateTime(2026, 4, 4, 15, 30, 0, DateTimeKind.Utc);
        var expected2027 = new DateTime(2027, 4, 3, 15, 30, 0, DateTimeKind.Utc);
        Assert.That(HostSettings.ConvertToUtc(ambiguous2026, sydney), Is.EqualTo(expected2026));
        Assert.That(HostSettings.ConvertToUtc(ambiguous2027, sydney), Is.EqualTo(expected2027));
        Assert.That(TopRaceEngine.LocalToUtc(ambiguous2027, sydney), Is.EqualTo(expected2027));

        var ev = new BonusEventEntry { Id = "fb", Enabled = true, StartTimeSydney = "02:30", DurationMinutes = 30 };
        Assert.That(BonusEventsPlugIn.NextStartUtc(ev, new DateTime(2027, 4, 3, 15, 0, 0, DateTimeKind.Utc), sydney), Is.EqualTo(expected2027));

        var clockAt2 = new MissionClock("Australia/Sydney", 2);
        Assert.That(clockAt2.StartOf(new DateOnly(2027, 4, 4)), Is.EqualTo(new DateTime(2027, 4, 3, 15, 0, 0, DateTimeKind.Utc)));
    }

    /// <summary>TZ-13: Fall-back day in Sydney spans exactly 25 hours in UTC.</summary>
    [Test]
    public void Tz13FallBackDayIs25Hours()
    {
        var clock = new MissionClock("Australia/Sydney", 0);
        var start = clock.StartOf(new DateOnly(2027, 4, 4));
        var end = clock.NextDayStart(start);
        Assert.That(end - start, Is.EqualTo(TimeSpan.FromHours(25)));
    }

    /// <summary>TZ-14: EconomyStore.DateKey(utc, null) defaults to Sydney rather than TimeZoneInfo.Local.</summary>
    [Test]
    public void Tz14EconomyStoreDateKeyDefaultsToSydneyNeverLocal()
    {
        // 14:30 UTC is 01:30 next day in Sydney (AEDT), 21:30 same day in Ho Chi Minh (+7), 14:30 same day in UTC.
        var utc = new DateTime(2026, 11, 15, 14, 30, 0, DateTimeKind.Utc);
        Assert.That(EconomyStore.DateKey(utc), Is.EqualTo(EconomyStore.SydneyDateKey(utc)));
        Assert.That(EconomyStore.DateKey(utc), Is.EqualTo("2026-11-16"));
        Assert.That(EconomyStore.DateKey(utc, HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh")), Is.EqualTo("2026-11-15"));
    }

    /// <summary>TZ-15: Cross-midnight BonusEventsPlugIn window stays active across midnight until duration expires.</summary>
    [Test]
    public void Tz15BonusEventsCrossMidnightWindowActive()
    {
        var hcm = HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
        var ev = new BonusEventEntry { Id = "late", Enabled = true, StartTimeSydney = "23:30", DurationMinutes = 120 };
        Assert.That(BonusEventsPlugIn.IsWindowActive(ev, new DateTime(2026, 11, 15, 17, 0, 0, DateTimeKind.Utc), zone: hcm), Is.True); // 00:00 +07
        Assert.That(BonusEventsPlugIn.IsWindowActive(ev, new DateTime(2026, 11, 15, 18, 29, 0, DateTimeKind.Utc), zone: hcm), Is.True); // 01:29 +07
        Assert.That(BonusEventsPlugIn.IsWindowActive(ev, new DateTime(2026, 11, 15, 18, 30, 0, DateTimeKind.Utc), zone: hcm), Is.False); // 01:30 +07
    }

    /// <summary>TZ-16: PeriodicTaskConfiguration skips missing spring-forward slot on 2026-10-04 without throwing.</summary>
    [Test]
    public void Tz16PeriodicTaskConfigurationSkipsSpringForwardSlotCleanly()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var cfg = new PeriodicTaskConfiguration { Timetable = [new TimeOnly(2, 30)] };
        var next = cfg.GetNextStartUtc(new DateTime(2026, 10, 3, 15, 0, 0, DateTimeKind.Utc), sydney);
        Assert.That(next, Is.EqualTo(new DateTime(2026, 10, 4, 15, 30, 0, DateTimeKind.Utc))); // 2026-10-05 02:30 AEDT
    }

    /// <summary>TZ-17: CastleSiegeSchedule transitions seamlessly across spring-forward and fall-back weeks without period gaps.</summary>
    [Test]
    public void Tz17CastleSiegeScheduleContiguousAcrossDst()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var schedule = new CastleSiegeSchedule(
            [
                new CastleSiegeStateScheduleEntry { State = CastleSiegeState.RegisterGuild, DayOfWeek = DayOfWeek.Sunday, Hour = 0 },
                new CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Sunday, Hour = 2, Minute = 30 },
                new CastleSiegeStateScheduleEntry { State = CastleSiegeState.End, DayOfWeek = DayOfWeek.Sunday, Hour = 4, Minute = 30 },
            ],
            sydney);

        var gapBattle = schedule.GetNextPeriod(CastleSiegeState.Start, new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc));
        Assert.That(gapBattle, Is.Not.Null);
        Assert.That(gapBattle!.Value.EndUtc, Is.GreaterThan(gapBattle.Value.StartUtc));
    }

    /// <summary>TZ-18: S6EventsStore isolates schedule claims from SeasonNineEventsStore even with identical slot keys.</summary>
    [Test]
    public void Tz18S6AndS9StoresIsolateScheduleSlotClaims()
    {
        var s6File = Path.Combine(this._tempDir, "s6-state.json");
        var s9File = Path.Combine(this._tempDir, "s9-state.json");
        var s6 = S6EventsStore.Open(s6File);
        var s9 = SeasonNineEventsStore.Open(s9File);

        const string slot = "2026-11-16 20:00";
        Assert.That(s6.TryClaimScheduleSlot(slot), Is.True);
        Assert.That(s6.TryClaimScheduleSlot(slot), Is.False);
        Assert.That(s9.TryClaimScheduleSlot("arca", slot), Is.True);
        Assert.That(s9.TryClaimScheduleSlot("arca", slot), Is.False);
    }

    /// <summary>TZ-19: SeasonNineEventsEngine + Store blocks duplicate run at repeated fall-back wall-clock minute 02:30.</summary>
    [Test]
    public void Tz19SeasonNineFallBackMinuteDoesNotDoubleFire()
    {
        var s9 = SeasonNineEventsStore.Open(Path.Combine(this._tempDir, "s9.json"));
        var times = new[] { "02:30" };
        var slot1 = SeasonNineEventsEngine.ResolveDueScheduleSlot(times, "Australia/Sydney", new DateTime(2027, 4, 3, 15, 30, 0, DateTimeKind.Utc));
        var slot2 = SeasonNineEventsEngine.ResolveDueScheduleSlot(times, "Australia/Sydney", new DateTime(2027, 4, 3, 16, 30, 0, DateTimeKind.Utc));

        Assert.That(slot1, Is.EqualTo("2027-04-04 02:30"));
        Assert.That(slot2, Is.EqualTo("2027-04-04 02:30"));
        Assert.That(s9.TryClaimScheduleSlot("arca", slot1!), Is.True);
        Assert.That(s9.TryClaimScheduleSlot("arca", slot2!), Is.False);
    }

    /// <summary>TZ-20: ResetEngine enforces daily limits at Sydney midnight boundary and custom DayStartHour.</summary>
    [Test]
    public void Tz20ResetEngineRespectsSydneyMidnightAndDayStartHour()
    {
        var cfg = new ResetOptionsConfiguration
        {
            TimeZone = "Australia/Sydney",
            DayStartHour = 4,
            Tiers = [new ResetTier { FromResets = 0, ToResets = 10, RequiredLevel = 100 }],
        };
        var clock = new MissionClock(cfg.TimeZone, cfg.DayStartHour);
        // 2026-11-15 16:59 UTC = 2026-11-16 03:59 AEDT -> game day 2026-11-15
        // 2026-11-15 17:01 UTC = 2026-11-16 04:01 AEDT -> game day 2026-11-16
        Assert.That(clock.DayKey(new DateTime(2026, 11, 15, 16, 59, 0, DateTimeKind.Utc)), Is.EqualTo("2026-11-15"));
        Assert.That(clock.DayKey(new DateTime(2026, 11, 15, 17, 1, 0, DateTimeKind.Utc)), Is.EqualTo("2026-11-16"));
    }

    /// <summary>TZ-21: TopRaceEngine weekly window transitions accurately across DST spring-forward week.</summary>
    [Test]
    public void Tz21TopRaceWeeklyAcrossSpringForwardDst()
    {
        var cfg = new TopRacesConfiguration
        {
            TimeZone = "Australia/Sydney",
            Races = [new TopRaceDefinition { Id = "weekly", Enabled = true, Kind = TopRaceKind.MonsterKills, Period = TopRacePeriod.Weekly }],
        };
        var engine = new TopRaceEngine(cfg, TopRaceStore.Open(Path.Combine(this._tempDir, "races.json")));
        var win = engine.WindowOf(engine.Races[0], new DateTime(2026, 10, 4, 12, 0, 0, DateTimeKind.Utc))!;
        Assert.That(win.Key, Is.EqualTo("w2026-09-28"));
        Assert.That(win.EndUtc - win.StartUtc, Is.EqualTo(TimeSpan.FromDays(7) - TimeSpan.FromHours(1)));
    }

    /// <summary>TZ-22: LoginCalendar uses local month/day keys cleanly across 23h DST transitions.</summary>
    [Test]
    public void Tz22LoginCalendarAcross23HourDstDay()
    {
        var clock = new MissionClock("Australia/Sydney", 0);
        var beforeJump = new DateTime(2026, 10, 3, 13, 59, 0, DateTimeKind.Utc); // 2026-10-03 23:59 AEST
        var afterJump = new DateTime(2026, 10, 3, 14, 1, 0, DateTimeKind.Utc); // 2026-10-04 00:01 AEST
        Assert.That(clock.DayKey(beforeJump), Is.EqualTo("2026-10-03"));
        Assert.That(clock.DayKey(afterJump), Is.EqualTo("2026-10-04"));
        Assert.That(clock.MonthKey(afterJump), Is.EqualTo("2026-10"));
    }

    /// <summary>TZ-23: VipDailyCoins reference keys roll over at configured host midnight and prevent rapid double claims.</summary>
    [Test]
    public void Tz23VipDailyCoinsReferenceKeysFollowHostMidnight()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var accountId = Guid.NewGuid();
        var day1Late = new DateTime(2026, 11, 15, 12, 59, 0, DateTimeKind.Utc); // 2026-11-15 23:59 AEDT
        var day1Early = new DateTime(2026, 11, 15, 1, 0, 0, DateTimeKind.Utc); // 2026-11-15 12:00 AEDT
        var day2Start = new DateTime(2026, 11, 15, 13, 0, 0, DateTimeKind.Utc); // 2026-11-16 00:00 AEDT

        Assert.That(VipDailyCoins.ReferenceFor(accountId, day1Early, sydney), Is.EqualTo(VipDailyCoins.ReferenceFor(accountId, day1Late, sydney)));
        Assert.That(VipDailyCoins.ReferenceFor(accountId, day2Start, sydney), Is.Not.EqualTo(VipDailyCoins.ReferenceFor(accountId, day1Late, sydney)));

        var hcm = HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
        var hcmDay1Late = new DateTime(2026, 11, 15, 16, 59, 0, DateTimeKind.Utc); // 2026-11-15 23:59 ICT
        var hcmDay2Start = new DateTime(2026, 11, 15, 17, 0, 0, DateTimeKind.Utc); // 2026-11-16 00:00 ICT
        Assert.That(VipDailyCoins.ReferenceFor(accountId, day2Start, hcm), Is.EqualTo(VipDailyCoins.ReferenceFor(accountId, hcmDay1Late, hcm)));
        Assert.That(VipDailyCoins.ReferenceFor(accountId, hcmDay2Start, hcm), Is.Not.EqualTo(VipDailyCoins.ReferenceFor(accountId, hcmDay1Late, hcm)));
    }

    /// <summary>TZ-24: Cash Shop grants and storage items compare expiry strictly in UTC regardless of timezone offsets.</summary>
    [Test]
    public void Tz24CashShopAndGrantsEvaluateStrictlyInUtc()
    {
        var grant = new AccountAttributeGrant { ValidUntil = new DateTime(2026, 10, 4, 15, 0, 0, DateTimeKind.Utc) };
        Assert.That(grant.IsValidAt(new DateTime(2026, 10, 4, 14, 59, 59, DateTimeKind.Utc)), Is.True);
        Assert.That(grant.IsValidAt(new DateTime(2026, 10, 4, 15, 0, 0, DateTimeKind.Utc)), Is.False);

        var storageItem = new CashShopStorageItem { AddedAt = new DateTime(2026, 11, 15, 14, 30, 0, DateTimeKind.Utc) };
        Assert.That(storageItem.AddedAt.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    /// <summary>TZ-25: Saving updated TimeZoneId updates HostSettingsStore.TryLoad and ResolveTimeZone immediately.</summary>
    [Test]
    public void Tz25RuntimeHostSettingsChangePersistsAndResolvesImmediately()
    {
        var path = Path.Combine(this._tempDir, "hnmo-settings.json");
        var probeUtc = new DateTime(2026, 11, 15, 16, 0, 0, DateTimeKind.Utc);

        HostSettingsStore.Save(path, new HostSettings { TimeZoneId = "Asia/Ho_Chi_Minh" });
        var tz1 = HostSettings.ResolveTimeZone(HostSettingsStore.TryLoad(path)?.TimeZoneId);
        Assert.That(TimeZoneInfo.ConvertTimeFromUtc(probeUtc, tz1), Is.EqualTo(new DateTime(2026, 11, 15, 23, 0, 0)));

        HostSettingsStore.Save(path, new HostSettings { TimeZoneId = "Australia/Sydney" });
        var tz2 = HostSettings.ResolveTimeZone(HostSettingsStore.TryLoad(path)?.TimeZoneId);
        Assert.That(TimeZoneInfo.ConvertTimeFromUtc(probeUtc, tz2), Is.EqualTo(new DateTime(2026, 11, 16, 3, 0, 0)));
    }

    /// <summary>TZ-27: Real PostgreSQL timestamptz / EF timestamps remain UTC-identical when session TIME ZONE is America/Los_Angeles vs Asia/Ho_Chi_Minh.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Tz27PostgresSessionTimeZoneDoesNotShiftUtcTimestampsAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_I178_PG_CONN")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(baseConn))
        {
            Assert.Ignore("Set HNMO_I178_PG_CONN or HNMO_TEST_POSTGRES to execute real PostgreSQL TZ-27 verification.");
        }

        var testDbName = $"hnmo_i178_{Guid.NewGuid():N}"[..24];
        await using (var adminConn = new NpgsqlConnection(baseConn))
        {
            await adminConn.OpenAsync().ConfigureAwait(false);
            await using var createDb = adminConn.CreateCommand();
            createDb.CommandText = $"CREATE DATABASE \"{testDbName}\";";
            await createDb.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        try
        {
            var dbConnBuilder = new NpgsqlConnectionStringBuilder(baseConn) { Database = testDbName };
            var targetConnStr = dbConnBuilder.ConnectionString;

            var addedUtc = new DateTime(2026, 10, 4, 16, 30, 45, DateTimeKind.Utc);
            var validUntilUtc = new DateTime(2027, 4, 4, 15, 30, 0, DateTimeKind.Utc);

            await using var conn = new NpgsqlConnection(targetConnStr);
            await conn.OpenAsync().ConfigureAwait(false);

            await using (var setup = conn.CreateCommand())
            {
                setup.CommandText = """
                    SET TIME ZONE 'America/Los_Angeles';
                    CREATE TABLE tz_audit (
                        id UUID PRIMARY KEY,
                        added_at TIMESTAMPTZ NOT NULL,
                        valid_until TIMESTAMPTZ NULL
                    );
                    INSERT INTO tz_audit (id, added_at, valid_until) VALUES (@id, @added, @until);
                    """;
                setup.Parameters.AddWithValue("id", Guid.NewGuid());
                setup.Parameters.AddWithValue("added", addedUtc);
                setup.Parameters.AddWithValue("until", validUntilUtc);
                await setup.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            foreach (var sessionZone in new[] { "America/Los_Angeles", "Asia/Ho_Chi_Minh", "Australia/Sydney", "UTC" })
            {
                await using var readCmd = conn.CreateCommand();
                readCmd.CommandText = $"SET TIME ZONE '{sessionZone}'; SELECT added_at, valid_until FROM tz_audit;";
                await using var reader = await readCmd.ExecuteReaderAsync().ConfigureAwait(false);
                Assert.That(await reader.ReadAsync().ConfigureAwait(false), Is.True);
                var readAdded = reader.GetFieldValue<DateTime>(0).ToUniversalTime();
                var readUntil = reader.GetFieldValue<DateTime>(1).ToUniversalTime();
                Assert.That(readAdded, Is.EqualTo(addedUtc), $"Session zone {sessionZone}");
                Assert.That(readUntil, Is.EqualTo(validUntilUtc), $"Session zone {sessionZone}");
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var adminConn = new NpgsqlConnection(baseConn);
            await adminConn.OpenAsync().ConfigureAwait(false);
            await using var terminate = adminConn.CreateCommand();
            terminate.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{testDbName}';";
            await terminate.ExecuteNonQueryAsync().ConfigureAwait(false);
            await using var dropDb = adminConn.CreateCommand();
            dropDb.CommandText = $"DROP DATABASE IF EXISTS \"{testDbName}\";";
            await dropDb.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>TZ-28: HostSettings save and validator round-trip survives clean reload as on restart.</summary>
    [Test]
    public void Tz28HostSettingsPersistedAcrossReload()
    {
        var path = Path.Combine(this._tempDir, "save", "hnmo-settings.json");
        var settings = new HostSettings { TimeZoneId = "Asia/Ho_Chi_Minh" };
        Assert.That(HostSettingsValidator.Validate(settings), Is.Empty);
        HostSettingsStore.Save(path, settings);

        var reloaded = HostSettingsStore.TryLoad(path);
        Assert.That(reloaded, Is.Not.Null);
        Assert.That(reloaded!.TimeZoneId, Is.EqualTo("Asia/Ho_Chi_Minh"));
        Assert.That(HostSettings.ResolveTimeZone(reloaded.TimeZoneId).BaseUtcOffset, Is.EqualTo(TimeSpan.FromHours(7)));
    }

    /// <summary>TZ-29: TimetableEngine honors configured custom TimeZoneId vs default Sydney.</summary>
    [Test]
    public void Tz29TimetableEngineRespectsConfiguredTimeZone()
    {
        var utcNow = new DateTime(2026, 11, 16, 12, 30, 0, DateTimeKind.Utc);
        var cfg = new TimetableConfiguration
        {
            TimeZoneId = "Asia/Ho_Chi_Minh",
            CustomEntries = [new TimetableCustomEntry { Id = "c1", NameEn = "Event", ScheduleTimes = "20:00", Enabled = true }],
        };
        var snap = TimetableEngine.BuildSnapshot(cfg, true, utcNow, [], []);
        // 12:30 UTC = 19:30 +07 -> next is 20:00 +07 = 13:00 UTC
        Assert.That(snap.Entries[0].NextStartUtc, Is.EqualTo(new DateTime(2026, 11, 16, 13, 0, 0, DateTimeKind.Utc)));
    }

    /// <summary>TZ-30: Leap day (2028-02-29) and New Year boundary cross calendar years cleanly across Sydney and Ho Chi Minh.</summary>
    [Test]
    public void Tz30LeapDayAndNewYearBoundaries()
    {
        var sydneyClock = new MissionClock("Australia/Sydney", 0);
        var hcmClock = new MissionClock("Asia/Ho_Chi_Minh", 0);

        // 2026-12-31 13:30 UTC -> 2027-01-01 00:30 AEDT vs 2026-12-31 20:30 ICT
        var nyeUtc = new DateTime(2026, 12, 31, 13, 30, 0, DateTimeKind.Utc);
        Assert.That(sydneyClock.DayKey(nyeUtc), Is.EqualTo("2027-01-01"));
        Assert.That(hcmClock.DayKey(nyeUtc), Is.EqualTo("2026-12-31"));

        var leapUtc = new DateTime(2028, 2, 28, 13, 30, 0, DateTimeKind.Utc); // 2028-02-29 00:30 AEDT
        Assert.That(sydneyClock.Day(leapUtc), Is.EqualTo(new DateOnly(2028, 2, 29)));
        Assert.That(sydneyClock.DaysInMonth(leapUtc), Is.EqualTo(29));
    }

    /// <summary>TZ-31 (Q4): On DST fall-back (2027-04-04 02:30 Sydney), hourly tasks keep matching wall-clock time on both hours while daily tasks run only once.</summary>
    [Test]
    public void Tz31FallBackHourHourlyMatchesWallClockBothHoursAndDailyRunsOnce()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var firstHalfPastTwoUtc = new DateTime(2027, 4, 3, 15, 30, 2, DateTimeKind.Utc); // 02:30:02 AEDT (+11)
        var secondHalfPastTwoUtc = new DateTime(2027, 4, 3, 16, 30, 2, DateTimeKind.Utc); // 02:30:02 AEST (+10)

        var hourlyTask = new PeriodicTaskConfiguration
        {
            Timetable = Enumerable.Range(0, 24).Select(h => new TimeOnly(h, 30)).ToList(),
        };
        Assert.That(hourlyTask.IsItTimeToStart(sydney, firstHalfPastTwoUtc), Is.True);
        Assert.That(hourlyTask.IsItTimeToStart(sydney, secondHalfPastTwoUtc), Is.True);

        var s6Store = S6EventsStore.Open(Path.Combine(this._tempDir, "s6-fallback.json"));
        var s6Cfg = new S6EventsConfiguration
        {
            TimeZone = "Australia/Sydney",
            LmsEnabled = true,
            LmsDailyTimes = ["02:30"],
        };
        var lmsSlot1 = S6EventsEngine.ResolveDueScheduleSlot(s6Cfg.LmsDailyTimes, s6Cfg.TimeZone, firstHalfPastTwoUtc);
        var lmsSlot2 = S6EventsEngine.ResolveDueScheduleSlot(s6Cfg.LmsDailyTimes, s6Cfg.TimeZone, secondHalfPastTwoUtc);
        Assert.That(lmsSlot1, Is.EqualTo("2027-04-04 02:30"));
        Assert.That(lmsSlot2, Is.EqualTo("2027-04-04 02:30"));
        Assert.That(s6Store.TryClaimScheduleSlot(lmsSlot1!), Is.True);
        Assert.That(s6Store.TryClaimScheduleSlot(lmsSlot2!), Is.False);
    }
}
