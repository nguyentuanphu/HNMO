// <copyright file="MultiShotAnimationCounterStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>A hit of a Multi-Shot without a number belongs to the last use.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MultiShotAnimationCounterStrategy_Name), Description = nameof(PlugInResources.MultiShotAnimationCounterStrategy_Description), ResourceType = typeof(PlugInResources))]
[Guid("38EFC180-911C-4AE5-B423-EB7712527ADB")]
public class MultiShotAnimationCounterStrategy : SkillAnimationCounterStrategyBase
{
    /// <inheritdoc />
    public override short Key => 235;

    /// <inheritdoc />
    public override byte GetAnimationCounterOfHit(byte hitCounter, byte lastCounter) => hitCounter == 0 ? lastCounter : hitCounter;
}
