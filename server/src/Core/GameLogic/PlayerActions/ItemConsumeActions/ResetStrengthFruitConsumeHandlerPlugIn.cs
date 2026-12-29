// <copyright file="ResetStrengthFruitConsumeHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Uses a Strength Reset Fruit (13:54) to refund Strength points.</summary>
[Guid("B2200002-4E12-4F55-9A11-000000000054")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetStrengthFruitConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ResetStrengthFruitConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetStrengthFruitConsumeHandlerPlugIn : ResetFruitConsumeHandlerBase
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(54, 13);

    /// <inheritdoc />
    protected override AttributeDefinition TargetStat => Stats.BaseStrength;
}
