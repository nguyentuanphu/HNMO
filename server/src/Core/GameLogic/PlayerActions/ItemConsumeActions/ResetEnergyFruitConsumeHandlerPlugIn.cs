// <copyright file="ResetEnergyFruitConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses an Energy Reset Fruit (13:57) to refund Energy points.</summary>
[Guid("B2200005-4E12-4F55-9A11-000000000057")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetEnergyFruitConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ResetEnergyFruitConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetEnergyFruitConsumeHandlerPlugIn : ResetFruitConsumeHandlerBase
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(57, 13);

    /// <inheritdoc />
    protected override AttributeDefinition TargetStat => Stats.BaseEnergy;
}
