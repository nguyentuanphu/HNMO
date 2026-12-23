// <copyright file="DeathInformation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// What is known about a death.
/// </summary>
/// <param name="Killer">Who dealt the last hit. For a pet and a summoned monster it's their owner.</param>
/// <param name="Hit">The last hit.</param>
/// <param name="Damages">The damage of each player, in the order of their first hits. The parties aren't filled in.</param>
/// <param name="Position">Where they died.</param>
public sealed record DeathInformation(ICombatant Killer, HitInfo Hit, IReadOnlyList<DamageDealt<ICombatant>> Damages, Point Position)
{
    /// <summary>Gets what struck the blow, which can be a helper of the <see cref="Killer"/>.</summary>
    public CombatantKind Striker { get; init; }
}
