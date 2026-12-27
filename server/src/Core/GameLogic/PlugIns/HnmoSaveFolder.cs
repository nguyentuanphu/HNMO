// <copyright file="HnmoSaveFolder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Resolves persistent state file paths inside the <c>save/</c> directory and migrates legacy state files.</summary>
public static class HnmoSaveFolder
{
    /// <summary>Gets the default state file name.</summary>
    public const string DefaultStateFileName = "hnmo-state.json";

    private static readonly string[] SecondaryRealms = ["s9", "arena", "classic"];

    /// <summary>Resolves a configured state file path relative to the package-level <c>save/</c> folder.</summary>
    /// <param name="fileName">The configured file name or path.</param>
    /// <param name="season">Optional realm/season identifier (<c>s9</c>, <c>arena</c>, <c>classic</c>, or empty/default).</param>
    /// <param name="packageRootDirectory">Optional package root directory containing <c>save/</c> (and typically <c>server/</c>).</param>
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

    /// <summary>Gets the <c>save/</c> root directory (sibling to <c>server/</c> when running from a packaged layout).</summary>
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

    /// <summary>Gets the upgrade migration marker path inside <c>save/old/</c> for the specified realm.</summary>
    /// <param name="season">Optional secondary realm identifier.</param>
    /// <param name="packageRootDirectory">Optional package root directory.</param>
    /// <returns>The full path to the marker JSON file.</returns>
    public static string GetMigrationMarkerPath(string? season = null, string? packageRootDirectory = null)
    {
        var realm = NormalizeSecondaryRealm(season);
        var markerFile = string.IsNullOrEmpty(realm) ? "server-moved.json" : $"server-moved-{realm}.json";
        return Path.Combine(GetSaveRoot(packageRootDirectory), "old", markerFile);
    }

    /// <summary>
    /// Migrates legacy <c>hnmo-state.json</c> files from <paramref name="legacySearchDirectories"/> or the current runtime layout
    /// into <c>save/old/</c>, merges missing JSON sections into the target <c>save/</c> state file without overwriting existing sections,
    /// and records the one-time marker only if all operations succeed.
    /// </summary>
    /// <param name="season">Optional secondary realm (<c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="nowUtc">The current UTC timestamp written to the marker.</param>
    /// <param name="packageRootDirectory">Optional package root directory.</param>
    /// <param name="legacySearchDirectories">Optional candidate legacy directories to scan.</param>
    /// <returns><c>true</c> if migration ran cleanly (or was already marked done); <c>false</c> if any copy or parse error occurred.</returns>
    public static bool MoveOldStateFiles(
        string? season,
        DateTime nowUtc,
        string? packageRootDirectory = null,
        IEnumerable<string>? legacySearchDirectories = null)
    {
        var markerPath = GetMigrationMarkerPath(season, packageRootDirectory);
        if (File.Exists(markerPath))
        {
            return true;
        }

        var targetStatePath = ResolveStatePath(DefaultStateFileName, season, packageRootDirectory);
        var saveRoot = GetSaveRoot(packageRootDirectory);
        var oldRoot = Path.Combine(saveRoot, "old");

        var searchDirs = legacySearchDirectories is not null
            ? legacySearchDirectories.Where(d => !string.IsNullOrWhiteSpace(d)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : GetDefaultLegacySearchDirectories(saveRoot);

        var archivedFiles = new List<string>();

        try
        {
            JsonObject targetSections = LoadJsonObjectIfExists(targetStatePath);
            var targetModified = false;

            foreach (var dir in searchDirs)
            {
                if (!Directory.Exists(dir))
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
                Directory.CreateDirectory(archiveDir);
                var archiveDest = Path.Combine(archiveDir, DefaultStateFileName);
                File.Copy(fullCandidate, archiveDest, overwrite: true);
                archivedFiles.Add(archiveDest);
            }

            if (targetModified)
            {
                HnmoStateStore.WriteObjectAtomic(targetStatePath, targetSections);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
            var markerPayload = new JsonObject
            {
                ["migratedAtUtc"] = nowUtc.ToUniversalTime(),
                ["season"] = NormalizeSecondaryRealm(season) ?? "default",
                ["target"] = targetStatePath,
                ["archivedFiles"] = new JsonArray(archivedFiles.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray()),
            };

            HnmoStateStore.WriteObjectAtomic(markerPath, markerPayload);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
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
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static JsonObject LoadJsonObjectIfExists(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        return LoadJsonObjectStrict(path);
    }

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
