// <copyright file="VaultExtensionDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>A certificate gives the vault of an account more room, from its next opening on.</summary>
[Guid("1F7F1A32-63DE-429D-96A5-2EEB1B0F2B5B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultExtensionDeliveryPlugIn_Name), Description = nameof(PlugInResources.VaultExtensionDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class VaultExtensionDeliveryPlugIn : ICashShopProductDeliveryPlugIn
{
    /// <inheritdoc />
    public ItemIdentifier Key => new(163, 14);

    /// <inheritdoc />
    public ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product)
    {
        if (player.Account is not { IsVaultExtended: false } account)
        {
            return new(CashShopUseResult.CannotUse);
        }

        account.IsVaultExtended = true;
        return new(CashShopUseResult.Success);
    }

    /// <inheritdoc />
    public ValueTask DeliveredAsync(Player player, CashShopProduct product)
    {
        player.ShowMessage(() => PlayerMessage.CashShopVaultExtended);
        return default;
    }
}
