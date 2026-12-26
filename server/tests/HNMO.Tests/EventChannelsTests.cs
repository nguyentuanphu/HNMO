// <copyright file="EventChannelsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CatchupCap;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests that scheduled events take place on one channel, which the host chooses, and that the players of all channels
/// get the messages.
/// </summary>
[TestFixture]
public class EventChannelsTests
{
    private string _statePath = string.Empty;
    private List<GameServerContext> _channels = [];
    private InMemoryPersistenceContextProvider _world = new();

    /// <summary>Prepares a state file and a new world.</summary>
    [SetUp]
    public void SetUp()
    {
        this._channels = [];
        this._world = new InMemoryPersistenceContextProvider();
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-channels-{Guid.NewGuid():N}.json");
    }

    /// <summary>Stops the channels and deletes the state file.</summary>
    [TearDown]
    public void TearDown()
    {
        this._channels.ForEach(channel => channel.StopPeriodicTasks());
        File.Delete(this._statePath);
    }

    /// <summary>Without a choice, the first channel which is on holds the events.</summary>
    [Test]
    public void TheFirstRunningChannelIsTheDefault()
    {
        var (first, second) = (this.AddChannel(0, "Lorencia"), this.AddChannel(1, "Noria"));
        Assert.That(EventChannels.RoleOf(first, EventChannels.First), Is.EqualTo(EventChannels.Role.Host));
        Assert.That(EventChannels.RoleOf(second, EventChannels.First), Is.EqualTo(EventChannels.Role.None));
        Assert.That(EventChannels.PickHost([second, first], EventChannels.First), Is.SameAs(first));

        first.StopPeriodicTasks();
        Assert.That(EventChannels.RoleOf(second, EventChannels.First), Is.EqualTo(EventChannels.Role.Host));
        Assert.That(EventChannels.PickHost([first, second], EventChannels.First), Is.SameAs(second));
    }

    /// <summary>A chosen channel holds the events alone; while it's off, exactly one of the others reports it.</summary>
    [Test]
    public void AChosenChannelHoldsTheEventsOrIsReported()
    {
        var (first, second, third) = (this.AddChannel(0, "Lorencia"), this.AddChannel(1, "Noria"), this.AddChannel(2, "Devias"));
        Assert.That(new[] { first, second, third }.Select(c => EventChannels.RoleOf(c, 1)), Is.EqualTo(new[] { EventChannels.Role.None, EventChannels.Role.Host, EventChannels.Role.None }));

        second.StopPeriodicTasks();
        Assert.That(EventChannels.RoleOf(first, 1), Is.EqualTo(EventChannels.Role.ReportChannelOff));
        Assert.That(EventChannels.RoleOf(third, 1), Is.EqualTo(EventChannels.Role.None));
        Assert.That(EventChannels.PickHost([first, second, third], 1), Is.Null);
    }

