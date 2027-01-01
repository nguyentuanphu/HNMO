// <copyright file="PublicItemTrailCategories.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Collections.Frozen;

/// <summary>Defines the public item trail event categories and maps internal activity log entries onto them.</summary>
public static class PublicItemTrailCategories
{
    /// <summary>Floor pickup category.</summary>
    public const string Pickup = "pickup";

    /// <summary>Floor or monster drop category.</summary>
    public const string Drop = "drop";

    /// <summary>Box or reward-box loot category.</summary>
    public const string Box = "box";

    /// <summary>Crafting or Chaos Machine mix category.</summary>
    public const string Craft = "craft";

    /// <summary>Item upgrade category.</summary>
    public const string Upgrade = "upgrade";

    /// <summary>Resonance event category (reserved; no backing event in Core yet).</summary>
    public const string Resonance = "resonance";

    /// <summary>Boss or event-drop loot category.</summary>
    public const string Boss = "boss";

    /// <summary>Player defeat category.</summary>
    public const string PlayerKill = "player-kill";

    /// <summary>Gets all valid public item trail event categories.</summary>
    public static FrozenSet<string> All { get; } = new[]
    {
        Pickup,
        Drop,
        Box,
        Craft,
        Upgrade,
        Resonance,
        Boss,
        PlayerKill,
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Validates and normalizes an optional public event category query parameter.</summary>
    /// <param name="raw">The raw category string (<c>null</c>/whitespace means all categories).</param>
    /// <param name="normalized">The canonical lowercase category, or <c>null</c> when unfiltered.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool TryNormalize(string? raw, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            return true;
        }

        var candidate = raw.Trim().ToLowerInvariant();
        if (All.Contains(candidate))
        {
            normalized = candidate;
            return true;
        }

        normalized = null;
        return false;
    }

    /// <summary>Maps an internal <see cref="ActivityLogEntry"/> onto a public trail category and sanitized source label.</summary>
    /// <param name="entry">The internal entry.</param>
    /// <param name="category">The resulting public event category.</param>
    /// <param name="sourceLabel">The sanitized source label.</param>
    /// <returns><c>true</c> if the entry belongs in the public item trail; otherwise <c>false</c>.</returns>
    public static bool TryMapFromActivityEntry(ActivityLogEntry entry, out string category, out string sourceLabel)
    {
        ArgumentNullException.ThrowIfNull(entry);
        switch (entry.Kind)
        {
            case ActivityEventKind.FloorPickup:
                category = Pickup;
                sourceLabel = "floor";
                return true;
            case ActivityEventKind.FloorDrop:
                category = Drop;
                sourceLabel = "floor";
                return true;
            case ActivityEventKind.CraftingMix:
                category = Craft;
                sourceLabel = "crafting";
                return true;
            case ActivityEventKind.ItemUpgrade:
                category = Upgrade;
                sourceLabel = SanitizeSourceLabel(entry.Details, "upgrade");
                return true;
            case ActivityEventKind.PlayerDefeat:
                category = PlayerKill;
                sourceLabel = SanitizeSourceLabel(entry.CombatMode, "field");
                return true;
            case ActivityEventKind.Loot:
                if (LooksLikeBox(entry.ItemSummary, entry.Details))
                {
                    category = Box;
                    sourceLabel = "box";
                    return true;
                }

                if (entry.Details is not null
                    && (entry.Details.Contains("EventDrop", StringComparison.OrdinalIgnoreCase)
                        || entry.Details.Contains("Boss", StringComparison.OrdinalIgnoreCase)))
                {
                    category = Boss;
                    sourceLabel = "boss";
                    return true;
                }

                category = Drop;
                sourceLabel = "monster";
                return true;
            case ActivityEventKind.Grant:
                if (LooksLikeBox(entry.ItemSummary, entry.Details))
                {
                    category = Box;
                    sourceLabel = "reward-box";
                    return true;
                }

                category = string.Empty;
                sourceLabel = string.Empty;
                return false;
            default:
                category = string.Empty;
                sourceLabel = string.Empty;
                return false;
        }
    }

    private static bool LooksLikeBox(string? summary, string? details)
    {
        return ContainsBoxToken(summary) || ContainsBoxToken(details);
    }

    private static bool ContainsBoxToken(string? text)
    {
        return !string.IsNullOrWhiteSpace(text)
            && (text.Contains("box", StringComparison.OrdinalIgnoreCase)
                || text.Contains("hộp", StringComparison.OrdinalIgnoreCase));
    }

    private static string SanitizeSourceLabel(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > 48 ? trimmed[..48] : trimmed;
    }
}
