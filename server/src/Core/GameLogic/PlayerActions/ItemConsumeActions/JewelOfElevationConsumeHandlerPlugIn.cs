// <copyright file="JewelOfElevationConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Jewel of Elevation (14:161) to add a Harmony option (60% chance) on Lucky Armor only.</summary>
[Guid("B2200012-4E12-4F55-9A11-000000000161")]
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelOfElevationConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.JewelOfElevationConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class JewelOfElevationConsumeHandlerPlugIn : ItemUpgradeConsumeHandlerPlugIn
{
    /// <summary>Default success chance for Jewel of Elevation.</summary>
    public const double DefaultSuccessChance = 0.6;

    /// <summary>Initializes a new instance of the <see cref="JewelOfElevationConsumeHandlerPlugIn"/> class.</summary>
    public JewelOfElevationConsumeHandlerPlugIn()
        : base(new(ItemOptionTypes.HarmonyOption, true, false, DefaultSuccessChance, ItemFailResult.None))
    {
    }

    /// <inheritdoc />
    public override ItemIdentifier Key => new(161, 14);

    /// <inheritdoc />
    protected override async ValueTask<bool> ModifyAsync(Player player, Item targetItem)
    {
        if (!LuckyArmorRules.IsLuckyArmor(targetItem))
        {
            return false;
        }

        return await base.ModifyAsync(player, targetItem).ConfigureAwait(false);
    }
}
