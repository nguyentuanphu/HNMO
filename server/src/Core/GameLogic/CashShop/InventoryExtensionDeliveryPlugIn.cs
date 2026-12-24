// <copyright file="InventoryExtensionDeliveryPlugIn.cs" company="HNMO">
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

/// <summary>The magic backpack gives a character more room, from its next selection on.</summary>
[Guid("B53546ED-BF6D-43EE-9F51-E8663B4E663D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.InventoryExtensionDeliveryPlugIn_Name), Description = nameof(PlugInResources.InventoryExtensionDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class InventoryExtensionDeliveryPlugIn : ICashShopProductDeliveryPlugIn, ISupportCustomConfiguration<InventoryExtensionDeliveryConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>The number of extensions which an inventory can have.</summary>
    internal const int MostExtensions = 4;

    /// <inheritdoc />
    public ItemIdentifier Key => new(162, 14);

    /// <inheritdoc />
    public InventoryExtensionDeliveryConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new InventoryExtensionDeliveryConfiguration();

    /// <inheritdoc />
    public ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product)
    {
        var maximum = Math.Min((this.Configuration ??= new()).MaximumExtensions, MostExtensions);
        if (player.SelectedCharacter is not { } character || character.InventoryExtensions >= maximum)
        {
            return new(CashShopUseResult.CannotUse);
        }

        character.InventoryExtensions++;
        return new(CashShopUseResult.Success);
    }

    /// <inheritdoc />
    public ValueTask DeliveredAsync(Player player, CashShopProduct product)
    {
        player.ShowMessage(() => PlayerMessage.CashShopInventoryExtended);
        return default;
    }
}
