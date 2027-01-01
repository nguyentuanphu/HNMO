// <copyright file="GoblinGoldCoinConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Goblin Gold Coin (<c>14:120</c>) when used directly from the inventory.
/// </summary>
[Guid("B91C4A7E-3D2F-4E81-9A5C-141200000003")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GoblinPointsDeliveryPlugIn_Name), Description = nameof(PlugInResources.GoblinPointsDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GoblinGoldCoinConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.GoblinGoldCoin;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        const int points = 1;
        if (player.Account is not { } account || (long)account.GoblinPoints + points > int.MaxValue)
        {
            return false;
        }

        account.GoblinPoints += points;
        CashShopBalanceReceipt.Record(player.PersistenceContext, account, CashShopCoinType.GoblinPoints, points, CashShopBalanceReason.PackageBonus);
        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopGoblinPointsReceived), points).ConfigureAwait(false);
        return true;
    }
}
