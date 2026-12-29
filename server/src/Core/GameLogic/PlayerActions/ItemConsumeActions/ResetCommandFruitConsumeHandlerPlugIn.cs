// <copyright file="ResetCommandFruitConsumeHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Uses a Command Reset Fruit (13:58) to refund Leadership points.</summary>
[Guid("B2200006-4E12-4F55-9A11-000000000058")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetCommandFruitConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ResetCommandFruitConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetCommandFruitConsumeHandlerPlugIn : ResetFruitConsumeHandlerBase
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(58, 13);

    /// <inheritdoc />
    protected override AttributeDefinition TargetStat => Stats.BaseLeadership;
}
