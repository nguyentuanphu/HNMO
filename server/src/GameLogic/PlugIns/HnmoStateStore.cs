// <copyright file="HnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Single atomic JSON state store (<c>save/hnmo-state.json</c> of the HNMO folder, see <see cref="HnmoSaveFolder"/>) shared by all plug-ins that keep
/// state outside the relational database, with per-plug-in sections, <c>.bak</c> recovery, and
/// automatic migration from legacy per-plug-in JSON files into <c>save/old/</c>.
/// </summary>
public sealed class HnmoStateStore
{
    /// <summary>The unified state file name.</summary>
    public const string StateFileName = "hnmo-state.json";

    /// <summary>The subfolder where migrated legacy JSON files are moved.</summary>
    public const string OldDirectoryName = "old";

    private static readonly JsonSerializerOptions DocumentJsonOptions = new() { WriteIndented = false };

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

    private readonly Dictionary<string, JsonElement> _sections = new(StringComparer.Ordinal);

    private readonly string _filePath;

    private readonly string? _legacySectionKey;

    private FileStamp _lastStamp = FileStamp.Missing;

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

    /// <summary>
    /// Gets the lock of this file's state. A wrapper that reads a section, changes it and writes it back holds it
    /// for the whole step, so two wrappers over the same file (each game server, website request and admin page
    /// opens its own) can't overwrite each other's change. The store's own methods take the same lock again.
    /// </summary>
    public object SyncRoot => this._lock;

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
            var bytes = File.ReadAllBytes(path);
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

        return Shared.GetOrAdd(
            resolved,
            path => new Lazy<HnmoStateStore>(() => new HnmoStateStore(path, legacySectionKey), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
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
            this.RefreshIfChangedLocked();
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
    /// Writes a section and atomically flushes the unified state file (plus <c>.bak</c>) to disk.
    /// </summary>
    /// <typeparam name="T">The section type.</typeparam>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="value">The section value.</param>
    /// <param name="options">The JSON serializer options.</param>
    public void WriteSection<T>(string sectionKey, T value, JsonSerializerOptions options)
    {
        HNMO.Interfaces.HnmoStateOwnership.EnsureSectionWritableHere(sectionKey);
        lock (this._lock)
        {
            var hadPrevious = this._sections.TryGetValue(sectionKey, out var previous);
            var serialized = JsonSerializer.SerializeToElement(value, options);
            this._sections[sectionKey] = serialized;
            try
            {
                var updated = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [sectionKey] = serialized,
                };
                this.SaveLocked(updated, removedSections: null);
            }
            catch
            {
                if (hadPrevious)
                {
                    this._sections[sectionKey] = previous;
                }
                else
                {
                    this._sections.Remove(sectionKey);
                }

                throw;
            }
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
            this.RefreshIfChangedLocked();
            var changed = new List<string>();
            var previousValues = new Dictionary<string, (bool HadPrevious, JsonElement Value)>(StringComparer.Ordinal);
            var updated = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (key, value) in sections)
            {
                if (this._sections.TryAdd(key, value.Clone()))
                {
                    previousValues[key] = (false, default);
                    updated[key] = this._sections[key];
                    changed.Add(key);
                }
                else if (overwriteExisting)
                {
                    previousValues[key] = (true, this._sections[key]);
                    var cloned = value.Clone();
                    this._sections[key] = cloned;
                    updated[key] = cloned;
                    changed.Add(key);
                }
            }

            if (changed.Count > 0)
            {
                try
                {
                    return this.SaveLocked(updated, removedSections: null, onlyIfMissing: !overwriteExisting) ?? changed;
                }
                catch
                {
                    foreach (var (key, (hadPrevious, previous)) in previousValues)
                    {
                        if (hadPrevious)
                        {
                            this._sections[key] = previous;
                        }
                        else
                        {
                            this._sections.Remove(key);
                        }
                    }

                    throw;
                }
            }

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
            this.RefreshIfChangedLocked();
            return this._sections.ContainsKey(sectionKey);
        }
    }

