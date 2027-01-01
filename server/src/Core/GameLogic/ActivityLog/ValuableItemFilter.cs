// <copyright file="ValuableItemFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Determines whether an item qualifies as valuable for floor-drop/pickup activity logging.</summary>
public static class ValuableItemFilter
{
    private const byte WingAndJewelGroup = 12;
    private const byte JewelAndBoxGroup = 14;

    private static readonly string[] ValuableNameTokens =
    [
        "box",
        "jewel",
        "feather",
        "gemstone",
        "talisman",
        "hộp",
        "ngọc",
        "lông vũ",
        "bùa",
    ];

    /// <summary>Evaluates whether a live <see cref="Item"/> is valuable under the configured threshold.</summary>
    /// <param name="item">The item.</param>
    /// <param name="minUpgradeLevel">The minimum valuable upgrade level (<c>1..15</c>).</param>
    /// <returns><c>true</c> if valuable; otherwise <c>false</c>.</returns>
    public static bool IsValuable(Item item, int minUpgradeLevel)
    {
        ArgumentNullException.ThrowIfNull(item);
        var def = item.Definition;
        var isExcellent = item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent);
        var isAncient = item.ItemSetGroups.Count > 0
            || item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.AncientOption);
        var isSocketed = item.SocketCount > 0
            || item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.SocketOption);
        var name = def?.Name.ValueInNeutralLanguage;
        return IsValuable(
            def?.Group ?? 0,
            def?.Number ?? 0,
            item.Level,
            isExcellent,
            isAncient,
            isSocketed,
            name,
            minUpgradeLevel);
    }

    /// <summary>Evaluates whether an <see cref="ActivityItemSnapshot"/> is valuable under the configured threshold.</summary>
    /// <param name="snapshot">The item snapshot.</param>
    /// <param name="minUpgradeLevel">The minimum valuable upgrade level (<c>1..15</c>).</param>
    /// <returns><c>true</c> if valuable; otherwise <c>false</c>.</returns>
    public static bool IsValuable(ActivityItemSnapshot snapshot, int minUpgradeLevel)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return IsValuable(
            snapshot.Group,
            snapshot.Number,
            snapshot.Level,
            snapshot.IsExcellent,
            snapshot.IsAncient,
            snapshot.Sockets.Count > 0,
            snapshot.Description,
            minUpgradeLevel);
    }

    /// <summary>Evaluates whether an item described by its attributes is valuable under the configured threshold.</summary>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number.</param>
    /// <param name="level">The upgrade level.</param>
    /// <param name="isExcellent">Whether the item is excellent.</param>
    /// <param name="isAncient">Whether the item is ancient.</param>
    /// <param name="isSocketed">Whether the item has sockets.</param>
    /// <param name="itemName">Optional item name.</param>
    /// <param name="minUpgradeLevel">The minimum valuable upgrade level (<c>1..15</c>).</param>
    /// <returns><c>true</c> if valuable; otherwise <c>false</c>.</returns>
    public static bool IsValuable(
        byte group,
        short number,
        byte level,
        bool isExcellent,
        bool isAncient,
        bool isSocketed,
        string? itemName,
        int minUpgradeLevel)
    {
        var threshold = Math.Clamp(minUpgradeLevel, ActivityLogSettings.MinAllowedUpgradeLevel, ActivityLogSettings.MaxAllowedUpgradeLevel);
        if (isExcellent || isAncient || isSocketed || level >= threshold)
        {
            return true;
        }

        if (IsWingOrJewelCategory(group, number))
        {
            return true;
        }

        return ContainsValuableNameToken(itemName);
    }

    /// <summary>Evaluates whether an <see cref="ActivityLogEntry"/> references at least one valuable item.</summary>
    /// <param name="entry">The activity log entry.</param>
    /// <param name="minUpgradeLevel">The minimum valuable upgrade level (<c>1..15</c>).</param>
    /// <returns><c>true</c> if any snapshot or the item summary matches the valuable filter.</returns>
    public static bool IsEntryValuable(ActivityLogEntry entry, int minUpgradeLevel)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.BeforeItems.Any(s => IsValuable(s, minUpgradeLevel))
            || entry.AfterItems.Any(s => IsValuable(s, minUpgradeLevel)))
        {
            return true;
        }

        return ContainsValuableNameToken(entry.ItemSummary);
    }

    private static bool IsWingOrJewelCategory(byte group, short number)
    {
        if (group == WingAndJewelGroup)
        {
            // Group 12 covers wings, capes, packed jewels, and seed/spheres.
            return (number >= 0 && number <= 6)
                || (number >= 15 && number <= 50)
                || (number >= 130 && number <= 143);
        }

        if (group == JewelAndBoxGroup)
        {
            // Group 14 covers core jewels, boxes, gemstones, and crafting stones.
            return number is 11 or 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44;
        }

        return false;
    }

    private static bool ContainsValuableNameToken(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var token in ValuableNameTokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
