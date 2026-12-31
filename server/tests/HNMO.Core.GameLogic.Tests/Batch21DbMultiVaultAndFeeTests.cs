// <copyright file="Batch21DbMultiVaultAndFeeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies DB-backed multi-page vault <see cref="ItemStorage"/> crash safety and Market seller/buyer access fee parity.</summary>
[TestFixture]
internal sealed class Batch21DbMultiVaultAndFeeTests
{
    /// <summary>UnconfirmedPages is written before the DB commit and cleared right after; zero items are written to the sidecar store.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiVaultRecordsUnconfirmedPagesBeforeDbCommitAndClearsAfterAsync()
    {
        var world = new PlayerWorld();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var store = new ControlledStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "unconfuser";
            player.OpenVault();
            var originalStorage = player.Account.Vault!;
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = itemDef;
            item.Level = 5;
            item.Durability = 15;
            originalStorage.Items.Add(item);

            HashSet<int>? seenDuringSave = null;
            Dictionary<int, Guid>? idsDuringSave = null;
            SetPersistenceStore(player, () =>
            {
                var snap = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["unconfuser"];
                seenDuringSave = [.. snap.UnconfirmedPages];
                idsDuringSave = new Dictionary<int, Guid>(snap.StorageIds);
                return ValueTask.FromResult<bool?>(true);
            });

            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);

            var after = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["unconfuser"];
            Assert.Multiple(() =>
            {
                Assert.That(seenDuringSave, Is.EquivalentTo(new[] { 0, 1 }));
                Assert.That(idsDuringSave, Has.Count.EqualTo(2));
                Assert.That(idsDuringSave![0], Is.EqualTo(originalStorage.GetId()));
                Assert.That(after.UnconfirmedPages, Is.Empty);
                Assert.That(after.ActivePage, Is.EqualTo(1));
                Assert.That(after.Pages, Is.Empty);
                Assert.That(player.Account.Vault, Is.Not.SameAs(originalStorage));
                Assert.That(originalStorage.Items.Single(), Is.SameAs(item), "Original Item instance stays untouched in its DB ItemStorage row.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>An IOException when writing vault metadata before OR after the DB commit never loses or duplicates any item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiVaultSurvivesPreAndPostCommitStateStoreIoExceptionsAsync()
    {
        var world = new PlayerWorld();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var store = new ControlledStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "iouser";
            player.OpenVault();
            var page0 = player.Account.Vault!;
            var item0 = player.PersistenceContext.CreateNew<Item>();
            item0.Definition = itemDef;
            item0.Level = 3;
            item0.Durability = 12;
            page0.Items.Add(item0);

            // 1. Pre-commit IOException aborts cleanly without swapping account.Vault.
            store.ThrowOnCall = 1;
            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(player.Account.Vault, Is.SameAs(page0));
                Assert.That(page0.Items.Single(), Is.SameAs(item0));
            });

            // 2. Post-commit IOException still preserves both real DB ItemStorage rows with zero loss/duplication.
            store.Reset();
            store.ThrowOnCall = 2;
            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);

            var meta = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["iouser"];
            var page0Reloaded = await player.PersistenceContext.GetByIdAsync<ItemStorage>(meta.StorageIds[0]).ConfigureAwait(false);
            var page1Reloaded = await player.PersistenceContext.GetByIdAsync<ItemStorage>(meta.StorageIds[1]).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(player.Account.Vault, Is.SameAs(page1Reloaded));
                Assert.That(page0Reloaded!.Items.Single(), Is.SameAs(item0));
                Assert.That(page1Reloaded!.Items, Is.Empty);
                Assert.That(meta.Pages, Is.Empty);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Market enforces seller AccessFee on listing, paying seller fee grants both seller &amp; buyer access, and buyer fee alone does not grant seller listing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketSellerFeeEnforcedAndGrantsBuyerAccessAsync()
    {
        var world = new PlayerWorld();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var store = new ControlledStateStore();
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration
            {
                SafeZoneOnly = false,
                AccessFee = 1_000,
                BuyerAccessFee = 200,
                AccessFeeCoinType = CashShopCoinType.WCoinC,
                ListingZenFee = 0,
                FeePercent = 0,
            },
            StateStore = store,
            SavePlayer = _ => true,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);

        var (seller, _) = await world.EnterAsync().ConfigureAwait(false);
        var (buyer, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            seller.Account!.LoginName = "seller21";
            seller.Account.WCoinC = 1_200;
            buyer.Account!.LoginName = "buyer21";
            buyer.Account.WCoinC = 500;
            buyer.TryAddMoney(500);

            var sellerItem = seller.PersistenceContext.CreateNew<Item>();
            sellerItem.Definition = itemDef;
            sellerItem.Durability = 1;
            Assert.That(await seller.Inventory!.AddItemAsync(12, sellerItem).ConfigureAwait(false), Is.True);

            // Unpaid seller is refused via both CreateListingAsync and CreateListingAtSlotAsync.
            var (ok1, err1) = await market.CreateListingAsync(seller, 14, 13, 0, "Zen", 100).ConfigureAwait(false);
            var (ok2, err2) = await market.CreateListingAtSlotAsync(seller, 12, "Zen", 100).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(ok1, Is.False);
                Assert.That(err1, Is.EqualTo("sellerAccessRequired"));
                Assert.That(ok2, Is.False);
                Assert.That(err2, Is.EqualTo("sellerAccessRequired"));
                Assert.That(seller.Inventory.GetItem(12), Is.SameAs(sellerItem));
            });

