// <copyright file="HnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Single atomic JSON state store (<c>save/hnmo-state.json</c> of the HNMO folder, see <see cref="HnmoSaveFolder"/>) shared by all plug-ins that keep
/// state outside the relational database, with per-plug-in sections, <c>.bak</c> recovery, and
/// automatic migration from legacy per-plug-in JSON files into <c>save/old/</c>.
/// </summary>
/// <remarks>
/// Several programs write one file: Season 6.3 keeps its own state and the folder-wide settings in <c>save/hnmo-state.json</c>,
/// and the panels of Season 9, the Arena and Classic save folder-wide settings there too (<see cref="OpenShared"/>).
/// So a save takes the file's lock (<see cref="SharedStateFile.Lock"/>), reads the file again when another program wrote it
/// since, changes only its own sections and replaces the file. Each save puts a new <c>stamp</c> at the file's start, by
/// which the other programs see that it was written. A file which got damaged or lost is written again from the newest
/// state at hand (memory or <c>.bak</c>), and says how old that state was (<c>repair</c>), so that a program which knows
/// newer sections keeps them and writes them again.
/// </remarks>
public sealed class HnmoStateStore
{
    /// <summary>The unified state file name.</summary>
    public const string StateFileName = "hnmo-state.json";

    /// <summary>The subfolder where migrated legacy JSON files are moved.</summary>
    public const string OldDirectoryName = "old";

    /// <summary>How much of the file's start is read to find its <c>stamp</c>.</summary>
    private const int StampHeaderLength = 128;

    private static readonly JsonSerializerOptions DocumentJsonOptions = new() { WriteIndented = false };

    /// <summary>
    /// A file which is older than this when it is looked at gets another time when it is written again, however coarse the
    /// clock of the file system is; for a younger one the stamp inside is compared too.
    /// </summary>
    private static readonly TimeSpan FileTimeMargin = TimeSpan.FromSeconds(3);

    /// <summary>How long a lock is waited for which was busy the whole <see cref="LockWait"/> just before.</summary>
    private static readonly TimeSpan ShortLockWait = TimeSpan.FromMilliseconds(250);

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, Lazy<HnmoStateStore>> Shared = new(PathComparer);

