// <copyright file="LoginTestSetup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Creates the game server context for the tests of the login, with mocks for the other servers.
/// </summary>
internal static class LoginTestSetup
{
    /// <summary>
    /// Creates a persistence context provider whose player contexts are the given one.
    /// </summary>
    /// <param name="playerContext">The player context.</param>
    /// <returns>The persistence context provider.</returns>
    public static IPersistenceContextProvider CreatePersistence(IPlayerContext playerContext)
    {
        var persistence = new Mock<IPersistenceContextProvider> { DefaultValue = DefaultValue.Mock };
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext);
        return persistence.Object;
    }

    /// <summary>
    /// Creates a game server context with one map. It has to be disposed, which stops its timers.
    /// </summary>
    /// <param name="persistence">The persistence context provider.</param>
    /// <param name="loginServer">The login server.</param>
    /// <param name="eventPublisher">The event publisher; a mock, when it's <c>null</c>.</param>
    /// <param name="maximumPlayers">The maximum players of the game server.</param>
    /// <param name="serverId">The id of the game server; game servers of one program share the login server.</param>
    /// <param name="gameConfiguration">The game configuration; a new one with one map, when it's <c>null</c>.</param>
    /// <param name="plugInConfigurations">Optional plug-in configurations for the context.</param>
    /// <returns>The game server context.</returns>
    public static GameServerContext CreateGameServerContext(IPersistenceContextProvider persistence, ILoginServer loginServer, IEventPublisher? eventPublisher = null, short maximumPlayers = 10, byte serverId = 0, GameConfiguration? gameConfiguration = null, IEnumerable<PlugInConfiguration>? plugInConfigurations = null)
    {
        if (gameConfiguration is null)
        {
            gameConfiguration = new Persistence.BasicModel.GameConfiguration();
            gameConfiguration.Maps.Add(new Persistence.BasicModel.GameMapDefinition { TerrainData = new byte[ushort.MaxValue + 3] });
        }

        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameServerContext = new GameServerContext(
            new Persistence.BasicModel.GameServerDefinition
            {
                ServerID = serverId,
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = maximumPlayers },
            },
            new Mock<IGuildServer>().Object,
            eventPublisher ?? new Mock<IEventPublisher>().Object,
            loginServer,
            new Mock<IFriendServer>().Object,
            persistence,
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager(new List<PlugInConfiguration>(plugInConfigurations ?? []), NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServerContext.PlugInManager;
        mapInitializer.PathFinderPool = gameServerContext.PathFinderPool;
        return gameServerContext;
    }
}
