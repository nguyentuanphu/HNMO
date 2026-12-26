// <copyright file="OpenStoreRulesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// A personal store opens from level 6 and not while trading, in an NPC dialog, dead or duelling (owner, 21 Nov 2026).
/// </summary>
[TestFixture]
public class OpenStoreRulesTest
{
    /// <summary>A store opens at level 6 in the world.</summary>
    [Test]
    public async Task OpensAtLevelSixAsync()
    {
        var player = await CreateSellerAsync(level: 6).ConfigureAwait(false);

        await new OpenStoreAction().OpenStoreAsync(player, "Store").ConfigureAwait(false);

        Assert.That(player.ShopStorage!.StoreOpen, Is.True);
    }

    /// <summary>A store doesn't open below level 6.</summary>
    [Test]
    public async Task DoesNotOpenBelowLevelSixAsync()
    {
        var player = await CreateSellerAsync(level: 5).ConfigureAwait(false);

        await new OpenStoreAction().OpenStoreAsync(player, "Store").ConfigureAwait(false);

        Assert.That(player.ShopStorage!.StoreOpen, Is.False);
    }

    /// <summary>A store doesn't open while the player trades.</summary>
    [Test]
    public async Task DoesNotOpenWhileTradingAsync()
    {
        var player = await CreateSellerAsync(level: 6).ConfigureAwait(false);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True, "test setup");

        await new OpenStoreAction().OpenStoreAsync(player, "Store").ConfigureAwait(false);

        Assert.That(player.ShopStorage!.StoreOpen, Is.False);
    }

    /// <summary>A store doesn't open while the player is dead.</summary>
    [Test]
    public async Task DoesNotOpenWhileDeadAsync()
    {
        var player = await CreateSellerAsync(level: 6).ConfigureAwait(false);
        player.IsAlive = false;

        await new OpenStoreAction().OpenStoreAsync(player, "Store").ConfigureAwait(false);

        Assert.That(player.ShopStorage!.StoreOpen, Is.False);
    }

    /// <summary>A store with a Jewel of Harmony item or an item without a price stays closed, and the player reads why.</summary>
    /// <param name="harmony">If set to <c>true</c>, the item has the option; otherwise, it has no price.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TellsWhyTheStoreStaysClosedAsync(bool harmony)
    {
        var player = await CreateSellerAsync(level: 6).ConfigureAwait(false);
        var item = player.ShopStorage!.Items.Single();
        if (harmony)
        {
            item.Definition!.Name = "Test Sword";
            item.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = new BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.HarmonyOption }, Level = 1 });
        }
        else
        {
            item.StorePrice = null;
        }

        await new OpenStoreAction().OpenStoreAsync(player, "Store").ConfigureAwait(false);

        Assert.That(player.ShopStorage.StoreOpen, Is.False);
        var expected = harmony ? "Test Sword has a Jewel of Harmony option" : "Set a price for every item";
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(view => view!.ShowMessageAsync(It.Is<string>(text => text.StartsWith(expected)), MessageType.BlueNormal), Times.Once);
    }

    private static async Task<Player> CreateSellerAsync(int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = level;
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Number = 1, Group = 0, Width = 1, Height = 1, Durability = 20, IsPersonalStoreSellable = true },
            ItemSlot = InventoryConstants.FirstStoreItemSlotIndex,
            Durability = 20,
            StorePrice = 1000,
        };
        Assert.That(await player.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, item).ConfigureAwait(false), Is.True);
        return player;
    }
}