    private static readonly IReadOnlyDictionary<string, string> LegacyFileToSection =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["account-safety.json"] = "accountSafety",
            ["offline-whispers.json"] = "offlineWhispers",
            ["community.json"] = "community",
            ["custom-ranks-state.json"] = "customRanks",
            ["event-alerts-state.json"] = "eventAlerts",
            ["gift-codes.json"] = "giftCodes",
            ["guilds.json"] = "guilds",
            ["hnmo-s6-events.json"] = "s6Events",
            ["hnmo-s9-events.json"] = "s9Events",
            ["missions.json"] = "missions",
            ["onboarding.json"] = "onboarding",
            ["resets.json"] = "resets",
            ["top-races.json"] = "topRaces",
            ["topup-milestones.json"] = "topUpMilestones",
            ["world-bosses.json"] = "worldBosses",
        };

    private readonly object _lock = new();

    private readonly string _filePath;

    private readonly string? _legacySectionKey;

    /// <summary>
    /// Sections of the memory which the next save has to write: <c>true</c> for those which a repaired file holds in an
    /// older state, <c>false</c> for those of legacy files, which only go into the file when it has none.
    /// </summary>
    private readonly Dictionary<string, bool> _notSavedYet = new(StringComparer.Ordinal);

    /// <summary>The sections as they are in the file; a save replaces the dictionary once the file is written.</summary>
    private Dictionary<string, JsonElement> _sections = new(StringComparer.Ordinal);

    /// <summary>
    /// The legacy files whose sections are in the memory: they are moved away once the state file is written. A file which
    /// stays would be taken in again at a later start, although its records can be in the database since.
    /// </summary>
    private List<string> _legacyFilesTaken = [];

    /// <summary>The repair which the next written file gets; the file as it is doesn't have it yet.</summary>
    private FileRepair? _newRepair;

    /// <summary>When the file's lock couldn't be taken last.</summary>
    private DateTime _lockMissedUtc;

    /// <summary>The file as this store last read or wrote it; <c>null</c> when it wasn't there or couldn't be read.</summary>
    private FileVersion? _version;

    /// <summary>When the last good file which this store read or wrote was written: that is how new the memory is.</summary>
    private DateTime? _knownUtc;

    /// <summary>The last repair of the file, as it stands in the file.</summary>
    private FileRepair? _repair;

    /// <summary>Whether the file of <see cref="_version"/> is damaged: the sections in memory are the good ones.</summary>
    private bool _isFileDamaged;

    /// <summary>
    /// Initializes a new instance of the <see cref="HnmoStateStore"/> class.
    /// </summary>
    /// <param name="filePath">The resolved path to the state file.</param>
    /// <param name="legacySectionKey">Optional section key when loading a single-section legacy file at <paramref name="filePath"/>.</param>
    public HnmoStateStore(string filePath, string? legacySectionKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        this._filePath = Path.GetFullPath(filePath);
        this._legacySectionKey = legacySectionKey;
        this.LoadAndMigrate();
    }

    /// <summary>Gets the resolved path to the state file on disk.</summary>
    public string FilePath => this._filePath;

    /// <summary>Gets the backup file path (<c>.bak</c>).</summary>
    public string BackupFilePath => this._filePath + ".bak";

    private enum ReadOutcome
    {
        Loaded,
        Missing,
        Damaged,
        Unreadable,
    }

    /// <summary>
    /// Gets the lock of this file's state. A wrapper that reads a section, changes it and writes it back holds it
    /// for the whole step, so two wrappers over the same file (each game server, website request and admin page
    /// opens its own) can't overwrite each other's change. The store's own methods take the same lock again.
    /// </summary>
    /// <remarks>Only for this program. For a section which several programs change, use <see cref="UpdateSection{T}"/>.</remarks>
    public object SyncRoot => this._lock;

    /// <summary>Gets or sets where warnings about damaged state files go (the program's log).</summary>
    public static Action<string>? WarningLog { get; set; }

    /// <summary>Gets or sets how long a save waits for another program which holds the file's lock.</summary>
    internal TimeSpan LockWait { get; set; } = SharedStateFile.LockWait;

    /// <summary>
    /// Resolves a configured legacy or state file path to the shared state file path. A bare file name or a
    /// <c>save/…</c> path relative to the server folder goes into the package's <c>save</c> folder
    /// (<see cref="HnmoSaveFolder.Default"/>); Season 9 and the Arena keep theirs in <c>save/s9/</c> and <c>save/arena/</c>.
    /// </summary>
    /// <param name="filePath">The configured file path, or <c>null</c>/whitespace for in-memory only.</param>
    /// <returns>The resolved state file path, or <c>null</c> for in-memory only.</returns>
    public static string? ResolveStateFilePath(string? filePath) =>
        ResolveStateFilePath(filePath, HnmoSaveFolder.Default, HNMO.Interfaces.HnmoSeasonInstance.Current);

    /// <summary>
    /// Resolves a configured legacy or state file path to the shared state file path of a season in a save folder.
    /// </summary>
    /// <param name="filePath">The configured file path, or <c>null</c>/whitespace for in-memory only.</param>
    /// <param name="saveFolder">The save folder relative paths of the server folder are mapped into.</param>
    /// <param name="season">The season key (<see cref="HNMO.Interfaces.HnmoSeasonInstance"/>).</param>
    /// <param name="splitSeasonSix">Whether Season 6.3 runs next to a Shared Host; defaults to this program's setting.</param>
    /// <returns>The resolved state file path, or <c>null</c> for in-memory only.</returns>
    public static string? ResolveStateFilePath(string? filePath, HnmoSaveFolder saveFolder, string season, bool? splitSeasonSix = null)
    {
        ArgumentNullException.ThrowIfNull(saveFolder);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        var fullPath = saveFolder.MapPath(filePath);
        var fileName = Path.GetFileName(fullPath);
        if (string.Equals(fileName, StateFileName, StringComparison.OrdinalIgnoreCase)
            || LegacyFileToSection.ContainsKey(fileName))
        {
            // A Season 9 program keeps its state in save/s9/: two programs never write one file. So does Season 6.3 in
            // save/s6/ next to a Shared Host, which keeps save/hnmo-state.json.
            var directory = Path.GetDirectoryName(fullPath);
            return HNMO.Interfaces.HnmoSeasonInstance.SaveFileFor(
                season,
                string.IsNullOrEmpty(directory) ? StateFileName : Path.Combine(directory, StateFileName),
                splitSeasonSix ?? HNMO.Interfaces.HnmoSeasonInstance.IsSplitSeasonSixEnabled());
        }

        return HNMO.Interfaces.HnmoSeasonInstance.SaveFileFor(season, fullPath);
    }

    /// <summary>Gets whether a file name is one of the per-plug-in JSON files the unified state file replaced.</summary>
    /// <param name="fileName">The file name.</param>
    /// <returns><c>true</c> for a legacy file name such as <c>guilds.json</c>.</returns>
    public static bool IsLegacyFileName(string fileName) => LegacyFileToSection.ContainsKey(fileName);

    /// <summary>
    /// Reads the sections of a unified state file without opening a store for it.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <returns>The sections, or <c>null</c> when the file is missing, unreadable or not a unified state file.</returns>
    public static IReadOnlyDictionary<string, JsonElement>? TryReadSections(string path) =>
        TryReadSections(path, out _);

    /// <summary>
    /// Reads the sections of a unified state file without opening a store for it, reporting whether reading/parsing failed.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <param name="parseOrReadError">True when the file could not be read or failed JSON parsing.</param>
    /// <returns>The sections, or <c>null</c> when the file is missing, unreadable, failed to parse, or not a unified state file.</returns>
    public static IReadOnlyDictionary<string, JsonElement>? TryReadSections(string path, out bool parseOrReadError)
    {
        parseOrReadError = false;
        try
        {
            using var stream = OpenForReading(path);
            var bytes = ReadToEnd(stream);
            if (bytes.Length == 0)
            {
                return null;
            }

            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("sections", out var sections)
                || sections.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return sections.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            parseOrReadError = true;
            return null;
        }
    }

    /// <summary>
    /// Opens or returns the shared <see cref="HnmoStateStore"/> for a configured file path.
    /// </summary>
    /// <param name="filePath">The file path, or <c>null</c>/whitespace for in-memory only.</param>
    /// <param name="legacySectionKey">Optional section key when <paramref name="filePath"/> points to a custom single-section file.</param>
    /// <returns>The shared store, or <c>null</c> when <paramref name="filePath"/> is empty.</returns>
    public static HnmoStateStore? Open(string? filePath, string? legacySectionKey = null)
    {
        var resolved = ResolveStateFilePath(filePath);
        return OpenResolved(resolved, legacySectionKey);
    }

    /// <summary>
    /// Opens or returns the host-wide shared <see cref="HnmoStateStore"/> at the root save location
    /// without season subfolder redirection (so host-wide sections are shared across s6, s9, classic, and arena).
    /// </summary>
    /// <param name="filePath">The configured or explicit state file path, or <c>null</c>/whitespace for in-memory only.</param>
    /// <param name="legacySectionKey">Optional legacy section key.</param>
    /// <returns>The shared store, or <c>null</c> when <paramref name="filePath"/> is empty.</returns>
    public static HnmoStateStore? OpenShared(string? filePath, string? legacySectionKey = null)
        => OpenResolved(ResolveSharedStateFilePath(filePath), legacySectionKey);

    /// <summary>
    /// Opens the store of a state which the Shared Host owns (<see cref="HNMO.Interfaces.HnmoStateOwnership"/>): the
    /// Shared Host's file for each program next to one, otherwise this program's own file.
    /// </summary>
    /// <param name="filePath">The configured state file path, or <c>null</c>/whitespace for in-memory only.</param>
    /// <returns>The store, or <c>null</c> when <paramref name="filePath"/> is empty.</returns>
    public static HnmoStateStore? OpenHostOwned(string? filePath)
        => IsNextToOrSharedHost ? OpenShared(filePath) : Open(filePath);

    /// <summary>
    /// Opens or returns the realm-scoped <see cref="HnmoStateStore"/> for <paramref name="realm"/>
    /// (<c>s6</c>, <c>s9</c>, <c>classic</c>, or <c>arena</c>).
    /// </summary>
    /// <param name="filePath">Base state file path, or <c>null</c>/whitespace for in-memory only.</param>
    /// <param name="realm">Target realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, or <c>arena</c>).</param>
    /// <param name="legacySectionKey">Optional legacy section key.</param>
    /// <returns>The realm-scoped store, or <c>null</c> when <paramref name="filePath"/> is empty.</returns>
    public static HnmoStateStore? OpenForRealm(string? filePath, string? realm, string? legacySectionKey = null)
        => OpenResolved(ResolveRealmStateFilePath(filePath, realm), legacySectionKey);

    /// <summary>Normalizes a realm identifier to <c>s6</c>, <c>s9</c>, <c>classic</c>, or <c>arena</c>.</summary>
    /// <param name="realm">Raw realm/season identifier.</param>
    /// <returns>Normalized realm identifier, or current season (<c>s6</c>/<c>s9</c>/<c>arena</c>) when blank/unknown.</returns>
    public static string NormalizeRealmKey(string? realm)
    {
        var trimmed = realm?.Trim().ToLowerInvariant();
        return trimmed switch
        {
            "s6" or "seasonsix" or "season6" => HNMO.Interfaces.HnmoSeasonInstance.SeasonSix,
            "s9" or "seasonnine" or "season9" => HNMO.Interfaces.HnmoSeasonInstance.SeasonNine,
            "arena" => HNMO.Interfaces.HnmoSeasonInstance.Arena,
            "classic" or "0.97d" or "097d" => "classic",
            _ => HNMO.Interfaces.HnmoSeasonInstance.Current,
        };
    }

    private static bool IsNextToOrSharedHost
        => HNMO.Interfaces.HnmoStateOwnership.IsNextToSharedHost || HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled();

    /// <summary>Resolves the unredirected shared state file path across all realms.</summary>
    /// <param name="filePath">Base state file path.</param>
    /// <returns>Resolved shared file path, or <c>null</c> when blank.</returns>
    public static string? ResolveSharedStateFilePath(string? filePath)
        => ResolveStateFilePath(filePath, HnmoSaveFolder.Default, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix, splitSeasonSix: false);

    /// <summary>Resolves the state file path scoped to a specific realm (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</summary>
    /// <param name="filePath">Base state file path.</param>
    /// <param name="realm">Target realm identifier.</param>
    /// <returns>Resolved realm file path, or <c>null</c> when blank.</returns>
    public static string? ResolveRealmStateFilePath(string? filePath, string? realm)
    {
        var shared = ResolveSharedStateFilePath(filePath);
        if (shared is null)
        {
            return null;
        }

        var normalizedRealm = NormalizeRealmKey(realm);
        if (string.Equals(normalizedRealm, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix, StringComparison.Ordinal))
        {
            return IsNextToOrSharedHost || HNMO.Interfaces.HnmoSeasonInstance.IsSplitSeasonSixEnabled()
                ? HNMO.Interfaces.HnmoSeasonInstance.SaveFileFor(normalizedRealm, shared, splitSeasonSix: true)
                : shared;
        }

        var dir = Path.GetDirectoryName(shared);
        var fileName = Path.GetFileName(shared);
        if (!string.IsNullOrEmpty(dir))
        {
            var leafDir = Path.GetFileName(dir);
            if (string.Equals(leafDir, normalizedRealm, StringComparison.OrdinalIgnoreCase))
            {
                return shared;
            }
        }

        return string.IsNullOrEmpty(dir)
            ? Path.Combine(normalizedRealm, fileName)
            : Path.Combine(dir, normalizedRealm, fileName);
    }

    private static HnmoStateStore? OpenResolved(string? resolved, string? legacySectionKey)
    {
        if (resolved is null)
        {
            return null;
        }

        var store = Shared.GetOrAdd(
            resolved,
            path => new Lazy<HnmoStateStore>(() => new HnmoStateStore(path, legacySectionKey), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return store.Value;
        }
        catch
        {
            // The next try opens it anew instead of getting the same exception until the program ends.
            Shared.TryRemove(KeyValuePair.Create(resolved, store));
            throw;
        }
    }

    /// <summary>
    /// Resolves a time zone identifier (default Sydney) with cross-platform Windows/IANA fallback.
    /// </summary>
    /// <param name="timeZoneId">The requested time zone id.</param>
    /// <returns>The resolved time zone.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        var configured = string.IsNullOrWhiteSpace(timeZoneId)
            ? HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.TimeZoneId
            : timeZoneId;
        return HnmoTime.ResolveZone(configured);
    }

    /// <summary>
    /// Converts a UTC timestamp into the wall-clock time of <paramref name="zone"/>.
    /// </summary>
    /// <param name="utc">The UTC timestamp.</param>
    /// <param name="zone">The target time zone.</param>
    /// <returns>The local wall-clock time in <paramref name="zone"/>.</returns>
    public static DateTime ToTimeZone(DateTime utc, TimeZoneInfo zone)
    {
        var normalized = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(normalized, zone);
    }

    /// <summary>
    /// Reads and deserializes a section, or returns <c>null</c> when the section does not exist or cannot be parsed.
    /// </summary>
    /// <typeparam name="T">The section type.</typeparam>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="options">The JSON serializer options.</param>
    /// <returns>The deserialized section value, or <c>default</c>.</returns>
    public T? ReadSection<T>(string sectionKey, JsonSerializerOptions options)
    {
        lock (this._lock)
        {
            this.RefreshForReading();
            if (!this._sections.TryGetValue(sectionKey, out var element))
            {
                return default;
            }

            try
            {
                return element.Deserialize<T>(options);
            }
            catch (JsonException)
            {
                return default;
            }
        }
    }

    /// <summary>
    /// Writes a section and atomically flushes the unified state file (plus <c>.bak</c>) to disk. All other sections stay as
    /// they are in the file, also when another program wrote or removed them. When it fails, nothing is changed.
    /// </summary>
    /// <typeparam name="T">The section type.</typeparam>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="value">The section value.</param>
    /// <param name="options">The JSON serializer options.</param>
    /// <exception cref="IOException">The file can't be written, or another program holds its lock.</exception>
    public void WriteSection<T>(string sectionKey, T value, JsonSerializerOptions options)
    {
        HNMO.Interfaces.HnmoStateOwnership.EnsureSectionWritableHere(sectionKey);
        lock (this._lock)
        {
            var element = JsonSerializer.SerializeToElement(value, options);
            this.Save([sectionKey], sections =>
            {
                sections[sectionKey] = element;
                return true;
            });
        }
    }

    /// <summary>
    /// Reads a section, changes it and writes it back in one step, which no other program can interrupt. For sections
    /// which several programs change.
    /// </summary>
    /// <typeparam name="T">The section type.</typeparam>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="change">Gets the section as it is in the file (<c>default</c> when it isn't there) and returns the new one. It must not use this store.</param>
    /// <param name="options">The JSON serializer options.</param>
    /// <returns>The written section.</returns>
    /// <exception cref="IOException">The file can't be written, or another program holds its lock.</exception>
    public T UpdateSection<T>(string sectionKey, Func<T?, T> change, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (this._lock)
        {
            T? result = default;
            this.Save([sectionKey], sections =>
            {
                result = change(ReadFrom<T>(sections, sectionKey, options));
                sections[sectionKey] = JsonSerializer.SerializeToElement(result, options);
                return true;
            });

            return result!;
        }
    }

    /// <summary>
    /// Adds the sections this store doesn't have yet (or overwrites existing ones when <paramref name="overwriteExisting"/> is <c>true</c>) and flushes once.
    /// </summary>
    /// <param name="sections">The sections to add or update.</param>
    /// <param name="overwriteExisting">Whether newer incoming sections should overwrite existing keys.</param>
    /// <returns>The keys that were added or updated.</returns>
    public IReadOnlyList<string> AddMissingSections(IReadOnlyDictionary<string, JsonElement> sections, bool overwriteExisting = false)
    {
        ArgumentNullException.ThrowIfNull(sections);
        lock (this._lock)
        {
            var changed = new List<string>();
            if (sections.Count == 0)
            {
                return changed;
            }

            this.Save(changed, current =>
            {
                foreach (var (key, value) in sections)
                {
                    if (overwriteExisting || !current.ContainsKey(key))
                    {
                        current[key] = value.Clone();
                        changed.Add(key);
                    }
                }

                return changed.Count > 0;
            });

            return changed;
        }
    }

    /// <summary>
    /// Returns whether a section is currently present in the store.
    /// </summary>
    /// <param name="sectionKey">The section key.</param>
    /// <returns><c>true</c> if the section exists.</returns>
    public bool HasSection(string sectionKey)
    {
        lock (this._lock)
        {
            this.RefreshForReading();
            return this._sections.ContainsKey(sectionKey);
        }
    }

    /// <summary>
    /// Removes a section cleanly and flushes the state file when it was present.
    /// </summary>
    /// <param name="sectionKey">The section key.</param>
    /// <exception cref="IOException">The file can't be written, or another program holds its lock.</exception>
    public void RemoveSection(string sectionKey)
    {
        lock (this._lock)
        {
            this.RefreshForReading();
            if (this._sections.ContainsKey(sectionKey) || this._notSavedYet.ContainsKey(sectionKey))
            {
                this.Save([sectionKey], sections => sections.Remove(sectionKey) || this._notSavedYet.ContainsKey(sectionKey));
            }
        }
    }

    /// <summary>
    /// Writes a section whose records were just moved into the database. When the file can't be written now, the program
    /// goes on (it may be starting) and the next save writes it: moved records which stay in the file would be moved again
    /// once the database has none of them left.
    /// </summary>
    /// <typeparam name="T">The section type.</typeparam>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="value">What stays in the file.</param>
    /// <param name="options">The JSON serializer options.</param>
    public void WriteSectionAfterMove<T>(string sectionKey, T value, JsonSerializerOptions options)
    {
        lock (this._lock)
        {
            this.SaveNowOrLater(sectionKey, () => this.WriteSection(sectionKey, value, options), () => this._sections[sectionKey] = JsonSerializer.SerializeToElement(value, options));
        }
    }

    /// <summary>Removes a section whose records were just moved into the database, like <see cref="WriteSectionAfterMove{T}"/>.</summary>
    /// <param name="sectionKey">The section key.</param>
    public void RemoveSectionAfterMove(string sectionKey)
    {
        lock (this._lock)
        {
            this.SaveNowOrLater(sectionKey, () => this.RemoveSection(sectionKey), () => this._sections.Remove(sectionKey));
        }
    }

    private static T? ReadFrom<T>(Dictionary<string, JsonElement> sections, string sectionKey, JsonSerializerOptions options)
    {
        try
        {
            return sections.TryGetValue(sectionKey, out var element) ? element.Deserialize<T>(options) : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary>Opens a state file for reading so that another program can replace it meanwhile.</summary>
    private static FileStream OpenForReading(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static byte[] ReadToEnd(FileStream stream)
    {
        using var content = new MemoryStream((int)Math.Min(stream.Length, int.MaxValue));
        stream.CopyTo(content);
        return content.ToArray();
    }

    /// <summary>Finds the <c>stamp</c> at the start of a state file; an older version of HNMO doesn't write one.</summary>
    private static string? FindStamp(ReadOnlySpan<byte> start)
    {
        try
        {
            var reader = new Utf8JsonReader(start, isFinalBlock: false, state: default);
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals("stamp"u8))
                {
                    return reader.Read() && reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }

                if (reader.ValueTextEquals("sections"u8))
                {
                    return null;
                }
            }
        }
        catch (JsonException)
        {
            // Not a state file, or damaged: its time and length have to do.
        }

        return null;
    }

    private static string NewStamp() => Guid.NewGuid().ToString("N");

    private static FileVersion VersionOf(FileStream stream, ReadOnlySpan<byte> start) =>
        new(File.GetLastWriteTimeUtc(stream.SafeFileHandle), stream.Length, FindStamp(start[..Math.Min(start.Length, StampHeaderLength)]), DateTime.UtcNow);

    /// <summary>Whether a file is the state file of all plug-ins (or its backup), not an older file of one of them.</summary>
    private static bool IsUnifiedFile(string path)
    {
        var name = Path.GetFileName(path);
        return string.Equals(name, StateFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, StateFileName + ".bak", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads a state file without changing anything.</summary>
    private static ReadResult ReadFile(string path, string? legacySectionKey)
    {
        try
        {
            using var stream = OpenForReading(path);
            var bytes = ReadToEnd(stream);
            var version = VersionOf(stream, bytes);
            var damaged = new ReadResult(ReadOutcome.Damaged, version, null, false);
            if (bytes.Length == 0)
            {
                return damaged;
            }

            try
            {
                using var document = JsonDocument.Parse(bytes);
                var root = document.RootElement;
                var sections = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                if (root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty("sections", out var sectionsElement)
                    && sectionsElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in sectionsElement.EnumerateObject())
                    {
                        sections[property.Name] = property.Value.Clone();
                    }

                    return new(ReadOutcome.Loaded, version, sections, false, Repair: ReadRepair(root));
                }

                if (!string.IsNullOrEmpty(legacySectionKey) && !IsUnifiedFile(path))
                {
                    sections[legacySectionKey] = root.Clone();
                    return new(ReadOutcome.Loaded, version, sections, true);
                }

                return damaged;
            }
            catch (JsonException)
            {
                return damaged;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(ReadOutcome.Missing, null, null, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(ReadOutcome.Unreadable, null, null, false, ex);
        }
    }

    private static FileRepair? ReadRepair(JsonElement root)
    {
        try
        {
            return root.TryGetProperty("repair", out var element) ? element.Deserialize<FileRepair>(DocumentJsonOptions) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Warn(string message)
    {
        Trace.TraceWarning(message);
        WarningLog?.Invoke(message);
    }

    /// <summary>Reads a state file; one which another program (a virus scanner, a backup) holds for a moment is tried again.</summary>
    private static ReadResult ReadFilePatiently(string path, string? legacySectionKey)
    {
        for (var attempt = 1; ; attempt++)
        {
            var result = ReadFile(path, legacySectionKey);
            if (result.Outcome != ReadOutcome.Unreadable || attempt == 10)
            {
                return result;
            }

            Thread.Sleep(10 * attempt);
        }
    }

    /// <summary>Renames the new file into place; on Windows a program which reads the old one can hold it for a moment.</summary>
    private static void MoveIntoPlace(string source, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 12 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(10 * attempt);
            }
            catch (UnauthorizedAccessException ex)
            {
                // What Windows says while another program has the file open; a save which fails is an IOException for the callers.
                throw new IOException($"The state file '{target}' can't be replaced now: another program holds it open, or it is write-protected.", ex);
            }
        }
    }

    /// <summary>
    /// Gives the new file a later time than the state before it. The time tells which of two states is newer, but two saves
    /// can fall into one tick of the clock, and the clock can be set back.
    /// </summary>
    private static void MakeNewerThan(DateTime? previousUtc, string path)
    {
        if (previousUtc is not { } previous || File.GetLastWriteTimeUtc(path) > previous)
        {
            return;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, previous.AddMilliseconds(1));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            // The save itself matters more than its time.
        }
    }

    private static void TryCopyQuietly(string sourcePath, string destinationPath)
    {
        try
        {
            File.Copy(sourcePath, destinationPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort backup/broken copy.
        }
    }

    private void LoadAndMigrate()
    {
        lock (this._lock)
        {
            var hasLegacyFiles = this.HasLegacyFiles();
            var file = ReadFilePatiently(this._filePath, this._legacySectionKey);
            if (!hasLegacyFiles
                && ((file.Outcome == ReadOutcome.Loaded && !file.IsLegacyFormat)
                    || (file.Outcome == ReadOutcome.Missing && !File.Exists(this.BackupFilePath))))
            {
                this.TakeOver(file);
                return;
            }

            // Something has to be repaired or migrated: under the lock, and with the file as it is then, because another
            // program can have done it meanwhile.
            using var fileLock = this.TakeFileLock();
            file = ReadFilePatiently(this._filePath, this._legacySectionKey);
            var canSave = fileLock is not null && file.Outcome != ReadOutcome.Unreadable;
            if (file.Outcome == ReadOutcome.Loaded)
            {
                this.TakeOver(file);
            }
            else
            {
                canSave = this.LoadBackup(file, canSave);
            }

            var migrated = file.IsLegacyFormat;
            if (hasLegacyFiles)
            {
                migrated |= this.TakeLegacyFiles();
                if (canSave && !migrated)
                {
                    this.MoveLegacyFilesAway();
                }
            }

            if (migrated && canSave)
            {
                try
                {
                    this.WriteFile(this._sections, this._notSavedYet.Keys);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The program goes on with the sections in its memory, and the next save tries again.
                    Warn($"HNMO state file {this._filePath}: older state is saved with the next change. {ex.Message}");
                }
            }
        }
    }

    /// <summary>Takes the sections of the <c>.bak</c> file, and writes them in the place of a damaged or missing state file.</summary>
    /// <returns>Whether the state file may be written: not while the backup, which may hold the newest state, can't be read.</returns>
    private bool LoadBackup(ReadResult file, bool canRepair)
    {
        if (file.Outcome == ReadOutcome.Missing && !File.Exists(this.BackupFilePath))
        {
            return canRepair;
        }

        Warn($"HNMO state file {this._filePath}: {file.Outcome}; its backup is used. {file.Error?.Message}");
        this._version = file.Version;
        this._isFileDamaged = file.Outcome == ReadOutcome.Damaged;
        if (!canRepair)
        {
            this._sections = ReadFilePatiently(this.BackupFilePath, this._legacySectionKey).Sections ?? this._sections;
            return false;
        }

        try
        {
            if (this.TakeNewestState())
            {
                this.WriteFile(this._sections, []);
            }
            else
            {
                // Nothing to write; the damaged file is kept for the host, too.
                TryCopyQuietly(this._filePath, this._filePath + ".broken");
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"HNMO state file {this._filePath} can't be repaired now: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Under the lock, when the file is damaged or gone: takes the newest state at hand into the memory (the memory itself,
    /// or the backup when other programs saved since), and marks the next save as a repair.
    /// </summary>
    /// <returns><c>false</c> when there is no state at all.</returns>
    /// <exception cref="IOException">The backup can't be read now; it may be newer than the memory.</exception>
    private bool TakeNewestState()
    {
        var backup = ReadFilePatiently(this.BackupFilePath, this._legacySectionKey);
        if (backup.Outcome == ReadOutcome.Unreadable)
        {
            throw new IOException($"The state file '{this._filePath}' can't be repaired now, because its backup can't be read.", backup.Error);
        }

        if (backup.Outcome == ReadOutcome.Loaded && !(backup.Version!.Value.WrittenUtc <= this._knownUtc))
        {
            var (version, isDamaged) = (this._version, this._isFileDamaged);
            this.TakeOver(backup);
            (this._version, this._isFileDamaged) = (version, isDamaged);
        }
        else if (this._knownUtc is null)
        {
            // Another program can know more than this one, which knows nothing.
            this._newRepair = new FileRepair { Id = NewStamp() };
            return false;
        }

        this._newRepair = new FileRepair { Id = NewStamp(), StateOf = this._knownUtc!.Value };
        return true;
    }

    /// <summary>Makes the memory equal to the file which was read, except for what the memory knows better.</summary>
    private void TakeOver(ReadResult file)
    {
        var sections = file.Sections ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (file.Repair is { } repair && repair.Id != this._repair?.Id && repair.StateOf < this._knownUtc)
        {
            // Another program repaired the file from an older state than this one knows. Only what was saved since is newer.
            foreach (var key in this._sections.Keys.Union(sections.Keys, StringComparer.Ordinal).Except(repair.SavedSince, StringComparer.Ordinal))
            {
                if (!(this._sections.TryGetValue(key, out var known) && sections.TryGetValue(key, out var other) && JsonElement.DeepEquals(known, other)))
                {
                    this._notSavedYet[key] = true;
                }
            }
        }

        // Saves after the repair which this store has seen already are older than what waits in its memory.
        var seen = file.Repair?.Id == this._repair?.Id ? this._repair?.SavedSince ?? [] : [];
        foreach (var (key, isNewer) in this._notSavedYet.ToList())
        {
            if (file.Repair?.SavedSince.Except(seen, StringComparer.Ordinal).Contains(key, StringComparer.Ordinal) == true)
            {
                this._notSavedYet.Remove(key);
            }
            else if (!this._sections.TryGetValue(key, out var element))
            {
                sections.Remove(key);
            }
            else if (isNewer)
            {
                sections[key] = element;
            }
            else
            {
                sections.TryAdd(key, element);
            }
        }

        if (file.IsLegacyFormat)
        {
            // Such a file holds one section only; others in the memory were never in it.
            foreach (var (key, element) in this._sections)
            {
                sections.TryAdd(key, element);
            }
        }

        this._sections = sections;
        this._version = file.Version;
        this._knownUtc = file.Version?.WrittenUtc ?? this._knownUtc;
        this._repair = file.Repair;
        this._isFileDamaged = false;
    }

    /// <summary>Whether the file is still the one this store read or wrote last. Reads only the file's start.</summary>
    private bool IsFileUnchanged(bool isLocked)
    {
        if (this._version is not { } version)
        {
            return !isLocked && !File.Exists(this._filePath);
        }

        if (this._isFileDamaged)
        {
            // It can have been read while it was being written.
            return false;
        }

        // Without the lock (reading), the time and the length are enough for a file that wasn't just written.
        var info = new FileInfo(this._filePath);
        if (!info.Exists || info.LastWriteTimeUtc != version.WrittenUtc || info.Length != version.Length)
        {
            return false;
        }

        if (!isLocked && version.SeenUtc - version.WrittenUtc > FileTimeMargin)
        {
            return true;
        }

        try
        {
            using var stream = OpenForReading(this._filePath);
            Span<byte> start = stackalloc byte[StampHeaderLength];
            var length = stream.ReadAtLeast(start, StampHeaderLength, throwOnEndOfStream: false);
            var now = VersionOf(stream, start[..length]);
            if (now.WrittenUtc != version.WrittenUtc || now.Length != version.Length || now.Stamp != version.Stamp)
            {
                return false;
            }

            if (now.Stamp is null && version.SeenUtc - version.WrittenUtc <= FileTimeMargin)
            {
                // Without a stamp, a second write right after the first one can look the same.
                return false;
            }

            this._version = now;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Before a section is read: takes over what another program wrote. The memory stays when that isn't possible now.</summary>
    private void RefreshForReading()
    {
        if (this.IsFileUnchanged(isLocked: false))
        {
            return;
        }

        this.TakeOverOrKeep(ReadFile(this._filePath, this._legacySectionKey));
    }

    private void TakeOverOrKeep(ReadResult file)
    {
        switch (file.Outcome)
        {
            case ReadOutcome.Loaded:
                this.TakeOver(file);
                break;
            case ReadOutcome.Damaged:
                if (!this._isFileDamaged)
                {
                    Warn($"HNMO state file {this._filePath} is damaged; the program goes on with the state in its memory.");
                }

                this._version = file.Version;
                this._isFileDamaged = true;
                break;
            case ReadOutcome.Missing:
                if (this._version is not null)
                {
                    Warn($"HNMO state file {this._filePath} is gone; the program goes on with the state in its memory.");
                }

                this._version = null;
                this._isFileDamaged = false;
                break;
            default:
                // Held by another program: looked at again the next time.
                break;
        }
    }

    /// <summary>
    /// Changes sections in the file: takes the file's lock, takes over what another program wrote since, applies the change
    /// and replaces the file. When anything fails, the change is neither in the file nor in the memory.
    /// </summary>
    /// <param name="changedKeys">The sections which the change writes or removes; read after it.</param>
    /// <param name="change">Changes the sections; <c>false</c> when there is nothing to write.</param>
    private void Save(IReadOnlyCollection<string> changedKeys, Func<Dictionary<string, JsonElement>, bool> change)
    {
        if (Directory.Exists(this._filePath))
        {
            throw new IOException($"Unified state path '{this._filePath}' is a directory.");
        }

        using var fileLock = this.TakeFileLock()
            ?? throw new IOException($"The state file '{this._filePath}' can't be written now: its lock can't be taken.");
        this._newRepair = null;
        if (!this.IsFileUnchanged(isLocked: true))
        {
            var file = ReadFilePatiently(this._filePath, this._legacySectionKey);
            if (file.Outcome == ReadOutcome.Unreadable)
            {
                // It may hold newer sections of another program, so it must not be replaced unseen.
                throw new IOException($"The state file '{this._filePath}' can't be read now, so it isn't changed.", file.Error);
            }

            this.TakeOverOrKeep(file);
            if (file.Outcome is ReadOutcome.Damaged or ReadOutcome.Missing)
            {
                this.TakeNewestState();
            }
        }

        var sections = new Dictionary<string, JsonElement>(this._sections, StringComparer.Ordinal);
        if (change(sections))
        {
            this.WriteFile(sections, changedKeys);
        }
    }

    private void SaveNowOrLater(string sectionKey, Action save, Action changeMemory)
    {
        try
        {
            save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"HNMO state file {this._filePath}: section '{sectionKey}' is saved with the next change. {ex.Message}");
            changeMemory();
            this._notSavedYet[sectionKey] = true;
        }
    }

    /// <summary>Takes the file's lock; <c>null</c> when another program doesn't let it go in time.</summary>
    /// <remarks>A lock which stays busy is waited for once; after that, for a minute, only briefly, so nothing stands still again and again.</remarks>
    private IDisposable? TakeFileLock()
    {
        var wait = DateTime.UtcNow - this._lockMissedUtc < TimeSpan.FromMinutes(1) && this.LockWait > ShortLockWait ? ShortLockWait : this.LockWait;
        var fileLock = SharedStateFile.Lock(this._filePath, wait);
        this._lockMissedUtc = fileLock is null ? DateTime.UtcNow : DateTime.MinValue;
        return fileLock;
    }

    /// <summary>The legacy files of plug-ins beside a unified state file.</summary>
    private bool HasLegacyFiles() =>
        string.Equals(Path.GetFileName(this._filePath), StateFileName, StringComparison.OrdinalIgnoreCase)
        && Path.GetDirectoryName(this._filePath) is { Length: > 0 } directory
        && LegacyFileToSection.Keys.Any(name => File.Exists(Path.Combine(directory, name)));

    /// <summary>Takes the sections of legacy files into the memory; a section which the state file has already wins.</summary>
    /// <returns>Whether the state file has to be written.</returns>
    private bool TakeLegacyFiles()
    {
        var directory = Path.GetDirectoryName(this._filePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return false;
        }

        var takenAny = false;
        foreach (var (legacyFileName, sectionKey) in LegacyFileToSection)
        {
            var legacyPath = Path.Combine(directory, legacyFileName);
            if (!File.Exists(legacyPath))
            {
                continue;
            }

            try
            {
                if (!this._sections.ContainsKey(sectionKey))
                {
                    var bytes = File.ReadAllBytes(legacyPath);
                    if (bytes.Length > 0)
                    {
                        using var document = JsonDocument.Parse(bytes);
                        this._sections[sectionKey] = document.RootElement.Clone();
                        this._notSavedYet.TryAdd(sectionKey, false);
                        takenAny = true;
                    }
                }

                this._legacyFilesTaken.Add(legacyPath);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // Leave unreadable or broken legacy file untouched so it can be inspected or retried.
            }
        }

        return takenAny;
    }

    /// <summary>Moves the legacy files to <c>old</c>, once the state file holds their sections.</summary>
    private void MoveLegacyFilesAway()
    {
        var notMoved = new List<string>();
        foreach (var legacyPath in this._legacyFilesTaken)
        {
            try
            {
                var oldDirectory = Path.Combine(Path.GetDirectoryName(legacyPath)!, OldDirectoryName);
                Directory.CreateDirectory(oldDirectory);
                File.Move(legacyPath, HnmoSaveFolder.MakeUniquePath(Path.Combine(oldDirectory, Path.GetFileName(legacyPath))), overwrite: false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // Another program has moved it.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Its state is in the unified file; the next save tries again.
                notMoved.Add(legacyPath);
            }
        }

        this._legacyFilesTaken = notMoved;
    }

    /// <summary>Replaces the file by these sections, under its lock, and then takes them into the memory.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="changedKeys">Those which this save writes or removes.</param>
    private void WriteFile(Dictionary<string, JsonElement> sections, IEnumerable<string> changedKeys)
    {
        var repair = (this._newRepair ?? this._repair) is { } last
            ? last with { SavedSince = last.SavedSince.Union(changedKeys).Union(this._notSavedYet.Keys).ToArray() }
            : null;
        var directory = Path.GetDirectoryName(this._filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var isUnified = string.Equals(Path.GetFileName(this._filePath), StateFileName, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(this._legacySectionKey);

        byte[] bytes;
        if (isUnified)
        {
            var payload = new StateDocument
            {
                Version = 1,
                Stamp = NewStamp(),
                Sections = sections,
                Repair = repair,
            };

            bytes = JsonSerializer.SerializeToUtf8Bytes(payload, DocumentJsonOptions);
        }
        else if (sections.TryGetValue(this._legacySectionKey!, out var singleSection))
        {
            bytes = JsonSerializer.SerializeToUtf8Bytes(singleSection, DocumentJsonOptions);
        }
        else
        {
            bytes = "{}"u8.ToArray();
        }

        if (Directory.Exists(this._filePath))
        {
            throw new IOException($"Unified state path '{this._filePath}' is a directory.");
        }

        var tempPath = $"{this._filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            MakeNewerThan(this._knownUtc, tempPath);
            if (this._isFileDamaged)
            {
                // The backup is still good: a damaged file must not take its place.
                TryCopyQuietly(this._filePath, this._filePath + ".broken");
            }
            else if (File.Exists(this._filePath))
            {
                File.Copy(this._filePath, this.BackupFilePath, overwrite: true);
            }

            MoveIntoPlace(tempPath, this._filePath);
            this._sections = sections;
            this._repair = repair;
            this._newRepair = null;
            this._notSavedYet.Clear();
            this._isFileDamaged = false;
            this._version = null;
            try
            {
                using var written = OpenForReading(this._filePath);
                this._version = VersionOf(written, bytes);
                this._knownUtc = this._version.Value.WrittenUtc;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It is written; the next use reads it again.
            }

            this.MoveLegacyFilesAway();
            if (!File.Exists(this.BackupFilePath))
            {
                TryCopyQuietly(this._filePath, this.BackupFilePath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private readonly record struct FileVersion(DateTime WrittenUtc, long Length, string? Stamp, DateTime SeenUtc);

    private readonly record struct ReadResult(ReadOutcome Outcome, FileVersion? Version, Dictionary<string, JsonElement>? Sections, bool IsLegacyFormat, Exception? Error = null, FileRepair? Repair = null);

    /// <summary>A repair of a damaged or lost file.</summary>
    private sealed record FileRepair
    {
        /// <summary>Gets what tells the repairs apart.</summary>
        [JsonPropertyName("id")]
        public string Id { get; init; } = string.Empty;

        /// <summary>Gets when the state from which the file was repaired had been written.</summary>
        [JsonPropertyName("stateOf")]
        public DateTime StateOf { get; init; }

        /// <summary>Gets the sections which were saved by the repair or after it.</summary>
        [JsonPropertyName("savedSince")]
        public string[] SavedSince { get; init; } = [];
    }

    private sealed class StateDocument
    {
        [JsonPropertyName("version")]
        [JsonPropertyOrder(-3)]
        public int Version { get; set; } = 1;

        /// <summary>Gets or sets the mark of this save; it stands before the sections so that it is found at the file's start.</summary>
        [JsonPropertyName("stamp")]
        [JsonPropertyOrder(-2)]
        public string Stamp { get; set; } = string.Empty;

        [JsonPropertyName("sections")]
        public Dictionary<string, JsonElement> Sections { get; set; } = new(StringComparer.Ordinal);

        [JsonPropertyName("repair")]
        [JsonPropertyOrder(1)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FileRepair? Repair { get; set; }
    }
}
