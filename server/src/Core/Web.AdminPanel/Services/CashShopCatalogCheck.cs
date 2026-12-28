// <copyright file="CashShopCatalogCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

/// <summary>Validates Cash Shop packages and Classic 0.97d catalog scope (§5.5).</summary>
public static class CashShopCatalogCheck
{
    /// <summary>Determines whether <paramref name="gameConfiguration"/> represents a Classic 0.97d realm (§5.5).</summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns><c>true</c> when Classic 0.97d scope applies.</returns>
    public static bool IsClassic097dConfiguration(GameConfiguration? gameConfiguration)
    {
        // TODO: Replace this inference once an explicit Classic realm flag is wired.
        if (gameConfiguration is null)
        {
            return false;
        }

        var activeMaps = gameConfiguration.Maps?
            .Where(m => m.IsActive && m.IntroducedIn > GameVersion.Unknown)
            .ToList() ?? [];
        if (activeMaps.Count > 0)
        {
            return activeMaps.All(m => m.IntroducedIn <= GameVersion.Version097d);
        }

        var activeClasses = gameConfiguration.CharacterClasses?
            .Where(c => c.IsActive && c.IntroducedIn > GameVersion.Unknown)
            .ToList() ?? [];
        if (activeClasses.Count > 0)
        {
            return activeClasses.All(c => c.IntroducedIn <= GameVersion.Version097d);
        }

        var activeItems = gameConfiguration.Items?
            .Where(i => i.IsActive && i.IntroducedIn > GameVersion.Unknown)
            .ToList() ?? [];
        return activeItems.Count > 0 && activeItems.All(i => i.IntroducedIn <= GameVersion.Version097d);
    }

    /// <summary>Determines whether <paramref name="seasonKey"/> equals <c>"classic"</c> (ordinal case-sensitive).</summary>
    /// <param name="seasonKey">The season key.</param>
    /// <returns><c>true</c> if <paramref name="seasonKey"/> is <c>"classic"</c>.</returns>
    public static bool IsClassic097dConfiguration(string? seasonKey)
        => string.Equals(seasonKey, "classic", StringComparison.Ordinal);

    /// <summary>Determines whether <paramref name="item"/> is allowed in Classic 0.97d (§5.5).</summary>
    /// <param name="item">The item definition.</param>
    /// <returns><c>true</c> if active and introduced in Unknown or &lt;= Version097d.</returns>
    public static bool IsAllowedInClassic097d(ItemDefinition? item)
        => item is { IsActive: true } && (item.IntroducedIn == GameVersion.Unknown || item.IntroducedIn <= GameVersion.Version097d);

    /// <summary>Determines whether <paramref name="package"/> is sellable under <paramref name="classicOnly"/> (§5.5).</summary>
    /// <param name="package">The cash shop package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d restrictions apply.</param>
    /// <returns><c>true</c> if sellable.</returns>
    public static bool IsSellable(CashShopPackage package, bool classicOnly)
    {
        ArgumentNullException.ThrowIfNull(package);
        var products = package.Products;
        if (!package.IsForSale || products is null || products.Count == 0)
        {
            return false;
        }

        if (package.IsBundle)
        {
            return package.Price >= 0
                   && products.All(p => IsDeliverable(p) && (!classicOnly || IsAllowedInClassic097d(p.ItemDefinition)));
        }

        return products.Any(p =>
            IsDeliverable(p)
            && p.Price >= 0
            && (!classicOnly || IsAllowedInClassic097d(p.ItemDefinition)));
    }

    /// <summary>Returns localized validation issues for <paramref name="package"/> in exact §5.5 order.</summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="package">The cash shop package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d restrictions apply.</param>
    /// <returns>The list of issue descriptions.</returns>
    public static IReadOnlyList<string> GetIssues(GameConfiguration configuration, CashShopPackage package, bool classicOnly)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(package);

        var isVi = string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        var issues = new List<string>();
        var products = package.Products?.ToList() ?? [];

        if (products.Count == 0)
        {
            issues.Add(isVi ? "Gói này không có sản phẩm nào." : "Package has no products.");
        }

        var packages = configuration.CashShopConfiguration?.Packages;
        if (packages is not null && packages.Count(p => p.PackageSequence == package.PackageSequence) > 1)
        {
            issues.Add(isVi ? $"Trùng số thứ tự gói {package.PackageSequence}." : $"Duplicate package sequence {package.PackageSequence}.");
        }

        foreach (var dupGroup in products.GroupBy(p => p.PriceSequence).Where(g => g.Count() > 1).OrderBy(g => g.Key))
        {
            issues.Add(isVi ? $"Trùng mã giá {dupGroup.Key} trong gói." : $"Duplicate price sequence {dupGroup.Key} within package.");
        }

        if (package.IsBundle && package.Price < 0)
        {
            issues.Add(isVi ? "Giá gói tổng hợp không được âm." : "Bundle price cannot be negative.");
        }

        foreach (var product in products.OrderBy(p => p.PriceSequence))
        {
            if (!package.IsBundle && product.Price < 0)
            {
                issues.Add(isVi ? $"Sản phẩm {product.PriceSequence} có giá âm." : $"Product {product.PriceSequence} has a negative price.");
            }

            if (product.Quantity < 1)
            {
                issues.Add(isVi ? $"Sản phẩm {product.PriceSequence} có số lượng nhỏ hơn 1." : $"Product {product.PriceSequence} has quantity below 1.");
            }

            if (product.ItemDefinition is null)
            {
                issues.Add(isVi ? $"Sản phẩm {product.PriceSequence} thiếu định nghĩa vật phẩm." : $"Product {product.PriceSequence} is missing an item definition.");
                continue;
            }

            if (!product.ItemDefinition.IsActive)
            {
                issues.Add(isVi ? $"Sản phẩm {product.PriceSequence} dùng vật phẩm không hoạt động." : $"Product {product.PriceSequence} references an inactive item.");
            }

            if (product.Duration > TimeSpan.Zero)
            {
                issues.Add(isVi ? $"Sản phẩm {product.PriceSequence} có thời hạn không được hỗ trợ." : $"Product {product.PriceSequence} has a time-limited duration.");
            }

            if (classicOnly && !IsAllowedInClassic097d(product.ItemDefinition))
            {
                var itemName = ResolveItemName(product.ItemDefinition);
                issues.Add(isVi
                    ? $"Sản phẩm {product.PriceSequence} ({itemName}) không thuộc Classic 0.97d."
                    : $"Product {product.PriceSequence} ({itemName}) is not allowed in Classic 0.97d.");
            }
        }

        return issues;
    }

    private static bool IsDeliverable(CashShopProduct product)
        => product.Quantity >= 1
           && product.ItemDefinition is { IsActive: true }
           && product.Duration <= TimeSpan.Zero;

    private static string ResolveItemName(ItemDefinition item)
    {
        var localized = item.Name.GetTranslation(CultureInfo.CurrentUICulture);
        if (!string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        var neutral = item.Name.ToString();
        return !string.IsNullOrWhiteSpace(neutral) ? neutral : $"{item.Group}:{item.Number}";
    }
}
