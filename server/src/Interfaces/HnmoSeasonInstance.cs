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

    /// <summary>The environment variable enabling an opt-in split Season 6.3 database (<c>hnmo_s6</c>) separate from the shared database (<c>hnmo</c>).</summary>
    public const string SplitSeasonSixDatabaseEnvVar = "HNMO_SPLIT_S6_DB";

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
    /// How far a standalone split Season 6.3 realm's AdminPanel port is from <see cref="HostSettings.AdminPort"/>
    /// so the pinned Shared Host stays on offset 0 without colliding with Season 6.3.
    /// </summary>
    public const int SplitSeasonSixAdminPortOffset = 4;

    /// <summary>Ordered metadata table for every supported realm.</summary>
    public static IReadOnlyList<SeasonDescriptor> AllSeasons { get; } =
    [
        new(SeasonSix, "Season 6.3", "Season 6.3", "S6.3", 0, 0, false, "hnmo", "server.log"),
        new(SeasonNine, "Season 9", "Season 9", "S9", SeasonNinePortOffset, 1, true, "hnmo_s9", "server-s9.log"),
        new(Arena, "Arena", "Đấu trường", "Arena", ArenaPortOffset, 2, true, "hnmo_arena", "server-arena.log"),
        new(Classic, "Classic 0.97d", "Classic 0.97d", "0.97d", ClassicPortOffset, 3, true, "hnmo_classic", "server-classic.log"),
    ];

    /// <summary>All secondary realms (which use <c>&lt;db&gt;_&lt;key&gt;</c> databases and share <c>&lt;db&gt;</c> accounts/coins).</summary>
    public static IReadOnlyList<SeasonDescriptor> SecondarySeasons { get; } =
        AllSeasons.Where(s => s.IsSecondary).ToArray();

    /// <summary>Gets all canonical database names (<c>hnmo</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, <c>hnmo_classic</c>).</summary>
    public static IReadOnlyList<string> AllDatabases { get; } =
        AllSeasons.Select(s => s.DatabaseName).ToArray();

    /// <summary>
    /// Gets a value indicating whether this build ships the standalone Classic realm runtime and permits
    /// running Classic with both Season 6.3 and Season 9 disabled.
    /// </summary>
    public static bool SupportsClassicStandalone => true;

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

    /// <summary>Tries to read an explicit non-empty season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    /// <param name="value">The value to parse.</param>
    /// <param name="canonical">When this method returns <see langword="true"/>, the canonical season key.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> matches a known season key; otherwise <see langword="false"/>.</returns>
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
    /// Reads a season key; null/blank resolves to <see cref="SeasonSix"/>, whereas unknown non-empty keys fail closed
    /// and throw <see cref="ArgumentException"/> instead of silently mapping to <c>s6</c>.
    /// </summary>
    /// <param name="value">The value, for example of <see cref="EnvironmentVariableName"/>.</param>
    /// <returns><see cref="SeasonSix"/>, <see cref="SeasonNine"/>, <see cref="Arena"/>, or <see cref="Classic"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is non-empty and not one of <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>.</exception>
    public static string Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return SeasonSix;
        }

        return TryParse(value, out var canonical)
            ? canonical
            : throw new ArgumentException($"Unknown HNMO season instance '{value.Trim()}'. Supported values: 's6', 's9', 'arena', or 'classic'.", nameof(value));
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

    /// <summary>The default shared PostgreSQL database name.</summary>
    public const string DefaultDatabaseName = "hnmo";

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

    /// <summary>Normalizes a host base database name, falling back to <see cref="DefaultDatabaseName"/> (<c>hnmo</c>).</summary>
    /// <param name="databaseName">Configured host database name.</param>
    /// <returns>Trimmed database name or <see cref="DefaultDatabaseName"/>.</returns>
    public static string NormalizeBaseDatabaseName(string? databaseName)
        => string.IsNullOrWhiteSpace(databaseName) ? DefaultDatabaseName : databaseName.Trim();

    /// <summary>Returns all managed PostgreSQL database names for <paramref name="baseDatabaseName"/> (shared base + per-season databases).</summary>
    /// <param name="baseDatabaseName">Configured host base database name (defaults to <see cref="DefaultDatabaseName"/>).</param>
    /// <returns>Ordered distinct list starting with the shared base database.</returns>
    public static IReadOnlyList<string> AllHostDatabaseNames(string? baseDatabaseName = null)
    {
        var baseName = NormalizeBaseDatabaseName(baseDatabaseName);
        var names = new List<string>(1 + AllSeasons.Count) { baseName };
        foreach (var season in AllSeasons)
        {
            var db = DatabaseNameFor(season.Key, baseName, splitSeasonSix: true);
            if (!names.Contains(db, StringComparer.Ordinal))
            {
                names.Add(db);
            }
        }

        return names;
    }

    /// <summary>How far a season's game/connect ports are from the configured (Season 6.3) ports.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>0 for Season 6.3, 100 for Season 9, 200 for Arena, 300 for Classic.</returns>
    public static int PortOffsetFor(string? season) => Describe(Parse(season)).PortOffset;

    /// <summary>How far a season's AdminPanel port is from <see cref="HostSettings.AdminPort"/>.</summary>
    /// <param name="season">The season key.</param>
    /// <returns>0 for Season 6.3, 1 for Season 9, 2 for Arena, 3 for Classic.</returns>
    public static int AdminPortOffsetFor(string? season) => Describe(Parse(season)).AdminPortOffset;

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
    public static int AdminPortOffsetFor(string? season, bool standaloneSharedHost) =>
        standaloneSharedHost && Parse(season) == SeasonSix
            ? SplitSeasonSixAdminPortOffset
            : AdminPortOffsetFor(season);

    /// <summary>Computes the connect server port for <paramref name="season"/> from the base Season 6.3 connect port.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="baseConnectPort">The base Season 6.3 connect port (default 44406).</param>
    /// <returns>The resolved connect server port.</returns>
    public static int ConnectPortFor(string? season, int baseConnectPort)
    {
        var normalizedBase = baseConnectPort is >= 1 and <= 65535 ? baseConnectPort : 44406;
        var port = normalizedBase + PortOffsetFor(season);
        return port <= 65535 ? port : normalizedBase;
    }

    /// <summary>Returns whether <paramref name="season"/> is enabled for player gameplay in <paramref name="settings"/>.</summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="season">The season key.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public static bool IsEnabled(HostSettings? settings, string? season)
    {
        var canonical = Parse(season);
        if (settings is null)
        {
            return canonical == SeasonSix;
        }

        return canonical switch
        {
            SeasonSix => settings.SeasonSixEnabled,
            SeasonNine => settings.SeasonNineEnabled,
            Arena => settings.ArenaEnabled,
            Classic => settings.ClassicEnabled,
            _ => false,
        };
    }

    /// <summary>Sets whether realm <paramref name="season"/> is enabled in <paramref name="settings"/>.</summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="season">The season key.</param>
    /// <param name="enabled">Whether the realm is enabled.</param>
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

    /// <summary>Gets the active primary playable realm key from <paramref name="settings"/> (<c>s6</c> -> <c>s9</c> -> <c>classic</c>).</summary>
    /// <param name="settings">The host settings.</param>
    /// <returns>The primary realm key.</returns>
    public static string GetPrimarySeason(HostSettings? settings) =>
        settings?.GetPrimarySeason() ?? SeasonSix;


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
    /// Returns whether the given enabled flags satisfy Arena's dependency rule:
    /// at least one other playable season enabled (Season 6.3, Season 9, or Classic).
    /// </summary>
    /// <param name="seasonSixEnabled">Whether Season 6.3 is enabled.</param>
    /// <param name="seasonNineEnabled">Whether Season 9 is enabled.</param>
    /// <param name="classicEnabled">Whether Classic 0.97d is enabled.</param>
    /// <returns><c>true</c> if Arena's base season dependencies are enabled.</returns>
    public static bool HasArenaDependencies(bool seasonSixEnabled, bool seasonNineEnabled, bool classicEnabled)
        => seasonSixEnabled || seasonNineEnabled || classicEnabled;

    /// <summary>
    /// Returns whether the configured seasons in <paramref name="settings"/> satisfy Arena's dependency rule:
    /// at least one other playable season enabled (Season 6.3, Season 9, or Classic).
    /// </summary>
    /// <param name="settings">Host settings.</param>
    /// <returns><c>true</c> if Arena's base season dependencies are enabled.</returns>
    public static bool HasArenaDependencies(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return HasArenaDependencies(settings.SeasonSixEnabled, settings.SeasonNineEnabled, settings.ClassicEnabled);
    }

    /// <summary>
    /// The seasons which run without a Hub link. The launcher and the server programs both ask here, so that they always
    /// agree: the old seasons which are on; without any, the one season which had characters before 1.0.8; otherwise the
    /// primary one.
    /// </summary>
    /// <remarks>Season 9 without its data pack can't run, so it doesn't count and never keeps another season off.</remarks>
    /// <param name="settings">Host settings.</param>
    /// <param name="allowGrandfathered">Whether verified grandfathered multi-season hosts keep all their old seasons.</param>
    /// <returns>The canonical season keys, never empty while a season is on which can run.</returns>
    public static IReadOnlyList<string> SeasonsWithoutHubLink(HostSettings settings, bool allowGrandfathered = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings is { IsSeasonNineDataMissing: true, SeasonNineEnabled: true })
        {
            settings = settings.CloneAdmissionSnapshot();
            settings.SeasonNineEnabled = false;
        }

        var enabled = EnabledPlayableSeasons(settings);
        if (enabled.Count <= SeasonAdmissionRules.UnlinkedMaxSeasons)
        {
            return enabled;
        }

        if (allowGrandfathered)
        {
            var old = enabled.Where(s => HostSettingsStore.IsGrandfatheredAllowedFor(settings, s)).ToList();
            if (old.Exists(s => s != Arena))
            {
                return old;
            }
        }

        return settings.OnlyOldSeason is { } only && enabled.Contains(only) ? [only] : [GetPrimaryPlayableSeason(settings)];
    }

    /// <summary>
    /// Returns whether <paramref name="season"/> should open its GameServer/ChatServer listeners and register playable
    /// game servers on ConnectServer, enforcing enabled switches, Arena requiring one other season (S6.3, S9, or Classic), and 1-season vs. Hub-linked/verified-grandfathered admission.
    /// </summary>
    /// <param name="settings">Host settings.</param>
    /// <param name="season">Season key (null defaults to <see cref="Current"/>).</param>
    /// <param name="isHubLinked">Whether the host folder holds a verified HNMO Hub account link (or effective multi-season permission).</param>
    /// <param name="allowGrandfathered">Whether verified grandfathered multi-season hosts keep all their old seasons when multi-season is not allowed.</param>
    /// <returns><c>true</c> if game servers should start and accept logins.</returns>
    public static bool IsPlayableSeason(HostSettings? settings, string? season = null, bool isHubLinked = false, bool allowGrandfathered = true)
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

        if (canonical == Arena && !HasArenaDependencies(settings))
        {
            return false;
        }

        if (canonical == Classic && !SupportsClassicStandalone)
        {
            return false;
        }

        return isHubLinked || SeasonsWithoutHubLink(settings, allowGrandfathered).Contains(canonical);
    }

    /// <summary>
    /// Where a season keeps a save file: Season 6.3 at the given path; secondary realms keep their files in a subfolder
    /// matching their key (<c>s9</c>, <c>arena</c>, <c>classic</c>) next to it so two programs never write the same file.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="path">The file path (of Season 6.3).</param>
    /// <param name="splitSeasonSix">Whether Season 6.3 runs next to a Shared Host and keeps this file in <c>s6</c>.</param>
    /// <returns>The file path of this season.</returns>
    public static string SaveFileFor(string season, string path, bool splitSeasonSix = false)
    {
        var canonical = Parse(season);
        if ((canonical == SeasonSix && !splitSeasonSix) || string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path);
        var file = Path.GetFileName(path);
        var leaf = string.IsNullOrEmpty(directory) ? string.Empty : Path.GetFileName(directory);
        if (string.Equals(leaf, canonical, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return string.IsNullOrEmpty(directory) ? Path.Combine(canonical, file) : Path.Combine(directory, canonical, file);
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
    /// <param name="DatabaseName">Default PostgreSQL database name.</param>
    /// <param name="LogFileName">Log file name in the logs folder.</param>
    public sealed record SeasonDescriptor(
        string Key,
        string DisplayName,
        string DisplayNameVi,
        string ShortBadge,
        int PortOffset,
        int AdminPortOffset,
        bool IsSecondary,
        string DatabaseName,
        string LogFileName)
    {
        /// <summary>Gets the human-readable display name.</summary>
        public string Name => this.DisplayName;

        /// <summary>Gets the ConnectServer and listener port offset from base ports.</summary>
        public int ConnectPortOffset => this.PortOffset;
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
    /// <param name="rawHostMode">Optional raw host mode; defaults to <see cref="HnmoHostModeParser.EnvironmentVariableName"/>.</param>
    /// <param name="runningSeasons">
    /// The keys of the seasons which really run, so that a season which is on but doesn't run isn't the owner.
    /// <see langword="null"/> when that isn't known: then only the settings count.
    /// </param>
    /// <returns><see langword="true"/> when <paramref name="currentSeason"/> matches the primary active season.</returns>
    /// <remarks>
    /// The Shared Host carries the Season 6.3 key but has no players to report, so it owns these tasks only while no season is on,
    /// or none runs. The seasons may see a change at different moments, so a caller changes the owner only after two equal answers.
    /// </remarks>
    public static bool IsPrimaryHubInstance(string currentSeason, HostSettings? settings = null, string? rawHostMode = null, IReadOnlyCollection<string>? runningSeasons = null)
    {
        if (runningSeasons is not null)
        {
            string[] order = [settings?.GetPrimarySeason() ?? SeasonSix, SeasonSix, SeasonNine, Classic, Arena];
            var owner = order.FirstOrDefault(season => runningSeasons.Contains(season, StringComparer.OrdinalIgnoreCase));
            return IsStandaloneSharedHostEnabled(settings: null, rawHostMode)
                ? owner is null
                : string.Equals(currentSeason, owner, StringComparison.OrdinalIgnoreCase);
        }

        if (IsStandaloneSharedHostEnabled(settings: null, rawHostMode))
        {
            return settings is null || EnabledPlayableSeasons(settings).Count == 0;
        }

        var primary = settings?.GetPrimarySeason() ?? SeasonSix;
        return string.Equals(currentSeason, primary, StringComparison.OrdinalIgnoreCase);
    }
}
