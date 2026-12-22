// <copyright file="ItemLevelPrice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The price at one level.
/// </summary>
[Cloneable]
public partial class ItemLevelPrice
{
    /// <summary>Gets or sets the level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the price.</summary>
    public long Price { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"+{this.Level}: {this.Price}";
}
