// <copyright file="GoblinPointsDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using HNMO.PlugIns;

/// <summary>
/// Delivers the Goblin Points which come with some packages: they are paid to the account instead of an item in the
/// bag. The quantity of the product is the amount.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoblinPointsDeliveryPlugIn_Name), Description = nameof(PlugInResources.GoblinPointsDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4A0F6D52-8B0C-4E7B-9D65-2C1F3E8A7B10")]
public class GoblinPointsDeliveryPlugIn : ICashShopProductDeliveryPlugIn
{
    /// <inheritdoc />
    public ItemIdentifier Key => ItemConstants.GoblinGoldCoin;

    /// <inheritdoc />
    public bool CanDeliver(CashShopProduct product) => product.Duration == TimeSpan.Zero && product.Quantity > 0;

    /// <inheritdoc />
    public ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product)
    {
        if (player.Account is not { } account || (long)account.GoblinPoints + product.Quantity > int.MaxValue)
        {
            return ValueTask.FromResult(CashShopUseResult.CannotUse);
        }

        account.GoblinPoints += product.Quantity;
        CashShopBalanceReceipt.Record(player.PersistenceContext, account, CashShopCoinType.GoblinPoints, product.Quantity, CashShopBalanceReason.PackageBonus);
        return ValueTask.FromResult(CashShopUseResult.Success);
    }

    /// <inheritdoc />
    public ValueTask DeliveredAsync(Player player, CashShopProduct product)
    {
        return player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopGoblinPointsReceived), product.Quantity);
    }
}
