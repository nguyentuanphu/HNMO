// <copyright file="EventRejoinTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.MiniGames.Kanturu;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests what players see who come back to a running Kanturu or Imperial Guardian event, and the end of these events.
/// </summary>
[TestFixture]
[NonParallelizable]
public class EventRejoinTest
{
    /// <summary>
    /// Somebody who comes back in the middle of a fight gets its state, the remaining time and the number of monsters.
    /// </summary>
    [Test]
    public async Task KanturuShowsTheRunningFightAsync()
    {
        var (gameContext, context) = await CreateKanturuAsync(new KanturuEventDefinition()).ConfigureAwait(false);
        await using var disposing = context.ConfigureAwait(false);
        var player = await EventTestHelper.EnterAsync(context, gameContext).ConfigureAwait(false);
        await EventTestHelper.SetStateAsync(context, MiniGameState.Playing).ConfigureAwait(false);
        var phase = new KanturuPhaseDefinition { Kind = KanturuPhaseKind.MonsterWave, State = KanturuState.MayaBattle, DetailState = 3, TimeLimit = TimeSpan.FromMinutes(15), KillTarget = 30 };
        await EventTestHelper.CallAsync(context, "BeginPhaseAsync", phase, CancellationToken.None).ConfigureAwait(false);
        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IKanturuEventViewPlugIn>()!);
        view.Invocations.Clear();

        await EventTestHelper.CallAsync(context, "OnObjectAddedToMapAsync", (context.Map, (ILocateable)player)).ConfigureAwait(false);

