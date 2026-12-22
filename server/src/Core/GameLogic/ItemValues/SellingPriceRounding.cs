// <copyright file="SellingPriceRounding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// How a selling price is rounded.
/// </summary>
public enum SellingPriceRounding
{
    /// <summary>Like every other price. Missing durability lowers the price.</summary>
    Standard,

    /// <summary>Down to tens. Missing durability doesn't matter.</summary>
    Tens,
}
