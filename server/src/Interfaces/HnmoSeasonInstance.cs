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

    /// <summary>The environment variable enabling an opt-in split Season 6.3 database (<c>hnmo_s6</c>) separate from the shared database (<c>hnmo</c>).</summary>
    public const string SplitSeasonSixDatabaseEnvVar = "HNMO_SPLIT_S6_DB";

    /// <summary>The key of Season 6.3, the default.</summary>
    public const string SeasonSix = "s6";

    /// <summary>The key of Season 9.</summary>
    public const string SeasonNine = "s9";

    /// <summary>The key of the HNMO Arena program.</summary>
    public const string Arena = "arena";

    /// <summary>The key of the Classic 0.97d program.</summary>
    public const string Classic = "classic";

    /// <summary>How far Season 9's ports are from Season 6.3's: connect server 44406 becomes 44506, and so on.</summary>
    public const int SeasonNinePortOffset = 100;

    /// <summary>How far the Arena's ports are from Season 6.3's: connect server 44406 becomes 44606, and so on.</summary>
    public const int ArenaPortOffset = 200;

    /// <summary>How far Classic 0.97d's ports are from Season 6.3's: connect server 44406 becomes 44706, and so on.</summary>
    public const int ClassicPortOffset = 300;

    /// <summary>
    /// How far a standalone split Season 6.3 realm's AdminPanel port is from <see cref="HostSettings.AdminPort"/>
    /// so the pinned Shared Host stays on offset 0 without colliding with Season 6.3.
    /// </summary>
    public const int SplitSeasonSixAdminPortOffset = 4;

    /// <summary>Gets descriptors for all four realms in canonical UI/hub order.</summary>
    public static IReadOnlyList<SeasonDescriptor> AllSeasons { get; } =
    [
        new(SeasonSix, "Season 6.3", 0, 0, "hnmo", "server.log"),
        new(SeasonNine, "Season 9", SeasonNinePortOffset, 1, "hnmo_s9", "server-s9.log"),
        new(Arena, "Arena", ArenaPortOffset, 2, "hnmo_arena", "server-arena.log"),
        new(Classic, "Classic 0.97d", ClassicPortOffset, 3, "hnmo_classic", "server-classic.log"),
    ];

    /// <summary>Gets descriptors for secondary realm processes started next to the base host process.</summary>
    public static IReadOnlyList<SeasonDescriptor> SecondarySeasons { get; } =
        AllSeasons.Where(s => s.Key != SeasonSix).ToArray();

    /// <summary>Gets all canonical database names (<c>hnmo</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, <c>hnmo_classic</c>).</summary>
    public static IReadOnlyList<string> AllDatabases { get; } =
        AllSeasons.Select(s => s.DatabaseName).ToArray();

    /// <summary>
    /// Gets a value indicating whether standalone Classic realm configurations are admitted.
    /// </summary>
    public static bool SupportsClassicStandalone => true;
    /// <summary>Gets the season of this program, read once from <see cref="EnvironmentVariableName"/>.</summary>
    public static string Current { get; } = Parse(Environment.GetEnvironmentVariable(EnvironmentVariableName));

    /// <summary>Gets a value indicating whether this program plays Season 9.</summary>
    public static bool IsSeasonNine => Current == SeasonNine;

    /// <summary>Gets a value indicating whether this program is the HNMO Arena.</summary>
    public static bool IsArena => Current == Arena;

    /// <summary>Gets a value indicating whether this program plays Classic 0.97d.</summary>
    public static bool IsClassic => Current == Classic;

    /// <summary>
    /// Gets a value indicating whether this program runs next to Season 6.3's (Season 9, Arena, or Classic): its own
    /// database, ports and save files, with the accounts and coins of Season 6.3's database.
    /// </summary>
    public static bool IsSecondary => Current != SeasonSix;

    /// <summary>Tries to normalize a season key without falling back on unknown values.</summary>
    /// <param name="value">Input season key.</param>
    /// <param name="canonical">Canonical key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) when valid; otherwise empty.</param>
    /// <returns><c>true</c> if <paramref name="value"/> matched one of the four canonical keys.</returns>
    public static bool TryParse(string? value, out string canonical)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            canonical = string.Empty;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case SeasonSix:
                canonical = SeasonSix;
                return true;
            case SeasonNine:
                canonical = SeasonNine;
                return true;
            case Arena:
                canonical = Arena;
                return true;
            case Classic:
                canonical = Classic;
                return true;
            default:
                canonical = string.Empty;
                return false;
        }
    }

    /// <summary>
    /// Reads a season key; null/blank resolves to <see cref="SeasonSix"/>, whereas unknown non-empty keys throw
    /// <see cref="ArgumentException"/> instead of silently mapping to <c>s6</c>.
    /// </summary>
    /// <param name="value">The value, for example of <see cref="EnvironmentVariableName"/>.</param>
    /// <returns><see cref="SeasonSix"/>, <see cref="SeasonNine"/>, <see cref="Arena"/> or <see cref="Classic"/>.</returns>
    public static string Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return SeasonSix;
        }

        return TryParse(value, out var canonical)
            ? canonical
            : throw new ArgumentException($"Unknown season key '{value.Trim()}'. Supported values: 's6', 's9', 'arena', or 'classic'.", nameof(value));
    }

    /// <summary>Returns the canonical database name for <paramref name="season"/> (<c>hnmo</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, or <c>hnmo_classic</c>).</summary>
    /// <param name="season">The season key.</param>
    /// <returns>The database name.</returns>
    public static string DatabaseNameFor(string? season) => DatabaseNameFor(Parse(season), "hnmo");

    /// <summary>
    /// Returns whether opt-in split Season 6.3 database mode (<c>hnmo_s6</c>) is enabled via <see cref="SplitSeasonSixDatabaseEnvVar"/>.
    /// Defaults to <see langword="false"/> so existing all-in-one installations stay on <c>hnmo</c>.
    /// </summary>
    /// <returns><see langword="true"/> when <see cref="SplitSeasonSixDatabaseEnvVar"/> is set to a truthy value (<c>1</c>, <c>true</c>, <c>yes</c>, <c>on</c>).</returns>
    public static bool IsSplitSeasonSixEnabled()
        => IsSplitSeasonSixEnabled(Environment.GetEnvironmentVariable(SplitSeasonSixDatabaseEnvVar));

    /// <summary>
    /// Parses a raw <see cref="SplitSeasonSixDatabaseEnvVar"/> value.
    /// </summary>
    /// <param name="rawValue">The raw environment variable value.</param>
    /// <returns><see langword="true"/> for <c>1</c>, <c>true</c>, <c>yes</c>, or <c>on</c> (case-insensitive); otherwise <see langword="false"/>.</returns>
    public static bool IsSplitSeasonSixEnabled(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return false;
        }

        return rawValue.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
    }

    /// <summary>
    /// Returns whether the specified season uses a realm database separate from the shared account database (<c>hnmo</c>).
    /// Secondary seasons always do; Season 6.3 only does when opt-in split mode is enabled.
    /// </summary>
    /// <param name="season">Optional season key; defaults to <see cref="Current"/>.</param>
    /// <param name="splitSeasonSix">Optional override for <see cref="IsSplitSeasonSixEnabled()"/>.</param>
    /// <returns><see langword="true"/> when the realm DB is separate from the shared DB.</returns>
    public static bool UsesSeparateSharedDatabase(string? season = null, bool? splitSeasonSix = null)
    {
        var canonical = string.IsNullOrWhiteSpace(season) ? Current : Parse(season);
        return canonical != SeasonSix || (splitSeasonSix ?? IsSplitSeasonSixEnabled());
    }

    /// <summary>The database of a season: Season 6.3 keeps the configured name, secondary realms append <c>_s9</c>, <c>_arena</c>, or <c>_classic</c>.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="databaseName">The configured database name (Season 6.3's).</param>
    /// <returns>The season's database name.</returns>
    public static string DatabaseNameFor(string season, string databaseName)
        => DatabaseNameFor(season, databaseName, splitSeasonSix: false);

    /// <summary>
    /// The database of a season, optionally splitting Season 6.3 onto <c>{databaseName}_s6</c> when <paramref name="splitSeasonSix"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="databaseName">The configured base database name.</param>
    /// <param name="splitSeasonSix">When <see langword="true"/>, Season 6.3 maps to <c>{databaseName}_s6</c>.</param>
    /// <returns>The season's database name.</returns>
    public static string DatabaseNameFor(string season, string databaseName, bool splitSeasonSix)
    {
        var canonical = Parse(season);
        if (string.IsNullOrWhiteSpace(databaseName) || (canonical == SeasonSix && !splitSeasonSix))
        {
            return databaseName;
        }

        return databaseName.EndsWith("_" + canonical, StringComparison.OrdinalIgnoreCase)
            ? databaseName
            : databaseName + "_" + canonical;
    }

    /// <summary>
    /// Returns whether pinned standalone Shared Host mode is enabled from <paramref name="settings"/> or <see cref="HnmoHostModeParser.EnvironmentVariableName"/>.
    /// </summary>
    /// <param name="settings">Optional host settings.</param>
    /// <param name="rawHostMode">Optional raw host mode environment value.</param>
    /// <returns><see langword="true"/> when standalone Shared Host mode is enabled.</returns>
    public static bool IsStandaloneSharedHostEnabled(HostSettings? settings = null, string? rawHostMode = null)
    {
        if (settings?.StandaloneSharedHostMode == true)
        {
            return true;
        }

        var modeValue = rawHostMode ?? Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        return string.Equals(modeValue?.Trim(), "shared", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves a realm's database name symmetrically (<c>hnmo_s6</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, <c>hnmo_classic</c>)
    /// when <paramref name="standaloneSharedHost"/> is <see langword="true"/>; otherwise preserves legacy <see cref="DatabaseNameFor(string, string)"/>.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="baseDatabaseName">The base database name (e.g. <c>hnmo</c>).</param>
    /// <param name="standaloneSharedHost">Whether standalone Shared Host mode is active.</param>
    /// <returns>The resolved database name for the realm.</returns>
    public static string ResolveRealmDatabaseName(string season, string baseDatabaseName, bool standaloneSharedHost)
        => DatabaseNameFor(season, baseDatabaseName, splitSeasonSix: standaloneSharedHost);

    /// <summary>
    /// Returns the required PostgreSQL databases for <paramref name="settings"/>.
    /// In standalone Shared Host mode, returns the shared DB (<c>hnmo</c>) plus only enabled realm DBs
    /// (so S9-only never requires <c>hnmo_s6</c>, and Classic-only never requires <c>hnmo_s6</c>).
    /// </summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="standaloneSharedHost">Optional override for <see cref="HostSettings.StandaloneSharedHostMode"/>.</param>
    /// <returns>Deduplicated ordered list of required database names.</returns>
    public static IReadOnlyList<string> RequiredDatabasesFor(HostSettings settings, bool? standaloneSharedHost = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var sharedMode = standaloneSharedHost ?? settings.StandaloneSharedHostMode;
        var baseDb = string.IsNullOrWhiteSpace(settings.DatabaseName) ? "hnmo" : settings.DatabaseName.Trim();
        var list = new List<string>(5) { baseDb };
        foreach (var season in EnabledPlayableSeasons(settings))
        {
            var db = ResolveRealmDatabaseName(season, baseDb, sharedMode);
            if (!string.IsNullOrWhiteSpace(db) && !list.Contains(db, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(db);
            }
        }

        return list;
    }

    /// <summary>The shared database of a season's database: <c>hnmo_s6</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, and <c>hnmo_classic</c> give <c>hnmo</c>.</summary>
    /// <param name="databaseName">A season's database name.</param>
    /// <returns>The shared database name.</returns>
    public static string SharedDatabaseName(string databaseName)
    {
        foreach (var season in AllSeasons)
        {
            if (databaseName.EndsWith("_" + season.Key, StringComparison.OrdinalIgnoreCase))
            {
                return databaseName[..^(season.Key.Length + 1)];
            }
        }

        return databaseName;
    }

    /// <summary>How far a season's game/connect ports are from the configured (Season 6.3) ports.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>0 for Season 6.3, 100 for Season 9, 200 for Arena, 300 for Classic.</returns>
    public static int PortOffsetFor(string? season) => Parse(season) switch
    {
        SeasonNine => SeasonNinePortOffset,
        Arena => ArenaPortOffset,
        Classic => ClassicPortOffset,
        _ => 0,
    };

    /// <summary>How far a season's AdminPanel port is from <see cref="HostSettings.AdminPort"/>.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>0 for Season 6.3, 1 for Season 9, 2 for Arena, 3 for Classic.</returns>
    public static int AdminPortOffsetFor(string? season) => Parse(season) switch
    {
        SeasonNine => 1,
        Arena => 2,
        Classic => 3,
        _ => 0,
    };

    /// <summary>
    /// How far a season's AdminPanel port is from <see cref="HostSettings.AdminPort"/>, accounting for standalone
    /// split Season 6.3 hosting where the pinned Shared Host occupies offset 0.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="standaloneSharedHost">
    /// When <see langword="true"/>, Season 6.3 maps to <see cref="SplitSeasonSixAdminPortOffset"/> (4);
    /// otherwise legacy offset 0 is returned.
    /// </param>
    /// <returns>0 (legacy) or 4 (standalone split) for Season 6.3, 1 for Season 9, 2 for Arena, 3 for Classic.</returns>
    public static int AdminPortOffsetFor(string? season, bool standaloneSharedHost) => Parse(season) switch
    {
        SeasonSix when standaloneSharedHost => SplitSeasonSixAdminPortOffset,
        SeasonNine => 1,
        Arena => 2,
        Classic => 3,
        _ => 0,
    };

    /// <summary>Returns whether <paramref name="season"/> is enabled for player gameplay in <paramref name="settings"/>.</summary>
    /// <param name="settings">Host settings.</param>
    /// <param name="season">Canonical season key.</param>
    /// <returns><c>true</c> if enabled for gameplay.</returns>
    public static bool IsEnabled(HostSettings settings, string? season)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Parse(season) switch
        {
            SeasonSix => settings.SeasonSixEnabled,
            SeasonNine => settings.SeasonNineEnabled,
            Arena => settings.ArenaEnabled,
            Classic => settings.ClassicEnabled,
            _ => false,
        };
    }

    /// <summary>Sets whether <paramref name="season"/> is enabled for gameplay in <paramref name="settings"/>.</summary>
    /// <param name="settings">Host settings.</param>
    /// <param name="season">Canonical season key.</param>
    /// <param name="enabled">Target enabled state.</param>
    public static void SetEnabled(HostSettings settings, string? season, bool enabled)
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

    /// <summary>
    /// Lists the canonical keys of all enabled playable seasons in <paramref name="settings"/>.
    /// Background S6.3 hosting AdminPanel/services with <see cref="HostSettings.SeasonSixEnabled"/> == false is excluded.
    /// </summary>
    /// <param name="settings">Host settings.</param>
    /// <returns>Enabled playable season keys.</returns>
    public static IReadOnlyList<string> EnabledPlayableSeasons(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var list = new List<string>(4);
        if (settings.SeasonSixEnabled) list.Add(SeasonSix);
        if (settings.SeasonNineEnabled) list.Add(SeasonNine);
        if (settings.ArenaEnabled) list.Add(Arena);
        if (settings.ClassicEnabled) list.Add(Classic);
        return list;
    }

    /// <summary>Returns the primary playable season key (prefers <c>s6</c> when enabled, otherwise <c>s9</c>, <c>classic</c>, <c>arena</c>, fallback <c>s6</c>).</summary>
    /// <param name="settings">Host settings.</param>
    /// <returns>Primary canonical season key.</returns>
    public static string GetPrimaryPlayableSeason(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.SeasonSixEnabled) return SeasonSix;
        if (settings.SeasonNineEnabled) return SeasonNine;
        if (settings.ClassicEnabled) return Classic;
        if (settings.ArenaEnabled) return Arena;
        return SeasonSix;
    }

    /// <summary>
    /// Returns whether <paramref name="season"/> should open its GameServer/ChatServer listeners and register playable
    /// game servers on ConnectServer, enforcing enabled switches, Arena S6+S9 rule, and 1-season vs. Hub-linked/verified-grandfathered admission.
    /// </summary>
    /// <param name="settings">Host settings.</param>
    /// <param name="season">Season key (null defaults to <see cref="Current"/>).</param>
    /// <param name="isHubLinked">Whether the host folder holds a verified HNMO Hub account link.</param>
    /// <returns><c>true</c> if game servers should start and accept logins.</returns>
    public static bool IsPlayableSeason(HostSettings? settings, string? season = null, bool isHubLinked = false)
    {
        var canonical = string.IsNullOrWhiteSpace(season) ? Current : Parse(season);
        if (settings is null)
        {
            return canonical == SeasonSix;
        }

        if (!IsEnabled(settings, canonical))
        {
            return false;
        }

        if (canonical == Arena && (!settings.SeasonSixEnabled || !settings.SeasonNineEnabled))
        {
            return false;
        }

        if (canonical == Classic && !SupportsClassicStandalone)
        {
            return false;
        }

        var enabled = EnabledPlayableSeasons(settings);
        if (enabled.Count <= SeasonAdmissionRules.UnlinkedMaxSeasons
            || isHubLinked
            || string.Equals(canonical, GetPrimaryPlayableSeason(settings), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return HostSettingsStore.IsGrandfatheredAllowedFor(settings, canonical);
    }

    /// <summary>
    /// Where a season keeps a save file: Season 6.3 at the given path; secondary realms keep their files in a subfolder
    /// matching their key (<c>s9</c>, <c>arena</c>, <c>classic</c>) next to it so two programs never write the same file.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="filePath">The file's path for Season 6.3.</param>
    /// <returns>The season's path.</returns>
    public static string SaveFileFor(string season, string filePath)
    {
        var canonical = Parse(season);
        if (canonical == SeasonSix || string.IsNullOrWhiteSpace(filePath))
        {
            return filePath;
        }

        var directory = Path.GetDirectoryName(filePath);
        if (string.Equals(Path.GetFileName(directory), canonical, StringComparison.OrdinalIgnoreCase))
        {
            return filePath;
        }

        return Path.Combine(directory ?? string.Empty, canonical, Path.GetFileName(filePath));
    }

    /// <summary>Describes one playable season/realm instance.</summary>
    /// <param name="Key">Canonical key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="Name">Human-readable display name.</param>
    /// <param name="ConnectPortOffset">Connect server and listener port offset from base ports.</param>
    /// <param name="AdminPortOffset">Admin panel HTTP port offset from <see cref="HostSettings.AdminPort"/>.</param>
    /// <param name="DatabaseName">Default PostgreSQL database name.</param>
    /// <param name="LogFileName">Log file name in the logs folder.</param>
    public sealed record SeasonDescriptor(
        string Key,
        string Name,
        int ConnectPortOffset,
        int AdminPortOffset,
        string DatabaseName,
        string LogFileName);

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
