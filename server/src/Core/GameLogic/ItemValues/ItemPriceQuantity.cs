// <copyright file="ItemPriceQuantity.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// How the durability of an item scales its price.
/// </summary>
public enum ItemPriceQuantity
{
    /// <summary>The durability scales the price only if the item counts as a stack.</summary>
    None,

    /// <summary>The price is multiplied by the durability.</summary>
    PerPiece,

    /// <summary>The price is multiplied by the durability and divided by the one of this kind of item.</summary>
    ByFillRatio,
}
