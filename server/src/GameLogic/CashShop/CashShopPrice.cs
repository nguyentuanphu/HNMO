// <copyright file="CashShopPrice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>
/// The price of a package of the cash shop, or of one of its price options.
/// </summary>
/// <param name="PackageSequence">The package sequence number of the script.</param>
/// <param name="PriceSequence">The price sequence number of the price option; 0, if it's the price of the whole package.</param>
/// <param name="Price">The price.</param>
/// <param name="CoinType">The coin type in which the price is paid.</param>
/// <param name="SaleEndUtc">The UTC time when the package sale ends (exclusive), or <c>null</c> when always on sale.</param>
public sealed record CashShopPrice(int PackageSequence, int PriceSequence, int Price, CashShopCoinType CoinType, DateTime? SaleEndUtc = null)
{
    /// <summary>
    /// Gets the prices of everything which can be bought now. The web game shows only these packages and options.
    /// </summary>
    /// <remarks>
    /// Left out is what can't be bought: packages which are off sale or outside their sale window, products which can't be delivered, and numbers
    /// which belong to several packages or to several options of a package.
    /// </remarks>
    /// <param name="configuration">The catalog.</param>
    /// <param name="canDeliver">Tells whether a product can be delivered; <c>null</c>, if all can.</param>
    /// <param name="utcNow">Optional UTC timestamp used to evaluate timed sales; defaults to <see cref="DateTime.UtcNow"/>.</param>
    /// <returns>The prices.</returns>
    public static IReadOnlyList<CashShopPrice> GetOffered(CashShopConfiguration configuration, Func<CashShopProduct, bool>? canDeliver = null, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var prices = new List<CashShopPrice>();
        foreach (var package in configuration.Packages.GroupBy(p => p.PackageSequence).Where(g => g.Count() == 1).Select(g => g.Single()).Where(p => p.IsForSale && p.IsWithinSaleWindow(now)).OrderBy(p => p.PackageSequence))
        {
            if (package.IsBundle)
            {
                if (package.Products.Count > 0 && package.Products.All(CanDeliver))
                {
                    Add(0, package.Price);
                }

                continue;
            }

            foreach (var option in package.Products.GroupBy(p => p.PriceSequence).Where(g => g.Count() == 1).Select(g => g.Single()).Where(CanDeliver))
            {
                Add(option.PriceSequence, option.Price);
            }

            void Add(int priceSequence, int price)
            {
                if (price >= 0)
                {
                    prices.Add(new CashShopPrice(package.PackageSequence, priceSequence, price, package.CoinType, package.SaleEndUtc));
                }
            }
        }

        return prices;

        bool CanDeliver(CashShopProduct product) => canDeliver?.Invoke(product) ?? true;
    }
}
