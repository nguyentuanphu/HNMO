// <copyright file="Batch24WiringAlignmentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies Batch #24 startup wiring for ArenaBattleService and HostFeatureSwitches.SetFor.</summary>
[TestFixture]
internal sealed class Batch24WiringAlignmentTests : IIpAddressResolver
{
    /// <summary>RealmServices.AddRealm registers a singleton ArenaBattleService backed by IHnmoStateStore.</summary>
    [Test]
    public void AddRealmRegistersArenaBattleServiceSingleton()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var config = new ConfigurationBuilder().Build();
        var options = new StartupOptions(["-demo"], _ => null);

        services.AddRealm(new RealmProfile("arena"), ["-demo"], options, config, new HostExtensions());

        using var provider = services.BuildServiceProvider();
        var first = provider.GetService<ArenaBattleService>();
        var second = provider.GetService<ArenaBattleService>();

        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.SameAs(first));
    }

    /// <summary>GameServerFactory.Create attaches ArenaBattleService to ArenaTeamRulesPlugIn and calls HostFeatureSwitches.SetFor.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerFactoryWiresArenaBattleServiceAndPlanFeatureSwitchesAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });

        var rules = new ArenaTeamRulesPlugIn();
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(rules);

        var arenaService = new ArenaBattleService(new NullStateStore(), "b24-arena.json");
        var customSwitches = new HostFeatureSwitches { GuildWar = false, ItemMarket = false };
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
            new CustomHostSettings(customSwitches),
            NullLoggerFactory.Instance,
            RealmKind.Arena,
            arenaBattleService: arenaService);

        var definition = new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(),
            ServerID = 20,
            Description = "ArenaTest",
            ExperienceRate = 1,
            GameConfiguration = world.Configuration,
            ServerConfiguration = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 },
        };

        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            Assert.That(rules.BattleService, Is.SameAs(arenaService));
            var applied = HostFeatureSwitches.GetFor(server.Context);
            Assert.That(applied.GuildWar, Is.False);
            Assert.That(applied.ItemMarket, Is.False);
            Assert.That(applied.CastleSiege, Is.True);
        }
    }

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);

    private sealed class CustomHostSettings(IPlanFeatureSwitches switches) : IServerHostSettings
    {
        public IPlanFeatureSwitches? PlanFeatureSwitches => switches;
    }

    private sealed class NullStateStore : IHnmoStateStore
    {
        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
            => update(null);
    }
}
