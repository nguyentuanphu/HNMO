// <copyright file="HnmoSeasonInstance.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;

/// <summary>
/// Which season this server program plays. Each season runs as its own game server program with its own database,
/// ports and save files, started by the HNMO folder's launcher. Season 6.3 is the default and keeps today's
/// database, ports and files exactly; a Season 9 program is started with <c>HNMO_SEASON=s9</c>, and the HNMO Arena
/// (battles across servers and seasons) with <c>HNMO_SEASON=arena</c>.
/// </summary>
public static class HnmoSeasonInstance
{
    /// <summary>The environment variable which names the season (<c>s6</c> or <c>s9</c>).</summary>
    public const string EnvironmentVariableName = "HNMO_SEASON";

    /// <summary>The key of Season 6.3, the default.</summary>
    public const string SeasonSix = "s6";

    /// <summary>The key of Season 9.</summary>
    public const string SeasonNine = "s9";

    /// <summary>The key of the HNMO Arena program.</summary>
    public const string Arena = "arena";

    /// <summary>The key of the Classic 0.97d realm (connect server offset +300, default 44706).</summary>
    public const string Classic = "classic";

    /// <summary>How far Season 9's ports are from Season 6.3's: connect server 44406 becomes 44506, and so on.</summary>
    public const int SeasonNinePortOffset = 100;

    /// <summary>How far the Arena's ports are from Season 6.3's: connect server 44406 becomes 44606, and so on.</summary>
    public const int ArenaPortOffset = 200;

    /// <summary>How far Classic 0.97d's ports are from Season 6.3's: connect server 44406 becomes 44706, and so on.</summary>
    public const int ClassicPortOffset = 300;

    /// <summary>
    /// Gets a value indicating whether this build ships the standalone Classic realm runtime and permits
    /// running Classic with both Season 6.3 and Season 9 disabled (capability seam for <c>classic-097d</c>).
    /// </summary>
    public static bool SupportsClassicStandalone => false;
    /// <summary>Gets the season of this program, read once from <see cref="EnvironmentVariableName"/>.</summary>
    public static string Current { get; } = Parse(Environment.GetEnvironmentVariable(EnvironmentVariableName));

    /// <summary>Gets a value indicating whether this program plays Season 9.</summary>
    public static bool IsSeasonNine => Current == SeasonNine;

    /// <summary>Gets a value indicating whether this program is the HNMO Arena.</summary>
    public static bool IsArena => Current == Arena;

    /// <summary>Gets a value indicating whether this program runs Classic 0.97d.</summary>
    public static bool IsClassic => Current == Classic;

    /// <summary>
    /// Gets a value indicating whether this program runs next to Season 6.3's (Season 9 or the Arena): its own database,
    /// ports and save files, with the accounts and coins of Season 6.3's database.
    /// </summary>
    public static bool IsSecondary => Current != SeasonSix;

