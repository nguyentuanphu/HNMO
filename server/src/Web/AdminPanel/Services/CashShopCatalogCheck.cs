// <copyright file="CashShopCatalogCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Properties;

/// <summary>
/// Checks the packages of the cash shop catalog for problems, which the catalog editor shows.
/// </summary>
public static class CashShopCatalogCheck
{
    /// <summary>
    /// Determines whether Classic (<c>0.97d</c>) realm features are currently enabled by <see cref="IHubFeatureGate"/>
    /// (<c>whitelabel-classic:classic</c>).
    /// </summary>
    /// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns><see langword="true"/> when Classic mode is allowed; otherwise <see langword="false"/>.</returns>
    public static bool IsClassicModeAllowed(IHubFeatureGate? featureGate = null)
        => (featureGate ?? HubFeatureGate.Default).IsRealmAllowed("classic");

    /// <summary>
    /// Determines whether the configuration represents a Classic <c>0.97d</c> realm AND Classic mode is enabled
    /// under <see cref="IHubFeatureGate"/> (<c>whitelabel-classic:classic</c>).
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns><see langword="true"/> when Classic <c>0.97d</c> mode is both configured and enabled.</returns>
    public static bool IsClassic097dAllowed(GameConfiguration? gameConfiguration, IHubFeatureGate? featureGate = null)
        => IsClassic097dConfiguration(gameConfiguration) && IsClassicModeAllowed(featureGate);

    /// <summary>
    /// Determines whether the loaded configuration represents a Classic <c>0.97d</c> realm (bounded to
    /// <see cref="GameVersion.Version097d"/>) so post-<c>0.97d</c> items are excluded from the cash shop catalog.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns><c>true</c> if the configuration is scoped to <see cref="GameVersion.Version097d"/> or older.</returns>
    public static bool IsClassic097dConfiguration(GameConfiguration? gameConfiguration)
    {
        if (gameConfiguration is null)
        {
            return false;
        }

        // TODO: Read the explicit Classic realm flag once the Classic (0.97d) realm track lands, instead of inferring from active version metadata.
        var activeMaps = gameConfiguration.Maps.Where(m => m.IsActive && m.IntroducedIn > GameVersion.Unknown).ToList();
        if (activeMaps.Count > 0)
        {
            return activeMaps.All(m => m.IntroducedIn <= GameVersion.Version097d);
        }

        var activeClasses = gameConfiguration.CharacterClasses.Where(c => c.IsActive && c.IntroducedIn > GameVersion.Unknown).ToList();
        if (activeClasses.Count > 0)
        {
            return activeClasses.All(c => c.IntroducedIn <= GameVersion.Version097d);
        }

        var versionedItems = gameConfiguration.Items.Where(i => i.IsActive && i.IntroducedIn > GameVersion.Unknown).ToList();
        return versionedItems.Count > 0 && versionedItems.All(i => i.IntroducedIn <= GameVersion.Version097d);
    }

