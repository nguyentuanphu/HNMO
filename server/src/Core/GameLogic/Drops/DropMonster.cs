// <copyright file="DropMonster.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of a killed monster which decide what it drops. Monsters are told apart by reference.
/// </summary>
public sealed class DropMonster
{
    /// <summary>Gets the level.</summary>
    public int Level { get; init; }

    /// <summary>Gets a value indicating whether it is a destructible object, which only drops its own groups.</summary>
    public bool IsDestructible { get; init; }

    /// <summary>Gets the number of drops of one kill.</summary>
    public int MaximumItemDrops { get; init; } = 1;

    /// <summary>Gets the monster's own drop groups.</summary>
    public IReadOnlyList<DropItemGroup> DropItemGroups { get; init; } = [];
}
