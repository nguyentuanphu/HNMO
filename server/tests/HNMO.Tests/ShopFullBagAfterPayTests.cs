// <copyright file="ShopFullBagAfterPayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using NUnit.Framework;

/// <summary>
/// Verifies that <see cref="BuyRequestAction.TryPlaceInBuyerBagAsync"/> retries another free slot
/// when the initial slot was taken after payment, and returns <see langword="false"/> when the bag is full
/// so the caller refunds payment and restores the item to the store instead of losing it.
/// </summary>
[TestFixture]
public sealed class ShopFullBagAfterPayTests
{
    [Test]
    public async ValueTask InitialSlotTaken_RetriesAnotherFreeSlot_AndSucceedsAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var def = new ItemDefinition { Group = 14, Number = 3, Width = 1, Height = 1, Durability = 1 };
        var blocker = new Item { Definition = def, Durability = 1, ItemSlot = 12 };
        var bought = new Item { Definition = def, Durability = 1 };

        Assert.That(await buyer.Inventory!.AddItemAsync(12, blocker).ConfigureAwait(false), Is.True);

        var placed = await BuyRequestAction.TryPlaceInBuyerBagAsync(buyer, bought, initialSlot: 12).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(placed, Is.True);
            Assert.That(bought.ItemSlot, Is.Not.EqualTo(12));
            Assert.That(buyer.Inventory.Items.Contains(bought), Is.True);
        });
    }

    [Test]
    public async ValueTask BagCompletelyFull_ReturnsFalseWithoutDroppingItemAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var def = new ItemDefinition { Group = 14, Number = 3, Width = 1, Height = 1, Durability = 1 };

        // Fill every backpack slot (12..75).
        for (byte slot = 12; slot <= 75; slot++)
        {
            await buyer.Inventory!.AddItemAsync(slot, new Item { Definition = def, Durability = 1 }).ConfigureAwait(false);
        }

        var bought = new Item { Definition = def, Durability = 1 };
        var placed = await BuyRequestAction.TryPlaceInBuyerBagAsync(buyer, bought, initialSlot: 12).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(placed, Is.False);
            Assert.That(buyer.Inventory!.Items.Contains(bought), Is.False);
        });
    }
}
