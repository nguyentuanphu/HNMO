// <copyright file="Batch115CraftingAndPersonalStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Honest concurrency, disconnect, and conservation tests for Chaos Goblin crafting and personal store flows (Batch 115).
/// </summary>
[TestFixture]
internal sealed class Batch115CraftingAndPersonalStoreTests : ActionTestBase
{
    private const byte MixRecipeNumber = 3;
    private const int InitialBagZen = 1_000;
    private const int MixPrice = 100;
    private const int StoreItemPrice = 10_000;
    private const int SellerStartingZen = 5_000;
    private const int BuyerStartingZen = 20_000;
    private const int StoreRaceRounds = 40;
    private const int HighMaxMoney = 2_000_000_000;
    private static readonly byte StoreSlot = InventoryConstants.FirstStoreItemSlotIndex;

    /// <summary>
    /// Red-check verifying that <see cref="AssertItemsAndMoneyConserved"/> catches duplicate item serials,
    /// missing item serials, double charges (lost Zen), and extra Zen.
    /// </summary>
    [Test]
    public void MoneyOrItemConservationDetectorCatchesDuplicateOrDoubleCharge()
    {
        var serial1 = Guid.NewGuid();
        var serial2 = Guid.NewGuid();
        var expectedSerials = new HashSet<Guid> { serial1, serial2 };
        const long expectedMoney = 50_000;

        // Baseline: valid serial multiset and exact Zen total pass.
        Assert.DoesNotThrow(() => AssertItemsAndMoneyConserved(expectedSerials, [serial1, serial2], expectedMoney, expectedMoney, "baseline"));

        // Duplicate item serial (extra copy) must fail.
        Assert.Throws<AssertionException>(() => AssertItemsAndMoneyConserved(expectedSerials, [serial1, serial1, serial2], expectedMoney, expectedMoney, "duplicate-serial"));

        // Missing item serial must fail.
        Assert.Throws<AssertionException>(() => AssertItemsAndMoneyConserved(expectedSerials, [serial1], expectedMoney, expectedMoney, "missing-serial"));

        // Duplicate replacing a missing serial (same total count) must fail.
        Assert.Throws<AssertionException>(() => AssertItemsAndMoneyConserved(expectedSerials, [serial1, serial1], expectedMoney, expectedMoney, "duplicate-replacing-missing"));

        // Double charge / lost Zen must fail.
        Assert.Throws<AssertionException>(() => AssertItemsAndMoneyConserved(expectedSerials, [serial1, serial2], expectedMoney, expectedMoney - StoreItemPrice, "double-charge"));

        // Extra / duplicated Zen must fail.
        Assert.Throws<AssertionException>(() => AssertItemsAndMoneyConserved(expectedSerials, [serial1, serial2], expectedMoney, expectedMoney + StoreItemPrice, "extra-zen"));
    }

