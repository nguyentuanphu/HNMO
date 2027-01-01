// <copyright file="BotMiniGameHandlerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.MiniGames;
using Moq;

/// <summary>
/// Verifies bot participation in mini game events (Blood Castle, Devil Square, Chaos Castle):
/// off by default (bots never join), and when the host enables <see cref="BotConfiguration.EventTimetableEnabled"/>
/// bots may enter scheduled Blood Castle / Devil Square events via <see cref="EnterMiniGameAction"/> while reserving
/// slots for real players (1.1.0 owner decision, 31 Dec 2026).
/// </summary>
[TestFixture]
public class BotMiniGameHandlerTest
{
    /// <summary>
    /// By default (timetable switch off), bots are never eligible to enter Blood Castle, Devil Square, or Chaos Castle.
    /// </summary>
    /// <param name="type">The event type.</param>
    [TestCase(MiniGameType.BloodCastle)]
    [TestCase(MiniGameType.DevilSquare)]
    [TestCase(MiniGameType.ChaosCastle)]
    public async ValueTask IsEligible_DefaultOff_RefusesBotsForEventsAsync(MiniGameType type)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateBotAsync(gameContext).ConfigureAwait(false);
        bot.Attributes![Stats.Level] = 300;
        var definition = new MiniGameDefinition
        {
            Type = type,
            MinimumCharacterLevel = 1,
            MaximumCharacterLevel = 400,
            MaximumPlayerCount = 10,
            ArePlayerKillersAllowedToEnter = true,
        };

        var eligible = BotMiniGameHandler.IsEligible(
            bot,
            definition,
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            totalActiveBotsOnRealm: 0,
            out var reason);

