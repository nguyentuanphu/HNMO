// <copyright file="DamageGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A party or a single player who dealt a part of the damage to a monster.
/// </summary>
/// <typeparam name="T">The type of the players.</typeparam>
/// <param name="Members">The players of the group who dealt damage.</param>
/// <param name="IsParty">Whether the group is a party.</param>
/// <param name="Share">The part of the whole damage, from 0 to 1.</param>
public sealed record DamageGroup<T>(IReadOnlyList<T> Members, bool IsParty, double Share);