    /// <summary>
    /// Red-check verifying that <see cref="AssertChaosMixSnapshotConserved"/> catches corrupted saved snapshots:
    /// lost ingredient, duplicated ingredient, half-mix state, too-high Zen, and double-charged Zen.
    /// </summary>
    [Test]
    public void CorruptedChaosMixSnapshotFailsAssertions()
    {
        var store = new CopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        var inputKind = ModelBuilder.Definition();
        (inputKind.Group, inputKind.Number, inputKind.Width, inputKind.Height, inputKind.Name) = (12, 15, 1, 1, "Chaos");
        var resultKind = ModelBuilder.Definition();
        (resultKind.Group, resultKind.Number, resultKind.Width, resultKind.Height, resultKind.Name) = (14, 13, 1, 1, "Bless");
        world.Configuration.Items.Add(inputKind);
        world.Configuration.Items.Add(resultKind);

        var inputSerial = Guid.NewGuid();
        var resultSerial = Guid.NewGuid();

        // Valid pre-mix saved snapshot passes.
        var preMixChar = CreateCraftCharacter(world, "PreMix", InitialBagZen, (inputKind, inputSerial, Bag));
        store.SeedCharacter(preMixChar);
        var reloadedPreMix = store.LoadCharacter(preMixChar.Id, world.Configuration);
        Assert.DoesNotThrow(() => AssertChaosMixSnapshotConserved(reloadedPreMix, inputSerial, resultKind, InitialBagZen, MixPrice, "valid-pre-mix"));

        // Valid completed mix saved snapshot passes.
        var completedChar = CreateCraftCharacter(world, "DoneMix", InitialBagZen - MixPrice, (resultKind, resultSerial, Bag));
        store.SeedCharacter(completedChar);
        var reloadedDone = store.LoadCharacter(completedChar.Id, world.Configuration);
        Assert.DoesNotThrow(() => AssertChaosMixSnapshotConserved(reloadedDone, inputSerial, resultKind, InitialBagZen, MixPrice, "valid-completed-mix"));

        // Lost ingredient (0 items, pre-mix Zen) must fail.
        var lostChar = CreateCraftCharacter(world, "LostMix", InitialBagZen);
        store.SeedCharacter(lostChar);
        var reloadedLost = store.LoadCharacter(lostChar.Id, world.Configuration);
        Assert.Throws<AssertionException>(() => AssertChaosMixSnapshotConserved(reloadedLost, inputSerial, resultKind, InitialBagZen, MixPrice, "lost-ingredient"));

        // Duplicated ingredient (2 copies of inputSerial) must fail.
        var dupChar = CreateCraftCharacter(world, "DupMix", InitialBagZen, (inputKind, inputSerial, Bag), (inputKind, inputSerial, (byte)(Bag + 1)));
        store.SeedCharacter(dupChar);
        var reloadedDup = store.LoadCharacter(dupChar.Id, world.Configuration);
        Assert.Throws<AssertionException>(() => AssertChaosMixSnapshotConserved(reloadedDup, inputSerial, resultKind, InitialBagZen, MixPrice, "duplicated-ingredient"));

        // Half-mix (result created and ingredient gone, but Zen never deducted) must fail.
        var halfChar = CreateCraftCharacter(world, "HalfMix", InitialBagZen, (resultKind, resultSerial, Bag));
        store.SeedCharacter(halfChar);
        var reloadedHalf = store.LoadCharacter(halfChar.Id, world.Configuration);
        Assert.Throws<AssertionException>(() => AssertChaosMixSnapshotConserved(reloadedHalf, inputSerial, resultKind, InitialBagZen, MixPrice, "half-mix-zen-untouched"));

        // Zen drift too high must fail.
        var highZenChar = CreateCraftCharacter(world, "HighZen", InitialBagZen + MixPrice, (inputKind, inputSerial, Bag));
        store.SeedCharacter(highZenChar);
        var reloadedHighZen = store.LoadCharacter(highZenChar.Id, world.Configuration);
        Assert.Throws<AssertionException>(() => AssertChaosMixSnapshotConserved(reloadedHighZen, inputSerial, resultKind, InitialBagZen, MixPrice, "zen-drift-high"));

        // Zen drift too low / double charge must fail.
        var lowZenChar = CreateCraftCharacter(world, "LowZen", InitialBagZen - (MixPrice * 2), (resultKind, resultSerial, Bag));
        store.SeedCharacter(lowZenChar);
        var reloadedLowZen = store.LoadCharacter(lowZenChar.Id, world.Configuration);
        Assert.Throws<AssertionException>(() => AssertChaosMixSnapshotConserved(reloadedLowZen, inputSerial, resultKind, InitialBagZen, MixPrice, "zen-drift-double-charge"));
    }

    /// <summary>
    /// Disconnects a player in the middle of a Chaos Goblin mix backed by a copy-on-save / copy-on-load store,
    /// reloads a fresh character instance from saved data, and verifies no item serial is lost or duplicated
    /// and Zen matches either the untouched pre-mix state or the completed post-mix state (never a half-mix).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectDuringChaosMixLosesOrDoublesNothingAsync()
    {
        var store = new CopyOnSaveStore();
        var liveWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        liveWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = MixPrice };
        var recipe = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = MixRecipeNumber,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var inputKind = ModelBuilder.Definition();
        (inputKind.Group, inputKind.Number, inputKind.Width, inputKind.Height, inputKind.Name, inputKind.Value) = (12, 15, 1, 1, "Chaos", 0);
        inputKind.QualifiedCharacters.Add(liveWorld.Class);
        liveWorld.Configuration.Items.Add(inputKind);

        var resultKind = ModelBuilder.Definition();
        (resultKind.Group, resultKind.Number, resultKind.Width, resultKind.Height, resultKind.Name, resultKind.Value) = (14, 13, 1, 1, "Bless", 0);
        resultKind.QualifiedCharacters.Add(liveWorld.Class);
        liveWorld.Configuration.Items.Add(resultKind);