        Assert.Multiple(() =>
        {
            Assert.That(eligible, Is.False);
            Assert.That(reason, Is.Not.Empty);
        });
    }

    /// <summary>
    /// End-to-end: when the saved per-season <see cref="BotConfiguration.EventTimetableEnabled"/> switch is turned on,
    /// <see cref="BotMiniGameHandler.TryEnterScheduledEventAsync"/> enters the bot through <see cref="EnterMiniGameAction"/>
    /// so the bot stands inside the event instance; Chaos Castle stays excluded and reserved real-player slots are respected.
    /// </summary>
    [Test]
    public async ValueTask SavedSwitchOn_EntersBotIntoScheduledEventAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var cfg = new BotConfiguration
        {
            EventTimetableEnabled = true,
            ReservedEventSlotsForRealPlayers = 2,
        };
        if (gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>() is { } existingPlugIn)
        {
            existingPlugIn.Configuration = cfg;
        }
        else
        {
            gameContext.FeaturePlugIns.AddPlugIn(new BotFeaturePlugIn { Configuration = cfg }, true);
        }

        var bot = await CreateBotAsync(gameContext, "EventBot").ConfigureAwait(false);
        bot.Attributes![Stats.Level] = 150;
        var persistenceContext = gameContext.PersistenceContextProvider.CreateNewContext(gameContext.Configuration);
        var definition = persistenceContext.CreateNew<MiniGameDefinition>();
        definition.Type = MiniGameType.BloodCastle;
        definition.IsActive = true;
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        definition.EnterDuration = TimeSpan.FromMinutes(1);
        definition.GameDuration = TimeSpan.FromMinutes(5);
        definition.ExitDuration = TimeSpan.FromMinutes(1);
        definition.MaximumPlayerCount = 10;
        var entrance = persistenceContext.CreateNew<ExitGate>();
        var entranceMap = gameContext.Configuration.Maps.Single();
        entranceMap.IsActive = true;
        entrance.Map = entranceMap;
        definition.Entrance = entrance;
        definition.GameLevel = 1;
        definition.MinimumCharacterLevel = 1;
        definition.MaximumCharacterLevel = 400;
        definition.MinimumSpecialCharacterLevel = 1;
        definition.MaximumSpecialCharacterLevel = 400;
        definition.ArePlayerKillersAllowedToEnter = true;
        gameContext.Configuration.MiniGameDefinitions.Add(definition);

        var openGame = await gameContext.MiniGames.GetOrCreateAsync(definition, bot).ConfigureAwait(false);
        var entered = await BotMiniGameHandler.TryEnterScheduledEventAsync(
            bot,
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);

        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(entered, Is.True);
                Assert.That(bot.CurrentMiniGame, Is.Not.Null);
                if (bot.CurrentMiniGame is { } current)
                {
                    Assert.That(current.Definition.Type, Is.EqualTo(MiniGameType.BloodCastle));
                    Assert.That(bot.CurrentMap, Is.SameAs(current.Map));
                }
            });
        }
        finally
        {
            if (bot.CurrentMiniGame is { } mg)
            {
                await mg.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                await openGame.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Even when a human party master carries bots in their party, <see cref="BotMiniGameHandler.SnapshotPartyBots"/>
    /// returns an empty list so bots never follow into events.
    /// </summary>
    [Test]
    public async ValueTask SnapshotReturnsEmptyWhenMasterEntersEventAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var leader = await CreateHumanAsync(gameContext, "Leader").ConfigureAwait(false);
        var member = await CreateHumanAsync(gameContext, "Member").ConfigureAwait(false);
        var bot1 = await CreateBotAsync(gameContext, "BotOne").ConfigureAwait(false);
        var bot2 = await CreateBotAsync(gameContext, "BotTwo").ConfigureAwait(false);

        var party = gameContext.PartyManager.CreateParty();
        await party.AddAsync(leader).ConfigureAwait(false);
        await party.AddAsync(member).ConfigureAwait(false);
        await party.AddAsync(bot1).ConfigureAwait(false);
        await party.AddAsync(bot2).ConfigureAwait(false);

        Assert.That(BotMiniGameHandler.SnapshotPartyBots(leader), Is.Empty);
        Assert.That(BotMiniGameHandler.SnapshotPartyBots(member), Is.Empty);
    }

    /// <summary>
    /// (b)+(c): When a real player enters a full event containing a bot before the start, the bot gives up its place
    /// atomically under the registry lock so the real player enters successfully.
    /// </summary>
    [Test]
    public async ValueTask FullEventWithBot_RealPlayerEvictsBotBeforeStartAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.FeaturePlugIns.AddPlugIn(new BotFeaturePlugIn
        {
            Configuration = new BotConfiguration
            {
                EventTimetableEnabled = true,
                ReservedEventSlotsForRealPlayers = 1,
            },
        }, true);

        var definition = CreateMiniGameDefinition(gameContext, MiniGameType.BloodCastle);
        definition.MaximumPlayerCount = 2;

        var bot = await CreateBotAsync(gameContext, "SeatBot").ConfigureAwait(false);
        var human1 = await CreateHumanAsync(gameContext, "Human1").ConfigureAwait(false);
        var human2 = await CreateHumanAsync(gameContext, "Human2").ConfigureAwait(false);

        var registry = new MiniGamePlayerRegistry(definition);
        var (r1, _) = await registry.TryEnterWithPolicyAsync(bot, _ => ValueTask.FromResult(true), null, (h, b) => h + b < definition.MaximumPlayerCount).ConfigureAwait(false);
        var (r2, _) = await registry.TryEnterWithPolicyAsync(human1, _ => ValueTask.FromResult(true), null, null).ConfigureAwait(false);
        var (r3, evicted) = await registry.TryEnterWithPolicyAsync(human2, _ => ValueTask.FromResult(true), null, null).ConfigureAwait(false);

        registry.CountHumansAndBots(out var humansAfter, out var botsAfter);
        Assert.Multiple(() =>
        {
            Assert.That(r1, Is.EqualTo(EnterResult.Success));
            Assert.That(r2, Is.EqualTo(EnterResult.Success));
            Assert.That(r3, Is.EqualTo(EnterResult.Success));
            Assert.That(evicted, Is.SameAs(bot));
            Assert.That(humansAfter, Is.EqualTo(2));
            Assert.That(botsAfter, Is.EqualTo(0));
        });
    }

    /// <summary>
    /// (d): <see cref="BotMiniGameHandler.IsEligible"/> uses the host's configured preset and link state.
    /// </summary>
    [Test]
    public async ValueTask IsEligible_UsesConfiguredPresetAndHostLinkStateAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var cfg = new BotConfiguration
        {
            EventTimetableEnabled = true,
            ReservedEventSlotsForRealPlayers = 2,
            EventTimetablePreset = HNMO.Interfaces.BotPopulationPresetId.FreshLaunch,
        };
        if (gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>() is { } existingPlugIn)
        {
            existingPlugIn.Configuration = cfg;
        }
        else
        {
            gameContext.FeaturePlugIns.AddPlugIn(new BotFeaturePlugIn { Configuration = cfg }, true);
        }

        var bot = await CreateBotAsync(gameContext, "PresetBot").ConfigureAwait(false);
        var definition = CreateMiniGameDefinition(gameContext, MiniGameType.BloodCastle);
        definition.MaximumPlayerCount = 10;

        var preset = HNMO.Interfaces.BotPresetsAndAntiKsPolicy.GetPreset(HNMO.Interfaces.BotPopulationPresetId.FreshLaunch);
        var isLinked = HNMO.GameLogic.HostFeatureSource.Current()?.IsLinked ?? DeveloperHub.IsHostLinkedToHub().IsLinked;
        var (target, _) = HNMO.Interfaces.BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(preset, 14, 100, isLinked);

        var allowed = BotMiniGameHandler.IsEligible(
            bot,
            definition,
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            totalActiveBotsOnRealm: target,
            out var reason);

        Assert.Multiple(() =>
        {
            Assert.That(allowed, Is.True, "A server already at its target bot population may still send bots into scheduled events.");
            Assert.That(reason, Is.Empty);
        });
    }

    /// <summary>
    /// (e): Bots never receive event rewards, prize bags, or ranking entries.
    /// </summary>
    [Test]
    public async ValueTask RewardService_SkipsBotsForRewardsAndPrizesAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateBotAsync(gameContext, "RewardBot").ConfigureAwait(false);
        var definition = CreateMiniGameDefinition(gameContext, MiniGameType.BloodCastle);
        definition.Rewards.Add(new MiniGameReward { RewardType = MiniGameRewardType.Money, RewardAmount = 500_000 });
        var map = new GameMap(gameContext.Configuration.Maps.Single(), TimeSpan.FromMinutes(1), 8);
        var service = new MiniGameRewardService(
            definition,
            gameContext,
            map,
            () => gameContext.DropGenerator,
            () => TimeSpan.Zero,
            () => bot,
            _ => true,
            _ => true,
            gameContext.LoggerFactory.CreateLogger(nameof(BotMiniGameHandlerTest)),
            this);

        var result = await service.GiveRewardsAndGetBonusScoreAsync(bot, rank: 1).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.BonusScore, Is.EqualTo(0));
            Assert.That(result.GivenMoney, Is.EqualTo(0));
            Assert.That(result.GivenExperience, Is.EqualTo(0));
        });
    }

    /// <summary>
    /// <see cref="MiniGameContext.TryEnterAsync"/> rejects bot accounts while allowing human players.
    /// </summary>
    [TestCase(MiniGameType.BloodCastle)]
    [TestCase(MiniGameType.DevilSquare)]
    [TestCase(MiniGameType.ChaosCastle)]
    public async ValueTask MiniGameContext_RefusesBotEntryAsync(MiniGameType type)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var bot = await CreateBotAsync(gameContext, "BotOne").ConfigureAwait(false);
        var human = await CreateHumanAsync(gameContext, "Human").ConfigureAwait(false);
        var definition = CreateMiniGameDefinition(gameContext, type);

        var miniGame = await gameContext.MiniGames.GetOrCreateAsync(definition, human).ConfigureAwait(false);
        try
        {
            var botResult = await miniGame.TryEnterAsync(bot).ConfigureAwait(false);
            var humanResult = await miniGame.TryEnterAsync(human).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(botResult, Is.EqualTo(EnterResult.Failed));
                Assert.That(bot.CurrentMiniGame, Is.Null);
                Assert.That(humanResult, Is.EqualTo(EnterResult.Success));
                Assert.That(human.CurrentMiniGame, Is.SameAs(miniGame));
            });
        }
        finally
        {
            await miniGame.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static MiniGameDefinition CreateMiniGameDefinition(IGameContext gameContext, MiniGameType type)
    {
        var definitionMock = new Mock<MiniGameDefinition>();
        definitionMock.SetupGet(d => d.Rewards).Returns(new List<MiniGameReward>());
        definitionMock.SetupGet(d => d.SpawnWaves).Returns(new List<MiniGameSpawnWave>());
        definitionMock.SetupGet(d => d.ChangeEvents).Returns(new List<MiniGameChangeEvent>());
        definitionMock.SetupGet(d => d.Entrance).Returns(new ExitGate { Map = gameContext.Configuration.Maps.Single() });
        var definition = definitionMock.Object;
        definition.Type = type;
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        definition.EnterDuration = TimeSpan.FromMinutes(1);
        definition.GameDuration = TimeSpan.FromMinutes(5);
        definition.ExitDuration = TimeSpan.FromMinutes(1);
        definition.MaximumPlayerCount = 10;
        return definition;
    }

    private static async ValueTask<OfflinePlayer> CreateBotAsync(IGameContext gameContext, string name = "Bot")
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.SelectedCharacter!.Name = name;
        bot.IsAlive = true;
        bot.Account!.IsBot = true;
        return bot;
    }

    private static async ValueTask<Player> CreateHumanAsync(IGameContext gameContext, string name)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.SelectedCharacter!.Name = name;
        player.IsAlive = true;
        return player;
    }
}
