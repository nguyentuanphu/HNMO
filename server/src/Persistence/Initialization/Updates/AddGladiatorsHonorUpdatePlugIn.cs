// <copyright file="AddGladiatorsHonorUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.Persistence.Initialization.VersionSeasonSix.Maps;
using HNMO.PlugIns;

/// <summary>
/// This update adds Gladiator's Honor with its effect, the attribute which tells that a character is in Vulcanus,
/// and the package of the cash shop.
/// </summary>
/// <remarks>
/// The package is time-limited, so an existing server doesn't sell it until its host turns it on, like the other ones.
/// </remarks>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("8E1F6B24-C95D-4A07-B3E8-70D42A9C5F16")]
public class AddGladiatorsHonorUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Gladiator's Honor";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds Gladiator's Honor: more experience and item drops in Vulcanus for one hour. Its package in the cash shop is off until you put it on sale.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(AddCashShopCharmsUpdatePlugIn).GUID, typeof(SealItemDropRateUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        this.AddStatIfNotExists(context, gameConfiguration, Stats.IsInVulcanus);
        MarkVulcanus(context, gameConfiguration);
        // Only this item: the host may have deleted other buff items.
        if (new BuffItems(context, gameConfiguration).CreateGladiatorsHonor() is { } item)
        {
            ItemRules.Apply([item]);
        }

        if (gameConfiguration.CashShopConfiguration is { } cashShop
            && CashShopInitializer.UsesClientScript(cashShop)
            && cashShop.Packages.All(package => package.PackageSequence != CashShopInitializer.GladiatorsHonorPackage))
        {
            new CashShopInitializer(context, gameConfiguration).AddGladiatorsHonorPackage(cashShop).IsForSale = false;
        }

        return ValueTask.CompletedTask;
    }

    private static void MarkVulcanus(IContext context, GameConfiguration gameConfiguration)
    {
        var attribute = Stats.IsInVulcanus.GetPersistent(gameConfiguration);
        foreach (var map in gameConfiguration.Maps.Where(map => map.Number == Vulcanus.Number))
        {
            if (map.CharacterPowerUpDefinitions.Any(powerUp => powerUp.TargetAttribute == attribute))
            {
                continue;
            }

            var mark = context.CreateNew<PowerUpDefinition>();
            mark.TargetAttribute = attribute;
            mark.Boost = context.CreateNew<PowerUpDefinitionValue>();
            mark.Boost.ConstantValue.Value = 1;
            mark.Boost.ConstantValue.AggregateType = AggregateType.AddRaw;
            map.CharacterPowerUpDefinitions.Add(mark);
        }
    }
}
