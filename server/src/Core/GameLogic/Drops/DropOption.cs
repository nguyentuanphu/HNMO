// <copyright file="DropOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An option which a dropped item can have. Options are told apart by reference.
/// </summary>
/// <param name="kind">The kind of the option.</param>
/// <param name="levels">The levels of its option table, in the order of the table. Empty if the option has no levels.</param>
public sealed class DropOption(ItemOptionKind kind, params IReadOnlyList<int> levels)
{
    /// <summary>Gets the kind of the option.</summary>
    public ItemOptionKind Kind { get; } = kind;

    /// <summary>Gets the levels of its option table, in the order of the table. Empty if the option has no levels.</summary>
    public IReadOnlyList<int> Levels { get; } = levels;
}