    /// <summary>
    /// Determines whether the active panel season runs in Classic 0.97d catalog mode.
    /// </summary>
    /// <param name="season">The active panel season key.</param>
    /// <returns><c>true</c>, when Classic 0.97d is selected.</returns>
    public static bool IsClassic097dConfiguration(string? season)
    {
        // TODO: switch to explicit Classic realm flag once classic-097d merges.
        return string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.Ordinal);
    }

    /// <summary>
    /// Determines whether an item definition is permitted in the Classic 0.97d catalog mode.
    /// </summary>
    /// <param name="item">The item definition.</param>
    /// <returns><c>true</c>, when active and introduced in version 0.97d, earlier, or <see cref="GameVersion.Unknown"/>.</returns>
    public static bool IsAllowedInClassic097d(ItemDefinition? item) =>
        item is not null
        && item.IsActive
        && (item.IntroducedIn == GameVersion.Unknown || item.IntroducedIn <= GameVersion.Version097d);

    /// <summary>
    /// Determines whether a player can buy the package: it's for sale, and its products can be
    /// delivered — all of them for a bundle, at least one price option otherwise.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c>, if the package can be bought; otherwise, <c>false</c>.</returns>
    public static bool IsSellable(CashShopPackage package) => IsSellable(package, classicOnly: false);

    /// <summary>
    /// Determines whether a player can buy the package, optionally enforcing Classic 0.97d item limits.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d catalog rules apply.</param>
    /// <returns><c>true</c>, if the package can be bought; otherwise, <c>false</c>.</returns>
    public static bool IsSellable(CashShopPackage package, bool classicOnly) => IsSellable(package, classicOnly, DateTime.UtcNow);

    /// <summary>
    /// Determines whether a player can buy the package at <paramref name="utcNow"/>, optionally enforcing Classic 0.97d item limits.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d catalog rules apply.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c>, if the package can be bought; otherwise, <c>false</c>.</returns>
    public static bool IsSellable(CashShopPackage package, bool classicOnly, DateTime utcNow) =>
        package.IsForSale && package.IsWithinSaleWindow(utcNow) && CanBeSold(package, classicOnly);

    /// <summary>
    /// Determines whether a player could buy the package if it was for sale: its products can be
    /// delivered — all of them for a bundle, at least one price option otherwise.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d catalog rules apply.</param>
    /// <returns><c>true</c>, if the package could be bought; otherwise, <c>false</c>.</returns>
    public static bool CanBeSold(CashShopPackage package, bool classicOnly)
    {
        if (package.Products.Count == 0)
        {
            return false;
        }

        // The game server refuses negative prices, which would add coins.
        return package.IsBundle
            ? package.Price >= 0 && package.Products.All(product => product.CanBeDelivered() && (!classicOnly || IsAllowedInClassic097d(product.ItemDefinition)))
            : package.Products.Any(product => product.CanBeDelivered() && product.Price >= 0 && (!classicOnly || IsAllowedInClassic097d(product.ItemDefinition)));
    }

    /// <summary>
    /// Gets the problems of a package, as localized texts.
    /// </summary>
    /// <param name="configuration">The cash shop configuration which contains the package.</param>
    /// <param name="package">The package.</param>
    /// <returns>The problems; empty, if there are none.</returns>
    public static IReadOnlyList<string> GetIssues(CashShopConfiguration configuration, CashShopPackage package) =>
        GetIssues(configuration, package, classicOnly: false);

    /// <summary>
    /// Gets the problems of a package, as localized texts, optionally checking Classic 0.97d compatibility.
    /// </summary>
    /// <param name="configuration">The cash shop configuration which contains the package.</param>
    /// <param name="package">The package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d catalog rules apply.</param>
    /// <returns>The problems; empty, if there are none.</returns>
    public static IReadOnlyList<string> GetIssues(CashShopConfiguration configuration, CashShopPackage package, bool classicOnly)
    {
        var issues = new List<string>();
        if (package.Products.Count == 0)
        {
            issues.Add(Resources.CashShopIssueNoProducts);
        }

        if (configuration.Packages.Count(p => p.PackageSequence == package.PackageSequence) > 1)
        {
            issues.Add(string.Format(Resources.CashShopIssueDuplicatePackageSequence, package.PackageSequence));
        }

        foreach (var duplicate in package.Products.GroupBy(p => p.PriceSequence).Where(g => g.Count() > 1))
        {
            issues.Add(string.Format(Resources.CashShopIssueDuplicatePriceSequence, duplicate.Key));
        }

        if (package.IsBundle && package.Price < 0)
        {
            issues.Add(Resources.CashShopIssueNegativeBundlePrice);
        }

        if (!package.HasValidSaleWindow())
        {
            issues.Add(L(
                "Sale end time must be after the sale start time.",
                "Thời gian kết thúc bán phải sau thời gian bắt đầu bán."));
        }

        foreach (var product in package.Products.OrderBy(p => p.PriceSequence))
        {
            if (!package.IsBundle && product.Price < 0)
            {
                issues.Add(string.Format(Resources.CashShopIssueNegativePrice, product.PriceSequence));
            }

            if (product.Quantity < 1)
            {
                issues.Add(string.Format(Resources.CashShopIssueInvalidQuantity, product.PriceSequence));
            }

            if (product.ItemDefinition is null)
            {
                issues.Add(string.Format(Resources.CashShopIssueMissingItem, product.PriceSequence));
            }
            else
            {
                if (!product.ItemDefinition.IsActive)
                {
                    issues.Add(string.Format(Resources.CashShopIssueInactiveItem, product.PriceSequence));
                }

                if (product.Duration > TimeSpan.Zero && !product.CanBeDelivered())
                {
                    issues.Add(string.Format(Resources.CashShopIssueTimeLimited, product.PriceSequence));
                }

                if (classicOnly && !IsAllowedInClassic097d(product.ItemDefinition))
                {
                    var effectiveCulture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                        ? CultureInfo.GetCultureInfo("vi")
                        : CultureInfo.GetCultureInfo("en");
                    var itemName = product.ItemDefinition.Name.GetTranslation(effectiveCulture) is { Length: > 0 } localized
                        ? localized
                        : (product.ItemDefinition.Name.ValueInNeutralLanguage is { Length: > 0 } neutral
                            ? neutral
                            : $"{product.ItemDefinition.Group}:{product.ItemDefinition.Number}");
                    issues.Add(L(
                        $"Product {product.PriceSequence} ({itemName}) is not allowed in Classic 0.97d.",
                        $"Sản phẩm {product.PriceSequence} ({itemName}) không thuộc Classic 0.97d."));
                }
            }
        }

        return issues;
    }

    /// <summary>Gets diagnostic badge descriptors for a package (missing ItemDefinition, inactive delivery, host-hidden, or ready).</summary>
    /// <param name="package">The cash shop package.</param>
    /// <param name="classicOnly">Whether Classic 0.97d catalog rules apply.</param>
    /// <returns>Ordered list of diagnostic badges.</returns>
    public static IReadOnlyList<(string Key, string CssClass, string Label)> GetDiagnosticBadges(
        CashShopPackage package,
        bool classicOnly)
    {
        var badges = new List<(string Key, string CssClass, string Label)>();
        var hasMissingItem = package.Products.Any(p => p.ItemDefinition is null);
        var hasInactiveDelivery = package.Products.Any(p =>
            p.ItemDefinition is { IsActive: false }
            || (p.ItemDefinition is not null && !p.CanBeDelivered()));

        if (hasMissingItem)
        {
            badges.Add(("missing-item", "text-bg-danger", L("Missing ItemDefinition", "Thiếu ItemDefinition")));
        }

        if (hasInactiveDelivery)
        {
            badges.Add(("inactive-delivery", "text-bg-warning", L("Inactive delivery", "Giao vật phẩm chưa bật")));
        }

        if (!package.IsForSale)
        {
            badges.Add(("host-hidden", "text-bg-secondary", L("Host-hidden", "Chủ máy đang ẩn")));
        }

        switch (package.GetSaleWindowState(DateTime.UtcNow))
        {
            case CashShopSaleWindowState.Invalid:
                badges.Add(("sale-invalid", "text-bg-danger", L("Invalid sale window", "Lịch bán không hợp lệ")));
                break;
            case CashShopSaleWindowState.NotStarted:
                badges.Add(("sale-scheduled", "text-bg-info", L("Scheduled", "Chưa mở bán")));
                break;
            case CashShopSaleWindowState.Ended:
                badges.Add(("sale-ended", "text-bg-secondary", L("Sale ended", "Đã hết hạn bán")));
                break;
            case CashShopSaleWindowState.Active:
                badges.Add(("sale-active", "text-bg-warning", L("Limited time", "Bán có thời hạn")));
                break;
        }

        if (badges.Count == 0 && IsSellable(package, classicOnly))
        {
            badges.Add(("ready", "text-bg-success", L("Ready", "Sẵn sàng")));
        }

        return badges;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
