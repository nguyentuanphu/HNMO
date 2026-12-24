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
using HNMO.Pathfinding;

/// <summary>Writes down what happens to items, and can prevent it.</summary>
[Guid("2B8E8C53-6B0F-4C6E-9C0B-3C3C0E3F6A88")]
internal sealed class ItemEventRecorder : IItemConsumingPlugIn, IItemConsumedPlugIn, IItemDestroyedPlugIn, IItemBoughtFromMerchantPlugIn, INpcItemPurchasePlugIn, IItemTradedToOtherPlayerPlugIn, IPlayerTeleportRestrictionPlugIn
{
    /// <summary>Gets what happened.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Gets or sets a value indicating whether everything is prevented.</summary>
    public bool IsPreventing { get; set; }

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
        plugIns.RegisterPlugInAtPlugInPoint<IItemTradedToOtherPlayerPlugIn>(result);
        plugIns.RegisterPlugInAtPlugInPoint<IPlayerTeleportRestrictionPlugIn>(result);
        return result;
    }

    /// <inheritdoc />
    public ValueTask ItemConsumingAsync(Player player, Item item, Item? targetItem, CancelEventArgs args)
        => this.Add($"{player.Name} uses {item.ItemSlot} x{item.Durability} on {targetItem?.ItemSlot}", args);

    /// <inheritdoc />
    public ValueTask ItemConsumedAsync(Player player, Item item, Item? targetItem)
        => this.Add($"{player.Name} used {item.ItemSlot} x{item.Durability} on {targetItem?.ItemSlot}");

    /// <inheritdoc />
    public ValueTask ItemDestroyedAsync(Player player, Item item)
        => this.Add($"{player.Name} lost {item.Definition!.Number}, worn {player.Inventory!.EquippedItems.Contains(item)}");

    /// <inheritdoc />
    public ValueTask ItemBoughtAsync(Player player, Item item, NonPlayerCharacter merchant)
        => this.Add($"{player.Name} bought {item.ItemSlot} from {merchant.Definition.Number} with {player.Money} left");

    /// <inheritdoc />
    public ValueTask ItemPurchasingAsync(Player player, Item offer, NonPlayerCharacter merchant, CancelEventArgs args)
        => this.Add($"{player.Name} buys {offer.ItemSlot} from {merchant.Definition.Number} with {player.Money}", args);

    /// <inheritdoc />
    public ValueTask ItemTradedAsync(Player source, Player target, Item item)
        => this.Add($"{source.Name} gave {target.Name} {item.ItemSlot}, has it {target.Inventory!.Items.Contains(item)}, trades {source.TradeSession is not null}");

    /// <inheritdoc />
    public void PlayerTeleporting(Player player, Point target, CancelEventArgs args) => this.Add($"{player.Name} to {target.X}/{target.Y}", args);

    private ValueTask Add(string text, CancelEventArgs? args = null)
    {
        this.Log.Add(text);
        if (args is not null)
        {
            args.Cancel = this.IsPreventing;
        }

        return default;
    }
}
