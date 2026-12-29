// <copyright file="JewelOfExtensionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Uses a Jewel of Extension (14:160) to repair durability on Lucky Armor only.</summary>
[Guid("B2200011-4E12-4F55-9A11-000000000160")]
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelOfExtensionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.JewelOfExtensionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class JewelOfExtensionConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(160, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (targetItem is null
            || targetItem.Definition is not { } targetDef
            || !LuckyArmorRules.IsLuckyArmor(targetDef)
            || player.Inventory?.GetItem(targetItem.ItemSlot) != targetItem)
        {
            return false;
        }

        var maxDurability = targetDef.Durability;
        if (maxDurability <= 0 || targetItem.Durability >= maxDurability)
        {
            return false;
        }

        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        targetItem.Durability = maxDurability;
        player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(targetItem, false));
        return true;
    }
}
