// <copyright file="ResetAgilityFruitConsumeHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Uses an Agility Reset Fruit (13:55) to refund Agility points.</summary>
[Guid("B2200003-4E12-4F55-9A11-000000000055")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetAgilityFruitConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ResetAgilityFruitConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetAgilityFruitConsumeHandlerPlugIn : ResetFruitConsumeHandlerBase
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(55, 13);

    /// <inheritdoc />
    protected override AttributeDefinition TargetStat => Stats.BaseAgility;
}
