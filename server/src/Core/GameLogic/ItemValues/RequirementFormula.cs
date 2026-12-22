// <copyright file="RequirementFormula.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// How a requirement grows with the drop level and the level of an item.
/// </summary>
/// <param name="Add">The fixed part.</param>
/// <param name="LevelWeight">How many drop levels each item level counts.</param>
/// <param name="Percent">The percentage of stored value times drop level.</param>
public sealed record RequirementFormula(int Add, int LevelWeight, int Percent)
{
    /// <summary>
    /// Gets a value indicating whether the stored level requirement replaces the drop level. Items without such a
    /// requirement for every item level keep the drop level.
    /// </summary>
    public bool UsesLevelRequirement { get; init; }
}
