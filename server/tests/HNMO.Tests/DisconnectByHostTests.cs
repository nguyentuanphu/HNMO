// <copyright file="DisconnectByHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests the disconnect of a player by the host or a game master.
/// </summary>
[TestFixture]
public class DisconnectByHostTests
{
    /// <summary>
    /// The client is sent back to the server selection before the connection ends: otherwise it takes the end for a lost
    /// connection and logs in again by itself.
    /// </summary>
    /// <param name="byAccount">Whether the account name is given instead of the character name.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ClientGoesBackToTheServerSelectionAsync(bool byAccount)
    {
        using var server = CreateServer();
        var player = await CreateOnlinePlayerAsync(server).ConfigureAwait(false);
        player.Account!.LoginName = "host-kick";
        var connectedAtLogout = false;
        Mock.Get(player.ViewPlugIns.GetPlugIn<ILogoutPlugIn>()!)
            .Setup(p => p.LogoutAsync(LogoutType.BackToServerSelection))
            .Callback(() => connectedAtLogout = player.PlayerState.CurrentState != PlayerState.Disconnected && player.PlayerState.CurrentState != PlayerState.Finished)
            .Returns(ValueTask.CompletedTask);

        var found = byAccount
            ? await server.DisconnectAccountAsync("host-kick").ConfigureAwait(false)
            : await server.DisconnectPlayerAsync("Kicked").ConfigureAwait(false);

        Assert.That(found, Is.True);
        Assert.That(connectedAtLogout, Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).Or.EqualTo(PlayerState.Disconnected));
    }

    /// <summary>
    /// A client which can't be reached is disconnected all the same.
    /// </summary>
    [Test]
    public async Task FailingNoticeDoesNotPreventTheDisconnectAsync()
    {
        using var server = CreateServer();
        var player = await CreateOnlinePlayerAsync(server).ConfigureAwait(false);
        Mock.Get(player.ViewPlugIns.GetPlugIn<ILogoutPlugIn>()!)
            .Setup(p => p.LogoutAsync(It.IsAny<LogoutType>()))
            .Throws(new InvalidOperationException("closed"));

        Assert.That(await server.DisconnectPlayerAsync("Kicked").ConfigureAwait(false), Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).Or.EqualTo(PlayerState.Disconnected));
    }

    private static async ValueTask<Player> CreateOnlinePlayerAsync(GameServer server)
    {
        var player = new TestPlayer(server.Context);
        await server.Context.AddPlayerAsync(player).ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(server.Context);
        character.Name = "Kicked";
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        return player;
    }

    private static GameServer CreateServer()
    {
        var map = new BasicModel.GameMapDefinition
        {
            Number = 0,
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        var gameConfiguration = new BasicModel.GameConfiguration
        {
            RecoveryInterval = int.MaxValue,
            ItemDropDuration = TimeSpan.FromMinutes(1),
        };
        gameConfiguration.Maps.Add(map);

        var serverConfiguration = new BasicModel.GameServerConfiguration();
        serverConfiguration.Maps.Add(map);

        return new GameServer(
            new BasicModel.GameServerDefinition
            {
                ServerID = 1,
                GameConfiguration = gameConfiguration,
                ServerConfiguration = serverConfiguration,
            },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new InMemoryPersistenceContextProvider(),
            new Mock<IFriendServer>().Object,
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            new ConfigurationChangeMediator());
    }

    private sealed class TestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
