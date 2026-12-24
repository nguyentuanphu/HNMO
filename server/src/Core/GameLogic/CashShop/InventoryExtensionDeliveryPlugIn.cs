// <copyright file="InventoryExtensionDeliveryPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>Makes the bag of the character bigger.</summary>
/// <remarks>Unconfirmed: the new part can be used when the character comes into the game the next time.</remarks>
[Guid("B53546ED-BF6D-43EE-9F51-E8663B4E663D")]
[PlugIn]
public class InventoryExtensionDeliveryPlugIn : ICashShopProductDeliveryPlugIn, ISupportCustomConfiguration<InventoryExtensionDeliveryConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public InventoryExtensionDeliveryConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new InventoryExtensionDeliveryConfiguration();

    /// <inheritdoc />
    public ValueTask DeliverAsync(CashShopProductDelivery delivery)
    {
        var settings = this.Configuration ??= new();
        if (!delivery.IsWaitingFor(new(settings.ProductGroup, settings.ProductNumber)))
        {
            return default;
        }

        if (delivery.Player.SelectedCharacter is not { } character || character.InventoryExtensions >= settings.MaximumExtensions)
        {
            delivery.Refuse(CashShopUseResult.CannotUse);
            return default;
        }

        character.InventoryExtensions++;
        delivery.Complete(
            () =>
            {
                character.InventoryExtensions--;
                return default;
            },
            () =>
            {
                delivery.Player.ShowMessage(PlayerMessage.CashShopInventoryExtended);
                return default;
            });
        return default;
    }
}
