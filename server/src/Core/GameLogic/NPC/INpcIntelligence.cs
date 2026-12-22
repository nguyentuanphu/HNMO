// <copyright file="INpcIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// Decides what a monster or a trap does.
/// </summary>
public interface INpcIntelligence
{
    /// <summary>Does the next thing. It's only called for somebody who is alive and on the map, and never twice at the same time.</summary>
    /// <returns>The time from the begin of this call to the next one.</returns>
    ValueTask<TimeSpan> ActAsync();

    /// <summary>Is called after each hit which it took.</summary>
    /// <param name="attacker">Who is responsible for the hit.</param>
    void RegisterHit(ICombatant attacker);

    /// <summary>Forgets everything, because a life has ended.</summary>
    void Forget();
}
