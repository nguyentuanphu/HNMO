// <copyright file="CashShopCatalogCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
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
    /// Determines whether an item definition is allowed under an optional maximum game version cap.
    /// </summary>
    /// <param name="item">The item definition.</param>
    /// <param name="maxItemVersion">The optional maximum game version (e.g. <see cref="GameVersion.Version097d"/>).</param>
    /// <returns><c>true</c> when allowed; otherwise <c>false</c>.</returns>
    public static bool IsItemAllowedInVersion(ItemDefinition? item, GameVersion? maxItemVersion) =>
        item is null
        || maxItemVersion is not { } cap
        || item.IntroducedIn == GameVersion.Unknown
        || item.IntroducedIn <= cap;

    /// <summary>
    /// Determines whether a player can buy the package: it's for sale, and its products can be
    /// delivered — all of them for a bundle, at least one price option otherwise.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c>, if the package can be bought; otherwise, <c>false</c>.</returns>
    public static bool IsSellable(CashShopPackage package) => IsSellable(package, null);

    /// <summary>
    /// Determines whether a player can buy the package within the optional <paramref name="maxItemVersion"/> cap.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="maxItemVersion">Optional maximum allowed <see cref="ItemDefinition.IntroducedIn"/> version.</param>
    /// <returns><c>true</c>, if the package can be bought; otherwise, <c>false</c>.</returns>
    public static bool IsSellable(CashShopPackage package, GameVersion? maxItemVersion)
    {
        if (!package.IsForSale || package.Products.Count == 0)
        {
            return false;
        }

        if (maxItemVersion is not null && package.Products.Any(p => !IsItemAllowedInVersion(p.ItemDefinition, maxItemVersion)))
        {
            return false;
        }

        // The game server refuses negative prices, which would add coins.
        return package.IsBundle
            ? package.Price >= 0 && package.Products.All(product => product.CanBeDelivered())
            : package.Products.Any(product => product.CanBeDelivered() && product.Price >= 0);
    }

    /// <summary>
    /// Gets the problems of a package, as localized texts.
    /// </summary>
    /// <param name="configuration">The cash shop configuration which contains the package.</param>
    /// <param name="package">The package.</param>
    /// <returns>The problems; empty, if there are none.</returns>
    public static IReadOnlyList<string> GetIssues(CashShopConfiguration configuration, CashShopPackage package) =>
        GetIssues(configuration, package, null);

    /// <summary>
    /// Gets the problems of a package, as localized texts, including version-cap violations.
    /// </summary>
    /// <param name="configuration">The cash shop configuration which contains the package.</param>
    /// <param name="package">The package.</param>
    /// <param name="maxItemVersion">Optional maximum allowed <see cref="ItemDefinition.IntroducedIn"/> version.</param>
    /// <returns>The problems; empty, if there are none.</returns>
    public static IReadOnlyList<string> GetIssues(CashShopConfiguration configuration, CashShopPackage package, GameVersion? maxItemVersion)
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

                if (!IsItemAllowedInVersion(product.ItemDefinition, maxItemVersion))
                {
                    var itemName = product.ItemDefinition.Name.ToString() is { Length: > 0 } localized
                        ? localized
                        : (product.ItemDefinition.Name.ValueInNeutralLanguage is { Length: > 0 } neutral
                            ? neutral
                            : $"{product.ItemDefinition.Group}:{product.ItemDefinition.Number}");
                    issues.Add(string.Format(
                        CultureInfo.CurrentUICulture,
                        L("Price option {0}: '{1}' ({2}) requires a newer version than 0.97d.", "Mức giá {0}: '{1}' ({2}) yêu cầu phiên bản mới hơn 0.97d."),
                        product.PriceSequence,
                        itemName,
                        product.ItemDefinition.IntroducedIn));
                }

                if (product.Duration > TimeSpan.Zero)
                {
                    issues.Add(string.Format(Resources.CashShopIssueTimeLimited, product.PriceSequence));
                }
            }
        }

        return issues;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
