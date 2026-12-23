// <copyright file="MultiShotAnimationCounterStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>A hit of a Multi-Shot without a number belongs to the last use.</summary>
[PlugIn]
[Guid("38EFC180-911C-4AE5-B423-EB7712527ADB")]
public class MultiShotAnimationCounterStrategy : SkillAnimationCounterStrategyBase
{
    /// <inheritdoc />
    public override short Key => 235;

    /// <inheritdoc />
    public override byte GetAnimationCounterOfHit(byte hitCounter, byte lastCounter) => hitCounter == 0 ? lastCounter : hitCounter;
}
