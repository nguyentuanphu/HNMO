// <copyright file="DropTestResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DropRules;

/// <summary>
/// What a number of tried kills would drop.
/// </summary>
/// <param name="Kills">The number of kills.</param>
/// <param name="Items">The items, the most frequent first.</param>
/// <param name="TotalZen">All Zen together.</param>
/// <param name="KillsWithZen">The number of kills which gave Zen.</param>
/// <param name="KillsWithNothing">The number of kills which gave neither an item nor Zen.</param>
public sealed record DropTestResult(int Kills, IReadOnlyList<DropTestItem> Items, long TotalZen, int KillsWithZen, int KillsWithNothing);
