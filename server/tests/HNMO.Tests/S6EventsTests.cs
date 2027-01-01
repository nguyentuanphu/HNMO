// <copyright file="S6EventsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Unit tests for <see cref="S6EventsEngine"/>, <see cref="S6EventsStore"/>, and <see cref="S6EventsPlugIn"/>.
/// </summary>
[TestFixture]
public class S6EventsTests
{
    private string _statePath = string.Empty;

    /// <summary>Creates a fresh temp state file path per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-s6e-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes temp state file after test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>Verifies tier selection and weighted reward picking rules.</summary>
    [Test]
    public void SelectsAffordableTierAndWeightedReward()
    {
        var tiers = S6EventsConfiguration.CreateDefaultCherryBlossomTiers();

        Assert.That(S6EventsEngine.SelectAffordableTier(tiers, 9)?.RequiredCount, Is.Null);
        Assert.That(S6EventsEngine.SelectAffordableTier(tiers, 55)?.RequiredCount, Is.EqualTo(50));
        Assert.That(S6EventsEngine.SelectAffordableTier(tiers, 55, requestedCount: 10)?.RequiredCount, Is.EqualTo(10));

        var rewards = tiers[0].Rewards;
        Assert.That(S6EventsEngine.PickWeightedReward(rewards, 0.1)?.ItemNumber, Is.EqualTo(85));
        Assert.That(S6EventsEngine.PickWeightedReward(rewards, 0.9)?.ItemNumber, Is.EqualTo(86));
    }

    /// <summary>Verifies schedule slot matching and single-claim deduplication.</summary>
    [Test]
    public void ResolvesScheduleSlotsAndDeduplicatesStoreClaims()
    {
        var tz = TimetableEngine.ResolveTimeZone("Australia/Sydney");
        var localTarget = new DateTime(2026, 11, 18, 20, 30, 0, DateTimeKind.Unspecified);
        var utcTarget = TimeZoneInfo.ConvertTimeToUtc(localTarget, tz);

        var slotKey = S6EventsEngine.ResolveDueScheduleSlot(["20:30"], "Australia/Sydney", utcTarget);
        Assert.That(slotKey, Is.EqualTo("2026-11-18 20:30"));

        var store = S6EventsStore.Open(this._statePath);
        Assert.That(store.TryClaimScheduleSlot(slotKey!), Is.True);
        Assert.That(store.TryClaimScheduleSlot(slotKey!), Is.False);
    }

