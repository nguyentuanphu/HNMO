// <copyright file="HnmoSeasonInstance.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Which season this server program plays. Each season runs as its own game server program with its own database,
/// ports and save files, started by the HNMO folder's launcher. Season 6.3 is the default and keeps today's
/// database, ports and files exactly; Season 9 uses <c>HNMO_SEASON=s9</c> (+100), Arena uses <c>HNMO_SEASON=arena</c>
/// (+200), and Classic 0.97d uses <c>HNMO_SEASON=classic</c> (+300).
/// </summary>
public static class HnmoSeasonInstance
{
    /// <summary>The environment variable which names the season (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    public const string EnvironmentVariableName = "HNMO_SEASON";

    /// <summary>The key of Season 6.3, the default.</summary>
    public const string SeasonSix = "s6";

    /// <summary>The key of Season 9.</summary>
    public const string SeasonNine = "s9";

    /// <summary>The key of the HNMO Arena program.</summary>
    public const string Arena = "arena";

    /// <summary>The key of the Classic 0.97d independent realm.</summary>
    public const string Classic = "classic";

    /// <summary>How far Season 9's ports are from Season 6.3's: connect server 44406 becomes 44506, and so on.</summary>
    public const int SeasonNinePortOffset = 100;

    /// <summary>How far the Arena's ports are from Season 6.3's: connect server 44406 becomes 44606, and so on.</summary>
    public const int ArenaPortOffset = 200;

    /// <summary>How far Classic 0.97d's ports are from Season 6.3's: connect server 44406 becomes 44706, and so on.</summary>
    public const int ClassicPortOffset = 300;

    /// <summary>
    /// Gets a value indicating whether this build ships the standalone Classic realm runtime and permits
    /// running Classic with both Season 6.3 and Season 9 disabled.
    /// </summary>
    public static bool SupportsClassicStandalone => true;

    /// <summary>Ordered metadata table for every supported realm.</summary>
    public static IReadOnlyList<SeasonDescriptor> AllSeasons { get; } =
    [
        new(SeasonSix, "Season 6.3", "Season 6.3", "S6.3", 0, 0, false),
        new(SeasonNine, "Season 9", "Season 9", "S9", SeasonNinePortOffset, 1, true),
        new(Arena, "Arena", "Đấu trường", "Arena", ArenaPortOffset, 2, true),
        new(Classic, "Classic 0.97d", "Cổ điển 0.97d", "0.97d", ClassicPortOffset, 3, true),
    ];

    /// <summary>All secondary realms (which use <c>&lt;db&gt;_&lt;key&gt;</c> databases and share <c>&lt;db&gt;</c> accounts/coins).</summary>
    public static IReadOnlyList<SeasonDescriptor> SecondarySeasons { get; } =
        AllSeasons.Where(s => s.IsSecondary).ToArray();

    private static readonly Dictionary<string, SeasonDescriptor> ByKey =
        AllSeasons.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the season of this program, read once from <see cref="EnvironmentVariableName"/>.</summary>
    public static string Current { get; } = Parse(Environment.GetEnvironmentVariable(EnvironmentVariableName));

    /// <summary>Gets a value indicating whether this program plays Season 9.</summary>
    public static bool IsSeasonNine => Current == SeasonNine;

    /// <summary>Gets a value indicating whether this program is the HNMO Arena.</summary>
    public static bool IsArena => Current == Arena;

    /// <summary>Gets a value indicating whether this program plays Classic 0.97d.</summary>
    public static bool IsClassic => Current == Classic;

    /// <summary>
    /// Gets a value indicating whether this program runs next to Season 6.3's (Season 9, Arena, or Classic 0.97d):
    /// its own database, ports and save files, with the accounts and coins of Season 6.3's database.
    /// </summary>
    public static bool IsSecondary => Current != SeasonSix;

    /// <summary>Gets the metadata descriptor for <paramref name="season"/>, falling back to Season 6.3.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>The matching <see cref="SeasonDescriptor"/>.</returns>
    public static SeasonDescriptor Describe(string? season)
    {
        var key = season?.Trim();
        if (!string.IsNullOrEmpty(key) && ByKey.TryGetValue(key, out var descriptor))
        {
            return descriptor;
        }

        return ByKey[SeasonSix];
    }

    /// <summary>Returns whether <paramref name="value"/> names a supported realm key.</summary>
    /// <param name="value">The season key candidate.</param>
    /// <returns><c>true</c> for <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c> (case-insensitive).</returns>
    public static bool IsKnown(string? value)
    {
        var key = value?.Trim();
        return !string.IsNullOrEmpty(key) && ByKey.ContainsKey(key);
    }

