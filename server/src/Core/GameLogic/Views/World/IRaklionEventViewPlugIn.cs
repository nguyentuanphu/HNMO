// <copyright file="IRaklionEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.GameLogic.Raklion;

/// <summary>Shows the event in the hatchery of Raklion.</summary>
public interface IRaklionEventViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the event to a player who asks for it.</summary>
    /// <param name="state">How far the event is.</param>
    /// <param name="selupanState">How far the fight against Selupan is.</param>
    /// <param name="canEnter">Whether the player can enter.</param>
    /// <param name="remainingTime">The time until the next state.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStateInfoAsync(RaklionState state, SelupanState selupanState, bool canEnter, TimeSpan remainingTime);

    /// <summary>Shows the state to a player who comes in.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCurrentStateAsync(RaklionState state);

    /// <summary>Shows a new state.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStateChangeAsync(RaklionState state);

    /// <summary>Shows a new state of the fight against Selupan.</summary>
    /// <param name="selupanState">The state.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSelupanStateAsync(SelupanState selupanState);

    /// <summary>Shows how the fight has ended.</summary>
    /// <param name="success">Whether the players have won.</param>
    /// <returns>The task.</returns>
    ValueTask ShowBattleResultAsync(bool success);

    /// <summary>Shows a skill of Selupan.</summary>
    /// <param name="selupan">Selupan.</param>
    /// <param name="target">The target; <c>null</c> for Selupan itself.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSelupanSkillAsync(IAttacker selupan, IAttackable? target, SelupanSkill skill);

    /// <summary>Shows the stab of an Iron Knight.</summary>
    /// <param name="ironKnight">The Iron Knight.</param>
    /// <param name="target">The target.</param>
    /// <returns>The task.</returns>
    ValueTask ShowIronKnightStabAsync(IAttacker ironKnight, IAttackable target);
}