    /// <summary>Reads a season key; empty selects Season 6.3, while unknown non-empty values fail closed.</summary>
    /// <param name="value">The value, for example of <see cref="EnvironmentVariableName"/>.</param>
    /// <returns><see cref="SeasonNine"/>, <see cref="Arena"/> or <see cref="SeasonSix"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is non-empty and not one of <c>s6</c>, <c>s9</c>, or <c>arena</c>.</exception>
    public static string Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return SeasonSix;
        }

        return TryParse(value, out var season)
            ? season
            : throw new ArgumentException($"Unknown HNMO season instance '{value.Trim()}'. Supported values: 's6', 's9', or 'arena'.", nameof(value));
    }

    /// <summary>Tries to read an explicit non-empty season key (<c>s6</c>, <c>s9</c>, or <c>arena</c>).</summary>
    /// <param name="value">The value to parse.</param>
    /// <param name="season">When this method returns <see langword="true"/>, the canonical season key.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> matches a known season key; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? value, out string season)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            season = string.Empty;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case SeasonSix:
                season = SeasonSix;
                return true;
            case SeasonNine:
                season = SeasonNine;
                return true;
            case Arena:
                season = Arena;
                return true;
            default:
                season = string.Empty;
                return false;
        }
    }

    /// <summary>The database of a season: Season 6.3 keeps the configured name, secondary seasons append <c>_{season}</c>.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="databaseName">The configured database name (Season 6.3's).</param>
    /// <returns>The season's database name.</returns>
    public static string DatabaseNameFor(string season, string databaseName)
    {
        if (season is not (SeasonNine or Arena or Classic) || string.IsNullOrWhiteSpace(databaseName))
        {
            return databaseName;
        }

        return databaseName.EndsWith("_" + season, StringComparison.OrdinalIgnoreCase) ? databaseName : databaseName + "_" + season;
    }

    /// <summary>The shared (Season 6.3) database of a season's database: <c>hnmo_s9</c>, <c>hnmo_arena</c>, and <c>hnmo_classic</c> give <c>hnmo</c>.</summary>
    /// <param name="databaseName">A season's database name.</param>
    /// <returns>The shared database name.</returns>
    public static string SharedDatabaseName(string databaseName)
    {
        foreach (var season in new[] { SeasonNine, Arena, Classic })
        {
            if (databaseName.EndsWith("_" + season, StringComparison.OrdinalIgnoreCase))
            {
                return databaseName[..^(season.Length + 1)];
            }
        }

        return databaseName;
    }

    /// <summary>How far a season's ports are from the configured (Season 6.3) ports.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>0 for Season 6.3, <see cref="SeasonNinePortOffset"/> for Season 9, <see cref="ArenaPortOffset"/> for Arena, <see cref="ClassicPortOffset"/> for Classic.</returns>
    public static int PortOffsetFor(string season) => season switch
    {
        SeasonNine => SeasonNinePortOffset,
        Arena => ArenaPortOffset,
        Classic => ClassicPortOffset,
        _ => 0,
    };

    /// <summary>Computes the connect server port for <paramref name="season"/> from the base Season 6.3 connect port.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="baseConnectPort">The base Season 6.3 connect port (default 44406).</param>
    /// <returns>The resolved connect server port.</returns>
    public static int ConnectPortFor(string season, int baseConnectPort)
    {
        var normalizedBase = baseConnectPort is >= 1 and <= 65535 ? baseConnectPort : 44406;
        var port = normalizedBase + PortOffsetFor(season);
        return port <= 65535 ? port : normalizedBase;
    }

    /// <summary>
    /// Where a season keeps a save file: Season 6.3 at the given path, secondary seasons in a subfolder named by key,
    /// so separate programs never write the same file. Paths already in that folder stay.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="filePath">The file's path for Season 6.3.</param>
    /// <returns>The season's path.</returns>
    public static string SaveFileFor(string season, string filePath)
    {
        if (season is not (SeasonNine or Arena or Classic) || string.IsNullOrWhiteSpace(filePath))
        {
            return filePath;
        }

        var directory = Path.GetDirectoryName(filePath);
        if (string.Equals(Path.GetFileName(directory), season, StringComparison.OrdinalIgnoreCase))
        {
            return filePath;
        }

        return Path.Combine(directory ?? string.Empty, season, Path.GetFileName(filePath));
    }

    /// <summary>
    /// Returns whether the current instance owns folder-wide shared tasks (such as hub reports and licence polling):
    /// Season 6.3 when enabled (or when settings are missing), or the active primary regular season when Season 6.3 is off.
    /// </summary>
    /// <param name="settings">Optional loaded host settings.</param>
    /// <returns><see langword="true"/> when this process is the primary hub-reporting instance.</returns>
    public static bool IsPrimaryHubInstance(HostSettings? settings = null)
        => IsPrimaryHubInstance(Current, settings);

    /// <summary>
    /// Returns whether <paramref name="currentSeason"/> owns folder-wide shared tasks given <paramref name="settings"/>.
    /// </summary>
    /// <param name="currentSeason">The running season key (e.g. <see cref="SeasonSix"/> or <see cref="SeasonNine"/>).</param>
    /// <param name="settings">Optional loaded host settings.</param>
    /// <returns><see langword="true"/> when <paramref name="currentSeason"/> matches the primary active season.</returns>
    public static bool IsPrimaryHubInstance(string currentSeason, HostSettings? settings = null)
    {
        var primary = settings?.GetPrimarySeason() ?? SeasonSix;
        return string.Equals(currentSeason, primary, StringComparison.OrdinalIgnoreCase);
    }
}
