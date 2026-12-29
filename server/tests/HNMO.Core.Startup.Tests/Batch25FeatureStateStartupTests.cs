// <copyright file="Batch25FeatureStateStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Integration tests verifying realm startup wires 1.0.9 feature-state loaders into active plug-ins.</summary>
[TestFixture]
internal sealed class Batch25FeatureStateStartupTests : IIpAddressResolver
{
    /// <summary>A server created via <see cref="GameServerFactory"/> wires <see cref="HnmoFeatureStateCache"/> into its active <see cref="MultiVaultPlugIn"/> and <see cref="AccountSafetyPlugIn"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerFactoryWires109FeatureStateCacheIntoActivePlugInsAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });

        var stateStore = new TestStateStore();
        var multiVault = new MultiVaultPlugIn
        {
            Configuration = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 },
            StateStore = stateStore,
        };
        var accountSafety = new AccountSafetyPlugIn
        {
            Configuration = new AccountSafetyConfiguration { ItemLockEnabled = true },
            StateStore = stateStore,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(multiVault);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(accountSafety);

        var cache = new HnmoFeatureStateCache();
        cache.SetFeatureRows(
            MultiVaultPlugIn.SectionKey,
            [new KeyValuePair<string, string>("LegacyUser", """{ "activeVaultIndex": 1, "purchasedExtraVaults": 2 }""")]);
        cache.SetFeatureRows(
            AccountSafetyPlugIn.FeatureStateAccountKey,
            [new KeyValuePair<string, string>("LegacyUser", """{ "lockedItems": [ { "storage": "inventory", "slot": 12 } ] }""")]);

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
            featureStateCache: cache);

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
            AlternativePublishedPort = 4711,
            Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 },
        });

        var server = (HNMO.GameServer.GameServer)factory.Create(definition);
        await using (server.ConfigureAwait(false))
        {
            await server.StartAsync().ConfigureAwait(false);

            var (player, _) = await world.EnterAsync().ConfigureAwait(false);
            try
            {
                player.Account!.LoginName = "legacyuser";

                var activeVault = MultiVaultPlugIn.Find(server.Context);
                var activeSafety = AccountSafetyPlugIn.Find(server.Context);
                Assert.Multiple(() =>
                {
                    Assert.That(activeVault, Is.SameAs(multiVault));
                    Assert.That(activeSafety, Is.SameAs(accountSafety));
                    Assert.That(activeVault!.FeatureStatePayloadLoader, Is.Not.Null);
                    Assert.That(activeSafety!.FeatureStatePayloadLoader, Is.Not.Null);
                    Assert.That(activeVault.GetUnlockedCount(player), Is.EqualTo(4), "2 default + 2 from 1.0.9 multiVault.account row.");
                    Assert.That(activeSafety.IsItemLocked(player, "inventory", 12), Is.True, "Item lock from 1.0.9 accountSafety.account row must load natively.");
                });
            }
            finally
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Explicitly assigned loaders are preserved and empty connection strings return 0 cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CachePreservesExplicitLoadersAndHandlesEmptyConnectionStringAsync()
    {
        var cache = new HnmoFeatureStateCache();
        Assert.That(await cache.LoadFromDatabaseAsync(string.Empty, NullLogger.Instance).ConfigureAwait(false), Is.EqualTo(0));

        var plugIns = new PlayerWorld().PlugInManager;
        Func<string, string?> customLoader = _ => """{ "purchasedExtraVaults": 1 }""";
        var mv = new MultiVaultPlugIn { FeatureStatePayloadLoader = customLoader };
        plugIns.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(mv);

        cache.WirePlugIns(plugIns);
        Assert.That(mv.FeatureStatePayloadLoader, Is.SameAs(customLoader));
    }

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);

    private sealed class TestStateStore : IHnmoStateStore
    {
        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
            => mutator(null);
    }
}
