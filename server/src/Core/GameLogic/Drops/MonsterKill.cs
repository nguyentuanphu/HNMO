// <copyright file="MonsterKill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A kill for which drops are generated.
/// </summary>
public sealed class MonsterKill
{
    /// <summary>Gets the killed monster.</summary>
    public required DropMonster Monster { get; init; }

    /// <summary>Gets the experience from which the money is derived.</summary>
    public double GainedExperience { get; init; }

    /// <summary>Gets the drop groups of the character.</summary>
    public IReadOnlyList<DropItemGroup> CharacterGroups { get; init; } = [];

    /// <summary>Gets the drop groups of the map.</summary>
    public IReadOnlyList<DropItemGroup> MapGroups { get; init; } = [];

    /// <summary>Gets the quest drop groups of the party or the character.</summary>
    public IReadOnlyList<DropItemGroup> QuestGroups { get; init; } = [];

    /// <summary>Gets the money table entry of the map, if there is one.</summary>
    public ZenTableEntry? ZenTable { get; init; }

    /// <summary>Gets the multipliers.</summary>
    public DropRates Rates { get; init; } = DropRates.Default;
}
