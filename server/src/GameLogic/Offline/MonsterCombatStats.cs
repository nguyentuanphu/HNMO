// <copyright file="MonsterCombatStats.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

/// <summary>The values of a monster which decide whether a bot can fight it (see <see cref="SafeTargetJudge"/>).</summary>
/// <param name="Level">The level.</param>
/// <param name="AverageDamage">The average damage of a hit.</param>
/// <param name="Defense">The defense.</param>
/// <param name="Health">The maximum health.</param>
/// <param name="AttackRate">The attack rate against players.</param>
/// <param name="ReadAt">The <see cref="Environment.TickCount64"/> at which the values were read.</param>
internal sealed record MonsterCombatStats(int Level, float AverageDamage, float Defense, float Health, float AttackRate, long ReadAt);
