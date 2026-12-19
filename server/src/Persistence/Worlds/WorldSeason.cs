// <copyright file="WorldSeason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Worlds;

/// <summary>
/// The game season a world plays. It decides which game data and which season-only features the world's
/// game servers use, and which data files the web game loads for a player of that world.
/// </summary>
public enum WorldSeason
{
    /// <summary>Season 6 Episode 3: the default, what every world was before worlds had a season.</summary>
    Season6 = 0,

    /// <summary>Season 9.</summary>
    Season9 = 1,

    /// <summary>HNMO Arena.</summary>
    Arena = 2,

    /// <summary>Classic 0.97d.</summary>
    Classic = 3,
}

/// <summary>Texts and keys of a <see cref="WorldSeason"/>.</summary>
public static class WorldSeasonExtensions
{
    /// <summary>Gets the short key used in addresses and the website's data ("s6", "s9", "arena", "classic").</summary>
    /// <param name="season">The season.</param>
    /// <returns>The key.</returns>
    public static string ToKey(this WorldSeason season) => season switch
    {
        WorldSeason.Season9 => "s9",
        WorldSeason.Arena => "arena",
        WorldSeason.Classic => "classic",
        _ => "s6",
    };

    /// <summary>Gets the badge players see next to a world ("S6.3", "S9", "Arena", "Classic 0.97d").</summary>
    /// <param name="season">The season.</param>
    /// <returns>The badge text.</returns>
    public static string ToBadge(this WorldSeason season) => season switch
    {
        WorldSeason.Season9 => "S9",
        WorldSeason.Arena => "Arena",
        WorldSeason.Classic => "Classic 0.97d",
        _ => "S6.3",
    };

    /// <summary>Reads a key written by <see cref="ToKey"/>; anything else is Season 6.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The season.</returns>
    public static WorldSeason ParseSeasonKey(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "s9" => WorldSeason.Season9,
        "arena" => WorldSeason.Arena,
        "classic" => WorldSeason.Classic,
        _ => WorldSeason.Season6,
    };
}
