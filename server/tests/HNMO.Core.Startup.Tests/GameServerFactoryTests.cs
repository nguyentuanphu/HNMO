// <copyright file="GameServerFactoryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using HNMO.GameLogic;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for <see cref="GameServerFactory"/>.</summary>
[TestFixture]
internal sealed class GameServerFactoryTests : IIpAddressResolver
{
    /// <summary>A server which is made this way listens at its ports, and the connect servers get to know it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });
        var others = OtherServers.Create();
        var registrations = new GameServerRegistrations(NullLoggerFactory.Instance);
        var gameServers = new Dictionary<int, IGameServer>();
        var factory = new GameServerFactory(
            others.Guilds,
            others.Events,
            others.Logins,
            others.Friends,
            world.PersistenceContextProvider,
            world.PlugInManager,
            registrations,
            this,
            new HNMO.GameServer.InProcessMapHostLocator(gameServers),
            new FakeHostSettings(),
            NullLoggerFactory.Instance,
            RealmKind.SeasonNine);
        var definition = new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(), ServerID = 6, Description = "Six", ExperienceRate = 1, GameConfiguration = world.Configuration, ServerConfiguration = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 },
        };
        definition.Endpoints.Add(new Model.GameServerEndpoint { Id = Guid.NewGuid(), NetworkPort = 0, AlternativePublishedPort = 4711, Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 } });
        definition.Endpoints.Add(new Model.GameServerEndpoint { Id = Guid.NewGuid(), NetworkPort = 0, AlternativePublishedPort = 4712, Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 106, Episode = 3 } });
        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            Assert.That((server.Id, server.Description, server.ServerState, server.Context.Realm), Is.EqualTo(((byte)6, "Six", ServerState.Stopped, RealmKind.SeasonNine)));
            Assert.That(server.Context.MapHostLocator, Is.Not.Null);
            await server.StartAsync().ConfigureAwait(false);
            Assert.That(server.ServerState, Is.EqualTo(ServerState.Started));
            foreach (var (endpoint, port) in definition.Endpoints.Zip([4711, 4712]))
            {
                var ports = new List<int>();
                registrations.Get(endpoint.Client).AddObserver(new Observer(ports));
                Assert.That(ports, Is.EqualTo(new[] { port }));
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);

    private sealed class Observer(List<int> ports) : IGameServerStateObserver
    {
        public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint) => ports.Add(publicEndPoint.Port);

        public void UnregisterGameServer(ushort gameServerId)
        {
        }

        public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
        {
        }
    }
}
