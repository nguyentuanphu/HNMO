// <copyright file="CashShopPackageUpgradeRow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Summary of a <c>config."CashShopPackage"</c> row evaluated during legacy database upgrade.</summary>
/// <param name="Id">The package row identifier.</param>
/// <param name="PackageSequence">The client-facing package sequence.</param>
/// <param name="IsForSale">Whether the package is currently enabled for sale.</param>
/// <param name="IsBundle">Whether the package is sold as a bundle.</param>
/// <param name="Price">The bundle price (ignored for non-bundles).</param>
/// <param name="ProductCount">Total number of attached products.</param>
/// <param name="AllProductsValid">Whether every attached product has a positive quantity, non-negative duration, and an active item definition.</param>
/// <param name="HasValidSingleProduct">Whether at least one attached product has a non-negative price, positive quantity, non-negative duration, and an active item definition.</param>
public sealed record CashShopPackageUpgradeRow(
    Guid Id,
    int PackageSequence,
    bool IsForSale,
    bool IsBundle,
    int Price,
    int ProductCount,
    bool AllProductsValid,
    bool HasValidSingleProduct);
