// <copyright file="ISkillAnimationCounterStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Says how the client counts the uses of a skill.</summary>
[Guid("09DE8B97-7398-4AC6-8981-5E3D9AB77C9E")]
[PlugInPoint("Skill animation counters", "Says how the client counts the uses of a skill.")]
public interface ISkillAnimationCounterStrategy : IStrategyPlugIn<short>
{
    /// <summary>Checks whether a use has a place in the count.</summary>
    /// <param name="animationCounter">The number which the client gave to the use.</param>
    /// <returns><c>true</c> if it has.</returns>
    bool IsAnimationCounted(byte animationCounter);

    /// <summary>Gets the use to which a hit belongs.</summary>
    /// <param name="hitCounter">The number which the client gave to the hit.</param>
    /// <param name="lastCounter">The number of the last use of the skill.</param>
    /// <returns>The number of the use.</returns>
    byte GetAnimationCounterOfHit(byte hitCounter, byte lastCounter);
}
