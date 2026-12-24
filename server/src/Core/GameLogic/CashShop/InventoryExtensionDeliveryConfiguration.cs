// <copyright file="InventoryExtensionDeliveryConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The settings of the magic backpack.</summary>
public class InventoryExtensionDeliveryConfiguration
{
    /// <summary>Gets or sets the highest number of extensions of an inventory. More than 4 has no effect.</summary>
    public int MaximumExtensions { get; set; } = InventoryExtensionDeliveryPlugIn.MostExtensions;
}
