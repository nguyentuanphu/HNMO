// <copyright file="MiniGameForceStartCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests that game master start commands honor the event server scope.
/// </summary>
[TestFixture]
public class MiniGameForceStartCommandTests
{
    private readonly List<IAsyncDisposable> _teardowns = new();

    /// <summary>
    /// Disposes the game contexts created by the tests.
    /// </summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var disposable in this._teardowns)
        {
            await disposable.DisposeAsync().ConfigureAwait(false);
        }

        this._teardowns.Clear();
    }

    /// <summary>
    /// An event which is disabled on the game master's server must not be force-started.
    /// </summary>
    [Test]
    public async Task ForceStartIsSkippedOnExcludedServerAsync()
    {
        var (player, strategyMock, _) = await this.CreatePlayerOnServerAsync(isEnabled: false).ConfigureAwait(false);

        await new StartBloodCastleEventChatCommandPlugIn().HandleCommandAsync(player, "/startbc").ConfigureAwait(false);

        strategyMock.Verify(s => s.ForceStart(), Times.Never);
    }

    /// <summary>
    /// An event which runs on the game master's server is force-started (proves the wiring above).
    /// </summary>
    [Test]
    public async Task ForceStartRunsOnAllowedServerAsync()
    {
        var (player, strategyMock, _) = await this.CreatePlayerOnServerAsync(isEnabled: true).ConfigureAwait(false);

        await new StartBloodCastleEventChatCommandPlugIn().HandleCommandAsync(player, "/startbc").ConfigureAwait(false);

        strategyMock.Verify(s => s.ForceStart(), Times.Once);
    }

    /// <summary>
    /// The scope decision is disabled for excluded servers.
    /// </summary>
    [Test]
    public void DisabledOnExcludedServer()
    {
        var contextMock = this.CreateServerContextMock(serverId: 0);
        var strategyMock = this.CreateStrategyMock(isEnabled: false);

        Assert.That(StartMiniGameEventChatCommandPlugInBase.IsDisabledOnServer(contextMock.Object, strategyMock.Object), Is.True);
    }

    /// <summary>
    /// The scope decision is enabled for listed servers.
    /// </summary>
    [Test]
    public void EnabledOnListedServer()
    {
        var contextMock = this.CreateServerContextMock(serverId: 1);
        var strategyMock = this.CreateStrategyMock(isEnabled: true);

        Assert.That(StartMiniGameEventChatCommandPlugInBase.IsDisabledOnServer(contextMock.Object, strategyMock.Object), Is.False);
    }

    /// <summary>
    /// A real blood castle plug-in reports disabled on an excluded server. This pins the
    /// regression where the guard matched a configuration type no real plug-in implements.
    /// </summary>
    [Test]
    public void RealBloodCastlePlugInIsDisabledOnExcludedServer()
    {
        var plugIn = new BloodCastleStartPlugIn
        {
            Configuration = new BloodCastleStartConfiguration { AllowedServerIds = new List<byte> { 1 } },
        };

        Assert.That(StartMiniGameEventChatCommandPlugInBase.IsDisabledOnServer(this.CreateServerContextMock(serverId: 0).Object, plugIn), Is.True);
    }

    /// <summary>
    /// A real blood castle plug-in reports enabled on a listed server.
    /// </summary>
    [Test]
    public void RealBloodCastlePlugInIsEnabledOnListedServer()
    {
        var plugIn = new BloodCastleStartPlugIn
        {
            Configuration = new BloodCastleStartConfiguration { AllowedServerIds = new List<byte> { 1 } },
        };

        Assert.That(StartMiniGameEventChatCommandPlugInBase.IsDisabledOnServer(this.CreateServerContextMock(serverId: 1).Object, plugIn), Is.False);
    }

    /// <summary>
    /// Contexts without a game server always allow the command.
    /// </summary>
    [Test]
    public void EnabledWithoutGameServer()
    {
        var plugIn = new BloodCastleStartPlugIn
        {
            Configuration = new BloodCastleStartConfiguration { AllowedServerIds = new List<byte> { 1 } },
        };

        Assert.That(StartMiniGameEventChatCommandPlugInBase.IsDisabledOnServer(new Mock<IGameContext>().Object, plugIn), Is.False);
    }

    /// <summary>
    /// A missing configuration allows the command, keeping previous behavior.
    /// </summary>
    [Test]
    public void EnabledWithoutConfiguration()
    {
        var plugIn = new BloodCastleStartPlugIn();

        Assert.That(StartMiniGameEventChatCommandPlugInBase.IsDisabledOnServer(this.CreateServerContextMock(serverId: 0).Object, plugIn), Is.False);
    }

    /// <summary>
    /// Illusion Temple follows the shared mini-game start scope: disabled on excluded servers.
    /// </summary>
    [Test]
    public async Task IllusionTempleForceStartIsSkippedOnExcludedServerAsync()
    {
        var (player, strategyMock, _) = await this.CreatePlayerOnServerAsync(isEnabled: false, MiniGameType.IllusionTemple).ConfigureAwait(false);

        await new StartIllusionTempleEventChatCommandPlugIn().HandleCommandAsync(player, "/startit").ConfigureAwait(false);

        strategyMock.Verify(s => s.ForceStart(), Times.Never);
        strategyMock.Verify(s => s.DisposeRunningGamesAsync(It.IsAny<IGameContext>()), Times.Never);
    }

    /// <summary>
    /// When Illusion Temple is already open (e.g. from its schedule), <c>/startit</c> disposes
    /// the running instance before forcing a new start so the previous run does not swallow it.
    /// </summary>
    [Test]
    public async Task IllusionTempleForceStartDisposesActiveGameBeforeRestartAsync()
    {
        var (player, startPlugIn, context, definition) = await this.CreateIllusionTemplePlayerAsync().ConfigureAwait(false);

        // First run opens (simulating a scheduled start before the GM runs /startit).
        startPlugIn.ForceStart();
        for (var i = 0; i < 4 && context.MiniGames.TryGetRunningMiniGame(definition, null) is null; i++)
        {
            await startPlugIn.ExecuteTaskAsync(context).ConfigureAwait(false);
        }

        var firstGame = context.MiniGames.TryGetRunningMiniGame(definition, null);
        Assert.That(firstGame, Is.Not.Null);
        Assert.That(firstGame!.State, Is.EqualTo(MiniGameState.Open));

        // Now /startit runs while the first instance is still active: it must dispose firstGame and open a fresh one.
        await new StartIllusionTempleEventChatCommandPlugIn().HandleCommandAsync(player, "/startit").ConfigureAwait(false);
        Assert.That(firstGame.IsDisposed || firstGame.IsDisposing, Is.True);

        for (var i = 0; i < 4 && context.MiniGames.TryGetRunningMiniGame(definition, null) is not { State: MiniGameState.Open }; i++)
        {
            await startPlugIn.ExecuteTaskAsync(context).ConfigureAwait(false);
        }

        var restartedGame = context.MiniGames.TryGetRunningMiniGame(definition, null);
        Assert.That(restartedGame, Is.Not.Null);
        Assert.That(restartedGame!.State, Is.EqualTo(MiniGameState.Open));
        Assert.That(restartedGame, Is.Not.SameAs(firstGame));
    }

    /// <summary>
    /// When no start plug-in is registered, the GM gets the localized unconfigured notice.
    /// </summary>
    [Test]
    public async Task ForceStartShowsNotConfiguredWhenStrategyMissingAsync()
    {
        var (player, _, _) = await this.CreatePlayerOnServerAsync(isEnabled: true, MiniGameType.BloodCastle).ConfigureAwait(false);

        await new StartIllusionTempleEventChatCommandPlugIn().HandleCommandAsync(player, "/startit").ConfigureAwait(false);

        var expected = player.GetLocalizedMessage(nameof(PlayerMessage.MiniGameNotConfigured));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(expected, MessageType.BlueNormal), Times.Once);
    }

    private Mock<IGameContext> CreateServerContextMock(byte serverId)
    {
        var contextMock = new Mock<IGameContext>();
        contextMock.As<IGameServerContext>().SetupGet(c => c.Id).Returns(serverId);
        return contextMock;
    }

    private Mock<IPeriodicMiniGameStartPlugIn> CreateStrategyMock(bool isEnabled)
    {
        var strategyMock = new Mock<IPeriodicMiniGameStartPlugIn>();
        strategyMock.SetupGet(s => s.Key).Returns(MiniGameType.BloodCastle);
        strategyMock.Setup(s => s.IsEnabledOn(It.IsAny<IGameContext>())).Returns(isEnabled);
        return strategyMock;
    }

    private async ValueTask<(Player Player, Mock<IPeriodicMiniGameStartPlugIn> Strategy, GameServerContext Context)> CreatePlayerOnServerAsync(bool isEnabled, MiniGameType miniGameType = MiniGameType.BloodCastle)
    {
        var gameConfigurationMock = new Mock<GameConfiguration>();
        var mapMock = new Mock<GameMapDefinition>();
        mapMock.SetupAllProperties();
        mapMock.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        mapMock.Setup(m => m.MonsterSpawns).Returns(new List<MonsterSpawnArea>());
        mapMock.Setup(m => m.ExitGates).Returns(new List<ExitGate>());
        mapMock.Object.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfigurationMock.SetupGet(c => c.Maps).Returns(new List<GameMapDefinition> { mapMock.Object });
        gameConfigurationMock.SetupGet(c => c.MiniGameDefinitions).Returns(new List<MiniGameDefinition>());
        gameConfigurationMock.SetupGet(c => c.Skills).Returns(new List<Skill>());
        gameConfigurationMock.SetupGet(c => c.CharacterClasses).Returns(new List<CharacterClass>());
        gameConfigurationMock.SetupGet(c => c.GlobalAttributeCombinations).Returns(new List<AttributeRelationship>());
        gameConfigurationMock.SetupGet(c => c.GlobalBaseAttributeValues).Returns(new List<ConstValueAttribute>());

        var serverConfigurationMock = new Mock<GameServerConfiguration>();
        serverConfigurationMock.SetupGet(c => c.Maps).Returns(gameConfigurationMock.Object.Maps);
        var definition = new GameServerDefinition
        {
            ServerID = 0,
            GameConfiguration = gameConfigurationMock.Object,
            ServerConfiguration = serverConfigurationMock.Object,
        };

        var strategyMock = new Mock<IPeriodicMiniGameStartPlugIn>();
        strategyMock.SetupGet(s => s.Key).Returns(miniGameType);
        strategyMock.Setup(s => s.IsEventActive(It.IsAny<IGameContext>())).Returns(false);
        strategyMock.Setup(s => s.IsEnabledOn(It.IsAny<IGameContext>())).Returns(isEnabled);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(strategyMock.Object);

        var contextProvider = new InMemoryPersistenceContextProvider();
        var changeMediator = new ConfigurationChangeMediator();
        var mapInitializer = new GameServerMapInitializer(definition, new NullLogger<GameServerMapInitializer>(), NullDropGenerator.Instance, changeMediator);
        var context = new GameServerContext(
            definition,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            contextProvider,
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            changeMediator,
            null);
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;
        context.StopPeriodicTasks();
        this._teardowns.Add(context);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        return (player, strategyMock, context);
    }

    private async ValueTask<(Player Player, IllusionTempleStartPlugIn StartPlugIn, GameServerContext Context, MiniGameDefinition Definition)> CreateIllusionTemplePlayerAsync()
    {
        var mapMock = new Mock<GameMapDefinition>();
        mapMock.SetupAllProperties();
        mapMock.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        mapMock.Setup(m => m.MonsterSpawns).Returns(new List<MonsterSpawnArea>());
        mapMock.Setup(m => m.ExitGates).Returns(new List<ExitGate>());
        mapMock.Object.Number = 50;
        mapMock.Object.Name = "Illusion Temple 6";
        mapMock.Object.IsActive = true;
        mapMock.Object.TerrainData = new byte[ushort.MaxValue + 3];

        var safezoneMapMock = new Mock<GameMapDefinition>();
        safezoneMapMock.SetupAllProperties();
        safezoneMapMock.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        safezoneMapMock.Setup(m => m.MonsterSpawns).Returns(new List<MonsterSpawnArea>());
        safezoneMapMock.Setup(m => m.ExitGates).Returns(new List<ExitGate>());
        safezoneMapMock.Object.Number = 0;
        safezoneMapMock.Object.Name = "Lorencia";
        safezoneMapMock.Object.IsActive = true;
        safezoneMapMock.Object.TerrainData = new byte[ushort.MaxValue + 3];

        var entranceGate = new ExitGate
        {
            Map = mapMock.Object,
            X1 = 140,
            Y1 = 40,
            X2 = 142,
            Y2 = 42,
        };
        var contextProvider = new InMemoryPersistenceContextProvider();
        using var persistenceContext = contextProvider.CreateNewContext();
        var miniGameDefinition = persistenceContext.CreateNew<MiniGameDefinition>();
        miniGameDefinition.Type = MiniGameType.IllusionTemple;
        miniGameDefinition.Name = "Illusion Temple 6";
        miniGameDefinition.GameLevel = 6;
        miniGameDefinition.IsActive = true;
        miniGameDefinition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        miniGameDefinition.EnterDuration = TimeSpan.FromMinutes(5);
        miniGameDefinition.GameDuration = TimeSpan.FromMinutes(15);
        miniGameDefinition.ExitDuration = TimeSpan.FromMinutes(1);
        miniGameDefinition.Entrance = entranceGate;
        miniGameDefinition.MinimumPlayerCount = 2;
        miniGameDefinition.MaximumPlayerCount = 10;

        var gameConfigurationMock = new Mock<GameConfiguration>();
        gameConfigurationMock.SetupGet(c => c.Maps).Returns(new List<GameMapDefinition> { safezoneMapMock.Object, mapMock.Object });
        gameConfigurationMock.SetupGet(c => c.MiniGameDefinitions).Returns(new List<MiniGameDefinition> { miniGameDefinition });
        gameConfigurationMock.SetupGet(c => c.Skills).Returns(new List<Skill>());
        gameConfigurationMock.SetupGet(c => c.CharacterClasses).Returns(new List<CharacterClass>());
        gameConfigurationMock.SetupGet(c => c.GlobalAttributeCombinations).Returns(new List<AttributeRelationship>());
        gameConfigurationMock.SetupGet(c => c.GlobalBaseAttributeValues).Returns(new List<ConstValueAttribute>());

        var serverConfigurationMock = new Mock<GameServerConfiguration>();
        serverConfigurationMock.SetupGet(c => c.Maps).Returns(new List<GameMapDefinition> { safezoneMapMock.Object });
        var definition = new GameServerDefinition
        {
            ServerID = 0,
            GameConfiguration = gameConfigurationMock.Object,
            ServerConfiguration = serverConfigurationMock.Object,
        };

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugIn<IPeriodicMiniGameStartPlugIn, IllusionTempleStartPlugIn>();
        var startPlugIn = plugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.IllusionTemple) as IllusionTempleStartPlugIn
            ?? throw new InvalidOperationException("The Illusion Temple start plug-in is missing.");
        startPlugIn.Configuration = IllusionTempleStartConfiguration.Default;
        startPlugIn.Configuration.Timetable.Clear();

        var changeMediator = new ConfigurationChangeMediator();
        var mapInitializer = new GameServerMapInitializer(definition, new NullLogger<GameServerMapInitializer>(), NullDropGenerator.Instance, changeMediator);
        var context = new GameServerContext(
            definition,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            contextProvider,
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            changeMediator,
            null);
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;
        context.StopPeriodicTasks();
        this._teardowns.Add(context);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        return (player, startPlugIn, context, miniGameDefinition);
    }
}
