// <copyright file="HnmoSaveFolder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Resolves persistent state file paths inside the <c>save/</c> directory and migrates legacy state files.</summary>
public sealed class HnmoSaveFolder
{
    /// <summary>Gets the default state file name.</summary>
    public const string DefaultStateFileName = "hnmo-state.json";

    /// <summary>Gets the subdirectory name for archived legacy state files.</summary>
    public const string OldDirectoryName = "old";

    /// <summary>Gets the file name storing world/realm configuration.</summary>
    public const string WorldsFileName = "hnmo-worlds.json";

    /// <summary>Gets the subdirectory name for state archives.</summary>
    public const string ArchivesDirectoryName = "archives";

    private static readonly string[] SecondaryRealms = ["s9", "arena", "classic"];

    /// <summary>Initializes a new instance of the <see cref="HnmoSaveFolder"/> class.</summary>
    /// <param name="directory">The target <c>save/</c> directory.</param>
    /// <param name="programFolders">Candidate legacy program folders to scan for old state files.</param>
    /// <param name="relativeTo">Base directory used to resolve relative paths.</param>
    public HnmoSaveFolder(string directory, IEnumerable<string> programFolders, string relativeTo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(programFolders);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativeTo);

        this.RelativeTo = Path.GetFullPath(relativeTo);
        this.Directory = Path.IsPathRooted(directory)
            ? Path.GetFullPath(directory)
            : Path.GetFullPath(Path.Combine(this.RelativeTo, directory));
        this.ProgramFolders = programFolders
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => Path.IsPathRooted(f) ? Path.GetFullPath(f) : Path.GetFullPath(Path.Combine(this.RelativeTo, f)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Gets the default <see cref="HnmoSaveFolder"/> for the running server layout.</summary>
    public static HnmoSaveFolder Default { get; } = CreateDefault();

    /// <summary>Gets the target <c>save/</c> directory.</summary>
    public string Directory { get; }

    /// <summary>Gets the candidate legacy program folders scanned during migration.</summary>
    public IReadOnlyList<string> ProgramFolders { get; }

    /// <summary>Gets the base directory used to resolve relative paths.</summary>
    public string RelativeTo { get; }

    /// <summary>Resolves a configured state file path relative to the package-level <c>save/</c> folder.</summary>
    /// <param name="fileName">The configured file name or path.</param>
    /// <param name="season">Optional realm/season identifier.</param>
    /// <param name="packageRootDirectory">Optional package root directory containing <c>save/</c>.</param>
    /// <returns>The resolved absolute path.</returns>
    public static string ResolveStatePath(string? fileName, string? season = null, string? packageRootDirectory = null)
    {
        var effective = string.IsNullOrWhiteSpace(fileName) ? DefaultStateFileName : fileName.Trim();
        if (Path.IsPathRooted(effective))
        {
            return Path.GetFullPath(effective);
        }

        var saveRoot = GetSaveRoot(packageRootDirectory);
        var normalized = effective.Replace('\\', '/');
        if (normalized.StartsWith("save/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["save/".Length..];
        }

        var realmFolder = NormalizeSecondaryRealm(season);
        var targetRelative = string.IsNullOrEmpty(realmFolder) || normalized.StartsWith(realmFolder + "/", StringComparison.OrdinalIgnoreCase)
            ? normalized
            : Path.Combine(realmFolder, normalized);

        return Path.GetFullPath(Path.Combine(saveRoot, targetRelative));
    }

    /// <summary>Gets the <c>save/</c> root directory.</summary>
    /// <param name="packageRootDirectory">Optional explicit package root directory.</param>
    /// <returns>The full path to the <c>save/</c> folder.</returns>
    public static string GetSaveRoot(string? packageRootDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(packageRootDirectory))
        {
            return Path.GetFullPath(Path.Combine(packageRootDirectory, "save"));
        }

        var baseDir = Path.GetFullPath(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var current = new DirectoryInfo(baseDir);
        while (current is not null)
        {
            if (string.Equals(current.Name, "server", StringComparison.OrdinalIgnoreCase) && current.Parent is not null)
            {
                return Path.GetFullPath(Path.Combine(current.Parent.FullName, "save"));
            }

            current = current.Parent;
        }

        return Path.GetFullPath(Path.Combine(baseDir, "save"));
    }

    /// <summary>Maps a relative or rooted state file path into <see cref="Directory"/>.</summary>
    /// <param name="path">The file name or path.</param>
    /// <returns>The resolved full path.</returns>
    public string MapPath(string path)
    {
        var effective = string.IsNullOrWhiteSpace(path) ? DefaultStateFileName : path.Trim();
        if (Path.IsPathRooted(effective))
        {
            return Path.GetFullPath(effective);
        }

        var normalized = effective.Replace('\\', '/');
        if (normalized.StartsWith("save/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["save/".Length..];
        }

        return Path.GetFullPath(Path.Combine(this.Directory, normalized));
    }

    /// <summary>Gets the upgrade migration marker path inside <c>save/old/</c> for <paramref name="season"/>.</summary>
    /// <param name="season">Optional secondary realm identifier.</param>
    /// <returns>The full path to the marker JSON file.</returns>
    public string MarkerPath(string? season)
    {
        var realm = NormalizeSecondaryRealm(season);
        var markerFile = string.IsNullOrEmpty(realm) ? "server-moved.json" : $"server-moved-{realm}.json";
        return Path.Combine(this.Directory, OldDirectoryName, markerFile);
    }

    /// <summary>
    /// Migrates legacy <c>hnmo-state.json</c> files from <see cref="ProgramFolders"/> into <c>save/old/</c>,
    /// merges missing sections into the target state file without overwriting existing sections, and writes the marker.
    /// </summary>
    /// <param name="season">Optional secondary realm (<c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="nowUtc">The current UTC timestamp written to the marker.</param>
    /// <returns>The archived legacy file paths created during this call (empty if already migrated or nothing found).</returns>
    public IReadOnlyList<string> MoveOldStateFiles(string? season, DateTime nowUtc)
    {
        var markerPath = this.MarkerPath(season);
        if (File.Exists(markerPath))
        {
            return [];
        }

        var realm = NormalizeSecondaryRealm(season);
        var targetStatePath = string.IsNullOrEmpty(realm)
            ? Path.Combine(this.Directory, DefaultStateFileName)
            : Path.Combine(this.Directory, realm, DefaultStateFileName);
        var oldRoot = Path.Combine(this.Directory, OldDirectoryName);
        var archivedFiles = new List<string>();

        var targetSections = LoadJsonObjectIfExists(targetStatePath);
        var targetModified = false;

        foreach (var dir in this.ProgramFolders)
        {
            if (!System.IO.Directory.Exists(dir))
            {
                continue;
            }

            var candidate = Path.Combine(dir, DefaultStateFileName);
            if (!File.Exists(candidate))
            {
                continue;
            }

            var fullCandidate = Path.GetFullPath(candidate);
            if (string.Equals(fullCandidate, targetStatePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parsedLegacy = LoadJsonObjectStrict(fullCandidate);
            foreach (var kvp in parsedLegacy)
            {
                if (!targetSections.ContainsKey(kvp.Key) && kvp.Value is not null)
                {
                    targetSections[kvp.Key] = kvp.Value.DeepClone();
                    targetModified = true;
                }
            }

            var folderTag = SanitizeFolderName(new DirectoryInfo(dir).Name);
            var archiveDir = Path.Combine(oldRoot, folderTag);
            System.IO.Directory.CreateDirectory(archiveDir);
            var archiveDest = Path.Combine(archiveDir, DefaultStateFileName);
            File.Copy(fullCandidate, archiveDest, overwrite: true);
            archivedFiles.Add(archiveDest);
        }

        if (targetModified)
        {
            HnmoStateStore.WriteObjectAtomic(targetStatePath, targetSections);
        }

        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
        var markerPayload = new JsonObject
        {
            ["migratedAtUtc"] = nowUtc.ToUniversalTime(),
            ["season"] = realm ?? "default",
            ["target"] = targetStatePath,
            ["archivedFiles"] = new JsonArray(archivedFiles.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray()),
        };

        HnmoStateStore.WriteObjectAtomic(markerPath, markerPayload);
        return archivedFiles;
    }

    private static HnmoSaveFolder CreateDefault()
    {
        var saveRoot = GetSaveRoot();
        var packageParent = Path.GetDirectoryName(saveRoot) ?? AppContext.BaseDirectory;
        return new HnmoSaveFolder(saveRoot, GetDefaultLegacySearchDirectories(saveRoot), packageParent);
    }

    private static List<string> GetDefaultLegacySearchDirectories(string saveRoot)
    {
        var packageParent = Path.GetDirectoryName(saveRoot);
        var list = new List<string> { Environment.CurrentDirectory, AppContext.BaseDirectory };
        if (!string.IsNullOrEmpty(packageParent))
        {
            list.Add(Path.Combine(packageParent, "server"));
            list.Add(packageParent);
        }

        return list
            .Where(System.IO.Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static JsonObject LoadJsonObjectIfExists(string path)
        => File.Exists(path) ? LoadJsonObjectStrict(path) : [];

    private static JsonObject LoadJsonObjectStrict(string path)
    {
        var content = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        return JsonNode.Parse(content) as JsonObject
            ?? throw new JsonException($"Expected a JSON object in state file '{path}'.");
    }

    private static string? NormalizeSecondaryRealm(string? season)
    {
        if (string.IsNullOrWhiteSpace(season))
        {
            return null;
        }

        var trimmed = season.Trim().ToLowerInvariant();
        return SecondaryRealms.Contains(trimmed, StringComparer.Ordinal) ? trimmed : null;
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrEmpty(clean) ? "legacy" : clean;
    }
}
