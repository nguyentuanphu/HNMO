// <copyright file="AdminNavEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Navigation entry metadata and realm visibility rules (§5.6).</summary>
public sealed record AdminNavEntry(
    string Route,
    string[]? OnlySeasons = null,
    string[]? ExcludedSeasons = null,
    bool HiddenOutsideSeason = false,
    bool IsShared = false)
{
    /// <summary>All realm keys covered by the Admin Panel.</summary>
    public static readonly IReadOnlyList<string> AllRealms = ["s6", "s9", "arena", "classic"];

    /// <summary>Routes shared across realms except <c>ThisSeason</c> overrides (§5.6).</summary>
    public static readonly IReadOnlySet<string> SharedRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "profile",
        "shared",
        "help",
        "server-control",
        "finish-setup",
        "seasons",
        "host-settings",
        "crash-watch",
        "server-logs",
        "logging-configuration",
    };

    /// <summary>Determines whether this entry is visible in the navigation menu for <paramref name="seasonKey"/>.</summary>
    /// <param name="seasonKey">The active realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <returns><c>true</c> if visible.</returns>
    public bool IsVisible(string seasonKey)
    {
        if (this.ExcludedSeasons is not null && this.ExcludedSeasons.Contains(seasonKey, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (this.OnlySeasons is not null && this.HiddenOutsideSeason)
        {
            return this.OnlySeasons.Contains(seasonKey, StringComparer.OrdinalIgnoreCase);
        }

        return true;
    }

    /// <summary>Determines whether a route should show a realm-specific badge when viewed in <paramref name="seasonKey"/>.</summary>
    /// <param name="seasonKey">The active realm key.</param>
    /// <returns>The badge season key, or <c>null</c> if none.</returns>
    public string? GetBadgeSeason(string seasonKey)
    {
        if (this.OnlySeasons is not { Length: 1 })
        {
            return null;
        }

        return string.Equals(this.OnlySeasons[0], seasonKey, StringComparison.OrdinalIgnoreCase)
            ? null
            : this.OnlySeasons[0];
    }
}
