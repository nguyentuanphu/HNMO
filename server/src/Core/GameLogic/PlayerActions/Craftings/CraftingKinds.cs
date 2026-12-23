// <copyright file="CraftingKinds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Kinds of items which recipes without settings know by their numbers.</summary>
internal static class CraftingKinds
{
    /// <summary>Gets the Jewel of Chaos.</summary>
    public static (byte Group, short Number) JewelOfChaos => (12, 15);

    /// <summary>Gets the Jewel of Life.</summary>
    public static (byte Group, short Number) JewelOfLife => (14, 16);

    /// <summary>Gets the Horn of Fenrir.</summary>
    public static (byte Group, short Number) HornOfFenrir => (13, 37);

    /// <summary>Determines whether an item is of a kind.</summary>
    /// <param name="item">The item.</param>
    /// <param name="kind">The kind.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsOfKind(this Item item, (byte Group, short Number) kind) => item.Definition is { } definition && (definition.Group, definition.Number) == kind;

    /// <summary>Finds a kind of item.</summary>
    /// <param name="player">The player who wants it.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>The definition; <c>null</c> if the realm doesn't have it.</returns>
    public static ItemDefinition? FindDefinition(Player player, (byte Group, short Number) kind)
        => player.GameContext.Configuration.Items.FirstOrDefault(x => x.IsActive && (x.Group, x.Number) == kind);

    /// <summary>Gets the item for a reference of a recipe.</summary>
    /// <param name="links">The items.</param>
    /// <param name="reference">The reference.</param>
    /// <returns>The item; <c>null</c> if there is none.</returns>
    public static Item? GetReferenced(IEnumerable<CraftingRequiredItemLink> links, byte reference)
        => links.Where(x => x.ItemRequirement.Reference == reference).SelectMany(x => x.Items).FirstOrDefault();
}