    /// <summary>
    /// Removes a section cleanly and flushes the state file when it was present.
    /// </summary>
    /// <param name="sectionKey">The section key.</param>
    public void RemoveSection(string sectionKey)
    {
        lock (this._lock)
        {
            this.RefreshIfChangedLocked();
            if (this._sections.TryGetValue(sectionKey, out var previous) && this._sections.Remove(sectionKey))
            {
                try
                {
                    this.SaveLocked(updatedSections: null, removedSections: [sectionKey]);
                }
                catch
                {
                    this._sections[sectionKey] = previous;
                    throw;
                }
            }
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

    private static bool TryParseUnifiedSections(byte[] bytes, out Dictionary<string, JsonElement> sections)
    {
        sections = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (bytes.Length == 0)
        {
            return false;
        }

        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("sections", out var sectionsElement)
            || sectionsElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in sectionsElement.EnumerateObject())
        {
            sections[property.Name] = property.Value.Clone();
        }

        return true;
    }

    private static byte[] ReadAllBytesWithRetry(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(10 * (attempt + 1));
            }
        }
    }

    private static FileStamp CreateStamp(FileInfo info, byte[] bytes) =>
        new(true, info.Length, info.LastWriteTimeUtc.Ticks, SHA256.HashData(bytes));

    private static FileStamp TryCaptureStampFromDisk(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return FileStamp.Missing;
            }

            var info = new FileInfo(path);
            var bytes = ReadAllBytesWithRetry(path);
            return CreateStamp(info, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileStamp.Missing;
        }
    }

    private void LoadAndMigrate()
    {
        lock (this._lock)
        {
            using var fileLock = SharedStateFile.Lock(this._filePath);
            if (fileLock is null)
            {
                throw new TimeoutException($"Timed out waiting for shared state lock on '{this._filePath}'.");
            }

            this._sections.Clear();
            this._lastStamp = FileStamp.Missing;

            var loaded = this.TryLoadFile(this._filePath, this._legacySectionKey, out var loadedFromLegacyFormat, out var loadedStamp);
            if (loaded)
            {
                this._lastStamp = loadedStamp;
            }
            else
            {
                if (File.Exists(this._filePath))
                {
                    TryCopyQuietly(this._filePath, this._filePath + ".broken");
                }

                if (this.TryLoadFile(this.BackupFilePath, this._legacySectionKey, out loadedFromLegacyFormat, out _))
                {
                    TryCopyQuietly(this.BackupFilePath, this._filePath);
                    this._lastStamp = TryCaptureStampFromDisk(this._filePath);
                }
            }

            var migratedFromDirectory = false;
            if (string.Equals(Path.GetFileName(this._filePath), StateFileName, StringComparison.OrdinalIgnoreCase))
            {
                migratedFromDirectory = this.MigrateLegacyFilesLocked(acquireFileLock: false);
            }

            if (loadedFromLegacyFormat && !migratedFromDirectory)
            {
                var migratedSections = new Dictionary<string, JsonElement>(this._sections, StringComparer.Ordinal);
                this.SaveLocked(migratedSections, removedSections: null, acquireFileLock: false);
            }
        }
    }

    private bool TryLoadFile(string path, string? legacySectionKey, out bool loadedFromLegacyFormat, out FileStamp stamp)
    {
        loadedFromLegacyFormat = false;
        stamp = FileStamp.Missing;
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(path);
            var bytes = ReadAllBytesWithRetry(path);
            if (bytes.Length == 0)
            {
                return false;
            }

            if (TryParseUnifiedSections(bytes, out var parsedSections))
            {
                foreach (var (key, value) in parsedSections)
                {
                    this._sections[key] = value;
                }

                stamp = CreateStamp(info, bytes);
                return true;
            }

            if (!string.IsNullOrEmpty(legacySectionKey))
            {
                using var document = JsonDocument.Parse(bytes);
                this._sections[legacySectionKey] = document.RootElement.Clone();
                loadedFromLegacyFormat = true;
                stamp = CreateStamp(info, bytes);
                return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool MigrateLegacyFilesLocked(bool acquireFileLock)
    {
        var directory = Path.GetDirectoryName(this._filePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return false;
        }

        var migratedSections = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var oldDirectory = Path.Combine(directory, OldDirectoryName);

        var toMove = new List<(string LegacyPath, string Destination)>();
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
                    var bytes = ReadAllBytesWithRetry(legacyPath);
                    if (bytes.Length > 0)
                    {
                        using var document = JsonDocument.Parse(bytes);
                        var cloned = document.RootElement.Clone();
                        this._sections[sectionKey] = cloned;
                        migratedSections[sectionKey] = cloned;
                    }
                }

                toMove.Add((legacyPath, Path.Combine(oldDirectory, legacyFileName)));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // Leave unreadable or broken legacy file untouched so it can be inspected or retried.
            }
        }

        if (migratedSections.Count > 0)
        {
            this.SaveLocked(migratedSections, removedSections: null, acquireFileLock: acquireFileLock);
        }

        if (toMove.Count > 0)
        {
            Directory.CreateDirectory(oldDirectory);
            foreach (var (legacyPath, destination) in toMove)
            {
                try
                {
                    File.Move(legacyPath, HnmoSaveFolder.MakeUniquePath(destination), overwrite: false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // State is already persisted in the unified file; keep going.
                }
            }
        }

        return migratedSections.Count > 0;
    }

    private void RefreshIfChangedLocked()
    {
        try
        {
            if (!this.HasDiskChangedLocked(out var diskBytes, out var diskInfo))
            {
                return;
            }

            if (diskBytes is null)
            {
                this._sections.Clear();
                this._lastStamp = FileStamp.Missing;
                return;
            }

            if (diskBytes.Length == 0)
            {
                return;
            }

            if (TryParseUnifiedSections(diskBytes, out var diskSections))
            {
                this._sections.Clear();
                foreach (var (key, value) in diskSections)
                {
                    this._sections[key] = value;
                }

                this._lastStamp = CreateStamp(diskInfo!, diskBytes);
                return;
            }

            if (!string.IsNullOrEmpty(this._legacySectionKey))
            {
                using var document = JsonDocument.Parse(diskBytes);
                this._sections.Clear();
                this._sections[this._legacySectionKey] = document.RootElement.Clone();
                this._lastStamp = CreateStamp(diskInfo!, diskBytes);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Keep current in-memory snapshot if a transient read/parse error occurs.
        }
    }

    private bool HasDiskChangedLocked(out byte[]? diskBytes, out FileInfo? diskInfo)
    {
        if (!File.Exists(this._filePath))
        {
            diskBytes = null;
            diskInfo = null;
            return this._lastStamp.Exists;
        }

        diskInfo = new FileInfo(this._filePath);
        diskBytes = ReadAllBytesWithRetry(this._filePath);
        if (!this._lastStamp.Exists
            || diskInfo.Length != this._lastStamp.Length
            || diskInfo.LastWriteTimeUtc.Ticks != this._lastStamp.LastWriteTimeUtcTicks)
        {
            return true;
        }

        var hash = SHA256.HashData(diskBytes);
        return !CryptographicOperations.FixedTimeEquals(hash, this._lastStamp.Sha256);
    }

    private IReadOnlyList<string>? SaveLocked(
        IReadOnlyDictionary<string, JsonElement>? updatedSections,
        IReadOnlyCollection<string>? removedSections,
        bool onlyIfMissing = false,
        bool acquireFileLock = true)
    {
        var directory = Path.GetDirectoryName(this._filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (Directory.Exists(this._filePath))
        {
            throw new IOException($"Unified state path '{this._filePath}' is a directory.");
        }

        var isUnified = string.Equals(Path.GetFileName(this._filePath), StateFileName, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(this._legacySectionKey);

        using var fileLock = acquireFileLock ? SharedStateFile.Lock(this._filePath) : null;
        if (acquireFileLock && fileLock is null)
        {
            throw new TimeoutException($"Timed out waiting for shared state lock on '{this._filePath}'.");
        }

        Dictionary<string, JsonElement>? mergedSections = null;
        List<string>? appliedKeys = onlyIfMissing ? new List<string>() : null;
        var primaryWasValid = File.Exists(this._filePath);
        byte[] bytes;
        if (isUnified)
        {
            if (this.HasDiskChangedLocked(out var diskBytes, out _))
            {
                if (diskBytes is null)
                {
                    primaryWasValid = false;
                    mergedSections = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                }
                else
                {
                    Dictionary<string, JsonElement>? parsedSections = null;
                    var parsedOk = false;
                    try
                    {
                        parsedOk = TryParseUnifiedSections(diskBytes, out parsedSections);
                    }
                    catch (JsonException)
                    {
                        parsedOk = false;
                    }

                    if (parsedOk && parsedSections is not null)
                    {
                        mergedSections = parsedSections;
                    }
                    else
                    {
                        primaryWasValid = false;
                        TryCopyQuietly(this._filePath, this._filePath + ".broken");
                        mergedSections = this.TryReadBackupSections()
                            ?? throw new InvalidDataException($"Refusing to overwrite damaged state file '{this._filePath}' because no valid backup exists.");
                    }
                }

                if (updatedSections is not null)
                {
                    foreach (var (key, value) in updatedSections)
                    {
                        if (onlyIfMissing)
                        {
                            if (mergedSections.TryAdd(key, value.Clone()))
                            {
                                appliedKeys!.Add(key);
                            }
                        }
                        else
                        {
                            mergedSections[key] = value.Clone();
                        }
                    }
                }

                if (removedSections is not null)
                {
                    foreach (var key in removedSections)
                    {
                        mergedSections.Remove(key);
                    }
                }

                if (onlyIfMissing && appliedKeys!.Count == 0 && (removedSections is null || removedSections.Count == 0))
                {
                    this._sections.Clear();
                    foreach (var (key, value) in mergedSections)
                    {
                        this._sections[key] = value;
                    }

                    if (primaryWasValid)
                    {
                        this._lastStamp = TryCaptureStampFromDisk(this._filePath);
                    }

                    return appliedKeys;
                }
            }
            else if (onlyIfMissing && updatedSections is not null)
            {
                appliedKeys!.AddRange(updatedSections.Keys);
            }

            var payload = new StateDocument
            {
                Version = 1,
                Sections = mergedSections ?? this._sections,
            };

            bytes = JsonSerializer.SerializeToUtf8Bytes(payload, DocumentJsonOptions);
        }
        else if (this._sections.TryGetValue(this._legacySectionKey!, out var singleSection))
        {
            bytes = JsonSerializer.SerializeToUtf8Bytes(singleSection, DocumentJsonOptions);
        }
        else
        {
            bytes = "{}"u8.ToArray();
        }

        var tempPath = $"{this._filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (primaryWasValid && File.Exists(this._filePath))
            {
                File.Copy(this._filePath, this.BackupFilePath, overwrite: true);
            }

            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tempPath, this._filePath, overwrite: true);
                    break;
                }
                catch (Exception ex) when (attempt < 11 && (ex is IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(10 * (attempt + 1));
                }
            }

            if (mergedSections is not null)
            {
                this._sections.Clear();
                foreach (var (key, value) in mergedSections)
                {
                    this._sections[key] = value;
                }
            }

            var info = new FileInfo(this._filePath);
            this._lastStamp = CreateStamp(info, bytes);

            if (!File.Exists(this.BackupFilePath))
            {
                TryCopyQuietly(this._filePath, this.BackupFilePath);
            }

            return appliedKeys;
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

    private Dictionary<string, JsonElement>? TryReadBackupSections()
    {
        try
        {
            if (!File.Exists(this.BackupFilePath))
            {
                return null;
            }

            var backupBytes = ReadAllBytesWithRetry(this.BackupFilePath);
            return TryParseUnifiedSections(backupBytes, out var sections) ? sections : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private readonly record struct FileStamp(bool Exists, long Length, long LastWriteTimeUtcTicks, byte[] Sha256)
    {
        public static FileStamp Missing { get; } = new(false, 0, 0, []);
    }

    private sealed class StateDocument
    {
        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        [JsonPropertyName("sections")]
        public Dictionary<string, JsonElement> Sections { get; set; } = new(StringComparer.Ordinal);
    }
}