            // Pay seller fee -> grants both seller and buyer access (no extra BuyerAccessFee charged).
            var (payOk, payErr) = await market.PayAccessAsync(seller, isBuyer: false).ConfigureAwait(false);
            Assert.That(payOk, Is.True, payErr);
            Assert.That(seller.Account.WCoinC, Is.EqualTo(200));
            Assert.That((await market.PayAccessAsync(seller, isBuyer: true).ConfigureAwait(false)).Success, Is.True);
            Assert.That(seller.Account.WCoinC, Is.EqualTo(200));

            // Seller can now list item cleanly.
            var (listOk, listErr) = await market.CreateListingAtSlotAsync(seller, 12, "Zen", 100).ConfigureAwait(false);
            Assert.That(listOk, Is.True, listErr);
            var listingId = store.Read<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey)!.Listings.Single().Id;

            // Seed another listing owned by someone else so seller can buy it without hitting buyerAccessRequired.
            store.Update<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey, cur =>
            {
                cur!.Listings.Add(new MarketPlugIn.MarketListing
                {
                    Id = "other21",
                    SellerLogin = "thirdparty",
                    SellerName = "ThirdParty",
                    Currency = "Zen",
                    Price = 50,
                    ListedAtUtc = world.Clock.UtcNow,
                    ExpiresAtUtc = world.Clock.UtcNow.AddHours(1),
                    Group = 14,
                    Number = 13,
                    Level = 0,
                });
                return cur;
            });
            seller.TryAddMoney(200);
            var (sellerBuyOk, sellerBuyErr) = await market.BuyListingAsync(seller, "other21").ConfigureAwait(false);
            Assert.That(sellerBuyOk, Is.True, sellerBuyErr);

            // Paying ONLY buyer fee allows buying but does NOT grant unpaid seller listing.
            var buyerItem = buyer.PersistenceContext.CreateNew<Item>();
            buyerItem.Definition = itemDef;
            buyerItem.Durability = 1;
            Assert.That(await buyer.Inventory!.AddItemAsync(12, buyerItem).ConfigureAwait(false), Is.True);
            Assert.That((await market.PayAccessAsync(buyer, isBuyer: true).ConfigureAwait(false)).Success, Is.True);
            Assert.That(buyer.Account.WCoinC, Is.EqualTo(300));
            var (buyOk, buyErr) = await market.BuyListingAsync(buyer, listingId).ConfigureAwait(false);
            Assert.That(buyOk, Is.True, buyErr);
            var (buyerListOk, buyerListErr) = await market.CreateListingAtSlotAsync(buyer, 12, "Zen", 100).ConfigureAwait(false);
            Assert.That(buyerListOk, Is.False);
            Assert.That(buyerListErr, Is.EqualTo("sellerAccessRequired"));
        }
        finally
        {
            await buyer.DisposeAsync().ConfigureAwait(false);
            await seller.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        storeProp.SetValue(persistence, storeCallback);
    }

    private sealed class ControlledStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);
        private int _updateCalls;

        public int? ThrowOnCall { get; set; }

        public void Reset()
        {
            this._updateCalls = 0;
            this.ThrowOnCall = null;
        }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            this._updateCalls++;
            if (this.ThrowOnCall == this._updateCalls)
            {
                throw new IOException("Simulated state store failure.");
            }

            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
