// <copyright file="Batch58StaffPermissionsStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies <see cref="GameServerFactory"/> wires <see cref="GmPermissionStore"/> into <see cref="GameContext.GmGiftGate"/>.</summary>
[TestFixture]
internal sealed class Batch58StaffPermissionsStartupTests : IIpAddressResolver
{
    /// <summary>Creating a game server with a <see cref="GmPermissionStore"/> wires <see cref="GameContext.GmGiftGate"/> automatically.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerFactoryWiresGmPermissionStoreIntoGameContextAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });

        var permStore = new GmPermissionStore();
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
            RealmKind.SeasonSix,
            gmPermissionStore: permStore);

        var definition = new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(),
            ServerID = 6,
            Description = "Six",
            ExperienceRate = 1,
            GameConfiguration = world.Configuration,
            ServerConfiguration = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 },
        };
        definition.Endpoints.Add(new Model.GameServerEndpoint
        {
            Id = Guid.NewGuid(),
            NetworkPort = 0,
            AlternativePublishedPort = 4714,
            Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 },
        });

        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            var gameContext = (GameContext)server.Context;
            Assert.That(gameContext.GmGiftGate, Is.Not.Null);
        }
    }

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);
}
