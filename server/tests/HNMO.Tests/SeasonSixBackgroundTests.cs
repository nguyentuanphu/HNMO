// <copyright file="SeasonSixBackgroundTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net.Sockets;
using System.Threading;
using HNMO.ChatServer;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Failing-first TDD tests for S6.3 background mode when <see cref="HostSettings.SeasonSixEnabled"/> is false:
/// game ports and S6 ConnectServer server registration are suppressed while AdminPanel &amp; services remain active.
/// </summary>
[TestFixture]
public sealed class SeasonSixBackgroundTests
{
    [Test]
    public void IsCurrentSeasonPlayableReturnsFalseOnlyForPrimaryBackgroundMode()
    {
        var s6Enabled = new HostSettings { SeasonSixEnabled = true };
        var s9Only = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true };
        var classicOnly = new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true };

        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(s6Enabled, HnmoSeasonInstance.SeasonSix), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(s9Only, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(s9Only, HnmoSeasonInstance.SeasonNine), Is.True);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(classicOnly, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(classicOnly, HnmoSeasonInstance.Classic), Is.True);
        });
    }

    [Test]
    public async Task ConnectServerHoldsZeroS6ServersAndS6GamePortRefusesConnectionsInBackgroundModeAsync()
    {
        var connectPort = FreePort();
        var s6GamePort = FreePort();
        Assert.Multiple(() =>
        {
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true }, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true }, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true }, HnmoSeasonInstance.SeasonNine), Is.True);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true }, HnmoSeasonInstance.Classic), Is.True);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(new HostSettings { SeasonSixEnabled = true }, HnmoSeasonInstance.SeasonSix), Is.True);
        });

        var persistence = new InMemoryPersistenceContextProvider();
        using (var init = persistence.CreateNewContext())
        {
            var client = init.CreateNew<GameClientDefinition>();
            client.Season = 6;
            client.Episode = 3;
            client.Version = new byte[] { 1, 0, 4, 0, 0 };
            client.Serial = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

            var csDef = init.CreateNew<ConnectServerDefinition>();
            csDef.InitializeDefaults();
            csDef.Id = Guid.NewGuid();
            csDef.ServerId = 0;
            csDef.Description = "Shared ConnectServer";
            csDef.Client = client;
            csDef.ClientListenerPort = connectPort;

            var gsCfg = init.CreateNew<GameServerConfiguration>();
            gsCfg.MaximumPlayers = 50;
            var gCfg = init.CreateNew<GameConfiguration>();
            var ep = init.CreateNew<GameServerEndpoint>();
            ep.NetworkPort = s6GamePort;
            ep.Client = client;
            var gsDef = init.CreateNew<GameServerDefinition>();
            gsDef.ServerID = 0;
            gsDef.Description = "S6.3 GameServer";
            gsDef.ServerConfiguration = gsCfg;
            gsDef.GameConfiguration = gCfg;
            gsDef.Endpoints.Add(ep);
            await init.SaveChangesAsync().ConfigureAwait(false);
        }

        var servers = new List<IManageableServer>();
        var gameServers = new Dictionary<int, IGameServer>();
        var plugIns = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var setupService = new SetupService(persistence, plugIns);
        var connectServerContainer = new ConnectServerContainer(
            servers,
            persistence,
            NullLogger<ConnectServerContainer>.Instance,
            new ConnectServerFactory(new NullLoggerFactory()),
            setupService);
        using var gameServerContainer = new GameServerContainer(
            new NullLoggerFactory(),
            servers,
            gameServers,
            persistence,
            connectServerContainer,
            Mock.Of<IGuildServer>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            Mock.Of<IIpAddressResolver>(),
            plugIns,
            setupService,
            Mock.Of<IConfigurationChangeMediator>(),
            Array.Empty<IGameEventListener>());
        using var chatServer = new ChatServer(Mock.Of<IIpAddressResolver>(), new NullLoggerFactory(), plugIns);
        var chatServerContainer = new ChatServerContainer(chatServer, persistence, setupService, NullLogger<ChatServerContainer>.Instance);

        bool BackgroundOnly() => Program.ShouldStartGameServersForCurrentSeason(
            new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true },
            HnmoSeasonInstance.SeasonSix);

        gameServerContainer.ShouldStartGameServersOverride = BackgroundOnly;
        chatServerContainer.ShouldStartGameServersOverride = BackgroundOnly;

        try
        {
            await connectServerContainer.RestartAllAsync(false).ConfigureAwait(false);
            await gameServerContainer.RestartAllAsync(false).ConfigureAwait(false);
            await chatServerContainer.RestartAllAsync(false).ConfigureAwait(false);
            await gameServerContainer.InitializeGameServerAsync(0).ConfigureAwait(false);

            var connectServers = connectServerContainer.ToList();
            var csImpl = connectServers.SingleOrDefault() as HNMO.ConnectServer.IConnectServer;
            var connectReachable = await CanConnectAsync(connectPort).ConfigureAwait(false);
            var gameReachable = await CanConnectAsync(s6GamePort).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(connectServers, Has.Count.EqualTo(1), "Shared ConnectServer must stay running when S6 is in background mode.");
                Assert.That(csImpl, Is.Not.Null);
                Assert.That(csImpl!.ConnectInfos, Is.Empty, "ConnectServer must register 0 S6 GameServers.");
                Assert.That(gameServers, Is.Empty, "S6 GameServerContainer must initialize 0 GameServers in background mode.");
                Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped), "S6 ChatServer must remain closed.");
                Assert.That(connectReachable, Is.True, "Shared ConnectServer TCP listener must accept connections.");
                Assert.That(gameReachable, Is.False, "S6 GameServer TCP port must refuse connections.");
            });
        }
        finally
        {
            await chatServerContainer.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await gameServerContainer.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await connectServerContainer.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        return ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task<bool> CanConnectAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
