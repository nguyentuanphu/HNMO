// <copyright file="Batch57FollowUpMarketStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>End-to-end started-server tests proving Item Market recovery settles unclear purchases strictly from durable receipts across restarts.</summary>
[TestFixture]
internal sealed class Batch57FollowUpMarketStartupTests : IIpAddressResolver
{
    /// <summary>Committed-but-response-lost purchase settles once across a real GameServer restart: buyer gets item once and seller gets coins once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartedServerRecoversConfirmedUnclearPurchaseOnceAcrossRestartAsync()
    {
        var world = CreateWorld(out var swordDef);
        var stateStore = new JsonStateStore();
        const string fileName = "market-fu-confirmed.json";
        var marketCfg = new MarketConfiguration
        {
            FileName = fileName,
            AllowWCoinC = true,
            FeePercent = 10,
            AccessFee = 0,
            BuyerAccessFee = 0,
            ListingZenFee = 0,
            SafeZoneOnly = false,
        };

        var sellerAccount = await SeedAccountAsync(world, "MarketSeller", wcoinC: 0).ConfigureAwait(false);
        var buyerAccount = await SeedAccountAsync(world, "MarketBuyer", wcoinC: 500).ConfigureAwait(false);

        // Server 1: seller lists item; buyer commits purchase via real AssetOperation, then response is lost (Unknown).
        var server1 = this.CreateServer(world, stateStore, new MarketPlugIn { Configuration = marketCfg, StateStore = stateStore });
        string listingId;
        await using (server1.ConfigureAwait(false))
        {
            await server1.StartAsync().ConfigureAwait(false);
            var market1 = MarketPlugIn.Find(server1.Context)!;

            var seller = await EnterAccountAsync(server1.Context, world, sellerAccount, "SellerChar").ConfigureAwait(false);
            var buyer = await EnterAccountAsync(server1.Context, world, buyerAccount, "BuyerChar").ConfigureAwait(false);
            try
            {
                var sword = seller.PersistenceContext.CreateNew<Model.Item>();
                sword.Definition = swordDef;
                sword.Durability = swordDef.Durability;
                Assert.That(await seller.Inventory!.AddItemAsync(sword).ConfigureAwait(false), Is.True);
                Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

                var (listed, listErr) = await market1.CreateListingAtSlotAsync(seller, sword.ItemSlot, "WCoinC", 100).ConfigureAwait(false);
                Assert.That(listed, Is.True, listErr);
                listingId = stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!.Listings.Single().Id;

                // Force buyer's bag full so the purchased item must wait in PendingDeliveries, then commit via real AssetOperation and simulate lost response.
                while (true)
                {
                    var filler = buyer.PersistenceContext.CreateNew<Model.Item>();
                    filler.Definition = swordDef;
                    filler.Durability = 1;
                    if (!await buyer.Inventory!.AddItemAsync(filler).ConfigureAwait(false))
                    {
                        await buyer.PersistenceContext.DeleteAsync(filler).ConfigureAwait(false);
                        break;
                    }
                }

                market1.SavePlayerWithOutcome = async (p, refId) =>
                {
                    var request = new AssetOperationRequest
                    {
                        OperationId = MarketPlugIn.ToOperationId(refId),
                        AccountId = p.Account!.GetId(),
                        Kind = "MarketOp",
                        PayloadHash = refId,
                        Source = SeasonRegistry.ToFeatureSeasonKey(p.GameContext.Realm),
                        Detail = refId,
                    };
                    var status = await p.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
                    Assert.That(status, Is.EqualTo(AssetCommitStatus.Committed));
                    return MarketSaveOutcome.Unknown;
                };

                var (bought, buyErr) = await market1.BuyListingAsync(buyer, listingId).ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(bought, Is.False);
                    Assert.That(buyErr, Is.EqualTo("paymentPending"));
                    Assert.That(buyer.Account!.WCoinC, Is.EqualTo(400));
                    Assert.That(stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!.PendingPurchases, Has.Count.EqualTo(1));
                });
            }
            finally
            {
                await buyer.DisposeAsync().ConfigureAwait(false);
                await seller.DisposeAsync().ConfigureAwait(false);
            }
        }

        // Server 2 (simulated restart): ZERO custom hooks — relies 100% on GameServerFactory wiring + GameServer.StartAsync recovery!
        var server2 = this.CreateServer(world, stateStore, new MarketPlugIn { Configuration = marketCfg });
        await using (server2.ConfigureAwait(false))
        {
            await server2.StartAsync().ConfigureAwait(false);

            var market2 = MarketPlugIn.Find(server2.Context)!;
            var recoveredState = stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!;
            Assert.Multiple(() =>
            {
                Assert.That(recoveredState.PendingPurchases, Is.Empty, "Startup recovery must settle confirmed purchase from durable AssetOperation receipt.");
                Assert.That(recoveredState.Listings, Is.Empty);
                Assert.That(recoveredState.PendingDeliveries, Has.Count.EqualTo(1));
                Assert.That(recoveredState.PendingDeliveries[0].RecipientLogin, Is.EqualTo("MarketBuyer"));
                Assert.That(recoveredState.PendingCoinPayouts, Has.Count.EqualTo(1));
                Assert.That(recoveredState.PendingCoinPayouts[0].Granted, Is.True, "Startup recovery must grant seller coin payout durably.");
                Assert.That(recoveredState.PendingCoinPayouts[0].Amount, Is.EqualTo(90));
            });

            // Seller logs in -> Player.EnterWorldAsync triggers RecoverForPlayerAsync -> ApplyCoinGrantsAsync gives 90 WCoinC once.
            var seller2 = await EnterAccountAsync(server2.Context, world, sellerAccount, "SellerChar").ConfigureAwait(false);
            var buyer2 = await EnterAccountAsync(server2.Context, world, buyerAccount, "BuyerChar").ConfigureAwait(false);
            try
            {
                // Free 1 slot for buyer and claim delivery.
                var firstItem = buyer2.Inventory!.Items.First(i => i.ItemSlot >= StorageLayout.Inventory.SingleSlotCount);
                await buyer2.Inventory.RemoveItemAsync(firstItem).ConfigureAwait(false);
                var (claimed, delivered, frozen, claimErr) = await market2.ClaimDeliveriesAsync(buyer2).ConfigureAwait(false);

                // Re-running maintenance and login recovery must be a complete no-op.
                await market2.RunMaintenanceAsync(server2.Context, server2.Context.Clock.UtcNow).ConfigureAwait(false);
                await MarketPlugIn.RecoverForPlayerAsync(seller2).ConfigureAwait(false);
                await MarketPlugIn.RecoverForPlayerAsync(buyer2).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(claimed, Is.True, claimErr);
                    Assert.That(delivered, Is.EqualTo(1));
                    Assert.That(frozen, Is.Zero);
                    Assert.That(buyer2.Account!.WCoinC, Is.EqualTo(400), "Buyer paid 100 WCoinC exactly once.");
                    Assert.That(seller2.Account!.WCoinC, Is.EqualTo(90), "Seller received 90 net WCoinC exactly once.");
                    Assert.That(stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!.PendingDeliveries, Is.Empty);
                });
            }
            finally
            {
                await buyer2.DisposeAsync().ConfigureAwait(false);
                await seller2.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Uncommitted unclear purchase is restored cleanly to Active on restart; buyer keeps coins and seller receives no payout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartedServerRestoresAbsentUnclearPurchaseOnRestartAsync()
    {
        var world = CreateWorld(out var swordDef);
        var stateStore = new JsonStateStore();
        const string fileName = "market-fu-absent.json";
        var marketCfg = new MarketConfiguration
        {
            FileName = fileName,
            AllowWCoinC = true,
            FeePercent = 10,
            AccessFee = 0,
            BuyerAccessFee = 0,
            ListingZenFee = 0,
            SafeZoneOnly = false,
        };

        var sellerAccount = await SeedAccountAsync(world, "AbsentSeller", wcoinC: 0).ConfigureAwait(false);
        var buyerAccount = await SeedAccountAsync(world, "AbsentBuyer", wcoinC: 500).ConfigureAwait(false);

        var server1 = this.CreateServer(world, stateStore, new MarketPlugIn { Configuration = marketCfg, StateStore = stateStore });
        await using (server1.ConfigureAwait(false))
        {
            await server1.StartAsync().ConfigureAwait(false);
            var market1 = MarketPlugIn.Find(server1.Context)!;
            var seller = await EnterAccountAsync(server1.Context, world, sellerAccount, "AbsSeller").ConfigureAwait(false);
            var buyer = await EnterAccountAsync(server1.Context, world, buyerAccount, "AbsBuyer").ConfigureAwait(false);
            try
            {
                var sword = seller.PersistenceContext.CreateNew<Model.Item>();
                sword.Definition = swordDef;
                sword.Durability = swordDef.Durability;
                Assert.That(await seller.Inventory!.AddItemAsync(sword).ConfigureAwait(false), Is.True);
                Assert.That(await market1.CreateListingAtSlotAsync(seller, sword.ItemSlot, "WCoinC", 100).ConfigureAwait(false) is (true, _), Is.True);
                var listingId = stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!.Listings.Single().Id;

                // Simulate response lost when NO AssetOperation was committed.
                market1.SavePlayerWithOutcome = (_, _) => ValueTask.FromResult(MarketSaveOutcome.Unknown);
                var (bought, buyErr) = await market1.BuyListingAsync(buyer, listingId).ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(bought, Is.False);
                    Assert.That(buyErr, Is.EqualTo("paymentPending"));
                    Assert.That(stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!.PendingPurchases, Has.Count.EqualTo(1));
                });
            }
            finally
            {
                await buyer.DisposeAsync().ConfigureAwait(false);
                await seller.DisposeAsync().ConfigureAwait(false);
            }
        }

        // Restart with ZERO custom hooks -> fresh context finds no receipt -> listing restored Active, zero delivery/payout!
        var server2 = this.CreateServer(world, stateStore, new MarketPlugIn { Configuration = marketCfg });
        await using (server2.ConfigureAwait(false))
        {
            await server2.StartAsync().ConfigureAwait(false);
            var state = stateStore.Read<MarketPlugIn.MarketState>(fileName, MarketPlugIn.SectionKey)!;
            Assert.Multiple(() =>
            {
                Assert.That(state.PendingPurchases, Is.Empty);
                Assert.That(state.Listings, Has.Count.EqualTo(1));
                Assert.That(state.Listings[0].Status, Is.EqualTo(MarketListingStatus.Active));
                Assert.That(state.PendingDeliveries, Is.Empty);
                Assert.That(state.PendingCoinPayouts, Is.Empty);
            });
        }
    }

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);

    private static PlayerWorld CreateWorld(out Model.ItemDefinition swordDef)
    {
        var world = new PlayerWorld();
        world.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        world.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = HNMO.DataModel.Configuration.Items.ItemStatProfile.DefaultName });
        swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 1, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(swordDef);
        return world;
    }

    private static async ValueTask<Model.Account> SeedAccountAsync(PlayerWorld world, string login, int wcoinC)
    {
        var template = world.Character(125, 125);
        if (!world.Configuration.Maps.Contains(template.CurrentMap!))
        {
            world.Configuration.Maps.Add(template.CurrentMap!);
        }

        if (!world.Configuration.CharacterClasses.Contains(template.CharacterClass!))
        {
            world.Configuration.CharacterClasses.Add(template.CharacterClass!);
        }

        using var ctx = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var account = ctx.CreateNew<Model.Account>();
        account.LoginName = login;
        account.WCoinC = wcoinC;
        account.LanguageIsoCode = "en";
        var character = ctx.CreateNew<Model.Character>();
        character.Name = login + "Char";
        character.CurrentMap = template.CurrentMap;
        character.CharacterClass = template.CharacterClass;
        character.PositionX = 125;
        character.PositionY = 125;
        character.Inventory = ctx.CreateNew<Model.ItemStorage>();
        foreach (var attr in template.Attributes)
        {
            character.Attributes.Add(new Model.StatAttribute(attr.Definition!, attr.Value) { Id = Guid.NewGuid() });
        }

        account.Characters.Add(character);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return account;
    }

    private static async ValueTask<Player> EnterAccountAsync(IGameContext gameContext, PlayerWorld world, Model.Account seeded, string charName)
    {
        var views = new PlayerViews();
        var player = new Player(gameContext, views);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        var account = (await player.PersistenceContext.GetAccountByLoginNameAsync(seeded.LoginName).ConfigureAwait(false))!;
        var character = account.Characters.First();
        character.Name = charName;
        player.Account = account;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);

        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        return player;
    }

    private HNMO.GameServer.GameServer CreateServer(PlayerWorld world, IHnmoStateStore stateStore, MarketPlugIn marketPlugIn)
    {
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
        plugIns.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(marketPlugIn);
        var others = OtherServers.Create();
        var registrations = new GameServerRegistrations(NullLoggerFactory.Instance);
        var gameServers = new Dictionary<int, IGameServer>();
        var factory = new GameServerFactory(
            others.Guilds,
            others.Events,
            others.Logins,
            others.Friends,
            world.PersistenceContextProvider,
            plugIns,
            registrations,
            this,
            new HNMO.GameServer.InProcessMapHostLocator(gameServers),
            new FakeHostSettings(),
            NullLoggerFactory.Instance,
            RealmKind.SeasonSix,
            stateStore: stateStore);

        var serverConfig = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 };
        foreach (var map in world.Configuration.Maps)
        {
            serverConfig.Maps.Add(map);
        }

        var definition = new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(),
            ServerID = 6,
            Description = "Six",
            ExperienceRate = 1,
            GameConfiguration = world.Configuration,
            ServerConfiguration = serverConfig,
        };
        definition.Endpoints.Add(new Model.GameServerEndpoint
        {
            Id = Guid.NewGuid(),
            NetworkPort = 0,
            AlternativePublishedPort = 4713,
            Client = new Model.GameClientDefinition { Id = Guid.NewGuid(), Season = 6, Episode = 3 },
        });
        return (HNMO.GameServer.GameServer)factory.Create(definition);
    }

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = mutator(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }
}
