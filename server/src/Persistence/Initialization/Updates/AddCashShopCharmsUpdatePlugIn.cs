// <copyright file="AddCashShopCharmsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.PlugIns;

/// <summary>
/// This update adds the items of the cash shop which didn't exist yet: the figurines and charms, the Talismans of
/// Resurrection and Mobility, the Open Access Ticket to Varka Map 7 and the Goblin Points of the packages.
/// </summary>
/// <remarks>
/// It puts packages on sale only if none of their products is time-limited, so an existing server doesn't sell
/// time-limited products until its host turns them on.
/// </remarks>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("D2A7C5B8-1E64-4F39-8B70-95C3E0F6A41D")]
public class AddCashShopCharmsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Cash shop charms, talismans and Goblin Points";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds the figurines and charms, the Talismans of Resurrection and Mobility, the Open Access Ticket to Varka Map 7 and the Goblin Points of the cash shop packages.";

    private const byte MiscGroup = 13;
    private const byte PotionGroup = 14;
    private const short GoblinGoldCoin = 120;

    /// <summary>
    /// The item numbers (group 13) of the products by their product sequence.
    /// </summary>
    private static readonly IReadOnlyDictionary<int, short> ProductItems = new Dictionary<int, short>
    {
        { 40, 69 },
        { 41, 70 },
        { 79, 127 },
        { 459, 128 },
        { 460, 129 },
        { 461, 130 },
        { 462, 132 },
        { 463, 134 },
    };

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 5, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    /// <remarks>The items get the item rule flags, so these have to exist first.</remarks>
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(AddItemRuleFlagsPlugIn).GUID, typeof(KeepTimeLimitedPackagesOffUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var addedItems = new CashShopCharmItems(context, gameConfiguration).CreateItems();
        ItemRules.Apply(addedItems);
        AssignCashShopProducts(gameConfiguration);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Assigns the items to the products of the in-game shop, which were created without them. The product sequences
    /// only identify these products in the script which comes with the game client, so a configuration which uses a
    /// custom script stays untouched.
    /// </summary>
    private static void AssignCashShopProducts(GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.CashShopConfiguration is not { } configuration
            || !CashShopInitializer.UsesClientScript(configuration))
        {
            return;
        }

        foreach (var package in configuration.Packages)
        {
            var assigned = false;
            foreach (var product in package.Products.Where(p => p.ItemDefinition is null))
            {
                if (ProductItems.TryGetValue(product.ProductSequence, out var number))
                {
                    product.ItemDefinition = gameConfiguration.Items.FirstOrDefault(item => item.Group == MiscGroup && item.Number == number);
                }
                else if (CashShopCharmItems.GoblinPointsOfProducts.TryGetValue(product.ProductSequence, out var points))
                {
                    product.ItemDefinition = gameConfiguration.Items.FirstOrDefault(item => item.Group == PotionGroup && item.Number == GoblinGoldCoin);
                    product.Quantity = points;
                }
                else
                {
                    continue;
                }

                assigned |= product.ItemDefinition is not null;
            }

            if (assigned && package.Products.All(product => product.CanBeDeliveredPermanently()))
            {
                package.IsForSale = true;
            }
        }
    }
}
