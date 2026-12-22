// <copyright file="ItemPriceQuantityScaling.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// Tells how the quantity scales a price.
/// </summary>
public enum ItemPriceQuantityScaling
{
    /// <summary>It does not scale the price.</summary>
    None = 0,

    /// <summary>By the piece.</summary>
    PerPiece = 1,

    /// <summary>By the fill ratio.</summary>
    ByFillRatio = 2,
}
