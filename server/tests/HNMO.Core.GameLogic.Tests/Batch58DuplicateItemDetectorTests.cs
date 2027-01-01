// <copyright file="Batch58DuplicateItemDetectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.AntiDupe;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #58 Piece C: duplicate item detection, freezing, case lifecycle, resilience, and periodic scheduling.</summary>
[TestFixture]
internal sealed class Batch58DuplicateItemDetectorTests
{
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    [Test]
    public void DefaultOptionsAndScanIntervalClamping()
    {
        var defaults = new DuplicateItemDetectorOptions();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.Enabled, Is.True);
            Assert.That(defaults.FreezeDuplicates, Is.True);
            Assert.That(defaults.ScanIntervalMinutes, Is.EqualTo(60));
            Assert.That(defaults.InitialDelayMinutes, Is.EqualTo(2));
            Assert.That(defaults.EffectiveScanInterval, Is.EqualTo(TimeSpan.FromMinutes(60)));
            Assert.That(defaults.EffectiveInitialDelay, Is.EqualTo(TimeSpan.FromMinutes(2)));
        });

        var tooLow = new DuplicateItemDetectorOptions { ScanIntervalMinutes = 1 };
        Assert.That(tooLow.EffectiveScanInterval, Is.EqualTo(TimeSpan.FromMinutes(5)));
    }

    [Test]
    public async Task ScanDetectsDuplicatesAcrossBagsVaultsClosedVaultPagesMarketAndEscrowAsync()
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld();
        var market = new MarketPlugIn { StateStore = stateStore, Configuration = new MarketConfiguration { FileName = HnmoSaveFolder.DefaultStateFileName } };
        var escrow = new EscrowContractsPlugIn { StateStore = stateStore, Configuration = new EscrowConfiguration { FileName = HnmoSaveFolder.DefaultStateFileName } };
        var multiVault = new MultiVaultPlugIn { StateStore = stateStore, Configuration = new MultiVaultConfiguration { FileName = HnmoSaveFolder.DefaultStateFileName } };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(escrow);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(multiVault);

        var detector = new DuplicateItemDetector(stateStore, new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName });
        DuplicateItemDetector.ConfigureForContext(world, detector);

        var c1 = world.Character();
        c1.Name = "Alice";
        var (p1, _) = await world.EnterAsync(c1).ConfigureAwait(false);
        p1.Account!.LoginName = "alice";
        world.Players.Add(p1);

        var c2 = world.Character();
        c2.Name = "Bob";
        var (p2, _) = await world.EnterAsync(c2).ConfigureAwait(false);
        p2.Account!.LoginName = "bob";
        world.Players.Add(p2);

        try
        {
            var bagDupSerial = Guid.NewGuid();
            var vaultDupSerial = Guid.NewGuid();
            var closedVaultDupSerial = Guid.NewGuid();
            var marketDupSerial = Guid.NewGuid();
            var escrowDupSerial = Guid.NewGuid();

            var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 14, Width = 1, Height = 1, Name = "Dragon Sword", Durability = 50 };

            var bagCopy1 = MakeItem(def, bagDupSerial, level: 9);
            var bagCopy2 = MakeItem(def, bagDupSerial, level: 9);
            var uniqueItem = MakeItem(def, null, level: 3);
            Assert.That(await p1.Inventory!.AddItemAsync(12, bagCopy1).ConfigureAwait(false), Is.True);
            Assert.That(await p2.Inventory!.AddItemAsync(12, bagCopy2).ConfigureAwait(false), Is.True);
            Assert.That(await p1.Inventory.AddItemAsync(13, uniqueItem).ConfigureAwait(false), Is.True);

            // Open vault copy vs bag copy.
            var openVaultStorage = new Model.ItemStorage();
            p1.Account.Vault = openVaultStorage;
            p1.OpenVault();
            Assert.That(await p1.Vault!.AddItemAsync(0, MakeItem(def, vaultDupSerial, level: 11)).ConfigureAwait(false), Is.True);
            Assert.That(await p2.Inventory.AddItemAsync(14, MakeItem(def, vaultDupSerial, level: 11)).ConfigureAwait(false), Is.True);

            // Closed vault page (legacy Pages snapshot AND DB-backed StorageIds).
            var dbClosedStorageId = Guid.Empty;
            using (var ctx = world.PersistenceContextProvider.CreateNewContext())
            {
                var dbClosedVault = ctx.CreateNew<ItemStorage>();
                var dbItem = ctx.CreateNew<Item>();
                dbItem.Definition = def;
                dbItem.Serial = closedVaultDupSerial;
                dbItem.Level = 13;
                dbItem.ItemSlot = 2;
                dbClosedVault.Items.Add(dbItem);
                await ctx.SaveChangesAsync().ConfigureAwait(false);
                dbClosedStorageId = dbClosedVault.GetId();
            }

            Assert.That(await p1.Inventory.AddItemAsync(15, MakeItem(def, closedVaultDupSerial, level: 13)).ConfigureAwait(false), Is.True);
            stateStore.Update<MultiVaultPlugIn.MultiVaultState>(HnmoSaveFolder.DefaultStateFileName, MultiVaultPlugIn.SectionKey, _ => new MultiVaultPlugIn.MultiVaultState
            {
                Accounts =
                {
                    ["charlie"] = new MultiVaultPlugIn.AccountVaultMeta
                    {
                        ActivePage = 0,
                        StorageIds = { [1] = dbClosedStorageId },
                    },
                },
            });

            // Market listing copy vs bag copy.
            Assert.That(await p1.Inventory.AddItemAsync(16, MakeItem(def, marketDupSerial, level: 7)).ConfigureAwait(false), Is.True);
            stateStore.Update<MarketPlugIn.MarketState>(HnmoSaveFolder.DefaultStateFileName, MarketPlugIn.SectionKey, _ => new MarketPlugIn.MarketState
            {
                Listings =
                [
                    new MarketPlugIn.MarketListing
                    {
                        Id = "L1",
                        SellerLogin = "dana",
                        Group = 0,
                        Number = 14,
                        Level = 7,
                        Serial = marketDupSerial,
                    },
                ],
            });

            // Escrow copy created via EscrowContractsPlugIn.CreateContract sets ItemSerial automatically.
            var escrowItem = MakeItem(def, escrowDupSerial, level: 12);
            var createdEscrow = escrow.CreateContract(escrowItem, "erin", "frank", "Zen", 1_000, DateTime.UtcNow, DateTime.UtcNow.AddDays(1));
            Assert.That(createdEscrow.ItemSerial, Is.EqualTo(escrowDupSerial));
            Assert.That(await p2.Inventory.AddItemAsync(17, MakeItem(def, escrowDupSerial, level: 12)).ConfigureAwait(false), Is.True);

            // Offline character bag copy (in persistence, NOT online in world.Players).
            var offlineDupSerial = Guid.NewGuid();
            Assert.That(await p1.Inventory.AddItemAsync(18, MakeItem(def, offlineDupSerial, level: 10)).ConfigureAwait(false), Is.True);
            using (var ctx = world.PersistenceContextProvider.CreateNewContext())
            {
                var offlineAcc = ctx.CreateNew<Account>();
                offlineAcc.LoginName = "offlineAcc";
                var offlineChar = ctx.CreateNew<Character>();
                offlineChar.Name = "OfflineHero";
                var offlineInv = ctx.CreateNew<ItemStorage>();
                var offlineItem = ctx.CreateNew<Item>();
                offlineItem.Definition = def;
                offlineItem.Serial = offlineDupSerial;
                offlineItem.Level = 10;
                offlineItem.ItemSlot = 12;
                offlineInv.Items.Add(offlineItem);
                offlineChar.Inventory = offlineInv;
                offlineAcc.Characters.Add(offlineChar);
                await ctx.SaveChangesAsync().ConfigureAwait(false);
            }

            var scanned = await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.That(scanned, Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(uniqueItem.Serial, Is.Not.Null.And.Not.EqualTo(Guid.Empty), "Every scanned player item gets a permanent origin ID.");
                Assert.That(detector.IsFrozen(uniqueItem.Serial!.Value), Is.False);
                Assert.That(detector.IsFrozen(bagDupSerial), Is.True);
                Assert.That(detector.IsFrozen(vaultDupSerial), Is.True);
                Assert.That(detector.IsFrozen(closedVaultDupSerial), Is.True);
                Assert.That(detector.IsFrozen(marketDupSerial), Is.True);
                Assert.That(detector.IsFrozen(escrowDupSerial), Is.True);
                Assert.That(detector.IsFrozen(offlineDupSerial), Is.True);

                Assert.That(detector.GetCase(closedVaultDupSerial)!.Copies.Select(c => c.Location), Does.Contain("ClosedVaultPage:2"));
                Assert.That(detector.GetCase(marketDupSerial)!.Copies.Select(c => c.Location), Does.Contain("MarketListing:L1"));
                Assert.That(detector.GetCase(escrowDupSerial)!.Copies.Select(c => c.Location), Does.Contain($"EscrowContract:{createdEscrow.Id}"));
                Assert.That(detector.GetCase(offlineDupSerial)!.Copies.Select(c => c.Location), Does.Contain("OfflineBag"));
                Assert.That(detector.GetCase(vaultDupSerial)!.Copies.Select(c => c.Location), Does.Contain("Vault"));
                Assert.That(detector.GetCase(bagDupSerial)!.FoundAtUtc, Is.Not.EqualTo(default(DateTime)));
            });
        }
        finally
        {
            await p1.DisposeAsync().ConfigureAwait(false);
            await p2.DisposeAsync().ConfigureAwait(false);
        }
    }

    [TestCase(RealmKind.SeasonSix, "en", DuplicateItemDetector.FrozenMessageEn)]
    [TestCase(RealmKind.SeasonNine, "vi", DuplicateItemDetector.FrozenMessageVi)]
    [TestCase(RealmKind.Arena, "en", DuplicateItemDetector.FrozenMessageEn)]
    [TestCase(RealmKind.Classic, "vi", DuplicateItemDetector.FrozenMessageVi)]
    public async Task FrozenItemBlocksAllSixActionsWithLocalizedNoticeAsync(RealmKind realm, string language, string expectedMessage)
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld { Realm = realm };
        var market = new MarketPlugIn { StateStore = stateStore, Configuration = new MarketConfiguration { FileName = HnmoSaveFolder.DefaultStateFileName, ListingZenFee = 0, SafeZoneOnly = false } };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);

        var detector = new DuplicateItemDetector(stateStore, new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName });
        DuplicateItemDetector.ConfigureForContext(world, detector);

        var c1 = world.Character();
        c1.Name = "Hero";
        var (player, views) = await world.EnterAsync(c1).ConfigureAwait(false);
        player.Account!.LoginName = "hero";
        player.Account.LanguageIsoCode = language;
        player.Account = player.Account;
        PlayerMessage.Culture = language == "vi" ? CultureInfo.GetCultureInfo("vi-VN") : CultureInfo.InvariantCulture;
        player.Account.Vault = new Model.ItemStorage();
        world.Players.Add(player);

        var c2 = world.Character();
        c2.Name = "Other";
        var (other, _) = await world.EnterAsync(c2).ConfigureAwait(false);
        other.Account!.LoginName = "other";
        world.Players.Add(other);

        try
        {
            var dupSerial = Guid.NewGuid();
            var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 5, Width = 1, Height = 1, Name = "Blade", IsTradable = true, IsDroppable = true, IsSellableToNpc = true, IsPersonalStoreSellable = true, IsStorable = true, Durability = 20 };
            var item = MakeItem(def, dupSerial, level: 7);
            Assert.That(await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);
            Assert.That(await other.Inventory!.AddItemAsync(12, MakeItem(def, dupSerial, level: 7)).ConfigureAwait(false), Is.True);

            Assert.That(await detector.ScanAsync(world).ConfigureAwait(false), Is.True);
            Assert.That(detector.IsFrozen(dupSerial), Is.True);

            // 1. Central restriction check works on ALL 4 seasons even without AccountSafetyPlugIn.
            views.TakeLog();
            Assert.That(await world.Restrictions.RefuseLockedAsync(player, RestrictedAction.Trade, item).ConfigureAwait(false), Is.True);
            Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);

            if (realm != RealmKind.Arena)
            {
                // 2. Drop blocked.
                views.TakeLog();
                await new DropItemAction().DropItemAsync(player, 12, new Point(10, 10)).ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
                    Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
                });

                // 3. NPC sell blocked.
                var merchantDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.Merchant, Number = 251, MerchantStore = new Model.ItemStorage() };
                var merchantNpc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), merchantDef, player.CurrentMap!) { Position = player.Position };
                await new TalkNpcAction().TalkToNpcAsync(player, merchantNpc).ConfigureAwait(false);
                views.TakeLog();
                Assert.That(await new SellItemToNpcAction().SellItemAsync(player, 12).ConfigureAwait(false), Is.False);
                Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
                await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

                // 4. Store (vault) move blocked.
                player.OpenVault();
                views.TakeLog();
                await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.Vault).ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
                    Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
                });

                // 5. Personal store pricing blocked.
                Assert.That(await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
                var shopSlot = (byte)StorageLayout.PersonalShop.FirstSlot;
                Assert.That(await player.ShopStorage!.AddItemAsync(shopSlot, item).ConfigureAwait(false), Is.True);
                views.TakeLog();
                var priceRes = await new SetItemPriceAction().TrySetPriceAsync(player, shopSlot, new ShopPrice(100)).ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(priceRes, Is.EqualTo(ItemPriceResult.ItemIsBlocked));
                    Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
                });
                Assert.That(await player.ShopStorage.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
                Assert.That(await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);

                // 6. Market listing blocked.
                views.TakeLog();
                var listRes = await market.CreateListingAsync(player, def.Group, def.Number, item.Level, "Zen", 1000).ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(listRes.Success, Is.False);
                    Assert.That(listRes.Error, Is.EqualTo("itemFrozen"));
                    Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
                });
            }

            // 7. Chaos/crafting mix blocked on ALL 4 seasons (including Arena).
            var chaosNpc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238 }, player.CurrentMap!) { Position = player.Position };
            await new TalkNpcAction().TalkToNpcAsync(player, chaosNpc).ConfigureAwait(false);
            Assert.That(await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
            views.TakeLog();
            await new ItemCraftAction().MixItemsAsync(player, 1, 0).ConfigureAwait(false);
            Assert.That(views.TakeLog().Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
            await other.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task AllowReopensOnlyOnMoreCopiesOrNewOwnerAndSingleCopyClosesCaseAsync()
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld();
        var detector = new DuplicateItemDetector(stateStore, new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName });
        DuplicateItemDetector.ConfigureForContext(world, detector);

        var (alice, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        alice.Account!.LoginName = "alice";
        var (bob, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        bob.Account!.LoginName = "bob";
        var (charlie, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        charlie.Account!.LoginName = "charlie";
        world.Players.Add(alice);
        world.Players.Add(bob);
        world.Players.Add(charlie);

        try
        {
            var serial = Guid.NewGuid();
            var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Width = 1, Height = 1, Durability = 10 };
            var copy1 = MakeItem(def, serial, 5);
            var copy2 = MakeItem(def, serial, 5);
            Assert.That(await alice.Inventory!.AddItemAsync(12, copy1).ConfigureAwait(false), Is.True);
            Assert.That(await bob.Inventory!.AddItemAsync(12, copy2).ConfigureAwait(false), Is.True);

            await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.That(detector.IsFrozen(serial), Is.True);

            // Admin allows the 2 copies (alice, bob).
            var now = DateTime.UtcNow;
            Assert.That(detector.AllowCase(serial, "admin1", now, "Verified event prize"), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(detector.IsFrozen(serial), Is.False);
                Assert.That(detector.GetCase(serial)!.Decision, Is.EqualTo(DuplicateItemDecision.Allow));
                Assert.That(detector.GetCase(serial)!.DecidedBy, Is.EqualTo("admin1"));
            });

            // Re-scan with same 2 copies and same owners stays allowed/unfrozen.
            await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.That(detector.IsFrozen(serial), Is.False);

            // A 3rd copy appears -> case reopens and re-freezes!
            var copy3 = MakeItem(def, serial, 5);
            Assert.That(await alice.Inventory.AddItemAsync(13, copy3).ConfigureAwait(false), Is.True);
            await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(detector.IsFrozen(serial), Is.True);
                Assert.That(detector.GetCase(serial)!.Decision, Is.EqualTo(DuplicateItemDecision.None));
                Assert.That(detector.GetCase(serial)!.Copies, Has.Exactly(3).Items);
            });

            // Allow again for 3 copies (alice, bob), then move one copy to charlie -> new owner reopens!
            Assert.That(detector.AllowCase(serial, "admin2", now.AddMinutes(5)), Is.True);
            Assert.That(detector.IsFrozen(serial), Is.False);
            Assert.That(await bob.Inventory.RemoveItemAsync(copy2).ConfigureAwait(false), Is.True);
            Assert.That(await charlie.Inventory!.AddItemAsync(12, copy2).ConfigureAwait(false), Is.True);
            await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.That(detector.IsFrozen(serial), Is.True);

            // Reduce to 1 copy -> case closes and item is free!
            Assert.That(await alice.Inventory.RemoveItemAsync(copy3).ConfigureAwait(false), Is.True);
            Assert.That(await charlie.Inventory.RemoveItemAsync(copy2).ConfigureAwait(false), Is.True);
            await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(detector.IsFrozen(serial), Is.False);
                Assert.That(detector.GetCase(serial)!.IsClosed, Is.True);
            });
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(false);
            await bob.DisposeAsync().ConfigureAwait(false);
            await charlie.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task AdminRemoveCopiesDeletesOnlineCopiesAndClosesCaseAsync()
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld();
        var detector = new DuplicateItemDetector(stateStore, new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName });
        DuplicateItemDetector.ConfigureForContext(world, detector);

        var (alice, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        alice.Account!.LoginName = "alice";
        var (bob, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        bob.Account!.LoginName = "bob";
        world.Players.Add(alice);
        world.Players.Add(bob);

        try
        {
            var serial = Guid.NewGuid();
            var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Width = 1, Height = 1, Durability = 10 };
            Assert.That(await alice.Inventory!.AddItemAsync(12, MakeItem(def, serial, 9)).ConfigureAwait(false), Is.True);
            Assert.That(await bob.Inventory!.AddItemAsync(12, MakeItem(def, serial, 9)).ConfigureAwait(false), Is.True);

            await detector.ScanAsync(world).ConfigureAwait(false);
            Assert.That(detector.IsFrozen(serial), Is.True);

            var removed = await detector.RemoveCopiesAsync(serial, "admin-op", DateTime.UtcNow, world, "Removed duped copies").ConfigureAwait(false);
            var afterRemove = detector.GetCase(serial)!;
            Assert.Multiple(() =>
            {
                Assert.That(removed, Is.EqualTo(2));
                Assert.That(alice.Inventory.GetItem(12), Is.Null);
                Assert.That(bob.Inventory.GetItem(12), Is.Null);
                Assert.That(afterRemove.Decision, Is.EqualTo(DuplicateItemDecision.Remove));
                Assert.That(afterRemove.DecidedBy, Is.EqualTo("admin-op"));
                Assert.That(afterRemove.Note, Is.EqualTo("Removed duped copies"));
                Assert.That(afterRemove.IsClosed, Is.False, "Case closes only when a subsequent scan observes <= 1 copy.");
                Assert.That(detector.IsFrozen(serial), Is.True, "Item stays frozen until the next scan confirms <= 1 copy.");
            });

            // Verify removal was saved to persistence.
            using (var verifyCtx = world.PersistenceContextProvider.CreateNewContext())
            {
                var aliceDbInv = await verifyCtx.GetByIdAsync<ItemStorage>(alice.Inventory.ItemStorage.GetId()).ConfigureAwait(false);
                var bobDbInv = await verifyCtx.GetByIdAsync<ItemStorage>(bob.Inventory.ItemStorage.GetId()).ConfigureAwait(false);
                Assert.That(aliceDbInv?.Items.Any(i => i.Serial == serial) ?? false, Is.False);
                Assert.That(bobDbInv?.Items.Any(i => i.Serial == serial) ?? false, Is.False);
            }

            // Next scan observes 0 copies -> closes case and unfreezes.
            Assert.That(await detector.ScanAsync(world).ConfigureAwait(false), Is.True);
            var afterScan = detector.GetCase(serial)!;
            Assert.Multiple(() =>
            {
                Assert.That(afterScan.IsClosed, Is.True);
                Assert.That(detector.IsFrozen(serial), Is.False);
            });
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(false);
            await bob.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task LoadAndScanFailuresKeepLastKnownFrozenListAndLogErrorsAsync()
    {
        var stateStore = new JsonStateStore();
        var logger = new CapturingLogger();
        var world = new PlayerWorld();
        var market = new MarketPlugIn { StateStore = stateStore, Configuration = new MarketConfiguration { FileName = HnmoSaveFolder.DefaultStateFileName } };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);

        var detector = new DuplicateItemDetector(stateStore, new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName }, logger);
        DuplicateItemDetector.ConfigureForContext(world, detector);

        var (p1, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        p1.Account!.LoginName = "p1";
        var (p2, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        p2.Account!.LoginName = "p2";
        world.Players.Add(p1);
        world.Players.Add(p2);

        try
        {
            var serial = Guid.NewGuid();
            var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 3, Width = 1, Height = 1, Durability = 10 };
            Assert.That(await p1.Inventory!.AddItemAsync(12, MakeItem(def, serial, 4)).ConfigureAwait(false), Is.True);
            Assert.That(await p2.Inventory!.AddItemAsync(12, MakeItem(def, serial, 4)).ConfigureAwait(false), Is.True);

            Assert.That(await detector.ScanAsync(world).ConfigureAwait(false), Is.True);
            Assert.That(detector.IsFrozen(serial), Is.True);

            // Load failure keeps last known frozen list and logs Error.
            stateStore.ThrowOnSection = DuplicateItemDetector.SectionKey;
            Assert.That(detector.ReloadState(), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(detector.IsFrozen(serial), Is.True);
                Assert.That(logger.ErrorCount, Is.EqualTo(1));
            });

            // Unexpected null after previous load keeps last known frozen list and logs Error.
            stateStore.ThrowOnSection = null;
            stateStore.ReturnNullOnSection = DuplicateItemDetector.SectionKey;
            Assert.That(detector.ReloadState(), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(detector.IsFrozen(serial), Is.True);
                Assert.That(logger.ErrorCount, Is.EqualTo(2));
            });

            // Scan failure (market store unreadable) keeps last known frozen list and logs Error.
            stateStore.ReturnNullOnSection = null;
            stateStore.ThrowOnSection = MarketPlugIn.SectionKey;
            Assert.That(await detector.ScanAsync(world).ConfigureAwait(false), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(detector.IsFrozen(serial), Is.True);
                Assert.That(logger.ErrorCount, Is.EqualTo(3));
            });

            // Once error clears, next scan succeeds cleanly.
            stateStore.ThrowOnSection = null;
            Assert.That(await detector.ScanAsync(world).ConfigureAwait(false), Is.True);
            Assert.That(detector.IsFrozen(serial), Is.True);
            Assert.That(detector.LastError, Is.Null);
        }
        finally
        {
            await p1.DisposeAsync().ConfigureAwait(false);
            await p2.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task PeriodicScanRunsAfterTwoMinutesThenEverySixtyMinutesAndStopsCleanlyAsync()
    {
        var stateStore = new JsonStateStore();
        var world = new PlayerWorld();
        var detector = new DuplicateItemDetector(stateStore, new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName });
        await using var game = new ServerGame(world, 0, RealmKind.SeasonSix);
        DuplicateItemDetector.ConfigureForContext(game, detector);

        var serial = Guid.NewGuid();
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 2, Width = 1, Height = 1, Durability = 10 };
        var (p1, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        var (p2, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await p1.Inventory!.AddItemAsync(12, MakeItem(def, serial, 1)).ConfigureAwait(false);
        await p2.Inventory!.AddItemAsync(12, MakeItem(def, serial, 1)).ConfigureAwait(false);
        Assert.That(game.TryAddPlayer(p1), Is.True);
        Assert.That(game.TryAddPlayer(p2), Is.True);

        var clock = world.Clock;
        game.ResumePeriodicTasks();
        Assert.That(() => clock.IsWaiting(TimeSpan.FromMinutes(2).TotalMilliseconds), Is.True.After(2000, 10));
        Assert.That(detector.IsFrozen(serial), Is.False);

        // Advance 2 minutes -> initial scan runs!
        clock.Advance(TimeSpan.FromMinutes(2).TotalMilliseconds);
        Assert.That(() => detector.IsFrozen(serial), Is.True.After(2000, 10));

        // Next scheduled wait is 60 minutes!
        Assert.That(() => clock.IsWaiting(TimeSpan.FromMinutes(60).TotalMilliseconds), Is.True.After(2000, 10));
        game.StopPeriodicTasks();

        await p1.DisposeAsync().ConfigureAwait(false);
        await p2.DisposeAsync().ConfigureAwait(false);
    }

    private static Item MakeItem(Model.ItemDefinition definition, Guid? serial, byte level)
    {
        var item = ModelBuilder.Item(definition);
        item.Serial = serial;
        item.Level = level;
        item.Durability = definition.Durability;
        return item;
    }

    private sealed class CapturingLogger : ILogger
    {
        public int ErrorCount { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                this.ErrorCount++;
            }
        }
    }

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Lock _lock = new();
        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public string? ThrowOnSection { get; set; }

        public string? ReturnNullOnSection { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                if (string.Equals(this.ThrowOnSection, sectionKey, StringComparison.Ordinal))
                {
                    throw new IOException($"Simulated read error on {sectionKey}.");
                }

                if (string.Equals(this.ReturnNullOnSection, sectionKey, StringComparison.Ordinal))
                {
                    return null;
                }

                var key = (fileName ?? string.Empty, sectionKey);
                return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
                var next = mutator(existing);
                this._raw[key] = JsonSerializer.Serialize(next, Options);
                return next;
            }
        }
    }
}
