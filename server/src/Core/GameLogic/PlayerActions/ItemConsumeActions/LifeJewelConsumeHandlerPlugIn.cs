// <copyright file="LifeJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Jewel of Life. It adds the normal option or raises it. After a failure the option is lost.</summary>
[Guid("8AC6592D-D51C-47C9-B491-4778C615691D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LifeJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.LifeJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LifeJewelConsumeHandlerPlugIn : ItemUpgradeConsumeHandlerPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="LifeJewelConsumeHandlerPlugIn"/> class.</summary>
    public LifeJewelConsumeHandlerPlugIn()
        : base(new(ItemOptionTypes.Option, true, true, 0.5, ItemFailResult.RemoveOption))
    {
    }

    /// <inheritdoc />
    public override ItemIdentifier Key => new(16, 14);

    /// <inheritdoc />
    protected override (double Chance, int? MaximumLevel) GetLimits(Player player, double chance)
        => player.GameContext.RateTuning.GetEffectiveLifeOptionSettings(player, chance);
}
