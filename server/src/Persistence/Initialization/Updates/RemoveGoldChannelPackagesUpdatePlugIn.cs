// <copyright file="RemoveGoldChannelPackagesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// This update removes the cash shop packages which only consist of items HNMO doesn't have (the Gold Channel Ticket, the
/// premium service and the rare item tickets). Six bundles stay without the ticket, and cost less by its price.
/// </summary>
/// <remarks>
/// A package which the host has changed stays as it is. None of these packages could be sold before, because an item of
/// each was missing, so there are no bought products of them.
/// </remarks>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("6B0F4E27-93D5-4C1A-A8E6-2F7D51C08B94")]
public class RemoveGoldChannelPackagesUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Cash shop without the Gold Channel Ticket";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Removes the cash shop packages of the Gold Channel Ticket and of other items which don't exist. Six bundles stay without the ticket, at a lower price. Packages which were changed by the host stay as they are.";

    /// <summary>
    /// The packages to remove, with their original values.
    /// </summary>
    private static readonly IReadOnlyDictionary<int, OriginalPackage> RemovedPackages =
        new Dictionary<int, OriginalPackage>
        {
            { 413, new("Gold Channel Ticket", 190, CashShopCoinType.WCoinC, false, [(607, 190, 1, 86400), (608, 400, 1, 259200), (609, 800, 1, 604800), (610, 2300, 1, 2592000)]) },
            { 412, new("[Gold Channel Ticket]", 190, CashShopCoinType.WCoinP, true, [(607, 190, 1, 86400), (608, 400, 1, 259200), (609, 800, 1, 604800), (610, 2300, 1, 2592000)]) },
            { 424, new("[+GP][Gold Channel Ticket_7 Day]", 800, CashShopCoinType.WCoinP, true, [(591, 0, 40, 0), (605, 800, 1, 604800)]) },
            { 422, new("[+GP][Gold Channel Ticket_30 Day]", 2300, CashShopCoinType.WCoinP, true, [(596, 0, 115, 0), (606, 2300, 1, 2592000)]) },
            { 2052, new("[Blue] Gold Channel Package", 600, CashShopCoinType.WCoinP, true, [(1113, 600, 1, 2592000), (1114, 480, 1, 604800)]) },
            { 2051, new("[Platinum] Gold Channel Package", 1600, CashShopCoinType.WCoinP, true, [(1115, 480, 1, 1296000), (1116, 1600, 1, 2592000)]) },
            { 391, new("Rare Item Ticket 8", 100000, CashShopCoinType.GoblinPoints, true, [(585, 100000, 1, 0)]) },
            { 390, new("Rare Item Ticket 11", 60000, CashShopCoinType.GoblinPoints, true, [(584, 60000, 1, 0)]) },
            { 187, new("Premium Service", 0, CashShopCoinType.WCoinC, false, [(209, 0, 1, 0)]) },
        };

    /// <summary>
    /// The bundles which stay, with their original values. The ticket is the product without an item.
    /// </summary>
    private static readonly IReadOnlyDictionary<int, OriginalPackage> BundlesWithTicket =
        new Dictionary<int, OriginalPackage>
        {
            { 146, new("[Level up (Master)]", 1570, CashShopCoinType.WCoinP, true, [(153, 700, 1, 604800), (154, 80, 1, 0), (155, 30, 1, 86400), (156, 600, 1, 604800), (157, 80, 1, 0), (158, 80, 1, 0)]) },
            { 144, new("[Level up (normal)]", 1570, CashShopCoinType.WCoinP, true, [(152, 700, 1, 604800), (154, 80, 1, 0), (155, 30, 1, 86400), (156, 600, 1, 604800), (157, 80, 1, 0), (158, 80, 1, 0)]) },
            { 2224, new("[Normal] eX700 OBT - Celebration Package", 4500, CashShopCoinType.WCoinC, true, [(1556, 1125, 1, 2592000), (1557, 1125, 1, 2592000), (1558, 1125, 1, 2592000), (1559, 1125, 1, 2592000)]) },
            { 2223, new("[Master] eX700 OBT - Celebration Package", 4500, CashShopCoinType.WCoinC, true, [(1556, 1125, 1, 2592000), (1558, 1125, 1, 2592000), (1559, 1125, 1, 2592000), (1560, 1125, 1, 2592000)]) },
            { 2222, new("[Master] eX700 OBT - Celebration Package", 4500, CashShopCoinType.WCoinP, true, [(1556, 1125, 1, 2592000), (1558, 1125, 1, 2592000), (1559, 1125, 1, 2592000), (1560, 1125, 1, 2592000)]) },
            { 2221, new("[Normal] eX700 OBT - Celebration Package", 4500, CashShopCoinType.WCoinP, true, [(1556, 1125, 1, 2592000), (1557, 1125, 1, 2592000), (1558, 1125, 1, 2592000), (1559, 1125, 1, 2592000)]) },
        };

    private static readonly int[] TicketPriceSequences = [156, 1556];

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 6, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    /// <remarks>The Goblin Points of two of these packages are assigned by the other update.</remarks>
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(AddCashShopCharmsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.CashShopConfiguration is not { } configuration
            || !CashShopInitializer.UsesClientScript(configuration))
        {
            return;
        }

        foreach (var package in configuration.Packages.ToList())
        {
            if (RemovedPackages.TryGetValue(package.PackageSequence, out var removed)
                && IsUnchanged(package, removed)
                && package.Products.Any(product => product.ItemDefinition is null))
            {
                configuration.Packages.Remove(package);
                await context.DeleteAsync(package).ConfigureAwait(false);
            }
            else if (BundlesWithTicket.TryGetValue(package.PackageSequence, out var bundle)
                     && IsUnchanged(package, bundle)
                     && package.Products.FirstOrDefault(product => product.ItemDefinition is null && TicketPriceSequences.Contains(product.PriceSequence)) is { } ticket)
            {
                // The bundle is time-limited, so it stays off until the host puts it on sale.
                package.Price -= ticket.Price;
                package.Products.Remove(ticket);
                await context.DeleteAsync(ticket).ConfigureAwait(false);
            }
        }
    }

    private static bool IsUnchanged(CashShopPackage package, OriginalPackage original)
    {
        return package.Name.ValueInNeutralLanguage == original.Name
            && package.Price == original.Price
            && package.CoinType == original.CoinType
            && package.IsGiftable == original.IsGiftable
            && package.Products
                .Select(product => (product.PriceSequence, product.Price, product.Quantity, Seconds: (int)product.Duration.TotalSeconds))
                .Order()
                .SequenceEqual(original.Products.Order());
    }

    private sealed record OriginalPackage(string Name, int Price, CashShopCoinType CoinType, bool IsGiftable, (int PriceSequence, int Price, int Quantity, int Seconds)[] Products);
}
