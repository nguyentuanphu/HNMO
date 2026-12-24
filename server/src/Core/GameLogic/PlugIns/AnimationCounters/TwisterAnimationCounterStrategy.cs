// <copyright file="TwisterAnimationCounterStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Each use of a Twister counts, and a hit without a number belongs to the last one.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TwisterAnimationCounterStrategy_Name), Description = nameof(PlugInResources.TwisterAnimationCounterStrategy_Description), ResourceType = typeof(PlugInResources))]
[Guid("DABF3A3F-7ED4-49C0-AA14-11DFAA06811B")]
public class TwisterAnimationCounterStrategy : SkillAnimationCounterStrategyBase
{
    /// <inheritdoc />
    public override short Key => 8;

    /// <inheritdoc />
    public override bool IsAnimationCounted(byte animationCounter) => true;

    /// <inheritdoc />
    public override byte GetAnimationCounterOfHit(byte hitCounter, byte lastCounter) => hitCounter == 0 ? lastCounter : hitCounter;
}
