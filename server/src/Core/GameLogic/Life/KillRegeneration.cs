// <copyright file="KillRegeneration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The regeneration of mana, health, ability and shield after a player killed a monster.
/// </summary>
public static class KillRegeneration
{
    /// <summary>
    /// Adds the bonus for a kill and rounds the sum down.
    /// </summary>
    /// <param name="state">The state before, with the rates which apply after a kill.</param>
    /// <param name="killer">What struck the killing blow. Only the player's own blow counts.</param>
    /// <returns>The new current value.</returns>
    public static float Regenerate(ResourceState state, CombatantKind killer)
    {
        if (killer != CombatantKind.Player)
        {
            return state.Current;
        }

        var bonus = (uint)((state.Multiplier * state.Maximum) + state.Absolute);
        return state.ChangeTo((uint)Math.Min(state.Maximum, state.Current + bonus));
    }
}