        var required = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
        };
        required.PossibleItems.Add(inputKind);
        settings.RequiredItems.Add(required);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = resultKind });

        // Seed the character with the mix ingredient and starting Zen into CopyOnSaveStore.
        var inputSerial = Guid.NewGuid();
        var seeded = CreateCraftCharacter(liveWorld, "ChaosCrafter", InitialBagZen, (inputKind, inputSerial, Bag));
        var characterId = seeded.Id;
        store.SeedCharacter(seeded);

        var liveCharacter = store.LoadCharacter(characterId, liveWorld.Configuration);
        var (player, _) = await liveWorld.EnterAsync(liveCharacter).ConfigureAwait(false);
        store.WatchPlayer(player);

        var machine = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238, Designation = "ChaosGoblin" },
            liveWorld.FirstMap)
        {
            Position = new Point(101, 100),
        };
        machine.Definition.ItemCraftings.Add(recipe);
        await new TalkNpcAction().TalkToNpcAsync(player, machine).ConfigureAwait(false);
        Assert.That(player.OpenedNpc, Is.SameAs(machine));

        var temporary = player.TemporaryStorage!;
        await new MoveItemAction().MoveItemAsync(player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(temporary.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { inputSerial }));

        var gatedTax = new GatedChaosTaxProvider();
        liveWorld.CastleSiegeTaxes = gatedTax;

        var mixesAttempted = 0;
        var mixTask = Task.Run(async () =>
        {
            Interlocked.Increment(ref mixesAttempted);
            await new ItemCraftAction().MixItemsAsync(player, MixRecipeNumber, 0).ConfigureAwait(false);
        });

        await gatedTax.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var disconnectTask = Task.Run(() => player.DisconnectAsync().AsTask());
        Assert.That(await WaitUntilAsync(() => player.PlayerState.CurrentState == PlayerState.Disconnected, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);
        gatedTax.Release.TrySetResult();

        await Task.WhenAll(mixTask, disconnectTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        var tempItemsAfterDisconnect = temporary.Items.ToList();
        await player.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        // Reload a BRAND-NEW character graph from saved data (never trusting only the in-memory Player).
        var restartWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        restartWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;
        restartWorld.Configuration.Items.Add(inputKind);
        restartWorld.Configuration.Items.Add(resultKind);
        var reloaded = store.LoadCharacter(characterId, restartWorld.Configuration);

        Assert.Multiple(() =>
        {
            Assert.That(mixesAttempted, Is.GreaterThanOrEqualTo(1));
            Assert.That(store.CompletedSaves, Is.GreaterThanOrEqualTo(1), "Disconnect must commit a saved snapshot to CopyOnSaveStore.");
            Assert.That(tempItemsAfterDisconnect, Is.Empty, "Temporary crafting storage must be drained after disconnect.");
            Assert.That(reloaded, Is.Not.SameAs(liveCharacter), "Reload must construct a fresh Character instance from saved data.");
            Assert.That(reloaded.Inventory, Is.Not.SameAs(liveCharacter.Inventory), "Reload must construct a fresh ItemStorage instance from saved data.");
        });

        AssertChaosMixSnapshotConserved(reloaded, inputSerial, resultKind, InitialBagZen, MixPrice, "DisconnectDuringChaosMix");
    }

    /// <summary>
    /// Races two buyers concurrently for the last uniquely serialized item in a personal store.
    /// Verifies exactly one buyer wins, the item serial appears once, and exact Zen is transferred and conserved.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoBuyersRaceForLastItemOnlyOneWinsAsync()
    {
        this.EnablePersonalStores();
        this.World.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var (seller, _) = await this.EnterAsync("Seller").ConfigureAwait(false);
        await using var sellerScope = seller.ConfigureAwait(false);
        var (buyerA, _) = await this.EnterAsync("BuyerA").ConfigureAwait(false);
        await using var buyerAScope = buyerA.ConfigureAwait(false);
        var (buyerB, _) = await this.EnterAsync("BuyerB").ConfigureAwait(false);
        await using var buyerBScope = buyerB.ConfigureAwait(false);

        seller.SelectedCharacter!.Inventory!.Money = SellerStartingZen;
        buyerA.SelectedCharacter!.Inventory!.Money = BuyerStartingZen;
        buyerB.SelectedCharacter!.Inventory!.Money = BuyerStartingZen;
        const long totalZen = SellerStartingZen + BuyerStartingZen + BuyerStartingZen;

        var item = CreateUniqueItem(this.Kind());
        var itemSerial = item.Serial!.Value;
        await this.PutPricedItemInOpenStoreAsync(seller, item, StoreItemPrice).ConfigureAwait(false);

        var listAction = new StoreItemListRequestAction();
        await listAction.RequestStoreItemListAsync(buyerA, seller).ConfigureAwait(false);
        await listAction.RequestStoreItemListAsync(buyerB, seller).ConfigureAwait(false);

        var buyAction = new BuyRequestAction();
        using var gate = new Barrier(2);

        var taskA = Task.Run(async () =>
        {
            gate.SignalAndWait();
            await buyAction.BuyItemAsync(buyerA, seller, StoreSlot).ConfigureAwait(false);
        });
        var taskB = Task.Run(async () =>
        {
            gate.SignalAndWait();
            await buyAction.BuyItemAsync(buyerB, seller, StoreSlot).ConfigureAwait(false);
        });

        await Task.WhenAll(taskA, taskB).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        var aWon = buyerA.Inventory!.Items.Any(i => i.Serial == itemSerial);
        var bWon = buyerB.Inventory!.Items.Any(i => i.Serial == itemSerial);
        var succeededBuyers = (aWon ? 1 : 0) + (bWon ? 1 : 0);
        var failedBuyers = 2 - succeededBuyers;

        var winner = aWon ? buyerA : buyerB;
        var loser = aWon ? buyerB : buyerA;
        var observedSerials = CollectSerials(seller, buyerA, buyerB);
        var actualTotalZen = (long)seller.Money + buyerA.Money + buyerB.Money;

        Assert.Multiple(() =>
        {
            Assert.That(succeededBuyers, Is.EqualTo(1));
            Assert.That(failedBuyers, Is.EqualTo(1));
            Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.Null);
            Assert.That(seller.Money, Is.EqualTo(SellerStartingZen + StoreItemPrice));
            Assert.That(winner.Money, Is.EqualTo(BuyerStartingZen - StoreItemPrice));
            Assert.That(loser.Money, Is.EqualTo(BuyerStartingZen));
        });

        AssertItemsAndMoneyConserved(new HashSet<Guid> { itemSerial }, observedSerials, totalZen, actualTotalZen, "TwoBuyersRace");
    }

    /// <summary>
    /// Races <see cref="CloseStoreAction.CloseStoreAsync"/> against <see cref="BuyRequestAction.BuyItemAsync"/>
    /// across 40 refilled rounds and verifies atomic outcomes and exact conservation on every round.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellerClosingWhileBuyerBuysIsAtomicAsync()
    {
        this.EnablePersonalStores();
        this.World.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var (seller, _) = await this.EnterAsync("CloseSeller").ConfigureAwait(false);
        await using var sellerScope = seller.ConfigureAwait(false);
        var (buyer, _) = await this.EnterAsync("CloseBuyer").ConfigureAwait(false);
        await using var buyerScope = buyer.ConfigureAwait(false);

        var itemDef = this.Kind();
        var openAction = new OpenStoreAction();
        var closeAction = new CloseStoreAction();
        var priceAction = new SetItemPriceAction();
        var listAction = new StoreItemListRequestAction();
        var buyAction = new BuyRequestAction();

        var buyWon = 0;
        var closeWon = 0;
        const long totalZen = SellerStartingZen + BuyerStartingZen;

        for (var round = 0; round < StoreRaceRounds; round++)
        {
            await ClearStorageAsync(seller.Inventory!).ConfigureAwait(false);
            await ClearStorageAsync(seller.ShopStorage!).ConfigureAwait(false);
            await ClearStorageAsync(buyer.Inventory!).ConfigureAwait(false);

            if (seller.ShopStorage!.StoreOpen)
            {
                await closeAction.CloseStoreAsync(seller).ConfigureAwait(false);
            }

            seller.SelectedCharacter!.Inventory!.Money = SellerStartingZen;
            buyer.SelectedCharacter!.Inventory!.Money = BuyerStartingZen;

            var item = CreateUniqueItem(itemDef);
            var itemSerial = item.Serial!.Value;
            Assert.That(await seller.ShopStorage.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
            Assert.That(await priceAction.TrySetPriceAsync(seller, StoreSlot, new ShopPrice(StoreItemPrice)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
            await openAction.OpenStoreAsync(seller, "RaceShop").ConfigureAwait(false);
            Assert.That(seller.ShopStorage.StoreOpen, Is.True, $"Round {round}: store failed to open.");

            await listAction.RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);

            using var gate = new Barrier(2);
            var closeTask = Task.Run(async () =>
            {
                gate.SignalAndWait();
                if (round % 4 == 0)
                {
                    await Task.Yield();
                }

                await closeAction.CloseStoreAsync(seller).ConfigureAwait(false);
            });
            var buyTask = Task.Run(async () =>
            {
                gate.SignalAndWait();
                if (round % 4 == 2)
                {
                    await Task.Yield();
                }

                await buyAction.BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
            });

            await Task.WhenAll(closeTask, buyTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            var buyerGotItem = buyer.Inventory!.Items.Any(i => i.Serial == itemSerial);
            var sellerDelta = seller.Money - SellerStartingZen;
            var buyerSpent = BuyerStartingZen - buyer.Money;

            if (buyerGotItem)
            {
                buyWon++;
                Assert.Multiple(() =>
                {
                    Assert.That(sellerDelta, Is.EqualTo(StoreItemPrice), $"Round {round}: buyer won but seller Zen delta mismatched.");
                    Assert.That(buyerSpent, Is.EqualTo(StoreItemPrice), $"Round {round}: buyer won but buyer spent mismatched.");
                    Assert.That(seller.ShopStorage.GetItem(StoreSlot), Is.Null, $"Round {round}: sold item remained in store.");
                });
            }
            else
            {
                closeWon++;
                Assert.Multiple(() =>
                {
                    Assert.That(sellerDelta, Is.Zero, $"Round {round}: close won but seller Zen changed.");
                    Assert.That(buyerSpent, Is.Zero, $"Round {round}: close won but buyer Zen changed.");
                    Assert.That(seller.ShopStorage.StoreOpen, Is.False, $"Round {round}: close won but store remained open.");
                    Assert.That(seller.ShopStorage.GetItem(StoreSlot)?.Serial, Is.EqualTo(itemSerial), $"Round {round}: close won but item left store slot.");
                });
            }

            var observedSerials = CollectSerials(seller, buyer);
            var actualTotalZen = (long)seller.Money + buyer.Money;
            AssertItemsAndMoneyConserved(new HashSet<Guid> { itemSerial }, observedSerials, totalZen, actualTotalZen, $"Round {round}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(buyWon, Is.GreaterThanOrEqualTo(1));
            Assert.That(closeWon, Is.GreaterThanOrEqualTo(1));
            Assert.That(buyWon + closeWon, Is.EqualTo(StoreRaceRounds));
        });
    }

    /// <summary>
    /// Verifies personal store purchases refuse cleanly when the seller is at <c>MaximumInventoryMoney</c>
    /// or when the buyer's inventory bag is completely full, conserving every item serial and all Zen.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpperLimitMoneyAndFullBagRefusePurchaseSafelyAsync()
    {
        this.EnablePersonalStores();
        var listAction = new StoreItemListRequestAction();
        var buyAction = new BuyRequestAction();

        // Case 1: Seller already at MaximumInventoryMoney.
        const int cappedMoney = 100_000;
        this.World.Configuration.MaximumInventoryMoney = cappedMoney;

        var (seller, _) = await this.EnterAsync("CapSeller").ConfigureAwait(false);
        await using var sellerScope = seller.ConfigureAwait(false);
        var (buyer, _) = await this.EnterAsync("CapBuyer").ConfigureAwait(false);
        await using var buyerScope = buyer.ConfigureAwait(false);

        seller.SelectedCharacter!.Inventory!.Money = cappedMoney;
        buyer.SelectedCharacter!.Inventory!.Money = BuyerStartingZen;
        const long case1TotalZen = cappedMoney + BuyerStartingZen;

        var storeItem = CreateUniqueItem(this.Kind());
        var storeItemSerial = storeItem.Serial!.Value;
        await this.PutPricedItemInOpenStoreAsync(seller, storeItem, StoreItemPrice).ConfigureAwait(false);
        await listAction.RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);

        await buyAction.BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(seller.ShopStorage!.StoreOpen, Is.True);
            Assert.That(seller.ShopStorage.GetItem(StoreSlot)?.Serial, Is.EqualTo(storeItemSerial));
            Assert.That(seller.Money, Is.EqualTo(cappedMoney));
            Assert.That(buyer.Money, Is.EqualTo(BuyerStartingZen));
        });
        AssertItemsAndMoneyConserved(
            new HashSet<Guid> { storeItemSerial },
            CollectSerials(seller, buyer),
            case1TotalZen,
            (long)seller.Money + buyer.Money,
            "SellerAtMaxMoney");

        // Case 2: Seller below limit, but buyer bag is completely full.
        this.World.Configuration.MaximumInventoryMoney = HighMaxMoney;
        seller.SelectedCharacter.Inventory.Money = SellerStartingZen;
        buyer.SelectedCharacter.Inventory.Money = BuyerStartingZen;
        const long case2TotalZen = SellerStartingZen + BuyerStartingZen;

        var expectedSerials = new HashSet<Guid> { storeItemSerial };
        var bagSlots = InventoryConstants.InventoryRows * InventoryConstants.RowSize;
        var fillerDef = this.Kind();
        for (var i = 0; i < bagSlots; i++)
        {
            var filler = CreateUniqueItem(fillerDef);
            var slot = (byte)(InventoryConstants.EquippableSlotsCount + i);
            Assert.That(await buyer.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false), Is.True);
            expectedSerials.Add(filler.Serial!.Value);
        }

        await listAction.RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);
        await buyAction.BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(seller.ShopStorage!.StoreOpen, Is.True);
            Assert.That(seller.ShopStorage.GetItem(StoreSlot)?.Serial, Is.EqualTo(storeItemSerial));
            Assert.That(seller.Money, Is.EqualTo(SellerStartingZen));
            Assert.That(buyer.Money, Is.EqualTo(BuyerStartingZen));
            Assert.That(buyer.Inventory!.Items.Any(i => i.Serial == storeItemSerial), Is.False);
        });
        AssertItemsAndMoneyConserved(
            expectedSerials,
            CollectSerials(seller, buyer),
            case2TotalZen,
            (long)seller.Money + buyer.Money,
            "BuyerBagFull");
    }

    private static void AssertChaosMixSnapshotConserved(
        Model.Character reloaded,
        Guid inputSerial,
        Model.ItemDefinition resultKind,
        int initialMoney,
        int mixPrice,
        string context)
    {
        Assert.That(reloaded.Inventory, Is.Not.Null, $"{context}: saved character lost its inventory.");

        var savedItems = reloaded.Inventory!.Items.ToList();
        var inputCount = savedItems.Count(i => i.Serial == inputSerial);
        var resultCount = savedItems.Count(i => i.Serial != inputSerial && (i.Definition as Model.ItemDefinition)?.Id == resultKind.Id);
        var finalMoney = reloaded.Inventory.Money;

        var duplicateSerials = savedItems
            .Where(i => i.Serial.HasValue)
            .GroupBy(i => i.Serial!.Value)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.That(duplicateSerials, Is.Empty, $"{context}: saved snapshot contains duplicate item serial(s): {string.Join(", ", duplicateSerials)}.");

        var preMixIntact = inputCount == 1 && resultCount == 0 && savedItems.Count == 1 && finalMoney == initialMoney;
        var completedValidMix = inputCount == 0 && resultCount == 1 && savedItems.Count == 1 && finalMoney == initialMoney - mixPrice;

        Assert.That(
            preMixIntact || completedValidMix,
            Is.True,
            $"{context}: expected atomic pre-mix (1 input, 0 result, {initialMoney} Zen) or completed mix (0 input, 1 result, {initialMoney - mixPrice} Zen) from saved data, " +
            $"got inputCount={inputCount}, resultCount={resultCount}, totalItems={savedItems.Count}, finalMoney={finalMoney}.");
    }

    private static Model.Character CreateCraftCharacter(
        PlayerWorld world,
        string name,
        int money,
        params (Model.ItemDefinition Definition, Guid Serial, byte Slot)[] items)
    {
        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = name;
        character.Inventory!.Money = money;
        foreach (var (definition, serial, slot) in items)
        {
            var item = ModelBuilder.Item(definition);
            item.Id = Guid.NewGuid();
            item.Durability = 1;
            item.Serial = serial;
            item.ItemSlot = slot;
            character.Inventory.Items.Add(item);
        }

        return character;
    }

    private static void AssertItemsAndMoneyConserved(
        IReadOnlySet<Guid> expectedSerials,
        IReadOnlyList<Guid> observedSerials,
        long expectedTotalMoney,
        long actualTotalMoney,
        string context)
    {
        var countsBySerial = observedSerials.GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());
        foreach (var serial in expectedSerials)
        {
            var count = countsBySerial.GetValueOrDefault(serial);
            Assert.That(count, Is.LessThanOrEqualTo(1), $"{context}: item serial {serial} was duplicated (count={count}).");
        }

        Assert.That(observedSerials, Has.Count.EqualTo(expectedSerials.Count), $"{context}: total item serial count changed.");
        Assert.That(observedSerials.ToHashSet(), Is.EquivalentTo(expectedSerials), $"{context}: observed serial set drifted from seeded set.");
        Assert.That(actualTotalMoney, Is.EqualTo(expectedTotalMoney), $"{context}: total Zen was not conserved.");
    }

    private static Model.Item CreateUniqueItem(Model.ItemDefinition definition)
    {
        var item = ModelBuilder.Item(definition);
        item.Durability = 1;
        item.Serial = Guid.NewGuid();
        return item;
    }

    private static List<Guid> CollectSerials(params Player[] players)
    {
        var serials = new List<Guid>();
        foreach (var player in players)
        {
            if (player.Inventory is { } inventory)
            {
                foreach (var item in inventory.Items.ToList())
                {
                    if (item.Serial is { } serial)
                    {
                        serials.Add(serial);
                    }
                }
            }

            if (player.ShopStorage is { } shop)
            {
                foreach (var item in shop.Items.ToList())
                {
                    if (item.Serial is { } serial)
                    {
                        serials.Add(serial);
                    }
                }
            }
        }

        return serials;
    }

    private static async Task ClearStorageAsync(IStorage storage)
    {
        foreach (var item in storage.Items.ToList())
        {
            await storage.RemoveItemAsync(item).ConfigureAwait(false);
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(5).ConfigureAwait(false);
        }

        return condition();
    }

    private void EnablePersonalStores()
        => this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(10, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });

    private async Task PutPricedItemInOpenStoreAsync(Player seller, Model.Item item, int price)
    {
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, StoreSlot, new ShopPrice(price)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(seller, "TestShop").ConfigureAwait(false);
        Assert.That(seller.ShopStorage.StoreOpen, Is.True);
    }

    private sealed class GatedChaosTaxProvider : ICastleSiegeTaxProvider
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<bool> TryPayStoreCostAsync(Player player, long cost)
            => ValueTask.FromResult(cost >= 0 && cost <= int.MaxValue && player.TryRemoveMoney((int)cost));

        public async ValueTask<bool> TryPayChaosCostAsync(Player player, long cost)
        {
            if (cost < 0 || cost > int.MaxValue || !player.TryRemoveMoney((int)cost))
            {
                return false;
            }

            this.Entered.TrySetResult();
            await this.Release.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            return true;
        }

        public ValueTask<bool> TryPayHuntEntryFeeAsync(Player player) => ValueTask.FromResult(true);
    }

    private sealed record ItemSnapshot(
        Guid Id,
        Guid? Serial,
        byte ItemSlot,
        double Durability,
        Guid DefinitionId,
        HNMO.DataModel.Configuration.Items.ItemDefinition Definition);

    private sealed record AttributeSnapshot(AttributeDefinition Definition, float Value);

    private sealed record CharacterSnapshot(
        Guid Id,
        string Name,
        CharacterClass CharacterClass,
        GameMapDefinition CurrentMap,
        byte PositionX,
        byte PositionY,
        Guid InventoryId,
        int Money,
        int LevelUpPoints,
        ImmutableArray<ItemSnapshot> Items,
        ImmutableArray<AttributeSnapshot> Attributes);

    private sealed class CopyOnSaveStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, CharacterSnapshot> _committedSnapshots = [];
        private readonly ConcurrentDictionary<IPlayerContext, ContextState> _contextStates = new();
        private int _completedSaves;

        public CopyOnSaveStore()
        {
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var configuration = args is [GameConfiguration gc] ? gc : null;
                    return this.CreateIsolatedContextProxy(configuration);
                }

                var fallback = new InMemoryPersistenceContextProvider();
                return method.Invoke(fallback, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public int CompletedSaves => Volatile.Read(ref this._completedSaves);

        public void SeedCharacter(Model.Character character)
        {
            lock (this._sync)
            {
                this._committedSnapshots[character.Id] = CaptureSnapshot(character);
            }
        }

        public Model.Character LoadCharacter(Guid characterId, Model.GameConfiguration configuration)
        {
            CharacterSnapshot snapshot;
            lock (this._sync)
            {
                if (!this._committedSnapshots.TryGetValue(characterId, out snapshot!))
                {
                    throw new InvalidOperationException($"Character {characterId} does not exist in CopyOnSaveStore.");
                }
            }

            return MaterializeCharacter(snapshot, configuration);
        }

        public void WatchPlayer(Player player)
        {
            var persistenceField = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic);
            var persistence = persistenceField?.GetValue(player);
            var contextProp = persistence?.GetType().GetProperty("Context", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (contextProp?.GetValue(persistence) is IPlayerContext ctx
                && player.SelectedCharacter is Model.Character character
                && this._contextStates.TryGetValue(ctx, out var state))
            {
                state.Track(character);
            }
        }

        public void ClearWatched() => this._contextStates.Clear();

        private static CharacterSnapshot CaptureSnapshot(Model.Character character)
        {
            var inventory = character.Inventory ?? throw new InvalidOperationException($"Character {character.Name} has no inventory.");
            var items = inventory.Items
                .Select(i =>
                {
                    var modelItem = (Model.Item)i;
                    var definition = modelItem.Definition ?? throw new InvalidOperationException($"Item {modelItem.Id} has no definition.");
                    var definitionId = (definition as Model.ItemDefinition)?.Id ?? Guid.Empty;
                    return new ItemSnapshot(modelItem.Id, modelItem.Serial, modelItem.ItemSlot, modelItem.Durability, definitionId, definition);
                })
                .ToImmutableArray();

            var attributes = character.Attributes
                .Where(a => a.Definition is not null)
                .Select(a => new AttributeSnapshot(a.Definition!, a.Value))
                .ToImmutableArray();

            return new CharacterSnapshot(
                character.Id,
                character.Name,
                character.CharacterClass!,
                character.CurrentMap!,
                character.PositionX,
                character.PositionY,
                ((Model.ItemStorage)inventory).Id,
                inventory.Money,
                character.LevelUpPoints,
                items,
                attributes);
        }

        private static Model.Character MaterializeCharacter(CharacterSnapshot snapshot, GameConfiguration? configuration)
        {
            var inventory = new Model.ItemStorage
            {
                Id = snapshot.InventoryId,
                Money = snapshot.Money,
            };

            foreach (var itemSnapshot in snapshot.Items)
            {
                var definition = configuration?.Items.FirstOrDefault(d => (d as Model.ItemDefinition)?.Id == itemSnapshot.DefinitionId)
                    ?? itemSnapshot.Definition;

                inventory.Items.Add(new Model.Item
                {
                    Id = itemSnapshot.Id,
                    Serial = itemSnapshot.Serial,
                    ItemSlot = itemSnapshot.ItemSlot,
                    Durability = itemSnapshot.Durability,
                    Definition = definition,
                });
            }

            var character = new Model.Character
            {
                Id = snapshot.Id,
                Name = snapshot.Name,
                CharacterClass = snapshot.CharacterClass,
                CurrentMap = snapshot.CurrentMap,
                PositionX = snapshot.PositionX,
                PositionY = snapshot.PositionY,
                Inventory = inventory,
                LevelUpPoints = snapshot.LevelUpPoints,
            };

            foreach (var attributeSnapshot in snapshot.Attributes)
            {
                character.Attributes.Add(new Model.StatAttribute(attributeSnapshot.Definition, attributeSnapshot.Value)
                {
                    Id = Guid.NewGuid(),
                });
            }

            return character;
        }

        private IPlayerContext CreateIsolatedContextProxy(GameConfiguration? configuration)
        {
            var isolatedProvider = new InMemoryPersistenceContextProvider();
            var innerCtx = isolatedProvider.CreateNewPlayerContext(configuration ?? new Model.GameConfiguration { Id = Guid.NewGuid() });
            var state = new ContextState(configuration);

            var proxy = ProxyFactory.Create<IPlayerContext>((m, a) =>
            {
                if (m.Name == nameof(IContext.Attach) && a is [object item])
                {
                    if (item is Model.Character attachedCharacter)
                    {
                        state.Track(attachedCharacter);
                    }

                    return m.Invoke(innerCtx, a);
                }

                if (m.Name == nameof(IContext.SaveChangesAsync) && a is [CancellationToken saveCt])
                {
                    return this.SaveSingleAsync(state, innerCtx, saveCt);
                }

                if (m.Name == nameof(IContext.GetByIdAsync)
                    && m.IsGenericMethod
                    && m.GetGenericArguments()[0] == typeof(Model.Character)
                    && a is [Guid id, CancellationToken _])
                {
                    return this.GetCharacterByIdAsync(state, id);
                }

                return m.Invoke(innerCtx, a);
            });

            this._contextStates[proxy] = state;
            return proxy;
        }

        private ValueTask<Model.Character?> GetCharacterByIdAsync(ContextState state, Guid id)
        {
            CharacterSnapshot? snapshot;
            lock (this._sync)
            {
                this._committedSnapshots.TryGetValue(id, out snapshot);
            }

            if (snapshot is null)
            {
                return ValueTask.FromResult<Model.Character?>(null);
            }

            var materialized = MaterializeCharacter(snapshot, state.Configuration);
            state.Track(materialized);
            return ValueTask.FromResult<Model.Character?>(materialized);
        }

        private async ValueTask<bool> SaveSingleAsync(ContextState state, IPlayerContext innerCtx, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var tracked = state.SnapshotTracked();
            if (tracked.Count == 0)
            {
                return await innerCtx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            lock (this._sync)
            {
                foreach (var character in tracked)
                {
                    this._committedSnapshots[character.Id] = CaptureSnapshot(character);
                }
            }

            Interlocked.Increment(ref this._completedSaves);
            return true;
        }

        private sealed class ContextState(GameConfiguration? configuration)
        {
            private readonly ConcurrentDictionary<Guid, Model.Character> _tracked = new();

            public GameConfiguration? Configuration { get; } = configuration;

            public void Track(Model.Character character) => this._tracked[character.Id] = character;

            public List<Model.Character> SnapshotTracked() => this._tracked.Values.ToList();
        }
    }

    private class ProxyFactory : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = null!;

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, ProxyFactory>();
            ((ProxyFactory)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod is null ? null : this._handler(targetMethod, args);
    }
}
