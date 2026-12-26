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
