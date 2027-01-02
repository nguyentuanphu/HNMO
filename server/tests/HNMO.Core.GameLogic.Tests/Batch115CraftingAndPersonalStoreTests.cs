// <copyright file="Batch115CraftingAndPersonalStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.PlayerShop;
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
    /// Disconnects a player in the middle of a Chaos Goblin mix and verifies that no item serial is lost or duplicated
    /// and Zen matches either the untouched pre-mix state or the completed post-mix state (never a half-mix).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectDuringChaosMixLosesOrDoublesNothingAsync()
    {
        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = MixPrice };
        var recipe = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = MixRecipeNumber,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var inputKind = this.Kind();
        (inputKind.Group, inputKind.Number, inputKind.Value) = (12, 15, 0);
        this.World.Configuration.Items.Add(inputKind);

        var resultKind = this.Kind();
        (resultKind.Group, resultKind.Number, resultKind.Value) = (14, 13, 0);
        this.World.Configuration.Items.Add(resultKind);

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

        var machine = await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        machine.Definition.ItemCraftings.Add(recipe);

        var input = await this.AddAsync(Bag, inputKind).ConfigureAwait(false);
        var inputSerial = Guid.NewGuid();
        input.Serial = inputSerial;
        this.Money = InitialBagZen;

        var character = this.Player.SelectedCharacter!;
        var temporary = this.Player.TemporaryStorage!;

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(temporary.Items, Is.EqualTo(new Item[] { input }));

        var gatedTax = new GatedChaosTaxProvider();
        this.World.CastleSiegeTaxes = gatedTax;

        var mixesAttempted = 0;
        var mixTask = Task.Run(async () =>
        {
            Interlocked.Increment(ref mixesAttempted);
            await new ItemCraftAction().MixItemsAsync(this.Player, MixRecipeNumber, 0).ConfigureAwait(false);
        });

        await gatedTax.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var disconnectTask = Task.Run(() => this.Player.DisconnectAsync().AsTask());
        Assert.That(await WaitUntilAsync(() => this.Player.PlayerState.CurrentState == PlayerState.Disconnected, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);
        gatedTax.Release.TrySetResult();

        await Task.WhenAll(mixTask, disconnectTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        var inventoryItems = character.Inventory!.Items.ToList();
        var tempItems = temporary.Items.ToList();
        var allItems = inventoryItems.Concat(tempItems).ToList();
        var inputCount = allItems.Count(i => i.Serial == inputSerial);
        var resultCount = allItems.Count(i => i != input && i.Definition == resultKind);
        var finalMoney = character.Inventory.Money;

        var preMixIntact = inputCount == 1 && resultCount == 0 && allItems.Count == 1 && finalMoney == InitialBagZen;
        var completedValidMix = inputCount == 0 && resultCount == 1 && allItems.Count == 1 && finalMoney == InitialBagZen - MixPrice;

        Assert.Multiple(() =>
        {
            Assert.That(mixesAttempted, Is.GreaterThanOrEqualTo(1));
            Assert.That(tempItems, Is.Empty, "Temporary crafting storage must be drained after disconnect.");
            Assert.That(inputCount, Is.LessThanOrEqualTo(1), "Input item serial was duplicated.");
            Assert.That(
                preMixIntact || completedValidMix,
                Is.True,
                $"Expected atomic pre-mix or completed mix state, got inputCount={inputCount}, resultCount={resultCount}, totalItems={allItems.Count}, finalMoney={finalMoney}.");
        });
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
}
