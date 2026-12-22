// <copyright file="CashShopProduct.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// A product of the cash shop.
/// </summary>
[Cloneable]
public partial class CashShopProduct
{
    /// <summary>Gets or sets the sequence of the product.</summary>
    public int ProductSequence { get; set; }

    /// <summary>Gets or sets the sequence of the price.</summary>
    public int PriceSequence { get; set; }

    /// <summary>Gets or sets the price.</summary>
    public int Price { get; set; }

    /// <summary>Gets or sets the item.</summary>
    public virtual ItemDefinition? ItemDefinition { get; set; }

    /// <summary>Gets or sets the level of the item.</summary>
    public byte ItemLevel { get; set; }

    /// <summary>Gets or sets the quantity.</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>Gets or sets the duration.</summary>
    public TimeSpan Duration { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.PriceSequence}: {(this.ItemDefinition is { } item ? item : this.ProductSequence)}";
}
