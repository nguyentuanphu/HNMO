// <copyright file="VaultExtensionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Vault Expansion Certificate (<c>14:163</c>) from the inventory bag to unlock the extended account vault.</summary>
[Guid("5E8A2C4D-1B76-4F92-A3E0-6C4D8B2A1635")]
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultExtensionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.VaultExtensionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class VaultExtensionConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(163, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        var delivery = new VaultExtensionDeliveryPlugIn();
        if (await delivery.DeliverAsync(player, null!).ConfigureAwait(false) != Views.CashShop.CashShopUseResult.Success)
        {
            return false;
        }

        await delivery.DeliveredAsync(player, null!).ConfigureAwait(false);
        return true;
    }
}
