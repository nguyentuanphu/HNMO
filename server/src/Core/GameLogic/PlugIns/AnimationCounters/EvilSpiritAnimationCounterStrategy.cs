// <copyright file="EvilSpiritAnimationCounterStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Each use of an Evil Spirit counts.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EvilSpiritAnimationCounterStrategy_Name), Description = nameof(PlugInResources.EvilSpiritAnimationCounterStrategy_Description), ResourceType = typeof(PlugInResources))]
[Guid("CDACDEBF-C2FF-466C-A926-4A76DA2A2DDB")]
public class EvilSpiritAnimationCounterStrategy : SkillAnimationCounterStrategyBase
{
    /// <inheritdoc />
    public override short Key => 9;

    /// <inheritdoc />
    public override bool IsAnimationCounted(byte animationCounter) => true;
}
