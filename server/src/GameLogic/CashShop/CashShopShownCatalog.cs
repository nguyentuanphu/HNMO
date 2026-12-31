// <copyright file="CashShopShownCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Globalization;
using System.Text;

/// <summary>
/// The prices and contents of all packages at the moment a player opened the cash shop.
/// </summary>
/// <remarks>
/// A purchase is only accepted while its package is still the same. Otherwise, the player could pay another
/// price or get another item than before the server owner changed the catalog.
/// </remarks>
public sealed class CashShopShownCatalog
{
    private readonly Dictionary<int, string> _packages = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopShownCatalog"/> class.
    /// </summary>
    /// <param name="configuration">The current catalog.</param>
    public CashShopShownCatalog(CashShopConfiguration configuration)
    {
        foreach (var package in configuration.Packages)
        {
            this._packages.TryAdd(package.PackageSequence, Describe(package));
        }
    }

    /// <summary>
    /// Determines whether the package still has the price and the content which it had when the shop was opened.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c>, if nothing which matters to the buyer changed; otherwise, <c>false</c>.</returns>
    public bool IsUnchanged(CashShopPackage package)
    {
        return this._packages.TryGetValue(package.PackageSequence, out var shown) && shown == Describe(package);
    }

    /// <summary>
    /// Determines whether all packages have the same prices and contents.
    /// </summary>
    /// <param name="other">The other catalog.</param>
    /// <returns><c>true</c>, if they are the same.</returns>
    public bool IsSameAs(CashShopShownCatalog other)
    {
        return this._packages.Count == other._packages.Count
               && this._packages.All(package => other._packages.TryGetValue(package.Key, out var description) && description == package.Value);
    }

    /// <summary>
    /// Describes what a buyer pays and gets. The name and the sale flags aren't included: they change neither
    /// of them, and the flags are checked with every purchase.
    /// </summary>
    private static string Describe(CashShopPackage package)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{package.IsForSale}|{package.CoinType}|{package.IsBundle}|{(package.IsBundle ? package.Price : 0)}");
        foreach (var product in package.Products.OrderBy(p => p.PriceSequence).ThenBy(p => p.ProductSequence))
        {
            text.Append(CultureInfo.InvariantCulture, $"|{product.PriceSequence},{product.ProductSequence},{(package.IsBundle ? 0 : product.Price)},");
            text.Append(CultureInfo.InvariantCulture, $"{product.ItemDefinition?.Group},{product.ItemDefinition?.Number},{product.ItemLevel},{product.Quantity},{product.Duration.Ticks}");
        }

        return text.ToString();
    }
}
