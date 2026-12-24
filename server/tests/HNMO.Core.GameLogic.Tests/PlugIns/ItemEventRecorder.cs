// <copyright file="ItemEventRecorder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.NPC;
using HNMO.Pathfinding;

/// <summary>Writes down what happens to items, and can prevent it.</summary>
[Guid("2B8E8C53-6B0F-4C6E-9C0B-3C3C0E3F6A88")]
internal sealed class ItemEventRecorder : IItemConsumingPlugIn, IItemConsumedPlugIn, IItemDestroyedPlugIn, IItemBoughtFromMerchantPlugIn, INpcItemPurchasePlugIn, IItemCraftedPlugIn, IMoneyPickedUpPlugIn, IItemTradedToOtherPlayerPlugIn, IPlayerTeleportRestrictionPlugIn
{
    /// <summary>Gets what happened.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Gets or sets a value indicating whether everything is prevented.</summary>
    public bool IsPreventing { get; set; }

    /// <summary>Gets or sets another price of a merchant.</summary>
    public long? Price { get; set; }

    /// <summary>Gets or sets what a merchant gives instead.</summary>
    public Item? Replacement { get; set; }

    /// <summary>Makes one and lets the game know it.</summary>
    /// <param name="plugIns">The plug-ins of the game.</param>
    /// <returns>The recorder.</returns>
    public static ItemEventRecorder Register(PlugInManager plugIns)
    {
        var result = new ItemEventRecorder();
        plugIns.RegisterPlugInAtPlugInPoint<IItemConsumingPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IItemConsumedPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IItemDestroyedPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IItemBoughtFromMerchantPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<INpcItemPurchasePlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IItemCraftedPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IMoneyPickedUpPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IItemTradedToOtherPlayerPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IPlayerTeleportRestrictionPlugIn>(result);
        return result;
    }

    /// <inheritdoc />
    public void ItemConsuming(Player player, Item item, Item? targetItem, CancelEventArgs eventArgs)
        => this.Add($"{player.Name} uses {item.ItemSlot} x{item.Durability} on {targetItem?.ItemSlot}", eventArgs);

    /// <inheritdoc />
    public void ItemConsumed(Player player, Item item, Item? targetItem)
        => this.Add($"{player.Name} used {item.ItemSlot} x{item.Durability} on {targetItem?.ItemSlot}");

    /// <inheritdoc />
    public void ItemDestroyed(Item item) => this.Add($"lost {item.Definition!.Number}");

    /// <inheritdoc />
    public void ItemBought(Player player, Item item, Item sourceItem, NonPlayerCharacter merchant)
        => this.Add($"{player.Name} bought {item.ItemSlot} like {sourceItem.ItemSlot} from {merchant.Definition.Number} with {player.Money} left");

    /// <inheritdoc />
    public ValueTask BeforePurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs)
    {
        this.Add($"{player.Name} buys {eventArgs.StoreItem.ItemSlot} from {merchant.Definition.Number} with {player.Money}", eventArgs);
        (eventArgs.Price, eventArgs.ReplacementItem) = (this.Price, this.Replacement);
        return default;
    }

    /// <inheritdoc />
    public ValueTask AfterPurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs, Item boughtItem)
    {
        this.Add($"{player.Name} paid {eventArgs.Price} for {boughtItem.ItemSlot}");
        return default;
    }

    /// <inheritdoc />
    public ValueTask ItemCraftedAsync(Player player, CraftingResult result)
    {
        this.Add($"{player.Name} crafted: {result}");
        return default;
    }

    /// <inheritdoc />
    public ValueTask MoneyPickedUpAsync(Player player, uint amount)
    {
        this.Add($"{player.Name} picked up {amount}");
        return default;
    }

    /// <inheritdoc />
    public void ItemTraded(ITrader source, ITrader target, Item item)
        => this.Add($"{source.Name} gave {target.Name} {item.ItemSlot}, has it {((Player)target).Inventory!.Items.Contains(item)}, trades {((Player)source).TradeSession is not null}");

    /// <inheritdoc />
    public void CheckTeleport(Player player, Point target, CancelEventArgs eventArgs) => this.Add($"{player.Name} to {target.X}/{target.Y}", eventArgs);

    private void Add(string text, CancelEventArgs? args = null)
    {
        this.Log.Add(text);
        if (args is not null)
        {
            args.Cancel = this.IsPreventing;
        }
    }
}