        view.Verify(v => v.ShowStateChangeAsync(KanturuState.MayaBattle, 3), Times.Once);
        view.Verify(v => v.ShowTimeLimitAsync(It.Is<TimeSpan>(t => t > TimeSpan.FromMinutes(14) && t <= TimeSpan.FromMinutes(15))), Times.Once);
        view.Verify(v => v.ShowMonsterUserCountAsync(30, 1), Times.Once);
    }

    /// <summary>
    /// The messages of a victory come at the victory and in the right order, not hours later at the end of the tower.
    /// </summary>
    [Test]
    public async Task KanturuShowsTheVictoryAtOnceAsync()
    {
        var definition = new KanturuEventDefinition
        {
            BarrierOpeningMessageKey = nameof(PlayerMessage.KanturuBarrierOpening),
            VictoryMessageKey = nameof(PlayerMessage.KanturuVictory),
            TowerConqueredMessageKey = nameof(PlayerMessage.KanturuTowerConquered),
            VictoryCinematicDuration = TimeSpan.Zero,
        };
        var (gameContext, context) = await CreateKanturuAsync(definition).ConfigureAwait(false);
        await using var disposing = context.ConfigureAwait(false);
        var player = await EventTestHelper.EnterAsync(context, gameContext).ConfigureAwait(false);
        await EventTestHelper.SetStateAsync(context, MiniGameState.Playing).ConfigureAwait(false);
        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), MessageType.GoldenCenter))
            .Callback<string, MessageType>((text, _) => messages.Add(text));

        await EventTestHelper.CallAsync(context, "OpenElphisBarrierAsync").ConfigureAwait(false);

        Assert.That(messages, Is.EqualTo(new[]
        {
            player.GetLocalizedMessage(nameof(PlayerMessage.KanturuBarrierOpening)),
            player.GetLocalizedMessage(nameof(PlayerMessage.KanturuVictory)),
            player.GetLocalizedMessage(nameof(PlayerMessage.KanturuTowerConquered)),
        }));
    }

    /// <summary>
    /// The winners stay in the tower as long as it's open. Without a victory the event ends after its normal time.
    /// </summary>
    [Test]
    public async Task KanturuGoesOnWhileTheTowerIsOpenAsync()
    {
        var (_, context) = await CreateKanturuAsync(new KanturuEventDefinition { VictoryCinematicDuration = TimeSpan.Zero }).ConfigureAwait(false);
        await using var disposing = context.ConfigureAwait(false);
        Assert.That(await EventTestHelper.CallAsync(context, "get_RemainingExtraDuration").ConfigureAwait(false), Is.EqualTo(TimeSpan.Zero));

        await EventTestHelper.CallAsync(context, "OpenElphisBarrierAsync").ConfigureAwait(false);

        Assert.That(
            await EventTestHelper.CallAsync(context, "get_RemainingExtraDuration").ConfigureAwait(false),
            Is.EqualTo(TimeSpan.FromHours(23)).Within(TimeSpan.FromMinutes(2)));
    }

    /// <summary>
    /// The gates of the first zone get the health for the level of the players, and somebody who comes back after a gate
    /// was destroyed gets its area as free.
    /// </summary>
    [Test]
    public async Task ImperialGuardianShowsOpenGatesAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var guardian = new ImperialGuardianEventDefinition { MonsterScalings = [new() { MaximumPlayerLevel = int.MaxValue, HealthMultiplier = 3 }] };
        if (gameContext.FeaturePlugIns.GetPlugIn<ImperialGuardianFeaturePlugIn>() is { } feature)
        {
            feature.Configuration = guardian;
        }
        else
        {
            gameContext.FeaturePlugIns.AddPlugIn(new ImperialGuardianFeaturePlugIn { Configuration = guardian }, true);
        }

        var map = EventTestHelper.AddMap(gameContext.Configuration, 69);
        EventTestHelper.AddWaveSpawn(map, 525, ImperialGuardianEventDefinition.GetWaveNumber(1, 0));
        EventTestHelper.AddWaveSpawn(map, 508, ImperialGuardianEventDefinition.GetWaveNumber(1, 0));
        await using var context = (ImperialGuardianContext)await gameContext.MiniGames.GetOrCreateAsync(CreateDefinition(MiniGameType.ImperialGuardian, map), null!).ConfigureAwait(false);
        var player = await EventTestHelper.EnterAsync(context, gameContext).ConfigureAwait(false);
        var gates = EventTestHelper.GetField<System.Collections.Concurrent.ConcurrentDictionary<ImperialGuardianGate, byte>>(context, "_gates");
        for (var i = 0; i < 200 && gates.IsEmpty; i++)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }

        var gate = gates.Keys.Single();
        await EventTestHelper.CallAsync(context, "OnGameStartAsync", (ICollection<Player>)[player]).ConfigureAwait(false);
        Assert.That(gate.Health, Is.EqualTo(3000));

        var area = gate.GetBlockedArea();
        gate.IsAttackable = true;
        await EventTestHelper.CallAsync(gate, "HitAsync", new HitInfo(1_000_000, 0, DamageAttributes.Undefined), player, null, null).ConfigureAwait(false);
        Assert.That(gate.IsAlive, Is.False);
        await Task.Delay(100).ConfigureAwait(false);
        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IChangeTerrainAttributesViewPlugin>()!);
        view.Invocations.Clear();

        await EventTestHelper.CallAsync(context, "OnObjectAddedToMapAsync", (context.Map, (ILocateable)player)).ConfigureAwait(false);

        var call = view.Invocations.Single();
        Assert.That(call.Arguments[1], Is.False, "The area is free.");
        Assert.That((IEnumerable<(byte, byte, byte, byte)>)call.Arguments[2], Is.EqualTo(new[] { area }));
    }

    /// <summary>
    /// The skill which summons the party follows the rules of the gates, e.g. of the closed hatchery.
    /// </summary>
    /// <param name="isRefused">Whether a rule refuses the map.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ThePartySummonFollowsTheGateRulesAsync(bool isRefused)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var hatchery = EventTestHelper.AddMap(gameContext.Configuration, 58);
        var summoner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await summoner.WarpToAsync(hatchery.ExitGates.First()).ConfigureAwait(false);
        await summoner.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(summoner.CurrentMap?.Definition.Number, Is.EqualTo(58));
        var member = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        member.IsAlive = true;
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(new RefusingRule { IsRefusing = isRefused });

        await new SummonPartySkillPlugin().SummonTargetsAsync(summoner, [member]).ConfigureAwait(false);

        Assert.That(member.SelectedCharacter!.CurrentMap?.Number == 58, Is.EqualTo(!isRefused));
    }

    private static async Task<(IGameContext GameContext, KanturuContext Context)> CreateKanturuAsync(KanturuEventDefinition eventDefinition)
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var configuration = new KanturuStartConfiguration { EventDefinition = eventDefinition };
        if (gameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.Kanturu) is KanturuStartPlugIn startPlugIn)
        {
            startPlugIn.Configuration = configuration;
        }
        else
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(new KanturuStartPlugIn { Configuration = configuration });
        }

        var map = EventTestHelper.AddMap(gameContext.Configuration, 39);
        var context = await gameContext.MiniGames.GetOrCreateAsync(CreateDefinition(MiniGameType.Kanturu, map), null!).ConfigureAwait(false);
        return (gameContext, (KanturuContext)context);
    }

    private static BasicModel.MiniGameDefinition CreateDefinition(MiniGameType type, BasicModel.GameMapDefinition map) => new()
    {
        Type = type,
        GameLevel = 1,
        MaximumPlayerCount = 10,
        EnterDuration = TimeSpan.FromMinutes(5),
        GameDuration = TimeSpan.FromMinutes(135),
        ExitDuration = TimeSpan.FromMinutes(1),
        MapCreationPolicy = MiniGameMapCreationPolicy.Shared,
        Entrance = map.ExitGates.First(),
    };

    [System.Runtime.InteropServices.Guid("0E9A7C52-3B1D-4F86-A2C4-5D7E8F901B23")]
    [PlugIn]
    private sealed class RefusingRule : IWarpGateEnteringPlugIn
    {
        public bool IsRefusing { get; init; }

        public ValueTask WarpGateEnteringAsync(Player player, ExitGate targetGate, CancelEventArgs eventArgs)
        {
            eventArgs.Cancel |= this.IsRefusing;
            return ValueTask.CompletedTask;
        }
    }
}