    /// <summary>Last Man Standing and Loren Deep open on the chosen channel only, whichever channel looks at the clock first.</summary>
    [Test]
    public async Task SeasonSixEventsOpenOnTheChosenChannelAsync()
    {
        var (first, second) = (this.AddChannel(0, "Lorencia"), this.AddChannel(1, "Noria"));
        var plugIns = new[] { first, second }.Select(c => this.ActivateSeasonSix(c, 1)).ToList();
        var player = await CreatePlayerAsync(first, "en").ConfigureAwait(false);
        var vietnamese = await CreatePlayerAsync(second, "vi").ConfigureAwait(false);

        await plugIns[0].ExecuteTaskAsync(first).ConfigureAwait(false);
        await plugIns[1].ExecuteTaskAsync(second).ConfigureAwait(false);

        Assert.That(plugIns.Select(p => p.IsLmsActive), Is.EqualTo(new[] { false, true }));
        Assert.That(plugIns.Select(p => p.IsLorenDeepActive), Is.EqualTo(new[] { false, true }));
        VerifyMessage(player, text => text.Contains("Last Man Standing registration is OPEN") && text.EndsWith("(Channel: Noria)"));
        VerifyMessage(vietnamese, text => text.Contains("ĐÃ MỞ đăng ký") && text.EndsWith("(Kênh: Noria)"));

        // Who asks on another channel is told where it is, and doesn't pay or join there.
        await plugIns[0].HandleLmsCommandAsync(player).ConfigureAwait(false);
        Assert.That(plugIns.Sum(p => p.CurrentContestantCount), Is.Zero);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(v => v.ShowMessageAsync(It.Is<string>(text => text.Contains("runs on the channel Noria")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>When the chosen channel is off, the event isn't lost without a word, and no other channel holds it.</summary>
    [Test]
    public async Task AnEventOfAChannelWhichIsOffIsWrittenDownAsync()
    {
        var (first, second) = (this.AddChannel(0, "Lorencia"), this.AddChannel(1, "Noria"));
        var plugIn = this.ActivateSeasonSix(first, 1);
        second.StopPeriodicTasks();

        await plugIn.ExecuteTaskAsync(first).ConfigureAwait(false);

        Assert.That(plugIn.IsLmsActive || plugIn.IsLorenDeepActive, Is.False);
        Assert.That(S6EventsStore.Open(this._statePath).Snapshot().MissedSlots.Keys, Is.EquivalentTo(new[] { "lms", "loren" }));
        Assert.That(await S6EventsPlugIn.TriggerLmsNowAsync([first, second]).ConfigureAwait(false), Is.EqualTo("ChannelOff"));

        // Held again: the note goes away.
        plugIn.Configuration!.GameServerId = 0;
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
        Assert.That(plugIn.IsLmsActive && plugIn.IsLorenDeepActive, Is.True);
        Assert.That(S6EventsStore.Open(this._statePath).Snapshot().MissedSlots, Is.Empty);
    }

    /// <summary>The Season 9 events follow the same rule, also when the host starts one by hand.</summary>
    [Test]
    public async Task SeasonNineEventsOpenOnTheChosenChannelAsync()
    {
        var (first, second) = (this.AddChannel(0, "Lorencia"), this.AddChannel(1, "Noria"));
        var plugIns = new[] { first, second }.Select(c => this.ActivateSeasonNine(c, 1)).ToList();
        var player = await CreatePlayerAsync(first, "en").ConfigureAwait(false);

        await plugIns[0].ExecuteTaskAsync(first).ConfigureAwait(false);
        await plugIns[1].ExecuteTaskAsync(second).ConfigureAwait(false);
        foreach (var key in new[] { "acheron", "arca", "ccs", "tsquare", "invasion:test" })
        {
            Assert.That(plugIns.Select(p => p.IsEventLive(key)), Is.EqualTo(new[] { false, true }), key);
        }

        VerifyMessage(player, text => text.Contains("[Arca Battle]") && text.EndsWith("(Channel: Noria)"));
        VerifyMessage(player, text => text.StartsWith("[Invasion]") && text.EndsWith("(Channel: Noria)"));
        Assert.That(await SeasonNineEventsPlugIn.TriggerEventNowAsync([first, second], "arca").ConfigureAwait(false), Is.EqualTo("AlreadyRunning"));
    }

    /// <summary>The channels of another world don't count.</summary>
    [Test]
    public void AnotherWorldHasItsOwnChannels()
    {
        this.AddChannel(0, "Lorencia");
        this._world = new InMemoryPersistenceContextProvider();
        var other = this.AddChannel(1, "Noria");
        Assert.That(EventChannels.RoleOf(other, EventChannels.First), Is.EqualTo(EventChannels.Role.Host));
        Assert.That(EventChannels.Running(other), Is.EqualTo(new[] { other }));
    }

    /// <summary>A server with one channel doesn't name it.</summary>
    [Test]
    public async Task ASingleChannelIsNotNamedAsync()
    {
        var only = this.AddChannel(0, "Lorencia");
        var player = await CreatePlayerAsync(only, "en").ConfigureAwait(false);
        await EventChannels.AnnounceAsync(only, "Begins!", "Bắt đầu!").ConfigureAwait(false);
        VerifyMessage(player, text => text == "Begins!");
    }

    /// <summary>A new stage of the season plan and the first player at the level cap are told on all channels, once.</summary>
    [Test]
    public async Task StageAndLevelCapAreToldOnAllChannelsAsync()
    {
        var (first, second) = (this.AddChannel(0, "Lorencia"), this.AddChannel(1, "Noria"));
        var player = await CreatePlayerAsync(first, "en").ConfigureAwait(false);
        var other = await CreatePlayerAsync(second, "en").ConfigureAwait(false);

        var plan = new SeasonPlanConfiguration { FileName = this._statePath, AnnounceInGame = true };
        plan.Stages.Clear();
        plan.Stages.Add(new SeasonStageDefinition { Id = "wings", NameEn = "Wings", NameVi = "Cánh", UnlockAtUtc = DateTime.UtcNow.AddMinutes(-1) });
        var planPlugIns = new[] { first, second }.Select(c => Activate<SeasonPlanPlugIn>(c)).ToList();
        planPlugIns.ForEach(p => p.Configuration = plan);
        await planPlugIns[0].ExecuteTaskAsync(first).ConfigureAwait(false);
        await planPlugIns[1].ExecuteTaskAsync(second).ConfigureAwait(false);
        VerifyMessage(player, text => text == "Season Plan unlocked: Wings!");
        VerifyMessage(other, text => text == "Season Plan unlocked: Wings!");

        var cap = Activate<CatchupCapPlugIn>(first);
        cap.Configuration = new CatchupCapConfiguration { FileName = this._statePath, LevelCapEnabled = true, AnnounceInGame = true, InitialLevelCap = 50 };
        player.Attributes![Stats.Level] = 50;
        cap.CharacterLeveledUp(player);
        VerifyMessage(player, text => text.StartsWith("Catch-up cap unlocked"));
        VerifyMessage(other, text => text.StartsWith("Catch-up cap unlocked"));
    }

    private static void VerifyMessage(Player player, Func<string, bool> isExpected)
        => Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(v => v.ShowMessageAsync(It.Is<string>(text => isExpected(text)), MessageType.GoldenCenter), Times.Once);

    private static async Task<Player> CreatePlayerAsync(GameServerContext channel, string language)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(channel).ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo(language);
        await channel.AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private static List<string> TimesAroundNow() => [.. new[] { 0, 1 }.Select(minutes => DateTime.UtcNow.AddMinutes(minutes).ToString("HH:mm", CultureInfo.InvariantCulture))];

    private static TPlugIn Activate<TPlugIn>(GameServerContext channel)
        where TPlugIn : class, IPeriodicTaskPlugIn
    {
        channel.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, TPlugIn>();
        channel.PlugInManager.ActivatePlugIn<TPlugIn>();
        return channel.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<TPlugIn>().Single();
    }

    private S6EventsPlugIn ActivateSeasonSix(GameServerContext channel, int chosenChannel)
    {
        var plugIn = Activate<S6EventsPlugIn>(channel);
        plugIn.Configuration = new S6EventsConfiguration
        {
            Enabled = true,
            FileName = this._statePath,
            TimeZone = "UTC",
            GameServerId = chosenChannel,
            LmsEnabled = true,
            LmsDailyTimes = TimesAroundNow(),
            LorenDeepEnabled = true,
            LorenDeepDailyTimes = TimesAroundNow(),
        };
        return plugIn;
    }

    private SeasonNineEventsPlugIn ActivateSeasonNine(GameServerContext channel, int chosenChannel)
    {
        channel.Configuration.Monsters.Add(new MonsterDefinition { Number = 44 });
        var plugIn = Activate<SeasonNineEventsPlugIn>(channel);
        var allDays = string.Join(",", Enum.GetNames<DayOfWeek>());
        plugIn.Configuration = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            SeasonNineOnly = false,
            FileName = this._statePath,
            TimeZone = "UTC",
            GameServerId = chosenChannel,
            AcheronGuardianDailyTimes = TimesAroundNow(),
            AcheronGuardianActiveDays = allDays,
            ArcaBattleDailyTimes = TimesAroundNow(),
            ArcaBattleActiveDays = allDays,
            ChaosCastleSurvivalDailyTimes = TimesAroundNow(),
            TormentedSquareDailyTimes = TimesAroundNow(),
            InvasionManagerEnabled = true,
            Invasions = [new S9InvasionScheduleEntry { Id = "test", MonsterNumber = 44, NameEn = "Test", NameVi = "Thử", Enabled = true, DailyTimes = TimesAroundNow(), DayOfWeek = -1, MapNumbers = [] }],
        };
        return plugIn;
    }

    private GameServerContext AddChannel(byte id, string name)
    {
        var configuration = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var channel = new GameServerContext(
            new GameServerDefinition { ServerID = id, Description = name, GameConfiguration = configuration, ServerConfiguration = new GameServerConfiguration() },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            this._world,
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(null, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = channel.PlugInManager;
        mapInitializer.PathFinderPool = channel.PathFinderPool;
        EventChannels.Register(channel);
        this._channels.Add(channel);
        return channel;
    }
}
