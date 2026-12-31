// <copyright file="ElevationJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration.Items;
using HNMO.PlugIns;

/// <summary>
/// The consume handler for the jewel of elevation: it adds a random harmony option to a lucky armor which has none.
/// </summary>
[Guid("5B0E6E0A-93C5-4C0B-8E57-2D4F7A1C9B36")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ElevationJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ElevationJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ElevationJewelConsumeHandlerPlugIn : ItemUpgradeConsumeHandlerPlugIn
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ElevationJewelConsumeHandlerPlugIn" /> class.
    /// </summary>
    /// <remarks>The rate is the one of the jewel of harmony (owner's decision, 2026-12-27); no original rate is known.</remarks>
    public ElevationJewelConsumeHandlerPlugIn()
        : base(new ItemUpgradeConfiguration(ItemOptionTypes.HarmonyOption, true, false, 0.6, ItemFailResult.None))
    {
    }

    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.JewelOfElevation;

    /// <inheritdoc />
    protected override bool ItemCanHaveOption(Item item) =>
        item.Definition?.IsLuckyArmor() is true && base.ItemCanHaveOption(item);
}
