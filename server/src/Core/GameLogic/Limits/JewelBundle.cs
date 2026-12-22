// <copyright file="JewelBundle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The bundles of 10, 20 or 30 jewels which Lahap makes.</summary>
public static class JewelBundle
{
    /// <summary>The price to open a bundle.</summary>
    public const int OpeningPrice = 1_000_000;

    /// <summary>Gets the level of a bundle and its price.</summary>
    /// <param name="size">The number of jewels.</param>
    /// <returns>The level and the price in Zen, or <c>null</c>, if there is no such bundle.</returns>
    public static (byte Level, int Price)? Create(int size) => size is 10 or 20 or 30 ? ((byte)((size / 10) - 1), size / 10 * 500_000) : null;

    /// <summary>Gets the number of jewels in a bundle.</summary>
    /// <param name="level">The level of the bundle.</param>
    /// <returns>The number of jewels, or <c>null</c>, if there is no such bundle.</returns>
    public static int? GetSize(int level) => level is >= 0 and <= 2 ? (level + 1) * 10 : null;
}
