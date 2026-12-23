// <copyright file="SkillAnimationCounterStrategyBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AnimationCounters;

/// <summary>The client counts the uses as usual: 0 isn't counted, and a hit names its use.</summary>
public abstract class SkillAnimationCounterStrategyBase : ISkillAnimationCounterStrategy
{
    /// <inheritdoc />
    public abstract short Key { get; }

    /// <inheritdoc />
    public virtual bool IsAnimationCounted(byte animationCounter) => animationCounter != 0;

    /// <inheritdoc />
    public virtual byte GetAnimationCounterOfHit(byte hitCounter, byte lastCounter) => hitCounter;
}
