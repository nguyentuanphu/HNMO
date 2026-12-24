// <copyright file="CashShopCatalogNumbers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Threading;

/// <summary>
/// Keeps the sequence numbers of the catalog fixed while it's edited. The client finds packages and products by
/// these numbers in its own files, so a number must always mean the same package or product.
/// </summary>
public sealed class CashShopCatalogNumbers
{
    private static readonly DateTime FirstDay = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly Lock NumberLock = new();

    private static int _lastNumber;

    private readonly Dictionary<CashShopPackage, int> _packages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CashShopProduct, (int Product, int Price)> _products = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopCatalogNumbers"/> class, which remembers the numbers
    /// of the saved catalog.
    /// </summary>
    /// <param name="savedConfiguration">The catalog as it's saved.</param>
    public CashShopCatalogNumbers(CashShopConfiguration? savedConfiguration)
    {
        foreach (var package in savedConfiguration?.Packages ?? [])
        {
            this._packages[package] = package.PackageSequence;
            foreach (var product in package.Products)
            {
                this._products[product] = (product.ProductSequence, product.PriceSequence);
            }
        }
    }

    /// <summary>
    /// Gets a number for a new entry. It's higher than all used ones, and it also grows with the time, so the
    /// number of a deleted entry isn't given to another one.
    /// </summary>
    /// <param name="usedNumbers">The used numbers.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns>The new number.</returns>
    public static int GetNew(IEnumerable<int> usedNumbers, DateTime utcNow)
    {
        var byTime = (int)Math.Clamp((utcNow - FirstDay).TotalMinutes, 1, int.MaxValue / 2);
        var number = Math.Max(byTime, usedNumbers.DefaultIfEmpty().Max() + 1);
        lock (NumberLock)
        {
            // Several entries can be added, or deleted and added again, within the same minute.
            _lastNumber = Math.Max(number, _lastNumber + 1);
            return _lastNumber;
        }
    }

    /// <summary>
    /// Determines whether the number of the package may be edited: only before it's saved for the first time, or
    /// to repair a number which was saved twice.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c>, if the number may be edited.</returns>
    public bool CanEdit(CashShopPackage package)
    {
        return !this._packages.TryGetValue(package, out var saved)
               || package.PackageSequence != saved
               || this._packages.Values.Count(number => number == saved) > 1;
    }

    /// <summary>
    /// Determines whether the numbers of the product may be edited, see <see cref="CanEdit(CashShopPackage)"/>.
    /// </summary>
    /// <param name="package">The package of the product.</param>
    /// <param name="product">The product.</param>
    /// <returns><c>true</c>, if the numbers may be edited.</returns>
    public bool CanEdit(CashShopPackage package, CashShopProduct product)
    {
        return !this._products.TryGetValue(product, out var saved)
               || (product.ProductSequence, product.PriceSequence) != saved
               || package.Products.Count(p => this._products.TryGetValue(p, out var other) && other.Price == saved.Price) > 1;
    }

    /// <summary>
    /// Finds a package number which would be saved twice because of an edit. Duplicates which were saved before
    /// are ignored, so that they don't block other changes.
    /// </summary>
    /// <param name="configuration">The edited catalog.</param>
    /// <returns>The number; <c>null</c>, if there is none.</returns>
    public int? FindNewDuplicatePackage(CashShopConfiguration configuration)
    {
        return configuration.Packages
            .GroupBy(p => p.PackageSequence)
            .Where(group => group.Count() > 1 && group.Any(p => !this._packages.TryGetValue(p, out var saved) || saved != p.PackageSequence))
            .Select(group => (int?)group.Key)
            .FirstOrDefault();
    }

    /// <summary>
    /// Finds a package with a price number which would be saved twice because of an edit, see <see cref="FindNewDuplicatePackage"/>.
    /// </summary>
    /// <param name="configuration">The edited catalog.</param>
    /// <returns>The package and the price number; <c>null</c>, if there is none.</returns>
    public (CashShopPackage Package, int PriceSequence)? FindNewDuplicatePrice(CashShopConfiguration configuration)
    {
        foreach (var package in configuration.Packages)
        {
            var duplicate = package.Products
                .GroupBy(p => p.PriceSequence)
                .FirstOrDefault(group => group.Count() > 1 && group.Any(p => !this._products.TryGetValue(p, out var saved) || saved.Price != p.PriceSequence));
            if (duplicate is not null)
            {
                return (package, duplicate.Key);
            }
        }

        return null;
    }
}
