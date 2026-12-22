// <copyright file="ItemSet.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A set of items which gives options when several of its items are worn. Each set is only equal to itself.
/// </summary>
/// <typeparam name="TOption">The type of the options.</typeparam>
public sealed class ItemSet<TOption>
{
    /// <summary>Gets a value indicating whether the set counts for all items which can belong to it, like an armor set.</summary>
    public bool AlwaysApplies { get; init; }

    /// <summary>Gets a value indicating whether several items of the same kind count once.</summary>
    public bool CountDistinct { get; init; }

    /// <summary>Gets the number of items in the set.</summary>
    public int Size { get; init; }

    /// <summary>Gets how many items are needed.</summary>
    public int MinimumItemCount { get; init; }

    /// <summary>Gets the item level from which items count; 0 if every level counts.</summary>
    public int SetLevel { get; init; }

    /// <summary>Gets the options in their stored order, each with its number.</summary>
    public IReadOnlyList<(int Number, TOption Option)> Options { get; init; } = [];
}