    /// <summary>Verifies Cherry Blossom &amp; Lucky Coin stacked item consumption and queued reward fallback.</summary>
    [Test]
    public async ValueTask ConsumesStackedBranchesAndDeliversExchangeRewardsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "s6acct" };
        player.SelectedCharacter!.Name = "S6Hero";
        var branchDef = new ItemDefinition { Group = 14, Number = 90, Durability = 255, Width = 1, Height = 2, Name = "Golden Cherry Blossom Branch" };
        var stack1 = player.PersistenceContext.CreateNew<Item>();
        stack1.Definition = branchDef;
        stack1.Durability = 7;
        await player.Inventory!.AddItemAsync(12, stack1).ConfigureAwait(false);

        var stack2 = player.PersistenceContext.CreateNew<Item>();
        stack2.Definition = branchDef;
        stack2.Durability = 6;
        await player.Inventory.AddItemAsync(14, stack2).ConfigureAwait(false);

        Assert.That(S6EventsEngine.CountStackedItems(player.Inventory, 14, 90), Is.EqualTo(13));

        var rewardItems = new[] { 85, 86 }.Select(number => new ItemDefinition { Group = 14, Number = (short)number, Durability = 1, Width = 1, Height = 1, IsActive = false }).ToList();
        rewardItems.ForEach(player.GameContext.Configuration.Items.Add);

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            FileName = this._statePath,
            CherryBlossomEnabled = true,
        };
        player.GameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        player.GameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        var plugin = S6EventsPlugIn.Get(player.GameContext)!;
        plugin.Configuration = cfg;

        // The items of all rewards are switched off: refused before the branches are taken.
        Assert.That(await plugin.HandleExchangeCommandAsync(player, isCherryBlossom: true, requestedCount: 10).ConfigureAwait(false), Is.False);
        Assert.That(S6EventsEngine.CountStackedItems(player.Inventory, 14, 90), Is.EqualTo(13));

        // With one of them, only that one is given.
        rewardItems[1].IsActive = true;
        var exchanged = await plugin.HandleExchangeCommandAsync(player, isCherryBlossom: true, requestedCount: 10).ConfigureAwait(false);
        Assert.That(exchanged, Is.True);
        Assert.That(S6EventsEngine.CountStackedItems(player.Inventory, 14, 90), Is.EqualTo(3));
        Assert.That(player.Money, Is.EqualTo(500_000));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == rewardItems[1]), Is.EqualTo(1));
    }

    /// <summary>An event reward leaves out an item which is switched off; its zen is still given.</summary>
    /// <param name="isSeasonNine">Whether it's a reward of the Season 9 events.</param>
    /// <param name="isActive">Whether the item is switched on.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventRewardLeavesOutInactiveItemAsync([Values] bool isSeasonNine, [Values] bool isActive)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.GameContext.Configuration.Items.Add(new ItemDefinition { Group = 14, Number = 254, Durability = 1, Width = 1, Height = 1, IsActive = isActive });

        var delivered = isSeasonNine
            ? await HNMO.GameLogic.PlugIns.SeasonNineEvents.SeasonNineEventsEngine.TryDeliverGoodsAsync(player, new() { Zen = 100, ItemGroup = 14, ItemNumber = 254, ItemCount = 1 }).ConfigureAwait(false)
            : await S6EventsEngine.TryDeliverGoodsAsync(player, new S6EventsOwedReward { Zen = 100, ItemGroup = 14, ItemNumber = 254, ItemCount = 1 }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.True);
            Assert.That(player.Money, Is.EqualTo(100));
            Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(isActive ? 1 : 0));
        });
    }

    /// <summary>Verifies LMS registration via /lms, elimination tracking, and Timetable integration.</summary>
    [Test]
    public async ValueTask RunsLastManStandingRegistrationEliminationAndTimetableExportAsync()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        var mapInit = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new HNMO.PlugIns.PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var p1 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        p1.Account!.LoginName = "fighter1";
        p1.SelectedCharacter!.Name = "FighterOne";
        p1.Attributes![Stats.Level] = 100;

        var p2 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        p2.Account!.LoginName = "fighter2";
        p2.SelectedCharacter!.Name = "FighterTwo";
        p2.Attributes![Stats.Level] = 100;

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            FileName = this._statePath,
            LmsEnabled = true,
            LmsMinPlayers = 2,
            LmsMinLevel = 50,
            LmsRewardCoins = 0, // skip coin DB call in minimal InMemory test context; Zen delivered immediately/queued
            LmsRewardZen = 2_000_000,
            LmsRewardItemGroup = -1,
        };
        gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        var active = S6EventsPlugIn.Get(gameContext)!;
        active.Configuration = cfg;

        var triggerStatus = await S6EventsPlugIn.TriggerLmsNowAsync([gameContext]).ConfigureAwait(false);
        Assert.That(triggerStatus, Is.EqualTo("Ok"));
        Assert.That(active.CurrentLmsPhase, Is.EqualTo(S6EventsPlugIn.LmsPhase.Registration));

        var ttSources = TimetableSourceCollector.CollectFromContext(gameContext, new TimetableConfiguration(), DateTime.UtcNow);
        var lmsTimetable = ttSources.FirstOrDefault(s => s.Id == "event-lms");
        Assert.That(lmsTimetable, Is.Not.Null);
        Assert.That(lmsTimetable!.IsLiveNow, Is.True);

        await active.HandleLmsCommandAsync(p1).ConfigureAwait(false);
        await active.HandleLmsCommandAsync(p2).ConfigureAwait(false);
        Assert.That(active.CurrentContestantCount, Is.EqualTo(2));

        await active.BeginLmsFightOrCancelAsync(gameContext, cfg).ConfigureAwait(false);
        Assert.That(active.CurrentLmsPhase, Is.EqualTo(S6EventsPlugIn.LmsPhase.Fighting));

        await active.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        Assert.That(active.CurrentLmsPhase, Is.EqualTo(S6EventsPlugIn.LmsPhase.Idle));
        Assert.That(p1.Money, Is.EqualTo(2_000_000));

        var history = S6EventsStore.Open(this._statePath).Snapshot().LmsHistory;
        Assert.That(history, Has.Count.EqualTo(1));
        Assert.That(history[0].CharacterName, Is.EqualTo("FighterOne"));
        Assert.That(history[0].Kills, Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that a Last Man Standing round which is cancelled for too few contestants gives
    /// the entry fee back, and doesn't leave the contestants in the arena.
    /// </summary>
    [Test]
    public async ValueTask CancelledLastManStandingRefundsTheEntryFeeAndWarpsBackAsync()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        var arena = new Moq.Mock<GameMapDefinition>();
        arena.SetupAllProperties();
        arena.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        arena.Setup(m => m.MonsterSpawns).Returns(new List<MonsterSpawnArea>());
        arena.Setup(m => m.ExitGates).Returns(new List<ExitGate>());
        arena.Object.TerrainData = new byte[ushort.MaxValue + 3];
        arena.Object.Number = 64;
        gameConfig.Maps.Add(arena.Object);
        var mapInit = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new HNMO.PlugIns.PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 100;
        player.Money = 5_000;

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            FileName = this._statePath,
            LmsEnabled = true,
            LmsMinPlayers = 2,
            LmsMinLevel = 50,
            LmsEntryFeeZen = 1_000,
            LmsRewardCoins = 0,
            LmsRewardItemGroup = -1,
        };
        gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        var active = S6EventsPlugIn.Get(gameContext)!;
        active.Configuration = cfg;

        await S6EventsPlugIn.TriggerLmsNowAsync([gameContext]).ConfigureAwait(false);
        await active.HandleLmsCommandAsync(player).ConfigureAwait(false);
        Assert.That(active.CurrentContestantCount, Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(4_000));

        Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(cfg.LmsArenaMapNumber));

        await active.BeginLmsFightOrCancelAsync(gameContext, cfg).ConfigureAwait(false);

        Assert.That(active.CurrentLmsPhase, Is.EqualTo(S6EventsPlugIn.LmsPhase.Idle));
        Assert.That(player.Money, Is.EqualTo(5_000));
        Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(cfg.LmsReturnMapNumber));
    }

    /// <summary>
    /// In Last Man Standing the contestants don't become murderers, who leaves the arena is out, and when the time is
    /// over everybody who is left comes back, not only the winner.
    /// </summary>
    [Test]
    public async ValueTask LastManStandingCountsOnlyTheContestantsInTheArenaAsync()
    {
        var gameContext = CreateContextWithArena();
        var fighters = new List<Player>();
        for (var i = 0; i < 3; i++)
        {
            var fighter = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            fighter.Account!.LoginName = $"fighter{i}";
            fighter.SelectedCharacter!.Name = $"Fighter{i}";
            fighter.Attributes![Stats.Level] = 100;
            fighters.Add(fighter);
        }

        var cfg = this.CreateConfiguration();
        var active = Activate(gameContext, cfg);
        await S6EventsPlugIn.TriggerLmsNowAsync([gameContext]).ConfigureAwait(false);
        foreach (var fighter in fighters)
        {
            await active.HandleLmsCommandAsync(fighter).ConfigureAwait(false);
        }

        Assert.That(fighters[0].IsExemptedFromPlayerKillPenalty(fighters[1]), Is.False, "Not before the fight.");
        await active.BeginLmsFightOrCancelAsync(gameContext, cfg).ConfigureAwait(false);
        Assert.That(active.CurrentLmsPhase, Is.EqualTo(S6EventsPlugIn.LmsPhase.Fighting));
        Assert.That(fighters[0].IsExemptedFromPlayerKillPenalty(fighters[1]), Is.True);

        // The third one warps away.
        var town = gameContext.Configuration.Maps.First(m => m.Number == 0);
        await fighters[2].WarpToAsync(new ExitGate { Map = town, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        Assert.That(fighters[0].IsExemptedFromPlayerKillPenalty(fighters[2]), Is.False);
        active.ForceStart();
        await active.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        Assert.That(active.CurrentContestantCount, Is.EqualTo(2));

        await active.CheckLmsCompletionAsync(gameContext, cfg, timedOut: true).ConfigureAwait(false);
        Assert.That(active.CurrentLmsPhase, Is.EqualTo(S6EventsPlugIn.LmsPhase.Idle));
        Assert.That(fighters.Select(f => (int)f.SelectedCharacter!.CurrentMap!.Number), Is.All.EqualTo((int)cfg.LmsReturnMapNumber));
    }

    /// <summary>The yearly period can go over the turn of the year; without days it's always open.</summary>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    /// <param name="day">The day.</param>
    /// <param name="expected">Whether the day lies in the period.</param>
    [TestCase("12-01", "01-06", "2026-11-30", false)]
    [TestCase("12-01", "01-06", "2026-12-01", true)]
    [TestCase("12-01", "01-06", "2027-01-06", true)]
    [TestCase("12-01", "01-06", "2027-01-07", false)]
    [TestCase("03-01", "03-31", "2027-03-31", true)]
    [TestCase("03-01", "03-31", "2027-12-24", false)]
    [TestCase("", "", "2027-07-01", true)]
    public void YearlyPeriods(string first, string last, string day, bool expected)
    {
        Assert.That(S6EventsEngine.IsInYearlyPeriod(first, last, DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));
    }

    /// <summary>The Christmas gift comes only in its days, and an account can't collect it with one character after the other.</summary>
    [Test]
    public async ValueTask ChristmasGiftsHaveDaysAndAnAccountLimitAsync()
    {
        var gameContext = CreateContextWithArena();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = "santa";
        var cfg = this.CreateConfiguration();
        cfg.TimeZone = "UTC";
        cfg.XMasGiftsPerAccountPerDay = 2;
        cfg.XMasGiftCooldownMinutes = 60;
        var active = Activate(gameContext, cfg);

        async ValueTask<bool> ClaimAsync(string name)
        {
            player.SelectedCharacter!.Name = name;
            return await active.HandleXMasCommandAsync(player).ConfigureAwait(false);
        }

        active.UtcNow = () => new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(await ClaimAsync("A").ConfigureAwait(false), Is.False, "Not in July.");

        active.UtcNow = () => new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(await ClaimAsync("A").ConfigureAwait(false), Is.True);
        Assert.That(await ClaimAsync("A").ConfigureAwait(false), Is.False, "The cooldown of the character.");
        Assert.That(await ClaimAsync("B").ConfigureAwait(false), Is.True);
        Assert.That(await ClaimAsync("C").ConfigureAwait(false), Is.False, "The limit of the account.");

        active.UtcNow = () => new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        Assert.That(await ClaimAsync("C").ConfigureAwait(false), Is.True, "The next day.");
    }

    /// <summary>A card can be thrown away: the next one of the deck takes its place, without points.</summary>
    [Test]
    public void ARummyCardCanBeThrownAway()
    {
        var game = MuRummyEngine.CreateNewGame(max => max - 1);
        var hand = game.Hand.ToList();
        var next = game.Deck[0];

        Assert.That(MuRummyEngine.TryDiscard(game, 5), Is.False);
        Assert.That(MuRummyEngine.TryDiscard(game, -1), Is.False);
        Assert.That(MuRummyEngine.TryDiscard(game, 1), Is.True);

        Assert.That(game.Hand, Is.EqualTo(new[] { hand[0], hand[2], hand[3], hand[4], next }));
        Assert.That((game.Score, game.Revision, game.Deck.Count), Is.EqualTo((0, 2, 18)));

        while (game.Hand.Count > 0)
        {
            Assert.That(MuRummyEngine.TryDiscard(game, 0), Is.True);
        }

        Assert.That(game.Deck, Is.Empty);
    }

    /// <summary>The window's command throws the chosen card away, and an outdated hand is refused.</summary>
    [Test]
    public async ValueTask TheRummyCommandThrowsACardAwayAsync()
    {
        var gameContext = CreateContextWithArena();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Rummy";
        var active = Activate(gameContext, this.CreateConfiguration());
        active.IsSeasonNineRealm = () => true;
        S6EventsStore.Open(this._statePath).SaveMuRummyGame("Rummy", MuRummyEngine.CreateNewGame(max => max - 1));

        Assert.That(await active.HandleRummyPacketAsync(player, "{\"action\":\"throw\",\"slots\":[2],\"rev\":9}").ConfigureAwait(false), Is.False);
        Assert.That(await active.HandleRummyPacketAsync(player, "{\"action\":\"throw\",\"slots\":[2],\"rev\":1}").ConfigureAwait(false), Is.True);
        Assert.That(await active.HandleRummyCommandAsync(player, "/rummy throw 1").ConfigureAwait(false), Is.True);
        Assert.That(S6EventsStore.Open(this._statePath).GetMuRummyGame("Rummy")!.Deck, Has.Count.EqualTo(17));
    }

    private static GameContext CreateContextWithArena()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        var arena = new Moq.Mock<GameMapDefinition>();
        arena.SetupAllProperties();
        arena.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        arena.Setup(m => m.MonsterSpawns).Returns(new List<MonsterSpawnArea>());
        arena.Setup(m => m.ExitGates).Returns(new List<ExitGate>());
        arena.Object.TerrainData = new byte[ushort.MaxValue + 3];
        arena.Object.Number = 64;
        gameConfig.Maps.Add(arena.Object);
        var mapInit = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new HNMO.PlugIns.PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static S6EventsPlugIn Activate(GameContext gameContext, S6EventsConfiguration configuration)
    {
        gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerKillPenaltyExemptionPlugIn>(S6EventsPlugIn.Get(gameContext)!);
        var active = S6EventsPlugIn.Get(gameContext)!;
        active.Configuration = configuration;
        return active;
    }

    private S6EventsConfiguration CreateConfiguration() => new()
    {
        Enabled = true,
        FileName = this._statePath,
        LmsEnabled = true,
        LmsDailyTimes = [],
        LmsMinPlayers = 2,
        LmsMinLevel = 50,
        LmsRewardCoins = 0,
        LmsRewardItemGroup = -1,
        LorenDeepEnabled = false,
    };
}
