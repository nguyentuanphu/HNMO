// <copyright file="SafeJunkSellGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.FunMode;

/// <summary>
/// Reason why an inventory item was blocked or allowed by <see cref="SafeJunkSellGuard"/>.
/// </summary>
public enum JunkSellBlockReason
{
    /// <summary>Item is on the strict junk-sell allowlist and safe to sell to an NPC.</summary>
    Allowed = 0,

    /// <summary>Item or its <see cref="ItemDefinition"/> is missing or inactive.</summary>
    MissingDefinition = 1,

    /// <summary>Item is explicitly locked by the player.</summary>
    PlayerLocked = 2,

    /// <summary>Item carries <c>FunCloneTag</c> or is owner/character bound.</summary>
    BoundOrFunClone = 3,

    /// <summary>Item has Excellent options.</summary>
    Excellent = 4,

    /// <summary>Item belongs to an Ancient set.</summary>
    Ancient = 5,

    /// <summary>Item has sockets or socket potential.</summary>
    Socket = 6,

    /// <summary>Item is a Jewel, Gemstone, or Refine Stone.</summary>
    Jewel = 7,

    /// <summary>Item upgrade level is <c>+7</c> or higher.</summary>
    LevelSevenOrHigher = 8,

    /// <summary>Item is an event ticket, quest item, or consumable excluded from junk selling.</summary>
    ProtectedCategory = 9,
}

/// <summary>
/// Decision returned by <see cref="SafeJunkSellGuard.EvaluateSellEligibility"/>.
/// </summary>
/// <param name="IsAllowed"><c>true</c> only when the item passes every safety guard and is on the strict sell allowlist.</param>
/// <param name="Reason">The decision reason.</param>
public readonly record struct JunkSellDecision(bool IsAllowed, JunkSellBlockReason Reason);

/// <summary>
/// Strict allowlist guard for Human-Like AutoPlay (<c>HPLAY-AE-01</c>) auto-sell junk trips.
/// <para>
/// <b>NEVER</b> sells <c>Excellent</c>, <c>Ancient</c>, <c>Socket</c>, <c>Jewels</c>, <c>+7+</c>,
/// <c>FunCloneTag</c>/bound, or player-locked items.
/// </para>
/// </summary>
public static class SafeJunkSellGuard
{
    /// <summary>Minimum item level that is strictly blocked from auto-selling (<c>+7+</c>).</summary>
    public const byte BlockedMinLevel = 7;

    private static readonly HashSet<(byte Group, short Number)> JewelIdentifiers =
    [
        (12, 15),  // Jewel of Chaos
        (12, 30),  // Bundled Jewel of Bless
        (12, 31),  // Bundled Jewel of Soul
        (12, 136), // Bundled Jewel of Life
        (12, 137), // Bundled Jewel of Creation
        (12, 138), // Bundled Jewel of Guardian
        (12, 139), // Bundled Gemstone
        (12, 140), // Bundled Jewel of Harmony
        (12, 141), // Bundled Jewel of Chaos
        (12, 142), // Bundled Lower Refining Stone
        (12, 143), // Bundled Higher Refining Stone
        (14, 13),  // Jewel of Bless
        (14, 14),  // Jewel of Soul
        (14, 16),  // Jewel of Life
        (14, 22),  // Jewel of Creation
        (14, 31),  // Jewel of Guardian
        (14, 41),  // Gemstone
        (14, 42),  // Jewel of Harmony
        (14, 43),  // Lower Refining Stone
        (14, 44),  // Higher Refining Stone
    ];

    private static readonly HashSet<(byte Group, short Number)> ProtectedEventAndQuestItems =
    [
        (13, 18), // Invisibility Cloak
        (13, 19), // Weapon of Archangel
        (13, 29), // Armor of Guardsman
        (13, 49), // Scroll of Archangel
        (13, 50), // Blood Bone
        (13, 51), // Illusion Temple / Ticket
        (14, 17), // Devil's Eye
        (14, 18), // Devil's Key
        (14, 19), // Devil's Invitation
        (14, 21), // Rena
        (14, 28), // Lost Map
        (14, 29), // Symbol of Kundun
    ];

