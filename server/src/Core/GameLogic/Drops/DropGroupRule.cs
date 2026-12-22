// <copyright file="DropGroupRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// Something which can drop with a certain chance. Groups are told apart by reference.
/// </summary>
public class DropGroupRule
{
    /// <summary>Gets the chance. With 1 or more, the group of a monster is guaranteed.</summary>
    public double Chance { get; init; }

    /// <summary>Gets what the group gives.</summary>
    public SpecialItemType ItemType { get; init; }

    /// <summary>Gets the group's own item list. When it is empty, <see cref="ItemType"/> alone decides.</summary>
    public IReadOnlyList<DropItemDefinition> PossibleItems { get; init; } = [];

    /// <summary>Gets the level of the dropped item, if the group sets one. Monsters use it only with <see cref="PossibleItems"/>.</summary>
    public int? ItemLevel { get; init; }

    /// <summary>Gets the lowest monster level, if it is limited.</summary>
    public int? MinimumMonsterLevel { get; init; }

    /// <summary>Gets the highest monster level, if it is limited.</summary>
    public int? MaximumMonsterLevel { get; init; }

    /// <summary>Gets the only monster which drops the group, if it is limited to one.</summary>
    public DropMonster? Monster { get; init; }

    /// <summary>Gets the highest number of excellent options, if it differs from the one of the item.</summary>
    public int? MaximumExcellentOptions { get; init; }

    /// <summary>Gets the chance of each further excellent option, if it differs from the one of the item.</summary>
    public float? ExcellentOptionChance { get; init; }

    /// <summary>Gets a value indicating whether it is a general excellent group, which the happy hour makes more likely.</summary>
    internal bool IsCommonExcellentGroup
        => this.ItemType == SpecialItemType.Excellent && this.Monster is null && this.PossibleItems.Count == 0;

    /// <summary>Determines whether a monster drops the group when it comes from a character, map or quest.</summary>
    /// <param name="monster">The monster.</param>
    /// <returns><c>true</c> if monster and level fit.</returns>
    internal bool IsRelevantFor(DropMonster monster)
    {
        return !(monster.Level < this.MinimumMonsterLevel)
            && !(monster.Level > this.MaximumMonsterLevel)
            && (this.Monster is null || this.Monster == monster);
    }
}
