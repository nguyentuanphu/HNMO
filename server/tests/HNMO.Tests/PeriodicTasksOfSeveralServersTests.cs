// <copyright file="PeriodicTasksOfSeveralServersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// All game servers of a program share the instances of the plug-ins, and each calls the periodic tasks with its own timer.
/// A task for the players or maps of the calling server has to run on every one of them.
/// </summary>
[TestFixture]
public class PeriodicTasksOfSeveralServersTests
{
    /// <summary>
    /// The plug-ins which may keep one time for the whole program, with the reason.
    /// </summary>
    private static readonly Dictionary<string, string> OncePerProgram = new(StringComparer.Ordinal)
    {
        ["GensRankingPlugIn"] = "one ranking in the database",
        ["MarketPlugIn"] = "one market per season",
        ["SeasonPlanPlugIn"] = "one plan per season",
        ["DuplicateItemsPlugIn"] = "one scan of the database",
        ["ArenaPlugIn"] = "one queue; the battles bring their own server",
        ["S6EventsPlugIn"] = "the events take place on the first server",
        ["SeasonNineEventsPlugIn"] = "the events take place on the first server",
        ["ActivityLogPlugIn"] = "one log",
        ["LuckyNumberPlugIn"] = "one draw",
        ["CrossSeasonFriendsPlugIn"] = "goes through all known servers",
        ["HnmoStateRetentionPlugIn"] = "one state store",
        ["PartyOptionsPlugIn"] = "one list of advertisements",
        ["EventAlertsPlugIn"] = "one schedule of alerts",
        ["EscrowContractsPlugIn"] = "one list of contracts",
        ["UnpaidCoinGrantsPlugIn"] = "one shared unpaid coin grant queue",
        ["ItemAuctionPlugIn"] = "one auction house per season",
    };

