// <copyright file="ClientUpdateService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HNMO.Web;

/// <summary>
/// Manages host-published desktop client update manifests and file downloads (i130).
/// Files live under <c>save/client-update/files/</c> and each publish captures an immutable snapshot under
/// <c>save/client-update/generations/&lt;generationId&gt;/</c> so concurrent publishes never mix generations.
/// </summary>
internal static class ClientUpdateService
{
    private const int RetainedGenerations = 3;
    private static readonly ConcurrentDictionary<string, object> PublishLocks = new(StringComparer.OrdinalIgnoreCase);

    public sealed record ManifestFile(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("sha256")] string Sha256,
        [property: JsonPropertyName("size")] long Size);

    public sealed record Manifest(
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("minVersion")] string? MinVersion,
        [property: JsonPropertyName("forceUpdate")] bool ForceUpdate,
        [property: JsonPropertyName("brandName")] string? BrandName,
        [property: JsonPropertyName("publishedUtc")] string PublishedUtc,
        [property: JsonPropertyName("files")] IReadOnlyList<ManifestFile> Files,
        [property: JsonPropertyName("generationId")] string? GenerationId = null);

    public static string UpdateRoot(string saveDir) => Path.Combine(saveDir, "client-update");
    public static string FilesRoot(string saveDir) => Path.Combine(UpdateRoot(saveDir), "files");
    public static string GenerationsRoot(string saveDir) => Path.Combine(UpdateRoot(saveDir), "generations");
    public static string ManifestPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "manifest.json");
    public static string ManifestSigPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "manifest.json.sig");

    public static bool IsSafeGenerationId(string? generationId) =>
        generationId is { Length: >= 8 and <= 64 }
        && generationId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string? TryResolveGenerationDir(string saveDir, string? generationId)
    {
        if (!IsSafeGenerationId(generationId))
        {
            return null;
        }

        var gensRoot = Path.GetFullPath(GenerationsRoot(saveDir));
        var candidate = Path.GetFullPath(Path.Combine(gensRoot, generationId!));
        return candidate.StartsWith(gensRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? candidate
            : null;
    }

    public static Manifest? ReadManifest(string saveDir, string? generationId = null)
    {
        string path;
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null)
            {
                return null;
            }

            path = Path.Combine(genDir, "manifest.json");
        }
        else
        {
            path = ManifestPath(saveDir);
        }

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    public static string? TryResolveManifestSigPath(string saveDir, string? generationId = null)
    {
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null)
            {
                return null;
            }

            var genSig = Path.Combine(genDir, "manifest.json.sig");
            if (File.Exists(genSig))
            {
                return genSig;
            }

            var current = ReadManifest(saveDir);
            if (current is not null
                && string.Equals(current.GenerationId, generationId, StringComparison.Ordinal)
                && File.Exists(ManifestSigPath(saveDir)))
            {
                return ManifestSigPath(saveDir);
            }

            return null;
        }

        var rootSig = ManifestSigPath(saveDir);
        return File.Exists(rootSig) ? rootSig : null;
    }

    public static Manifest Publish(string saveDir, string version, string? minVersion, bool forceUpdate, string? brandName)
    {
        var cleanVersion = version.Trim();
        if (string.IsNullOrWhiteSpace(cleanVersion))
        {
            throw new ArgumentException("Version is required.", nameof(version));
        }

        var gate = PublishLocks.GetOrAdd(Path.GetFullPath(saveDir), static _ => new object());
        lock (gate)
        {
            var updateRoot = UpdateRoot(saveDir);
            var filesRoot = Path.GetFullPath(FilesRoot(saveDir));
            Directory.CreateDirectory(updateRoot);
            Directory.CreateDirectory(filesRoot);

            var generationId = $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}"[..32];
            var genDir = TryResolveGenerationDir(saveDir, generationId)
                ?? throw new InvalidOperationException("Failed to resolve generation snapshot directory.");
            var genFilesDir = Path.Combine(genDir, "files");
            Directory.CreateDirectory(genFilesDir);

            var entries = new List<ManifestFile>();
            try
            {
                foreach (var file in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
                {
                    if (IsReparsePointOrLinksOutside(filesRoot, file))
                    {
                        continue;
                    }

                    var rel = Path.GetRelativePath(filesRoot, file).Replace('\\', '/');
                    if (rel.StartsWith('.') || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var snapshotPath = Path.Combine(genFilesDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
                    File.Copy(file, snapshotPath, overwrite: true);

                    // Compute SHA-256 and Size strictly from the immutable snapshot copy.
                    using var stream = File.OpenRead(snapshotPath);
                    var hash = Convert.ToHexString(SHA256.HashData(stream));
                    entries.Add(new ManifestFile(rel, hash, new FileInfo(snapshotPath).Length));
                }

                entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
                var manifest = new Manifest(
                    cleanVersion,
                    string.IsNullOrWhiteSpace(minVersion) ? null : minVersion.Trim(),
                    forceUpdate,
                    string.IsNullOrWhiteSpace(brandName) ? null : brandName.Trim(),
                    DateTimeOffset.UtcNow.ToString("O"),
                    entries,
                    generationId);

                var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
                var genManifest = Path.Combine(genDir, "manifest.json");
                var genTmp = genManifest + ".tmp";
                File.WriteAllText(genTmp, json);
                File.Move(genTmp, genManifest, overwrite: true);

                // Invalidate any stale root .sig from an earlier manifest before swapping manifest.json.
                var sigPath = ManifestSigPath(saveDir);
                if (File.Exists(sigPath))
                {
                    File.Delete(sigPath);
                }

                var target = ManifestPath(saveDir);
                var tmp = target + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, target, overwrite: true);

                PruneOldGenerations(saveDir, keepGenerationId: generationId);
                return manifest;
            }
            catch
            {
                try
                {
                    if (Directory.Exists(genDir))
                    {
                        Directory.Delete(genDir, recursive: true);
                    }
                }
                catch
                {
                    // Keep primary publish failure accurate if cleanup fails.
                }

                throw;
            }
        }
    }

    public static string? TryResolveFile(string saveDir, string? relativePath) =>
        TryResolveFile(saveDir, relativePath, generationId: null);

    public static string? TryResolveFile(string saveDir, string? relativePath, string? generationId)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var clean = relativePath.TrimStart('/').Replace('\\', '/');
        if (clean.Length == 0 || clean.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        string baseRoot;
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null || !File.Exists(Path.Combine(genDir, "manifest.json")))
            {
                return null;
            }

            baseRoot = Path.GetFullPath(Path.Combine(genDir, "files"));
        }
        else
        {
            var activeGen = ReadManifest(saveDir)?.GenerationId;
            var activeGenFiles = activeGen is not null ? TryResolveGenerationDir(saveDir, activeGen) : null;
            if (activeGenFiles is not null)
            {
                var pinnedRoot = Path.GetFullPath(Path.Combine(activeGenFiles, "files"));
                var pinnedCandidate = TryResolveWithinRoot(pinnedRoot, clean);
                if (pinnedCandidate is not null)
                {
                    return pinnedCandidate;
                }
            }

            baseRoot = Path.GetFullPath(FilesRoot(saveDir));
        }

        return TryResolveWithinRoot(baseRoot, clean);
    }

    private static string? TryResolveWithinRoot(string rootFull, string normalizedRelPath)
    {
        var candidate = Path.GetFullPath(Path.Combine(rootFull, normalizedRelPath.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!File.Exists(candidate) || IsReparsePointOrLinksOutside(rootFull, candidate))
        {
            return null;
        }

        return candidate;
    }

    private static bool IsReparsePointOrLinksOutside(string rootFull, string filePath)
    {
        var current = filePath;
        while (!string.IsNullOrEmpty(current) && current.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return true;
            }

            if (string.Equals(current, rootFull, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = Path.GetDirectoryName(current) ?? string.Empty;
        }

        return false;
    }

    private static void PruneOldGenerations(string saveDir, string keepGenerationId)
    {
        var gensRoot = GenerationsRoot(saveDir);
        if (!Directory.Exists(gensRoot))
        {
            return;
        }

        try
        {
            var ordered = Directory.EnumerateDirectories(gensRoot)
                .Select(d => new DirectoryInfo(d))
                .OrderByDescending(d => d.CreationTimeUtc)
                .ThenByDescending(d => d.Name, StringComparer.Ordinal)
                .ToList();

            var kept = 0;
            foreach (var dir in ordered)
            {
                if (string.Equals(dir.Name, keepGenerationId, StringComparison.Ordinal))
                {
                    kept++;
                    continue;
                }

                if (kept < RetainedGenerations)
                {
                    kept++;
                    continue;
                }

                try
                {
                    dir.Delete(recursive: true);
                }
                catch
                {
                    // Concurrent reader may still hold a handle; leave for later cleanup.
                }
            }
        }
        catch
        {
            // Non-critical retention cleanup.
        }
    }
}
