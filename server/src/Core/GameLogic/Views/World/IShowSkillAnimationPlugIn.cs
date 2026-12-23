// <copyright file="IShowSkillAnimationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.DataModel.Configuration;

/// <summary>Shows skills which are used on a target.</summary>
public interface IShowSkillAnimationPlugIn : IViewPlugIn
{
    /// <summary>Shows a skill.</summary>
    /// <param name="attacker">Who uses it.</param>
    /// <param name="target">The target, if there is one.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="effectApplied">Whether its effect works on the target.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, Skill skill, bool effectApplied);

    /// <summary>Shows a skill.</summary>
    /// <param name="attacker">Who uses it.</param>
    /// <param name="target">The target, if there is one.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="effectApplied">Whether its effect works on the target.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, short skillNumber, bool effectApplied);

    /// <summary>Shows that a combo was completed.</summary>
    /// <param name="attacker">Who completed it.</param>
    /// <param name="target">The target, if there is one.</param>
    /// <returns>The task.</returns>
    ValueTask ShowComboAnimationAsync(IAttacker attacker, IAttackable? target);

    /// <summary>Shows that somebody begins to charge Nova.</summary>
    /// <param name="attacker">Who does it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowNovaStartAsync(IAttacker attacker);
}