    /// <summary>
    /// A new periodic task with one time for the whole program needs a reason: usually it needs a <c>PerServerSchedule</c>.
    /// </summary>
    [Test]
    public void OneTimeForAllServersNeedsAReason()
    {
        var timeField = new Regex("^_(next|last)[A-Za-z]*$");
        var offenders = typeof(IPeriodicTaskPlugIn).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IPeriodicTaskPlugIn)))
            .Where(t => t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(f => (f.FieldType == typeof(DateTime) || f.FieldType == typeof(DateTimeOffset) || f.FieldType == typeof(long)) && timeField.IsMatch(f.Name)))
            .Select(t => t.Name)
            .Where(name => !OncePerProgram.ContainsKey(name))
            .ToList();

        Assert.That(offenders, Is.Empty);
    }

    /// <summary>
    /// The progress of the players is saved on every server, not only on the one whose timer comes first.
    /// </summary>
    [Test]
    public async Task ProgressIsSavedOnEveryServerAsync()
    {
        var plugIn = new PeriodicSaveProgressPlugIn();
        var servers = Enumerable.Range(0, 3).Select(id =>
        {
            // The own timer of the server saves too, after a second: on a slow machine, that was counted as well.
            var created = CreateServer((byte)id);
            created.Server.StopPeriodicTasks();
            return created;
        }).ToList();

        for (var second = 0; second < 2; second++)
        {
            foreach (var (server, _) in servers)
            {
                await plugIn.ExecuteTaskAsync(server).ConfigureAwait(false);
            }
        }

        Assert.That(servers.Select(s => s.Log.Count(line => line.StartsWith("Starting periodical save", StringComparison.Ordinal))), Is.All.EqualTo(1));
    }

    /// <summary>
    /// A lost connection is found on every server.
    /// </summary>
    [Test]
    public async Task LostConnectionIsFoundOnEveryServerAsync()
    {
        var plugIn = new LostConnectionDetectionPlugIn { Configuration = new LostConnectionDetectionConfiguration { Timeout = TimeSpan.FromMilliseconds(50) } };
        var players = new List<Player>();
        for (var i = 0; i < 2; i++)
        {
            var player = await CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
            player.ReportAlive();
            players.Add(player);
        }

        await Task.Delay(200).ConfigureAwait(false);
        foreach (var player in players)
        {
            await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
            Assert.That(await player.GameContext.GetPlayersAsync().ConfigureAwait(false), Does.Not.Contain(player));
        }
    }

    /// <summary>
    /// The points for the time in the game are paid on every server.
    /// </summary>
    [Test]
    public async Task PlayTimeIsPaidOnEveryServerAsync()
    {
        var plugIn = new GoblinPointsForPlayTimePlugIn { Configuration = new GoblinPointsForPlayTimeConfiguration { Interval = TimeSpan.Zero, Points = 5 } };
        for (var i = 0; i < 2; i++)
        {
            var player = await CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
            player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
            await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
            Assert.That(player.Account!.GoblinPoints, Is.EqualTo(5), $"server {i}");
        }
    }

    /// <summary>
    /// The check of one server doesn't forget since when the players of the other servers play.
    /// </summary>
    [Test]
    public async Task MissionPlayTimeOfOtherServersIsKeptAsync()
    {
        var elsewhere = await CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
        var gone = await CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
        var here = (GameContext)gone.GameContext;
        await here.RemovePlayerAsync(gone).ConfigureAwait(false);
        var plugIn = new MissionsPlugIn { Configuration = new MissionsConfiguration() };
        var lastTick = (ConcurrentDictionary<Player, DateTime>)Field<MissionsPlugIn>("_lastTick").GetValue(plugIn)!;
        lastTick[elsewhere] = DateTime.UtcNow;
        lastTick[gone] = DateTime.UtcNow;

        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(here).ConfigureAwait(false);

        Assert.That(lastTick.Keys, Is.EqualTo(new[] { elsewhere }));
    }

    /// <summary>
    /// The later waves of an event come on the server where it started, not on the one whose timer comes first.
    /// </summary>
    [Test]
    public async Task WavesOfAnEventStayOnItsServerAsync()
    {
        var sharedWorld = new InMemoryPersistenceContextProvider();
        var (first, _) = CreateServer(0, sharedWorld);
        var (second, _) = CreateServer(1, sharedWorld);
        var configuration = new S6EventsConfiguration { Enabled = true, LorenDeepEnabled = true, LmsEnabled = false, LorenDeepDailyTimes = [] };
        var plugIn = new S6EventsPlugIn { Configuration = configuration };
        var wave = Field<S6EventsPlugIn>("_lorenWave");
        await plugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
        await plugIn.StartLorenDeepAsync(first, configuration, DateTime.UtcNow).ConfigureAwait(false);
        Field<S6EventsPlugIn>("_lorenStartedUtc").SetValue(plugIn, DateTime.UtcNow.AddMinutes(-11));

        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(second).ConfigureAwait(false);
        Assert.That(wave.GetValue(plugIn), Is.EqualTo(1));

        await plugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
        Assert.That(wave.GetValue(plugIn), Is.EqualTo(2));
    }

    /// <summary>
    /// The same for the events of Season 9; the second server takes over when the first one is stopped.
    /// </summary>
    [Test]
    public async Task SeasonNineEventsTickOnTheFirstRunningServerAsync()
    {
        var sharedWorld = new InMemoryPersistenceContextProvider();
        var (first, _) = CreateServer(0, sharedWorld);
        var (second, _) = CreateServer(1, sharedWorld);
        var now = new DateTime(2026, 12, 23, 3, 33, 0, DateTimeKind.Utc);
        var plugIn = new SeasonNineEventsPlugIn
        {
            IsSeasonNineRealm = () => true,
            UtcNow = () => now,
            Configuration = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                AcheronGuardianEnabled = false,
                ArcaBattleEnabled = false,
                ChaosCastleSurvivalEnabled = false,
                TormentedSquareEnabled = false,
                InvasionManagerEnabled = false,
            },
        };
        var lastTick = (ConcurrentDictionary<byte, DateTime>)Field<SeasonNineEventsPlugIn>("_lastTickByServer").GetValue(plugIn)!;
        await plugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
        Assert.That(lastTick[0], Is.EqualTo(now));

        var before = now;
        now = now.AddMinutes(1);
        await plugIn.ExecuteTaskAsync(second).ConfigureAwait(false);
        Assert.That(lastTick[0], Is.EqualTo(before));
        Assert.That(lastTick.ContainsKey(1), Is.False);

        await first.DisposeAsync().ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(second).ConfigureAwait(false);
        Assert.That(lastTick[1], Is.EqualTo(now));
    }

    /// <summary>
    /// For S6 events: channel 2 of 3 starts the event there and only there; a missing channel logs once with no event;
    /// changing the channel mid-event keeps the running event on its original server.
    /// </summary>
    [Test]
    public async Task S6EventsChannelSelectionAndMidEventChangeAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"s6-channels-{Guid.NewGuid():N}.json");
        try
        {
            var sharedWorld = new InMemoryPersistenceContextProvider();
            var (ch1, log1) = CreateServer(0, sharedWorld);
            var (ch2, _) = CreateServer(1, sharedWorld);
            var (ch3, _) = CreateServer(2, sharedWorld);
            var sydneyNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney"));
            var due = sydneyNow.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

            // 1. Chosen channel is off: lowest channel logs once, no event starts.
            var cfg = new S6EventsConfiguration
            {
                Enabled = true,
                FileName = tempFile,
                GameServerId = 5,
                LmsEnabled = false,
                LorenDeepEnabled = true,
                LorenDeepDailyTimes = [due],
            };
            var plugIn = new S6EventsPlugIn { Configuration = cfg };
            foreach (var server in new[] { ch1, ch2, ch3 })
            {
                await plugIn.ExecuteTaskAsync(server).ConfigureAwait(false);
            }

            Assert.That((bool)Field<S6EventsPlugIn>("_lorenActive").GetValue(plugIn)!, Is.False);
            Assert.That(log1.Count(l => l.Contains("because its channel", StringComparison.Ordinal)), Is.EqualTo(1));

            // 2. Channel 2 of 3 chosen: event starts on ch2 and only on ch2.
            cfg.GameServerId = 1;
            plugIn.ForceStart();
            await plugIn.ExecuteTaskAsync(ch1).ConfigureAwait(false);
            await plugIn.ExecuteTaskAsync(ch3).ConfigureAwait(false);
            Assert.That((bool)Field<S6EventsPlugIn>("_lorenActive").GetValue(plugIn)!, Is.False);

            await plugIn.ExecuteTaskAsync(ch2).ConfigureAwait(false);
            Assert.That((bool)Field<S6EventsPlugIn>("_lorenActive").GetValue(plugIn)!, Is.True);
            Assert.That(Field<S6EventsPlugIn>("_lorenHostContext").GetValue(plugIn), Is.SameAs(ch2));

            // 3. Setting changed mid-event: running event stays on ch2 (wave 2 runs on ch2, not ch1).
            cfg.GameServerId = 0;
            Field<S6EventsPlugIn>("_lorenStartedUtc").SetValue(plugIn, DateTime.UtcNow.AddMinutes(-11));
            plugIn.ForceStart();
            await plugIn.ExecuteTaskAsync(ch1).ConfigureAwait(false);
            Assert.That(Field<S6EventsPlugIn>("_lorenWave").GetValue(plugIn), Is.EqualTo(1));

            await plugIn.ExecuteTaskAsync(ch2).ConfigureAwait(false);
            Assert.That(Field<S6EventsPlugIn>("_lorenWave").GetValue(plugIn), Is.EqualTo(2));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// For Season 9 events: channel 2 of 3 starts the event there and only there; a missing channel logs once with no event;
    /// changing the channel mid-event keeps the running event on its original server.
    /// </summary>
    [Test]
    public async Task SeasonNineEventsChannelSelectionAndMidEventChangeAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"s9-channels-{Guid.NewGuid():N}.json");
        try
        {
            var sharedWorld = new InMemoryPersistenceContextProvider();
            var (ch1, log1) = CreateServer(0, sharedWorld);
            var (ch2, _) = CreateServer(1, sharedWorld);
            var (ch3, _) = CreateServer(2, sharedWorld);
            var now = new DateTime(2026, 12, 23, 3, 33, 0, DateTimeKind.Utc);
            var sydneyNow = TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney"));
            var due = sydneyNow.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

            // 1. Chosen channel is off: lowest channel logs once, no event starts.
            var cfg = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                FileName = tempFile,
                GameServerId = 5,
                AcheronGuardianEnabled = false,
                ArcaBattleEnabled = false,
                ChaosCastleSurvivalEnabled = true,
                ChaosCastleSurvivalDailyTimes = [due],
                TormentedSquareEnabled = false,
                InvasionManagerEnabled = false,
            };
            var plugIn = new SeasonNineEventsPlugIn
            {
                IsSeasonNineRealm = () => true,
                UtcNow = () => now,
                Configuration = cfg,
            };
            foreach (var server in new[] { ch1, ch2, ch3 })
            {
                await plugIn.ExecuteTaskAsync(server).ConfigureAwait(false);
            }

            var active = (ConcurrentDictionary<string, DateTime>)Field<SeasonNineEventsPlugIn>("_activeDeadlinesUtc").GetValue(plugIn)!;
            Assert.That(active.ContainsKey("ccs"), Is.False);
            Assert.That(log1.Count(l => l.Contains("because its channel", StringComparison.Ordinal)), Is.EqualTo(1));

            // 2. Channel 2 of 3 chosen: event starts on ch2 and only on ch2.
            cfg.GameServerId = 1;
            plugIn.ForceStart();
            await plugIn.ExecuteTaskAsync(ch1).ConfigureAwait(false);
            await plugIn.ExecuteTaskAsync(ch3).ConfigureAwait(false);
            Assert.That(active.ContainsKey("ccs"), Is.False);

            await plugIn.ExecuteTaskAsync(ch2).ConfigureAwait(false);
            Assert.That(active.ContainsKey("ccs"), Is.True);
            Assert.That(Field<SeasonNineEventsPlugIn>("_activeHostContext").GetValue(plugIn), Is.SameAs(ch2));

            // 3. Setting changed mid-event: running event stays hosted on ch2, not stolen by ch1.
            cfg.GameServerId = 0;
            now = now.AddMinutes(1);
            await plugIn.ExecuteTaskAsync(ch1).ConfigureAwait(false);
            Assert.That(Field<SeasonNineEventsPlugIn>("_activeHostContext").GetValue(plugIn), Is.SameAs(ch2));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// Announcements check their schedule on every server, so a run on the first server doesn't skip the second.
    /// </summary>
    [Test]
    public async Task AnnouncementsAreScheduledPerServerAsync()
    {
        var (first, _) = CreateServer(0);
        var (second, _) = CreateServer(1);
        var plugIn = new ArenaScheduleNoticesPlugIn();
        var schedule = (PerServerSchedule)Field<ArenaScheduleNoticesPlugIn>("_schedule").GetValue(plugIn)!;

        Assert.That(schedule.IsDue(first), Is.True);
        Assert.That(schedule.IsDue(second), Is.True);

        await plugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
        Assert.That(schedule.IsDue(first), Is.False);
        Assert.That(schedule.IsDue(second), Is.True);

        await plugIn.ExecuteTaskAsync(second).ConfigureAwait(false);
        Assert.That(schedule.IsDue(second), Is.False);
    }

    /// <summary>
    /// Moving a player from one game server to another between two runs of <see cref="TopRacesPlugIn"/> or
    /// <see cref="MarriagePlugIn"/> doesn't pay a prize twice.
    /// </summary>
    [Test]
    public async Task TopRacesAndMarriageAcrossServerMoveDoNotPayTwiceAsync()
    {
        var (first, log) = CreateServer(0);
        var (second, _) = CreateServer(1);
        first.Configuration.MaximumInventoryMoney = 1_000_000;
        second.Configuration.MaximumInventoryMoney = 1_000_000;
        var player = await PlayerTestHelper.CreatePlayerAsync(first).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await first.AddPlayerAsync(player).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.SelectedCharacter!.Name = "RaceTester";
        player.Account = new BasicModel.Account { LoginName = "race-tester" };
        var startMoney = player.Money;

        var topRaces = new TopRacesPlugIn { Configuration = new TopRacesConfiguration { FileName = string.Empty } };
        var engine = topRaces.GetEngine();
        engine.AddOwed(player.SelectedCharacter.Id.ToString(), new TopRaceOwedReward
        {
            Reference = "race-1:1:goods",
            RaceId = "race-1",
            TitleEn = "Level Race",
            TitleVi = "Đua cấp",
            PeriodKey = "2026-12-27",
            Rank = 1,
            Reward = new MissionReward { Zen = 500 },
        });

        topRaces.ForceStart();
        await topRaces.ExecuteTaskAsync(first).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(startMoney + 500));

        await first.RemovePlayerAsync(player).ConfigureAwait(false);
        await second.AddPlayerAsync(player).ConfigureAwait(false);
        await topRaces.ExecuteTaskAsync(second).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(startMoney + 500));

        var marriage = new MarriagePlugIn { Configuration = new MarriageConfiguration { FileName = string.Empty } };
        var marriageSchedule = (PerServerSchedule)Field<MarriagePlugIn>("_schedule").GetValue(marriage)!;
        await marriage.ExecuteTaskAsync(first).ConfigureAwait(false);
        await marriage.ExecuteTaskAsync(second).ConfigureAwait(false);
        Assert.That(marriageSchedule.IsDue(first), Is.False);
        Assert.That(marriageSchedule.IsDue(second), Is.False);
        Assert.That(player.Money, Is.EqualTo(startMoney + 500));
    }

    private static FieldInfo Field<T>(string name) => typeof(T).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static async ValueTask<Player> CreatePlayerAsync(IGameContext gameContext)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 10;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private static (GameServerContext Server, ConcurrentQueue<string> Log) CreateServer(byte id, InMemoryPersistenceContextProvider? world = null)
    {
        var log = new ConcurrentQueue<string>();
        var gameConfiguration = new BasicModel.GameConfiguration();
        gameConfiguration.Maps.Add(new BasicModel.GameMapDefinition());
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var server = new GameServerContext(
            new BasicModel.GameServerDefinition { ServerID = id, GameConfiguration = gameConfiguration, ServerConfiguration = new BasicModel.GameServerConfiguration() },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            world ?? new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new ListLoggerFactory(log),
            new PlugInManager(new List<PlugInConfiguration>(), new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = server.PlugInManager;
        mapInitializer.PathFinderPool = server.PathFinderPool;
        EventChannels.Register(server);
        return (server, log);
    }

    private sealed class ListLoggerFactory(ConcurrentQueue<string> lines) : ILoggerFactory, ILogger
    {
        /// <inheritdoc />
        public void AddProvider(ILoggerProvider provider)
        {
        }

        /// <inheritdoc />
        public ILogger CreateLogger(string categoryName) => this;

        /// <inheritdoc />
        public void Dispose()
        {
        }

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => lines.Enqueue(formatter(state, exception));
    }
}
