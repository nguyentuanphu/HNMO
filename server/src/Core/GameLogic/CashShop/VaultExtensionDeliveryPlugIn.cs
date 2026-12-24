// <copyright file="VaultExtensionDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>Makes the vault of the account bigger, from the next time on when it's opened.</summary>
[Guid("1F7F1A32-63DE-429D-96A5-2EEB1B0F2B5B")]
[PlugIn]
public class VaultExtensionDeliveryPlugIn : ICashShopProductDeliveryPlugIn
{
    private static readonly ItemIdentifier Certificate = new(14, 163);

    /// <inheritdoc />
    public ValueTask DeliverAsync(CashShopProductDelivery delivery)
    {
        if (!delivery.IsWaitingFor(Certificate))
        {
            return default;
        }

        if (delivery.Player.Account is not { IsVaultExtended: false } account)
        {
            delivery.Refuse(CashShopUseResult.CannotUse);
            return default;
        }

        account.IsVaultExtended = true;
        delivery.Complete(
            () =>
            {
                account.IsVaultExtended = false;
                return default;
            },
            () =>
            {
                delivery.Player.ShowMessage(PlayerMessage.CashShopVaultExtended);
                return default;
            });
        return default;
    }
}
