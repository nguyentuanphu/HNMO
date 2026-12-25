// <copyright file="BloodCastleArchangelTalkPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Character;

/// <summary>
/// Tests for the <see cref="BloodCastleArchangelTalkPlugIn"/>.
/// </summary>
[TestFixture]
public class BloodCastleArchangelTalkPlugInTest
{
    private const short OtherNpcNumber = 233;

    private readonly List<IAsyncDisposable> _disposables = [];

    /// <summary>
    /// Disposes the created mini game contexts.
    /// </summary>
    [TearDown]
    public async ValueTask TearDownAsync()
    {
        foreach (var disposable in this._disposables)
        {
            await disposable.DisposeAsync().ConfigureAwait(false);
        }

        this._disposables.Clear();
    }

    /// <summary>
    /// Tests that talking to the Archangel inside the blood castle is handled by the plugin.
    /// </summary>
    [Test]
    public async ValueTask TalkingToArchangelInBloodCastleIsHandledAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMiniGame = this.CreateBloodCastle(player);
        var eventArgs = new NpcTalkEventArgs();

        await CreatePlugIn()
            .PlayerTalksToNpcAsync(player, CreateNpc(player, BloodCastleArchangelTalkPlugIn.ArchangelNumber), eventArgs)
            .ConfigureAwait(false);

        Assert.That(eventArgs.HasBeenHandled, Is.True);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowDialogPlugIn>()!)
            .Verify(p => p.ShowDialogAsync(It.IsAny<byte>(), It.IsAny<byte>()), Times.Once);
    }

    /// <summary>
    /// Tests that talking to the Archangel outside the blood castle is left to other handlers.
    /// </summary>
    [Test]
    public async ValueTask TalkingToArchangelOutsideBloodCastleIsNotHandledAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var eventArgs = new NpcTalkEventArgs();

        await CreatePlugIn()
            .PlayerTalksToNpcAsync(player, CreateNpc(player, BloodCastleArchangelTalkPlugIn.ArchangelNumber), eventArgs)
            .ConfigureAwait(false);

        Assert.That(eventArgs.HasBeenHandled, Is.False);
    }

    /// <summary>
    /// Tests that the plugin uses the configured NPC instead of the default one.
    /// </summary>
    [Test]
    public async ValueTask ConfiguredArchangelIsUsedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMiniGame = this.CreateBloodCastle(player);
        var plugIn = new BloodCastleArchangelTalkPlugIn
        {
            Configuration = new NpcTalkPlugInConfiguration { Npc = new MonsterDefinition { Number = OtherNpcNumber } },
        };
        var defaultArchangelArgs = new NpcTalkEventArgs();
        var configuredArchangelArgs = new NpcTalkEventArgs();

        await plugIn.PlayerTalksToNpcAsync(player, CreateNpc(player, BloodCastleArchangelTalkPlugIn.ArchangelNumber), defaultArchangelArgs).ConfigureAwait(false);
        await plugIn.PlayerTalksToNpcAsync(player, CreateNpc(player, OtherNpcNumber), configuredArchangelArgs).ConfigureAwait(false);

        Assert.That(defaultArchangelArgs.HasBeenHandled, Is.False);
        Assert.That(configuredArchangelArgs.HasBeenHandled, Is.True);
    }

    /// <summary>The result shows all the experience which the player got, not only the first reward of the list.</summary>
    [Test]
    public async ValueTask TheResultShowsAllTheExperienceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(GameContextTestHelper.CreateGameContext(maximumLevel: 400)).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Knight";
        var context = this.CreateBloodCastle(player);
        context.Definition.Rewards.Add(new MiniGameReward { RewardType = MiniGameRewardType.Experience, RewardAmount = 20 });
        context.Definition.Rewards.Add(new MiniGameReward { RewardType = MiniGameRewardType.Experience, RewardAmount = 30 });

        async Task CallAsync(string method, object argument)
            => await ((ValueTask)typeof(BloodCastleContext).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(context, [argument])!).ConfigureAwait(false);

        await CallAsync("OnGameStartAsync", new List<Player> { player }).ConfigureAwait(false);
        var before = player.SelectedCharacter.Experience;
        await CallAsync("GameEndedAsync", new List<Player> { player }).ConfigureAwait(false);
        await CallAsync("ShowScoreAsync", player).ConfigureAwait(false);

        var given = (int)(player.SelectedCharacter.Experience - before);
        Assert.That(given, Is.GreaterThan(0));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IBloodCastleScoreTableViewPlugin>()!)
            .Verify(v => v.ShowScoreTableAsync(It.IsAny<bool>(), "Knight", It.IsAny<int>(), given, It.IsAny<int>()), Times.AtLeastOnce);
    }

    private static BloodCastleArchangelTalkPlugIn CreatePlugIn()
    {
        return new BloodCastleArchangelTalkPlugIn
        {
            Configuration = new NpcTalkPlugInConfiguration { Npc = new MonsterDefinition { Number = BloodCastleArchangelTalkPlugIn.ArchangelNumber } },
        };
    }

    private static NonPlayerCharacter CreateNpc(Player player, short number)
    {
        return new Mock<NonPlayerCharacter>(new MonsterSpawnArea(), new MonsterDefinition { Number = number }, player.CurrentMap!).Object;
    }

    private BloodCastleContext CreateBloodCastle(Player player)
    {
        var mapDefinition = new GameMapDefinition { Number = 11 };
        var definitionMock = new Mock<MiniGameDefinition>();
        definitionMock.SetupGet(d => d.Rewards).Returns(new List<MiniGameReward>());
        definitionMock.SetupGet(d => d.SpawnWaves).Returns(new List<MiniGameSpawnWave>());
        definitionMock.SetupGet(d => d.ChangeEvents).Returns(new List<MiniGameChangeEvent>());
        definitionMock.SetupGet(d => d.Entrance).Returns(new ExitGate { Map = mapDefinition });
        var definition = definitionMock.Object;
        definition.Type = MiniGameType.BloodCastle;
        definition.EnterDuration = TimeSpan.FromMinutes(1);
        definition.GameDuration = TimeSpan.FromMinutes(5);
        definition.ExitDuration = TimeSpan.FromMinutes(1);

        var mapInitializerMock = new Mock<IMapInitializer>();
        mapInitializerMock.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns<GameMapDefinition>(map => new GameMap(map, TimeSpan.FromMinutes(1), 16));
        var context = new BloodCastleContext(new MiniGameMapKey(mapDefinition.Number, definition.GameLevel, string.Empty), definition, player.GameContext, mapInitializerMock.Object);
        this._disposables.Add(context);
        return context;
    }
}
