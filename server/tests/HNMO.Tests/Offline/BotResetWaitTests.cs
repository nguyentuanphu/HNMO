// <copyright file="BotResetWaitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies that a game server which doesn't carry out a requested reset of the bot population itself
/// (see <see cref="BotConfiguration.ResetBots"/>) spawns its bots only after the first game server is
/// done with it, instead of playing accounts which are being deleted.
/// </summary>
[TestFixture]
public class BotResetWaitTests
{
    /// <summary>
    /// The second game server waits until the first one cleared the flag in the database, then it spawns its bots.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondServerSpawnsItsBotsAfterTheResetAsync()
    {
        var gameContext = await CreateSecondServerAsync().ConfigureAwait(false);
        await SaveResetFlagAsync(gameContext, true).ConfigureAwait(false);
        var plugIn = CreatePlugIn();
        try
        {
            await RunStartupAsync(plugIn, gameContext).ConfigureAwait(false);
            Assert.That(gameContext.PlayerCount, Is.Zero, "the reset is still pending");

            await SaveResetFlagAsync(gameContext, false).ConfigureAwait(false);
            await RunStartupAsync(plugIn, gameContext).ConfigureAwait(false);

            Assert.That(gameContext.PlayerCount, Is.EqualTo(1));
            Assert.That(plugIn.Configuration!.ResetBots, Is.False);
        }
        finally
        {
            await StopAsync(plugIn, gameContext).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Without a saved configuration nobody can clear the flag there, so the server doesn't wait for it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingConfigurationDoesNotBlockTheServerAsync()
    {
        var gameContext = await CreateSecondServerAsync().ConfigureAwait(false);
        var plugIn = CreatePlugIn();
        try
        {
            await RunStartupAsync(plugIn, gameContext).ConfigureAwait(false);

            Assert.That(gameContext.PlayerCount, Is.EqualTo(1));
        }
        finally
        {
            await StopAsync(plugIn, gameContext).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A second game server with presence rotation off must still spawn its bots once the first server clears ResetBots.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondServerWithPresenceRotationOffWaitsAndSpawnsAfterFirstServerResetsAsync()
    {
        var gameContext = await CreateSecondServerAsync().ConfigureAwait(false);
        await SaveResetFlagAsync(gameContext, true).ConfigureAwait(false);
        var plugIn = new BotFeaturePlugIn
        {
            Configuration = new BotConfiguration { Enabled = true, ResetBots = true, PresenceRotation = false, NumberOfAccounts = 2, MaxCharactersPerAccount = 1 },
        };
        try
        {
            await RunStartupAsync(plugIn, gameContext).ConfigureAwait(false);
            Assert.That(gameContext.PlayerCount, Is.Zero, "The second server must wait while ResetBots is pending.");

            await SaveResetFlagAsync(gameContext, false).ConfigureAwait(false);
            await RunStartupAsync(plugIn, gameContext).ConfigureAwait(false);

            Assert.That(gameContext.PlayerCount, Is.EqualTo(1), "Once reset finishes, the second server must spawn its bots even with PresenceRotation off.");
            Assert.That(plugIn.Configuration!.ResetBots, Is.False);
        }
        finally
        {
            await StopAsync(plugIn, gameContext).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// With <see cref="BotConfiguration.ResetBots"/> ticked, stopping and starting a <see cref="GameServer"/>
    /// through the Admin Panel (<see cref="GameServer.ShutdownAsync"/> then <see cref="GameServer.StartAsync()"/>)
    /// must delete the old bots and regenerate them instead of respawning the old bots unchanged.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminPanelStopAndStartGameServerCarriesOutRequestedResetAsync()
    {
        var persistence = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(persistence, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, false)
            .ConfigureAwait(false);

        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugIn<IFeaturePlugIn, BotFeaturePlugIn>();

        var cfg = new BotConfiguration
        {
            Enabled = true,
            PresenceRotation = false,
            StartAsFreshCharacters = false,
            NumberOfAccounts = 1,
            MaxCharactersPerAccount = 1,
        };

        GameServerDefinition def;
        using (var setup = persistence.CreateNewContext())
        {
            var gameConfig = (await setup.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            var defs = (await setup.GetAsync<GameServerDefinition>().ConfigureAwait(false)).OrderBy(d => d.ServerID).ToList();
            def = defs[0];
            def.Endpoints.Clear();
            foreach (var extra in defs.Skip(1))
            {
                await setup.DeleteAsync(extra).ConfigureAwait(false);
            }

            var plugInRow = gameConfig.PlugInConfigurations.FirstOrDefault(p => p.TypeId == typeof(BotFeaturePlugIn).GUID);
            if (plugInRow is null)
            {
                plugInRow = setup.CreateNew<PlugInConfiguration>();
                plugInRow.TypeId = typeof(BotFeaturePlugIn).GUID;
                gameConfig.PlugInConfigurations.Add(plugInRow);
            }

            plugInRow.IsActive = true;
            plugInRow.SetConfiguration(cfg, null);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var gameServer = new GameServer(
            def,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            new ConfigurationChangeMediator());

        try
        {
            await gameServer.StartAsync().ConfigureAwait(false);
            Assert.That(gameServer.ServerState, Is.EqualTo(ServerState.Started), "GameServer must start cleanly.");
            var gameContext = (GameContext)gameServer.Context;
            var botPlugIn = gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!;
            botPlugIn.Configuration = cfg;
            await RunStartupAsync(botPlugIn, gameContext).ConfigureAwait(false);

            var initialBots = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
            Assert.That(initialBots, Has.Count.EqualTo(1), "Initial startup pass must spawn 1 bot.");
            var oldBotId = initialBots[0].SelectedCharacter!.Id;

            // Tick ResetBots & StartAsFreshCharacters, then Stop & Start the GameServer from Admin Panel.
            cfg.ResetBots = true;
            cfg.StartAsFreshCharacters = true;
            await SaveResetFlagAsync(gameContext, true).ConfigureAwait(false);

            await gameServer.ShutdownAsync().ConfigureAwait(false);
            await gameServer.StartAsync().ConfigureAwait(false);
            await RunStartupAsync(botPlugIn, gameContext).ConfigureAwait(false);

            var afterBots = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
            Assert.That(afterBots, Has.Count.EqualTo(1), "Restarted GameServer must have 1 bot online.");
            Assert.That(cfg.ResetBots, Is.False, "ResetBots must clear after Stop + Start carries out the reset.");
            Assert.That(afterBots[0].SelectedCharacter!.Id, Is.Not.EqualTo(oldBotId), "Old bot must be deleted and regenerated, not respawned unchanged.");
        }
        finally
        {
            await gameServer.ShutdownAsync().ConfigureAwait(false);
            if (gameServer.Context is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Verifies AN point 3: when <see cref="BotFeaturePlugIn.StopForServerShutdownAsync"/> is called while
    /// <see cref="BotFeaturePlugIn.ExecuteTaskAsync"/> is still starting bots, the startup pass aborts and
    /// all bots spawned so far are stopped instead of staying orphaned online.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopForServerShutdown_WhileStartupIsInProgress_StopsBotsCleanlyAsync()
    {
        var persistence = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(persistence, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, false)
            .ConfigureAwait(false);

        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugIn<IFeaturePlugIn, BotFeaturePlugIn>();
        var cfg = new BotConfiguration
        {
            Enabled = true,
            PresenceRotation = false,
            StartAsFreshCharacters = false,
            NumberOfAccounts = 6,
            MaxCharactersPerAccount = 1,
        };

        GameServerDefinition def;
        using (var setup = persistence.CreateNewContext())
        {
            var gameConfig = (await setup.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            var defs = (await setup.GetAsync<GameServerDefinition>().ConfigureAwait(false)).OrderBy(d => d.ServerID).ToList();
            def = defs[0];
            def.Endpoints.Clear();
            foreach (var extra in defs.Skip(1))
            {
                await setup.DeleteAsync(extra).ConfigureAwait(false);
            }

            var plugInRow = gameConfig.PlugInConfigurations.FirstOrDefault(p => p.TypeId == typeof(BotFeaturePlugIn).GUID);
            if (plugInRow is null)
            {
                plugInRow = setup.CreateNew<PlugInConfiguration>();
                plugInRow.TypeId = typeof(BotFeaturePlugIn).GUID;
                gameConfig.PlugInConfigurations.Add(plugInRow);
            }

            plugInRow.IsActive = true;
            plugInRow.SetConfiguration(cfg, null);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var gameServer = new GameServer(
            def,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            new ConfigurationChangeMediator());

        try
        {
            await gameServer.StartAsync().ConfigureAwait(false);
            var gameContext = (GameContext)gameServer.Context;
            var botPlugIn = gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!;
            botPlugIn.Configuration = cfg;

            await botPlugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            botPlugIn.ForceStart();

            var startupTask = botPlugIn.ExecuteTaskAsync(gameContext).AsTask();
            var shutdownTask = botPlugIn.StopForServerShutdownAsync(gameContext).AsTask();
            await Task.WhenAll(startupTask, shutdownTask).ConfigureAwait(false);

            var remaining = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
            Assert.That(remaining, Is.Empty, "No bots may remain online after StopForServerShutdownAsync completes.");

            // Subsequent startup still succeeds cleanly.
            await RunStartupAsync(botPlugIn, gameContext).ConfigureAwait(false);
            var restarted = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
            Assert.That(restarted, Has.Count.EqualTo(6), "Bots must spawn cleanly on the next startup after interrupted shutdown.");
        }
        finally
        {
            await gameServer.ShutdownAsync().ConfigureAwait(false);
            if (gameServer.Context is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static BotFeaturePlugIn CreatePlugIn()
    {
        return new BotFeaturePlugIn
        {
            Configuration = new BotConfiguration { Enabled = true, ResetBots = true, NumberOfAccounts = 2, MaxCharactersPerAccount = 1 },
        };
    }

    /// <summary>
    /// Runs the startup pass of the server, without waiting for the time it is due.
    /// </summary>
    private static async ValueTask RunStartupAsync(BotFeaturePlugIn plugIn, GameContext gameContext)
    {
        await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
    }

    private static async ValueTask StopAsync(BotFeaturePlugIn plugIn, GameContext gameContext)
    {
        plugIn.Configuration!.Enabled = false;
        await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
    }

    private static async ValueTask SaveResetFlagAsync(IGameContext gameContext, bool isResetRequested)
    {
        using var context = gameContext.PersistenceContextProvider.CreateNewContext();
        var typeId = typeof(BotFeaturePlugIn).GUID;
        var entity = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).FirstOrDefault(c => c.TypeId == typeId);
        if (entity is null)
        {
            entity = context.CreateNew<PlugInConfiguration>();
            entity.TypeId = typeId;
            entity.IsActive = true;
        }

        entity.SetConfiguration(new BotConfiguration { ResetBots = isResetRequested }, null);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the second of two game servers, whose share is the second of the two bot accounts.
    /// </summary>
    private static async ValueTask<GameServerContext> CreateSecondServerAsync()
    {
        var template = GameContextTestHelper.CreateGameContext();
        var gameConfiguration = template.Configuration;
        var persistence = template.PersistenceContextProvider;

        GameServerDefinition? definition = null;
        using (var context = persistence.CreateNewContext())
        {
            for (byte id = 0; id < 2; id++)
            {
                definition = context.CreateNew<GameServerDefinition>();
                definition.ServerID = id;
                definition.GameConfiguration = gameConfiguration;
                definition.ServerConfiguration = context.CreateNew<GameServerConfiguration>();
                definition.ServerConfiguration.MaximumPlayers = 100;
            }

            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.HomeMap = gameConfiguration.Maps.First();
            for (var i = 1; i <= 2; i++)
            {
                var account = context.CreateNew<Account>();
                account.LoginName = BotGenerator.GetLoginName(i);
                account.IsBot = true;
                var character = context.CreateNew<Character>();
                character.Name = $"Bot{i}";
                character.CharacterClass = characterClass;
                account.Characters.Add(character);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var mapInitializer = new MapInitializer(gameConfiguration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameServerContext(
            definition!,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            persistence,
            mapInitializer,
            NullLoggerFactory.Instance,
            template.PlugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }
}
