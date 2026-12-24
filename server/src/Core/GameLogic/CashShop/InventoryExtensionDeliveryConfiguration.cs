// <copyright file="InventoryExtensionDeliveryConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The settings of the product which makes the bag bigger.</summary>
public class InventoryExtensionDeliveryConfiguration
{
    /// <summary>Gets or sets the group of the item.</summary>
    public byte ProductGroup { get; set; } = 14;

    /// <summary>Gets or sets the number of the item.</summary>
    public short ProductNumber { get; set; } = 162;

    /// <summary>Gets or sets the highest number of extensions.</summary>
    public int MaximumExtensions { get; set; } = 2;
}
