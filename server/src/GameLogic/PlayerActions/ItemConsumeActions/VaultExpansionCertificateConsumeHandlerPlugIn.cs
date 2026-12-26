// <copyright file="VaultExpansionCertificateConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Vault Expansion Certificate in the inventory, which a player got as a drop, a gift or a reward and not from the cash shop storage.
/// </summary>
[Guid("D2A7E1B4-91C6-4E0E-8C0F-57B0C4F6A9E3")]
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultExpansionCertificateConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.VaultExpansionCertificateConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class VaultExpansionCertificateConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => VaultExtensionDeliveryPlugIn.VaultExpansionCertificate;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        if (!VaultExtensionDeliveryPlugIn.TryExtendVault(player))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.VaultAlreadyExtended)).ConfigureAwait(false);
            return false;
        }

        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopVaultExtended)).ConfigureAwait(false);
        return true;
    }
}
