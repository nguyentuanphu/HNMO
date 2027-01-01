// <copyright file="PersonalStoreBuySpaceRaceTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;

/// <summary>
/// Two buys at two personal stores at the same time, with one free slot in the buyer's inventory:
/// the second buy must not take the money and lose the item.
/// </summary>
[TestFixture]
public class PersonalStoreBuySpaceRaceTest
{
    private const int Price = 100;

    /// <summary>
    /// The second buy checked the space before the first buy filled the last slot; it is refused under the store lock.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondBuyIsRefusedWhenTheLastSlotWasTakenMeanwhileAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var firstSeller = await PlayerTestHelper.CreatePlayerAsync(buyer.GameContext).ConfigureAwait(false);
        var secondSeller = await PlayerTestHelper.CreatePlayerAsync(buyer.GameContext).ConfigureAwait(false);
        buyer.Money = 1_000_000;
        await FillInventoryButOneSlotAsync(buyer).ConfigureAwait(false);

        var firstItem = await PutIntoStoreAsync(firstSeller).ConfigureAwait(false);
        var secondItem = await PutIntoStoreAsync(secondSeller).ConfigureAwait(false);
        var action = new BuyRequestAction();

        Task secondBuy;
        using (await secondSeller.ShopStorage!.StoreLock.LockAsync().ConfigureAwait(false))
        {
            // The second buy checks the inventory (one slot free) and waits for its store's lock ...
            secondBuy = action.BuyItemAsync(buyer, secondSeller, InventoryConstants.FirstStoreItemSlotIndex).AsTask();

            // Give secondBuy a moment to pass the pre-lock space check and reach StoreLock, then take the last free slot.
            await Task.Delay(50).ConfigureAwait(false);
            await firstSeller.ShopStorage!.RemoveItemAsync(firstItem).ConfigureAwait(false);
            Assert.That(await buyer.Inventory!.AddItemAsync(firstItem).ConfigureAwait(false), Is.True);
        }

        await secondBuy.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, firstItem)), Is.True, "the first item is in the inventory");
            Assert.That(secondSeller.ShopStorage.GetItem(InventoryConstants.FirstStoreItemSlotIndex), Is.SameAs(secondItem), "the second item stays in the store");
            Assert.That(buyer.Money, Is.EqualTo(1_000_000), "the second item is not paid");
            Assert.That(secondSeller.Money, Is.EqualTo(0), "the second seller gets nothing");
        });
    }

    /// <summary>
    /// The slot holds another item (same kind, same price) when the buy gets the store lock: the checks (sellable,
    /// account safety lock, currency) were made for the first item, so the buy is refused and nothing is paid. REBUILD of c0dac18c.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyIsRefusedWhenTheSlotHoldsAnotherItemUnderTheLockAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var seller = await PlayerTestHelper.CreatePlayerAsync(buyer.GameContext).ConfigureAwait(false);
        buyer.Money = 1_000_000;
        var checkedItem = await PutIntoStoreAsync(seller).ConfigureAwait(false);
        var otherItem = CreateItem();
        otherItem.StorePrice = Price;
        var action = new BuyRequestAction();

        Task buy;
        using (await seller.ShopStorage!.StoreLock.LockAsync().ConfigureAwait(false))
        {
            // The buy checks the first item and waits for the store lock ...
            buy = action.BuyItemAsync(buyer, seller, InventoryConstants.FirstStoreItemSlotIndex).AsTask();
            Assert.That(buy.IsCompleted, Is.False, "the buy waits for the store lock");

            // ... while the seller closes the store, puts another item with the same price into the slot and opens it again.
            seller.ShopStorage.StoreOpen = false;
            await seller.ShopStorage.RemoveItemAsync(checkedItem).ConfigureAwait(false);
            Assert.That(await seller.ShopStorage.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, otherItem).ConfigureAwait(false), Is.True);
            seller.ShopStorage.StoreOpen = true;
        }

        await buy.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, otherItem) || ReferenceEquals(i, checkedItem)), Is.False, "the buyer gets no item");
            Assert.That(seller.ShopStorage.GetItem(InventoryConstants.FirstStoreItemSlotIndex), Is.SameAs(otherItem), "the other item stays in the store");
            Assert.That(buyer.Money, Is.EqualTo(1_000_000), "nothing is paid");
            Assert.That(seller.Money, Is.EqualTo(0), "the seller gets nothing");
        });
    }

    /// <summary>
    /// K3: the item is bound while the buy waits for the store lock (the account editor can bind existing items): the
    /// buy is refused under the lock and nothing is paid. A free item is bought.
    /// </summary>
    /// <param name="bound">Whether the item is bound meanwhile.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnItemBoundWhileTheBuyWaitsIsNotSoldAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var context = GameContextTestHelper.CreateGameContext([]);
            var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            var seller = await PlayerTestHelper.CreatePlayerAsync(buyer.GameContext).ConfigureAwait(false);
            buyer.Money = 1_000_000;
            var item = await PutIntoStoreAsync(seller).ConfigureAwait(false);
            var action = new BuyRequestAction();

            Task buy;
            using (await seller.ShopStorage!.StoreLock.LockAsync().ConfigureAwait(false))
            {
                buy = action.BuyItemAsync(buyer, seller, InventoryConstants.FirstStoreItemSlotIndex).AsTask();
                Assert.That(buy.IsCompleted, Is.False, "the buy waits for the store lock");
                if (bound)
                {
                    HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
                }
            }

            await buy.ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(buyer.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.EqualTo(!bound));
                Assert.That(buyer.Money, Is.EqualTo(bound ? 1_000_000 : 1_000_000 - Price));
                Assert.That(seller.ShopStorage.GetItem(InventoryConstants.FirstStoreItemSlotIndex), bound ? Is.SameAs(item) : Is.Null);
            });
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    private static async ValueTask FillInventoryButOneSlotAsync(Player player)
    {
        Item? last = null;
        while (player.Inventory!.CheckInvSpace(CreateItem()) is not null)
        {
            last = CreateItem();
            await player.Inventory.AddItemAsync(last).ConfigureAwait(false);
        }

        await player.Inventory.RemoveItemAsync(last!).ConfigureAwait(false);
    }

    private static async ValueTask<Item> PutIntoStoreAsync(Player seller)
    {
        var item = CreateItem();
        item.StorePrice = Price;
        await seller.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, item).ConfigureAwait(false);
        seller.ShopStorage!.StoreOpen = true;
        return item;
    }

    private static Item CreateItem()
    {
        var definition = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Name = "Small Axe",
            Width = 1,
            Height = 1,
            Durability = 10,
            IsDroppable = true,
            IsTradable = true,
            IsPersonalStoreSellable = true,
            IsStorable = true,
        };
        return new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = definition, Durability = 1 };
    }
}
