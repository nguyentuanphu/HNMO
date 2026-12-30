// <copyright file="Batch52EventsTimetableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for <see cref="EventTimetableQuery"/> UTC ordering, active handling, disabled filtering, and Classic 0.97d bounds.</summary>
[TestFixture]
internal sealed class Batch52EventsTimetableTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>Returns upcoming events sorted ascending by NextStartUtc with accurate SecondsUntilStart and 0 when active.</summary>
    [Test]
    public void GetUpcomingEvents_OrdersAscendingAndComputesSecondsAndActiveZero()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var bc = CreateScheduled<BloodCastleStartPlugIn>(new TimeOnly(11, 0));
        var ds = CreateScheduled<DevilSquareStartPlugIn>(new TimeOnly(10, 30));
        var cc = new ActiveMiniGameStub(MiniGameType.ChaosCastle, NowUtc.AddMinutes(90));
        var hh = new HappyHourPlugIn { Configuration = new HappyHourConfiguration { Timetable = [new TimeOnly(12, 0)] } };
        var unscheduled = new UnscheduledPlugIn();

        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(bc);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(ds);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(cc);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(hh);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(unscheduled);

        var events = EventTimetableQuery.GetUpcomingEvents(world, NowUtc, TimeZoneInfo.Utc, CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(events.Select(e => e.Key), Is.EqualTo(new[] { "ChaosCastle", "DevilSquare", "BloodCastle", "HappyHour" }));
            Assert.That(events[0].IsActive, Is.True);
            Assert.That(events[0].NextStartUtc, Is.EqualTo(NowUtc));
            Assert.That(events[0].SecondsUntilStart, Is.Zero);
            Assert.That(events[1].NextStartUtc, Is.EqualTo(NowUtc.AddMinutes(30)));
            Assert.That(events[1].SecondsUntilStart, Is.EqualTo(1800));
            Assert.That(events[2].NextStartUtc, Is.EqualTo(NowUtc.AddHours(1)));
            Assert.That(events[2].SecondsUntilStart, Is.EqualTo(3600));
            Assert.That(events[3].NextStartUtc, Is.EqualTo(NowUtc.AddHours(2)));
            Assert.That(events[3].SecondsUntilStart, Is.EqualTo(7200));
        });
    }

    /// <summary>Disabled plug-ins are excluded from the timetable.</summary>
    [Test]
    public void GetUpcomingEvents_ExcludesDisabledPlugIns()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var bc = CreateScheduled<BloodCastleStartPlugIn>(new TimeOnly(10, 15));
        var ds = CreateScheduled<DevilSquareStartPlugIn>(new TimeOnly(10, 30));

        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(bc);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(ds);
        world.PlugInManager.DeactivatePlugIn(typeof(DevilSquareStartPlugIn));

        var events = EventTimetableQuery.GetUpcomingEvents(world, NowUtc, TimeZoneInfo.Utc);

        Assert.That(events.Select(e => e.Key), Is.EqualTo(new[] { "BloodCastle" }));
    }

    /// <summary>Classic 0.97d includes only Blood Castle, Devil Square, Golden Invasion, and Red Dragon Invasion.</summary>
    [Test]
    public void GetUpcomingEvents_Classic097d_StrictlyFiltersPost097dEvents()
    {
        var world = new PlayerWorld { Realm = RealmKind.Classic };
        RegisterAllSampleEvents(world);

        var events = EventTimetableQuery.GetUpcomingEvents(world, NowUtc, TimeZoneInfo.Utc);

        Assert.That(
            events.Select(e => e.Key),
            Is.EquivalentTo(new[] { "BloodCastle", "DevilSquare", nameof(GoldenInvasionPlugIn), nameof(RedDragonInvasionPlugIn) }));
    }

    /// <summary>Non-Classic realms (Season 6.3 and Season 9) include all enabled scheduled events.</summary>
    /// <param name="realm">The realm kind to verify.</param>
    [TestCase(RealmKind.SeasonSix)]
    [TestCase(RealmKind.SeasonNine)]
    public void GetUpcomingEvents_NonClassicRealms_IncludeAllEnabledEvents(RealmKind realm)
    {
        var world = new PlayerWorld { Realm = realm };
        RegisterAllSampleEvents(world);

        var events = EventTimetableQuery.GetUpcomingEvents(world, NowUtc, TimeZoneInfo.Utc);

        Assert.That(
            events.Select(e => e.Key),
            Is.EquivalentTo(new[]
            {
                "BloodCastle",
                "DevilSquare",
                "ChaosCastle",
                "IllusionTemple",
                nameof(GoldenInvasionPlugIn),
                nameof(RedDragonInvasionPlugIn),
                nameof(WhiteWizardInvasionPlugIn),
                "HappyHour",
                "Crywolf",
            }));
    }

    /// <summary>TimetableEngine.CollectFromContext excludes post-0.97d mini-games, invasions, bonus, and Arena entries on Classic 0.97d.</summary>
    [Test]
    public void TimetableEngine_Classic097d_ExcludesPost097dCollectedEntries()
    {
        var world = new PlayerWorld { Realm = RealmKind.Classic };
        world.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.BloodCastle, GameLevel = 1, Name = "BC1", IsActive = true, GameDuration = TimeSpan.FromMinutes(15) });
        world.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.ChaosCastle, GameLevel = 1, Name = "CC1", IsActive = true, GameDuration = TimeSpan.FromMinutes(10) });
        world.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.DevilSquare, GameLevel = 1, Name = "DS1", IsActive = false, GameDuration = TimeSpan.FromMinutes(20) });

        var collected = TimetableEngine.CollectFromContext(world, new TimetableConfiguration());
        Assert.That(collected.Select(e => e.Id), Is.EqualTo(new[] { "minigame:BloodCastle:1" }));
    }

    private static T CreateScheduled<T>(TimeOnly time)
        where T : class, IPeriodicTaskPlugIn, IScheduledPlugIn, new()
    {
        var plugIn = new T();
        if (plugIn is BloodCastleStartPlugIn bc)
        {
            bc.Configuration = new BloodCastleStartConfiguration { Timetable = [time] };
        }
        else if (plugIn is DevilSquareStartPlugIn ds)
        {
            ds.Configuration = new DevilSquareStartConfiguration { Timetable = [time] };
        }
        else if (plugIn is ChaosCastleStartPlugIn cc)
        {
            cc.Configuration = new ChaosCastleStartConfiguration { Timetable = [time] };
        }
        else if (plugIn is IllusionTempleStartPlugIn it)
        {
            it.Configuration = new IllusionTempleStartConfiguration { Timetable = [time] };
        }

        return plugIn;
    }

    private static void RegisterAllSampleEvents(PlayerWorld world)
    {
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(CreateScheduled<BloodCastleStartPlugIn>(new TimeOnly(10, 10)));
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(CreateScheduled<DevilSquareStartPlugIn>(new TimeOnly(10, 20)));
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(CreateScheduled<ChaosCastleStartPlugIn>(new TimeOnly(10, 30)));
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(CreateScheduled<IllusionTempleStartPlugIn>(new TimeOnly(10, 40)));
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new GoldenInvasionPlugIn { Configuration = new PeriodicInvasionConfiguration { Timetable = [new TimeOnly(10, 50)] } });
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new RedDragonInvasionPlugIn { Configuration = new PeriodicInvasionConfiguration { Timetable = [new TimeOnly(11, 0)] } });
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new WhiteWizardInvasionPlugIn { Configuration = new PeriodicInvasionConfiguration { Timetable = [new TimeOnly(11, 10)] } });
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new HappyHourPlugIn { Configuration = new HappyHourConfiguration { Timetable = [new TimeOnly(11, 20)] } });
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new CrywolfPlugIn
        {
            Configuration = new HNMO.GameLogic.Crywolf.CrywolfEventDefinition
            {
                StartDays = [NowUtc.DayOfWeek],
                StartTimes = [new TimeOnly(11, 30)],
            },
        });
    }

    [Guid("D7D2B1F6-2C84-4E53-9F7A-6C4E8A12B901")]
    private sealed class ActiveMiniGameStub(MiniGameType key, DateTime nextStartUtc) : IPeriodicMiniGameStartPlugIn
    {
        public MiniGameType Key => key;

        public void ForceStart()
        {
        }

        public ValueTask ExecuteTaskAsync(GameContext gameContext) => default;

        public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => nextStartUtc;

        public ValueTask<TimeSpan?> GetDurationUntilNextStartAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition) => new(TimeSpan.Zero);

        public ValueTask<MiniGameContext?> GetMiniGameContextAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition) => new((MiniGameContext?)null);

        public bool IsEnabledOn(IGameContext gameContext) => true;

        public bool IsEventActive(IGameContext gameContext) => true;

        public ValueTask DisposeRunningGamesAsync(IGameContext gameContext) => default;
    }

    [Guid("A1E3C5D7-8F24-4B96-8C01-7D5E2F90A402")]
    private sealed class UnscheduledPlugIn : IPeriodicTaskPlugIn, IScheduledPlugIn
    {
        public void ForceStart()
        {
        }

        public ValueTask ExecuteTaskAsync(GameContext gameContext) => default;

        public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => null;
    }
}