    /// <summary>Reads a season key; empty selects Season 6.3, while unknown non-empty values fail closed.</summary>
    /// <param name="value">The value, for example of <see cref="EnvironmentVariableName"/>.</param>
    /// <returns><see cref="SeasonSix"/>, <see cref="SeasonNine"/>, <see cref="Arena"/>, or <see cref="Classic"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is non-empty and not one of <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>.</exception>
    public static string Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return SeasonSix;
        }

        return TryParse(value, out var season)
            ? season
            : throw new ArgumentException($"Unknown HNMO season instance '{value.Trim()}'. Supported values: 's6', 's9', 'arena', or 'classic'.", nameof(value));
    }

    /// <summary>Tries to read an explicit non-empty season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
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
            case Classic:
                season = Classic;
                return true;
            default:
                season = string.Empty;
                return false;
        }
    }

    /// <summary>Returns whether <paramref name="season"/> is enabled in <paramref name="settings"/>.</summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="season">The season key.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public static bool IsEnabled(HostSettings? settings, string season) => Describe(season).Key switch
    {
        SeasonNine => settings?.SeasonNineEnabled == true,
        Arena => settings?.ArenaEnabled == true,
        Classic => settings?.ClassicEnabled == true,
        _ => settings?.SeasonSixEnabled ?? true,
    };

    /// <summary>Sets whether realm <paramref name="season"/> is enabled in <paramref name="settings"/>.</summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="season">The season key.</param>
    /// <param name="enabled">Whether the realm is enabled.</param>
    public static void SetEnabled(HostSettings settings, string season, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(settings);
        switch (Parse(season))
        {
            case SeasonSix:
                settings.SeasonSixEnabled = enabled;
                break;
            case SeasonNine:
                settings.SeasonNineEnabled = enabled;
                break;
            case Arena:
                settings.ArenaEnabled = enabled;
                break;
            case Classic:
                settings.ClassicEnabled = enabled;
                break;
        }
    }

    /// <summary>Gets the active primary playable realm key from <paramref name="settings"/> (<c>s6</c> -> <c>s9</c> -> <c>classic</c>).</summary>
    /// <param name="settings">The host settings.</param>
    /// <returns>The primary realm key.</returns>
    public static string GetPrimarySeason(HostSettings? settings) =>
        settings?.GetPrimarySeason() ?? SeasonSix;

    /// <summary>Gets the active primary playable realm key (<c>s6</c> -> <c>s9</c> -> <c>classic</c>).</summary>
    /// <param name="seasonSixEnabled">Whether Season 6.3 is enabled.</param>
    /// <param name="seasonNineEnabled">Whether Season 9 is enabled.</param>
    /// <param name="classicEnabled">Whether Classic 0.97d is enabled.</param>
    /// <returns>The primary realm key.</returns>
    public static string GetPrimarySeason(bool seasonSixEnabled, bool seasonNineEnabled, bool classicEnabled) =>
        seasonSixEnabled
            ? SeasonSix
            : seasonNineEnabled
                ? SeasonNine
                : classicEnabled
                    ? Classic
                    : SeasonSix;

    /// <summary>The database of a season: Season 6.3 keeps the configured name; secondary realms add <c>_&lt;key&gt;</c>.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="databaseName">The configured database name (Season 6.3's).</param>
    /// <returns>The season's database name.</returns>
    public static string DatabaseNameFor(string season, string databaseName)
    {
        var descriptor = Describe(season);
        if (!descriptor.IsSecondary || string.IsNullOrWhiteSpace(databaseName))
        {
            return databaseName;
        }

        var suffix = "_" + descriptor.Key;
        return databaseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? databaseName : databaseName + suffix;
    }

    /// <summary>The shared (Season 6.3) database of a season's database: e.g. <c>hnmo_s9</c>, <c>hnmo_arena</c>, and <c>hnmo_classic</c> give <c>hnmo</c>.</summary>
    /// <param name="databaseName">A season's database name.</param>
    /// <returns>The shared database name.</returns>
    public static string SharedDatabaseName(string databaseName)
    {
        foreach (var secondary in SecondarySeasons)
        {
            var suffix = "_" + secondary.Key;
            if (databaseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return databaseName[..^suffix.Length];
            }
        }

        return databaseName;
    }

    /// <summary>How far a season's ports are from the configured (Season 6.3) ports.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>Port offset (0, 100, 200, or 300).</returns>
    public static int PortOffsetFor(string season) => Describe(season).PortOffset;

    /// <summary>How far a season's admin panel port is from <see cref="HostSettings.AdminPort"/>.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>Admin port offset (0, 1, 2, or 3).</returns>
    public static int AdminPortOffsetFor(string season) => Describe(season).AdminPortOffset;

    /// <summary>
    /// The file where a season saves its own state: Season 6.3 keeps the given path, while secondary realms put
    /// the file in a subfolder named for the realm (<c>s9</c>, <c>arena</c>, <c>classic</c>).
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="path">The file path (of Season 6.3).</param>
    /// <returns>The file path of this season.</returns>
    public static string SaveFileFor(string season, string path)
    {
        var descriptor = Describe(season);
        if (!descriptor.IsSecondary || string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path);
        var file = Path.GetFileName(path);
        var leaf = string.IsNullOrEmpty(directory) ? string.Empty : Path.GetFileName(directory);
        if (string.Equals(leaf, descriptor.Key, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return string.IsNullOrEmpty(directory) ? Path.Combine(descriptor.Key, file) : Path.Combine(directory, descriptor.Key, file);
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

    /// <summary>
    /// Metadata describing a realm instance hosted by this HNMO installation.
    /// </summary>
    /// <param name="Key">The season instance key (e.g. <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="DisplayName">The English display name.</param>
    /// <param name="DisplayNameVi">The Vietnamese display name.</param>
    /// <param name="ShortBadge">Short realm badge label (e.g. <c>S6.3</c>, <c>S9</c>, <c>Arena</c>, <c>0.97d</c>).</param>
    /// <param name="PortOffset">TCP port offset relative to Season 6.3.</param>
    /// <param name="AdminPortOffset">Admin panel HTTP port offset relative to <see cref="HostSettings.AdminPort"/>.</param>
    /// <param name="IsSecondary">Whether the realm runs in a secondary database with shared central accounts.</param>
    public sealed record SeasonDescriptor(
        string Key,
        string DisplayName,
        string DisplayNameVi,
        string ShortBadge,
        int PortOffset,
        int AdminPortOffset,
        bool IsSecondary);
}
