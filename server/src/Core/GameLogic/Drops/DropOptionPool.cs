// <copyright file="DropOptionPool.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Options from which a dropped item gets some by chance.
/// </summary>
/// <param name="Options">The options to select from.</param>
/// <param name="AddChance">The chance of each roll to add an option.</param>
/// <param name="MaximumOptionsPerItem">The number of rolls.</param>
/// <param name="AddsRandomly">Whether ordinary drops roll for these options.</param>
public sealed record DropOptionPool(
    IReadOnlyList<DropOption> Options,
    float AddChance,
    int MaximumOptionsPerItem = 1,
    bool AddsRandomly = true)
{
    /// <summary>Determines whether the pool has an option of a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><c>true</c> if there is at least one.</returns>
    public bool Contains(ItemOptionKind kind) => this.Options.Any(option => option.Kind == kind);
}
