// <copyright file="ClientUpdateService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HNMO.Web;

/// <summary>
/// Manages host-published desktop client update manifests and file downloads (i130).
/// Files live under <c>save/client-update/files/</c> and the published manifest at
/// <c>save/client-update/manifest.json</c>.
/// </summary>
internal static class ClientUpdateService
{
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
        [property: JsonPropertyName("files")] IReadOnlyList<ManifestFile> Files);

    public static string UpdateRoot(string saveDir) => Path.Combine(saveDir, "client-update");
    public static string FilesRoot(string saveDir) => Path.Combine(UpdateRoot(saveDir), "files");
    public static string ManifestPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "manifest.json");
    public static string ManifestSigPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "manifest.json.sig");

    public static Manifest? ReadManifest(string saveDir)
    {
        var path = ManifestPath(saveDir);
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

    public static Manifest Publish(string saveDir, string version, string? minVersion, bool forceUpdate, string? brandName)
    {
        var cleanVersion = version.Trim();
        if (string.IsNullOrWhiteSpace(cleanVersion))
        {
            throw new ArgumentException("Version is required.", nameof(version));
        }

        var filesRoot = FilesRoot(saveDir);
        Directory.CreateDirectory(filesRoot);

        var entries = new List<ManifestFile>();
        foreach (var file in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(filesRoot, file).Replace('\\', '/');
            if (rel.StartsWith('.') || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var stream = File.OpenRead(file);
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            entries.Add(new ManifestFile(rel, hash, new FileInfo(file).Length));
        }

        entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        var manifest = new Manifest(
            cleanVersion,
            string.IsNullOrWhiteSpace(minVersion) ? null : minVersion.Trim(),
            forceUpdate,
            string.IsNullOrWhiteSpace(brandName) ? null : brandName.Trim(),
            DateTimeOffset.UtcNow.ToString("O"),
            entries);

        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(UpdateRoot(saveDir));
        var target = ManifestPath(saveDir);
        var tmp = target + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, target, overwrite: true);
        return manifest;
    }

    public static string? TryResolveFile(string saveDir, string? relativePath)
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

        var root = Path.GetFullPath(FilesRoot(saveDir));
        var candidate = Path.GetFullPath(Path.Combine(root, clean.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return File.Exists(candidate) ? candidate : null;
    }
}
