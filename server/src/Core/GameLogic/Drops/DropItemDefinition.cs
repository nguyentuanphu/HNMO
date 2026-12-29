// <copyright file="DropItemDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of a kind of item which decide when and how it drops.
/// </summary>
public sealed class DropItemDefinition
{
    /// <summary>Gets the number of the item.</summary>
    public int Number { get; init; }

    /// <summary>Gets the lowest monster level which drops the item.</summary>
    public int DropLevel { get; init; }

    /// <summary>Gets the highest monster level which drops the item, if it is limited.</summary>
    public int? MaximumDropLevel { get; init; }

    /// <summary>Gets the highest level of the item.</summary>
    public int MaximumItemLevel { get; init; }

    /// <summary>Gets the durability before any bonus.</summary>
    public int Durability { get; init; }

    /// <summary>Gets the highest number of sockets; 0 for items without sockets.</summary>
    public int MaximumSockets { get; init; }

    /// <summary>Gets a value indicating whether the item is active; only active items drop.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>Gets a value indicating whether the item is in the general lists of monster drops.</summary>
    public bool DropsFromMonsters { get; init; } = true;

    /// <summary>Gets a value indicating whether the item can be worn.</summary>
    public bool IsWearable { get; init; } = true;

    /// <summary>Gets a value indicating whether the item is a trainable pet.</summary>
    public bool IsTrainablePet { get; init; }

    /// <summary>Gets a value indicating whether the item can have a skill.</summary>
    public bool CanHaveSkill { get; init; }

    /// <summary>Gets the options, in the order in which they are rolled.</summary>
    public IReadOnlyList<DropOptionPool> OptionPools { get; init; } = [];

    /// <summary>Gets the sets which the item belongs to.</summary>
    public IReadOnlyList<ItemSetMembership> Sets { get; init; } = [];

    /// <summary>Determines whether a monster is in the level range of the item.</summary>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <returns><c>true</c> if it is.</returns>
    public bool CanDropAtMonsterLevel(int monsterLevel)
    {
        return this.DropLevel <= monsterLevel && !(monsterLevel > this.MaximumDropLevel);
    }

    /// <summary>Determines whether this item can drop from a group with the specified level range.</summary>
    /// <param name="groupMinLevel">Inclusive lower bound of the group level range.</param>
    /// <param name="groupMaxLevel">Inclusive upper bound of the group level range (or <c>null</c> for unbounded).</param>
    /// <returns><c>true</c> when the item's drop level range overlaps the group level range.</returns>
    public bool CanDropFromGroup(int groupMinLevel, int? groupMaxLevel)
    {
        if (groupMaxLevel is { } gMax && this.DropLevel > gMax)
        {
            return false;
        }

        return this.MaximumDropLevel is not { } iMax || iMax >= groupMinLevel;
    }
}
