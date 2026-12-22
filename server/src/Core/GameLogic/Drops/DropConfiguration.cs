// <copyright file="DropConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The settings of the drop generation.
/// </summary>
public sealed class DropConfiguration
{
    /// <summary>Gets the realm. Classic has no sockets, ancient items, guardian options, Muuns and pentagrams.</summary>
    public RealmKind Realm { get; init; }

    /// <summary>Gets all items, in the order in which the draws count them.</summary>
    public IReadOnlyList<DropItemDefinition> Items { get; init; } = [];

    /// <summary>Gets the highest option level of dropped items. Only 1 to 4 are valid, anything else counts as 3.</summary>
    public int MaximumItemOptionLevelDrop { get; init; } = 3;

    /// <summary>Gets the number of levels by which a monster has to be higher to drop an item as an excellent one.</summary>
    public int ExcellentItemDropLevelDelta { get; init; } = 25;
}
