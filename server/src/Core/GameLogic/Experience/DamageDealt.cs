// <copyright file="DamageDealt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The damage a player dealt to a monster.
/// </summary>
/// <typeparam name="T">The type of the player.</typeparam>
/// <param name="Attacker">The player.</param>
/// <param name="Party">The party of the player or its id, or <c>null</c>. Players with equal values are in the same party.</param>
/// <param name="Damage">The sum of the damage.</param>
public sealed record DamageDealt<T>(T Attacker, object? Party, long Damage);