    /// <summary>
    /// Evaluates whether <paramref name="item"/> is strictly safe to sell as junk during an Auto-Restock trip.
    /// </summary>
    /// <param name="item">The candidate item.</param>
    /// <param name="playerLockedSerials">Optional set of item serials locked by the player.</param>
    /// <param name="playerLockedSlots">Optional set of inventory slots locked by the player.</param>
    /// <param name="isExplicitlyLocked">Explicit per-item lock flag.</param>
    /// <returns>The <see cref="JunkSellDecision"/>.</returns>
    public static JunkSellDecision EvaluateSellEligibility(
        Item? item,
        IReadOnlySet<Guid>? playerLockedSerials = null,
        IReadOnlySet<byte>? playerLockedSlots = null,
        bool isExplicitlyLocked = false)
    {
        if (item?.Definition is not { IsActive: true } definition)
        {
            return new(false, JunkSellBlockReason.MissingDefinition);
        }

        if (isExplicitlyLocked
            || (item.Serial is { } serial && serial != Guid.Empty && playerLockedSerials?.Contains(serial) == true)
            || (playerLockedSlots?.Contains(item.ItemSlot) == true))
        {
            return new(false, JunkSellBlockReason.PlayerLocked);
        }

        if (definition.IsBoundToCharacter
            || item.IsBoundToOwner()
            || FunCloneTag.IsFunClone(item))
        {
            return new(false, JunkSellBlockReason.BoundOrFunClone);
        }

        if (item.IsExcellent())
        {
            return new(false, JunkSellBlockReason.Excellent);
        }

        if (item.IsAncient())
        {
            return new(false, JunkSellBlockReason.Ancient);
        }

        if (item.SocketCount > 0
            || definition.MaximumSockets > 0
            || item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketOption) == true)
        {
            return new(false, JunkSellBlockReason.Socket);
        }

        if (IsJewel(definition))
        {
            return new(false, JunkSellBlockReason.Jewel);
        }

        if (item.Level >= BlockedMinLevel)
        {
            return new(false, JunkSellBlockReason.LevelSevenOrHigher);
        }

        if (!IsOnStrictJunkAllowlist(definition))
        {
            return new(false, JunkSellBlockReason.ProtectedCategory);
        }

        return new(true, JunkSellBlockReason.Allowed);
    }

    /// <summary>
    /// Filters <paramref name="items"/> to only those items that pass <see cref="EvaluateSellEligibility"/>.
    /// </summary>
    /// <param name="items">Candidate inventory items.</param>
    /// <param name="playerLockedSerials">Optional set of item serials locked by the player.</param>
    /// <param name="playerLockedSlots">Optional set of inventory slots locked by the player.</param>
    /// <returns>Strictly allowlisted junk items safe to sell.</returns>
    public static IReadOnlyList<Item> FilterSellableItems(
        IEnumerable<Item> items,
        IReadOnlySet<Guid>? playerLockedSerials = null,
        IReadOnlySet<byte>? playerLockedSlots = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var result = new List<Item>();
        foreach (var item in items)
        {
            if (EvaluateSellEligibility(item, playerLockedSerials, playerLockedSlots).IsAllowed)
            {
                result.Add(item);
            }
        }

        return result;
    }

    /// <summary>Returns <c>true</c> if <paramref name="definition"/> is a Jewel, Gemstone, or Refine Stone.</summary>
    public static bool IsJewel(ItemDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return JewelIdentifiers.Contains((definition.Group, definition.Number));
    }

    private static bool IsOnStrictJunkAllowlist(ItemDefinition definition)
    {
        if (ProtectedEventAndQuestItems.Contains((definition.Group, definition.Number)))
        {
            return false;
        }

        // Strict allowlist: normal equipment groups (0..11: weapons, shields, armors)
        // and non-jewel/non-ticket accessories/misc only when not consumable potions/scrolls (Group 14/15).
        // Group 12 wings/orbs, Group 13 pets/rings/pendants, Group 14 potions/misc, Group 15 scrolls are excluded
        // unless explicitly normal non-special equipment (Groups 0..11).
        return definition.Group <= 11;
    }
}
