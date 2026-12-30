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
public sealed record CashShopPrice(int PackageSequence, int PriceSequence, int Price, CashShopCoinType CoinType)
{
    /// <summary>
    /// Gets all prices of the catalog which a purchase can cost.
    /// </summary>
    /// <remarks>
    /// Numbers which belong to several packages, or to several options of a package, are left out: they can't be bought.
    /// </remarks>
    /// <param name="configuration">The catalog.</param>
    /// <returns>The prices.</returns>
    public static IReadOnlyList<CashShopPrice> GetAll(CashShopConfiguration configuration)
    {
        var prices = new List<CashShopPrice>();
        foreach (var package in configuration.Packages.Where(p => p.IsForSale).GroupBy(p => p.PackageSequence).Where(g => g.Count() == 1).Select(g => g.Single()).OrderBy(p => p.PackageSequence))
        {
            if (package.IsBundle)
            {
                Add(0, package.Price);
                continue;
            }

            foreach (var option in package.Products.GroupBy(p => p.PriceSequence).Where(g => g.Count() == 1).Select(g => g.Single()))
            {
                Add(option.PriceSequence, option.Price);
            }

            void Add(int priceSequence, int price)
            {
                if (price >= 0)
                {
                    prices.Add(new CashShopPrice(package.PackageSequence, priceSequence, price, package.CoinType));
                }
            }
        }

        return prices;
    }
}
