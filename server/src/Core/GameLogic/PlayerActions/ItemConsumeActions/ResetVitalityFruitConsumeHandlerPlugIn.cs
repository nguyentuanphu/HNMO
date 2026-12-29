// <copyright file="ResetVitalityFruitConsumeHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Uses a Vitality Reset Fruit (13:56) to refund Vitality points.</summary>
[Guid("B2200004-4E12-4F55-9A11-000000000056")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetVitalityFruitConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ResetVitalityFruitConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetVitalityFruitConsumeHandlerPlugIn : ResetFruitConsumeHandlerBase
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(56, 13);

    /// <inheritdoc />
    protected override AttributeDefinition TargetStat => Stats.BaseVitality;
}
