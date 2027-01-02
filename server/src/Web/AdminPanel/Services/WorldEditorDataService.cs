// <copyright file="WorldEditorDataService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Packaging;
using HNMO.Web.Shared.Components.TerrainEditor;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using ZstdSharp;

/// <summary>
/// Resolves game world data assets and synchronizes saved terrain changes to both the
/// server data folder and the web client's data directory (ROADMAP 14.24).
/// </summary>
public sealed class WorldEditorDataService : IDisposable
{
    private const int OzjPrefixBytes = 24;
    private const int OztPrefixBytes = 4;
    private const int OzpPrefixBytes = 4;
    private const byte InitialMapKey = 0x5E;
    private const byte MapKeyIncrement = 0x3D;

    private static readonly byte[] MapXorKey = [0xD1, 0x73, 0x52, 0xF6, 0xD2, 0x9A, 0xCB, 0x27, 0x3E, 0xAF, 0x59, 0x31, 0x37, 0xB3, 0xE7, 0xA2];

    private static readonly Dictionary<short, int> SharedWorldFolders = new()
    {
        [9] = 10, [32] = 10,
        [11] = 12, [12] = 12, [13] = 12, [14] = 12, [15] = 12, [16] = 12, [17] = 12, [52] = 12,
        [18] = 19, [19] = 19, [20] = 19, [21] = 19, [22] = 19, [23] = 19, [53] = 19,
        [24] = 25, [25] = 25, [26] = 25, [27] = 25, [28] = 25, [29] = 25, [36] = 25,
        [45] = 47, [46] = 47, [47] = 47, [48] = 47, [49] = 47, [50] = 47,
    };

    private static readonly Dictionary<string, string> FallbackExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ".ozj",
        [".jpeg"] = ".ozj",
        [".tga"] = ".ozt",
        [".png"] = ".ozp",
    };

    private readonly IHostSettingsService? _hostSettings;
    private readonly IConfiguration? _configuration;
    private readonly ILogger<WorldEditorDataService>? _logger;
    private readonly string? _explicitServerDataDir;
    private readonly string? _explicitWebDataDir;
    private readonly bool _isSeasonNine;
    private readonly string _season;
    private readonly object _packCacheLock = new();
    private readonly Dictionary<string, CachedPackSet> _packCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HpkDecompressorPool _decompressorPool = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="WorldEditorDataService"/> class.
    /// </summary>
    /// <param name="hostSettings">Optional host settings service.</param>
    /// <param name="configuration">Optional application configuration.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="season">Optional admin panel season override; defaults to <see cref="HnmoSeasonInstance.Current"/>.</param>
    public WorldEditorDataService(
        IHostSettingsService? hostSettings = null,
        IConfiguration? configuration = null,
        ILogger<WorldEditorDataService>? logger = null,
        AdminPanelSeason? season = null)
    {
        this._hostSettings = hostSettings;
        this._configuration = configuration;
        this._logger = logger;
        var effectiveSeason = season?.Season ?? HnmoSeasonInstance.Current;
        this._season = effectiveSeason;
        this._isSeasonNine = string.Equals(effectiveSeason, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WorldEditorDataService"/> class with explicit paths for testing.
    /// </summary>
    /// <param name="serverDataDirectory">The server data directory.</param>
    /// <param name="webDataDirectory">The web client data directory.</param>
    public WorldEditorDataService(string serverDataDirectory, string webDataDirectory)
    {
        this._explicitServerDataDir = serverDataDirectory;
        this._explicitWebDataDir = webDataDirectory;
        this._season = HnmoSeasonInstance.Current;
    }

    /// <summary>Gets the client world folder index (<c>WorldN</c> / <c>ObjectN</c>) for a map number.</summary>
    /// <param name="mapNumber">Zero-based map number.</param>
    /// <returns>One-based folder index.</returns>
    public static int GetWorldFolderNumber(short mapNumber) =>
        SharedWorldFolders.TryGetValue(mapNumber, out var shared) ? shared : mapNumber + 1;

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (this._packCacheLock)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            foreach (var cached in this._packCache.Values)
            {
                cached.Dispose();
            }

            this._packCache.Clear();
        }

        this._decompressorPool.Dispose();
    }

    /// <summary>Encrypts raw world binary data (<c>EncTerrainN.obj</c> / <c>.map</c>) using the client map cipher.</summary>
    /// <param name="rawData">Plaintext buffer.</param>
    /// <returns>Encrypted buffer.</returns>
    public static byte[] EncryptMapBuffer(ReadOnlySpan<byte> rawData)
    {
        var encrypted = rawData.ToArray();
        byte mapKey = InitialMapKey;
        for (var i = 0; i < encrypted.Length; i++)
        {
            encrypted[i] = (byte)((encrypted[i] + mapKey) ^ MapXorKey[i % MapXorKey.Length]);
            mapKey = (byte)(encrypted[i] + MapKeyIncrement);
        }

        return encrypted;
    }

    /// <summary>Encodes top-down RGBA pixels into an uncompressed 32-bit bottom-up TGA image.</summary>
    /// <param name="rgba">RGBA pixels (<c>width * height * 4</c>).</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <returns>Complete TGA byte payload.</returns>
    public static byte[] EncodeUncompressedTga(ReadOnlySpan<byte> rgba, int width, int height)
    {
        var expected = width * height * 4;
        if (width <= 0 || height <= 0 || rgba.Length != expected)
        {
            throw new ArgumentException($"Expected {expected} RGBA bytes for {width}x{height} TGA.", nameof(rgba));
        }

        var tga = new byte[18 + expected];
        tga[2] = 2; // uncompressed true-color image
        BinaryPrimitives.WriteUInt16LittleEndian(tga.AsSpan(12, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(tga.AsSpan(14, 2), (ushort)height);
        tga[16] = 32; // 32-bit BGRA
        tga[17] = 8;  // 8-bit alpha, bottom-left origin

        var dst = 18;
        for (var y = height - 1; y >= 0; y--)
        {
            var row = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var src = row + (x * 4);
                tga[dst++] = rgba[src + 2]; // B
                tga[dst++] = rgba[src + 1]; // G
                tga[dst++] = rgba[src];     // R
                tga[dst++] = rgba[src + 3]; // A
            }
        }

        return tga;
    }

    /// <summary>Determines whether client height/mapping assets exist for a map so full 3D rendering can load.</summary>
    /// <param name="mapNumber">Map number.</param>
    /// <returns><c>true</c> if <c>TerrainHeight.OZB</c> can be resolved.</returns>
    public bool HasWorldAssets(short mapNumber)
    {
        var folder = GetWorldFolderNumber(mapNumber);
        var relPath = $"World{folder}/TerrainHeight.OZB";
        if (this.TryResolveDataFilePath(relPath) is not null)
        {
            return true;
        }

        var (serverDir, _) = this.ResolveDirectories();
        foreach (var packsDir in this.ResolveReadPacksDirs(serverDir))
        {
            if (Directory.Exists(packsDir) && this.HasPackEntryCached(packsDir, relPath))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads a relative data file (<c>World1/...</c> or <c>Object1/...</c>), unwrapping <c>.ozj</c>/<c>.ozt</c> when needed.</summary>
    /// <param name="relativePath">Relative path beneath the data root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tuple of bytes and MIME content type, or <c>null</c> when missing or unsafe.</returns>
    public async Task<(byte[] Bytes, string ContentType)?> TryReadDataBytesAsync(string relativePath, CancellationToken cancellationToken)
    {
        var parts = SanitizePathParts(relativePath);
        if (parts is null || parts.Length == 0)
        {
            return null;
        }

        var (serverDir, webDir) = this.ResolveDirectories();

        // Check this season's update-safe overlay FIRST so reopening a map after a restart loads prior edits.
        var overlayBase = !string.IsNullOrWhiteSpace(serverDir) ? serverDir : webDir;
        if (!string.IsNullOrWhiteSpace(overlayBase))
        {
            var overlayRoot = ResolveOverlayRoot(overlayBase, this._isSeasonNine, this._season);
            if (Directory.Exists(overlayRoot) && TryResolveLooseFile(overlayRoot, parts) is { } overlayPath)
            {
                var overlayRaw = await File.ReadAllBytesAsync(overlayPath, cancellationToken).ConfigureAwait(false);
                return Unwrap(overlayPath, overlayRaw);
            }
        }

        foreach (var root in new[] { webDir, serverDir })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            if (TryResolveLooseFile(root, parts) is { } filePath)
            {
                var raw = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
                return Unwrap(filePath, raw);
            }
        }

        var relPath = string.Join('/', parts);
        foreach (var packsDir in this.ResolveReadPacksDirs(serverDir))
        {
            if (Directory.Exists(packsDir) && this.TryReadFromPacksCached(packsDir, relPath) is { } packed)
            {
                return packed;
            }
        }

        return null;
    }

    /// <summary>Writes encrypted client <c>EncTerrainN.att</c> files to web and server data folders.</summary>
    /// <param name="mapNumber">Map number.</param>
    /// <param name="tileAttributes">65,536 tile attribute bytes.</param>
    /// <param name="seasonOverride">Optional active season key (e.g. arena, classic, s9, s6) for live overlay mirroring.</param>
    /// <returns>List of written file paths.</returns>
    public IReadOnlyList<string> WriteClientAttributes(short mapNumber, ReadOnlySpan<byte> tileAttributes, string? seasonOverride = null)
    {
        var bytes = TerrainFileConverter.ToClientFile(tileAttributes, mapNumber);
        var folder = GetWorldFolderNumber(mapNumber);
        return this.WriteWorldFileToRoots(folder, $"EncTerrain{folder}.att", bytes, seasonOverride);
    }

    /// <summary>Encrypts raw world object records (<c>EncTerrainN.obj</c>) and writes to web and server data folders.</summary>
    /// <param name="mapNumber">Map number.</param>
    /// <param name="rawObjectData">Unencrypted 4-byte header + N x 30-byte records.</param>
    /// <param name="seasonOverride">Optional active season key (e.g. arena, classic, s9, s6) for live overlay mirroring.</param>
    /// <returns>List of written file paths.</returns>
    public IReadOnlyList<string> WriteClientObjects(short mapNumber, ReadOnlySpan<byte> rawObjectData, string? seasonOverride = null)
    {
        if (rawObjectData.Length < 4 || ((rawObjectData.Length - 4) % 30) != 0)
        {
            throw new ArgumentException("Invalid world object buffer length.", nameof(rawObjectData));
        }

        var encrypted = EncryptMapBuffer(rawObjectData);
        var folder = GetWorldFolderNumber(mapNumber);
        return this.WriteWorldFileToRoots(folder, $"EncTerrain{folder}.obj", encrypted, seasonOverride);
    }

    /// <summary>Writes updated <c>TerrainLight.jpg</c> lightmap files to web and server data folders.</summary>
    /// <param name="mapNumber">Map number.</param>
    /// <param name="jpegBytes">JPEG bytes.</param>
    /// <param name="seasonOverride">Optional active season key (e.g. arena, classic, s9, s6) for live overlay mirroring.</param>
    /// <returns>List of written file paths.</returns>
    public IReadOnlyList<string> WriteClientLightMap(short mapNumber, byte[] jpegBytes, string? seasonOverride = null)
    {
        if (jpegBytes is null || jpegBytes.Length < 4 || jpegBytes[0] != 0xFF || jpegBytes[1] != 0xD8)
        {
            throw new ArgumentException("Invalid JPEG lightmap payload.", nameof(jpegBytes));
        }

        var folder = GetWorldFolderNumber(mapNumber);
        return this.WriteWorldFileToRoots(folder, "TerrainLight.jpg", jpegBytes, seasonOverride);
    }

    /// <summary>Encodes and writes regenerated <c>mini_map.tga</c> (and <c>.ozt</c> for server data) across web and server roots.</summary>
    /// <param name="mapNumber">Map number.</param>
    /// <param name="rgbaBytes">Top-down RGBA pixel bytes.</param>
    /// <param name="width">Image width.</param>
    /// <param name="height">Image height.</param>
    /// <returns>List of written file paths.</returns>
    public IReadOnlyList<string> WriteClientMinimap(short mapNumber, ReadOnlySpan<byte> rgbaBytes, int width, int height)
    {
        var tga = EncodeUncompressedTga(rgbaBytes, width, height);
        var folder = GetWorldFolderNumber(mapNumber);
        var relDir = $"World{folder}";
        var written = new List<string>();
        var (serverDir, webDir) = this.ResolveDirectories();

        if (!string.IsNullOrWhiteSpace(webDir))
        {
            var webPath = Path.Combine(webDir, relDir, "mini_map.tga");
            Directory.CreateDirectory(Path.GetDirectoryName(webPath)!);
            WriteAtomic(webPath, tga);
            written.Add(webPath);
        }

        if (!string.IsNullOrWhiteSpace(serverDir))
        {
            var ozt = new byte[OztPrefixBytes + tga.Length];
            tga.CopyTo(ozt.AsSpan(OztPrefixBytes));
            var serverPath = Path.Combine(serverDir, relDir, "mini_map.ozt");
            Directory.CreateDirectory(Path.GetDirectoryName(serverPath)!);
            WriteAtomic(serverPath, ozt);
            written.Add(serverPath);
        }

        return written;
    }

    /// <summary>Rebuilds the map's <c>worldN.hpk</c> pack archive combining existing packed entries with edited loose files.</summary>
    /// <param name="mapNumber">Map number.</param>
    /// <returns>Tuple of pack path and packed entry count.</returns>
    public (string PackPath, int EntryCount) RebuildWorldPack(short mapNumber, string? seasonKey = null)
    {
        var folder = GetWorldFolderNumber(mapNumber);
        var (serverDir, webDir) = this.ResolveDirectories();
        var packRoot = !string.IsNullOrWhiteSpace(serverDir)
            ? serverDir
            : !string.IsNullOrWhiteSpace(webDir)
                ? webDir
                : throw new InvalidOperationException("No data directory is configured.");

        var packsDir = ResolvePacksDir(packRoot, this._isSeasonNine);

        Directory.CreateDirectory(packsDir);
        this.InvalidatePackCache(packsDir);
        var packPath = Path.Combine(packsDir, $"world{folder}.hpk");

        var entries = new Dictionary<string, (string OrigPath, byte[] Payload, byte ContentCode)>(StringComparer.Ordinal);
        if (File.Exists(packPath))
        {
            ReadPackEntries(packPath, packsDir, entries);
        }

        foreach (var root in new[] { serverDir, webDir })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var sub in new[] { $"World{folder}", $"Object{folder}" })
            {
                var dir = Path.Combine(root, sub);
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var relPath = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (HpkCodec.IsExcludedEditorFile(relPath))
                    {
                        continue;
                    }

                    var raw = File.ReadAllBytes(file);
                    var (unwrappedBytes, mime) = Unwrap(file, raw);
                    var code = HpkCodec.EncodeContentType(mime);
                    entries[relPath.ToLowerInvariant()] = (relPath, unwrappedBytes, code);
                }
            }
        }

        var ordered = entries.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value.OrigPath, kv.Value.Payload, kv.Value.ContentCode)).ToList();
        // Always write to the isolated, update-safe per-season overlay — never mutate the shared worldN.hpk pack.
        // Same behavior whether or not the running web bridge holds the pack open on Windows.
        var overlayDir = this.WritePerSeasonOverlayForHost(packRoot, ordered, seasonKey);
        return (overlayDir, ordered.Count);
    }

    /// <summary>Resolves the update-safe per-season overlay folder under the host's <c>save/</c> directory.</summary>
    internal static string ResolveOverlayRoot(string dataRoot, bool isSeasonNine, string? seasonOverride = null)
    {
        var seasonKey = ResolveOverlaySeasonKey(isSeasonNine, seasonOverride);
        var fullData = Path.GetFullPath(dataRoot);
        var parent = Path.GetDirectoryName(fullData.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? fullData;
        if (string.Equals(Path.GetFileName(parent), "app", StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(parent) is { } tidyRoot)
        {
            parent = tidyRoot;
        }

        return Path.GetFullPath(Path.Combine(parent, "save", "editor-overlay", seasonKey));
    }

    private string ResolveHostOverlayRoot(string dataRoot, string? seasonOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(this._hostSettings?.SettingsFilePath))
        {
            var saveDir = Path.GetDirectoryName(Path.GetFullPath(this._hostSettings.SettingsFilePath));
            if (!string.IsNullOrWhiteSpace(saveDir))
            {
                return Path.GetFullPath(Path.Combine(saveDir, "editor-overlay", ResolveOverlaySeasonKey(this._isSeasonNine, seasonOverride)));
            }
        }

        return ResolveOverlayRoot(dataRoot, this._isSeasonNine, seasonOverride);
    }

    private string WritePerSeasonOverlayForHost(
        string dataRoot,
        IReadOnlyList<(string LowerPath, string OrigPath, byte[] Payload, byte ContentCode)> items,
        string? seasonOverride = null)
    {
        var overlayRoot = this.ResolveHostOverlayRoot(dataRoot, seasonOverride);
        WriteOverlayItems(overlayRoot, items);
        return overlayRoot;
    }

    /// <summary>Writes edited world entries to an isolated per-season overlay folder (zero file locking).</summary>
    internal static string WritePerSeasonOverlay(
        string dataRoot,
        bool isSeasonNine,
        IReadOnlyList<(string LowerPath, string OrigPath, byte[] Payload, byte ContentCode)> items,
        string? seasonOverride = null)
    {
        var overlayRoot = ResolveOverlayRoot(dataRoot, isSeasonNine, seasonOverride);
        WriteOverlayItems(overlayRoot, items);
        return overlayRoot;
    }

    private static void WriteOverlayItems(
        string overlayRoot,
        IReadOnlyList<(string LowerPath, string OrigPath, byte[] Payload, byte ContentCode)> items)
    {
        Directory.CreateDirectory(overlayRoot);

        foreach (var item in items)
        {
            // Normalize to lowercase relative path so Linux and Windows lookups always match identically.
            var parts = SanitizePathParts(item.LowerPath);
            if (parts is null || parts.Length == 0)
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(overlayRoot, Path.Combine(parts)));
            if (!target.StartsWith(overlayRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            WriteAtomic(target, item.Payload);
        }
    }

    /// <summary>Removes a single map's overlay folders (WorldN/ObjectN) after a full pack rebuild succeeds so stale edits never shadow the new pack.</summary>
    internal static void ClearPerSeasonMapOverlay(string dataRoot, bool isSeasonNine, int worldFolder, string? seasonOverride = null)
    {
        var overlayRoot = ResolveOverlayRoot(dataRoot, isSeasonNine, seasonOverride);
        if (!Directory.Exists(overlayRoot))
        {
            return;
        }

        foreach (var sub in new[] { $"world{worldFolder}", $"object{worldFolder}", $"World{worldFolder}", $"Object{worldFolder}" })
        {
            var dir = Path.GetFullPath(Path.Combine(overlayRoot, sub));
            if (dir.StartsWith(overlayRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>Removes a per-season editor overlay so the original untouched pack is served again.</summary>
    internal static bool ClearPerSeasonOverlay(string dataRoot, bool isSeasonNine, string? seasonOverride = null)
    {
        var overlayRoot = ResolveOverlayRoot(dataRoot, isSeasonNine, seasonOverride);
        if (!Directory.Exists(overlayRoot))
        {
            return false;
        }

        Directory.Delete(overlayRoot, recursive: true);
        return true;
    }

    private static string ResolveOverlaySeasonKey(bool isSeasonNine, string? seasonOverride)
    {
        if (!string.IsNullOrWhiteSpace(seasonOverride))
        {
            var cleaned = seasonOverride.Trim().ToLowerInvariant();
            if (cleaned is "s6" or "s9" or "arena" or "classic")
            {
                return cleaned;
            }
        }

        return isSeasonNine ? "s9" : "s6";
    }

    private static string[]? SanitizePathParts(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.IndexOf('\0') >= 0)
        {
            return null;
        }

        var parts = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part is "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return null;
            }
        }

        return parts;
    }

    private static string? TryResolveLooseFile(string root, string[] parts)
    {
        var dir = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var next = FindEntryCaseInsensitive(dir, parts[i], directoriesOnly: true);
            if (next is null)
            {
                return null;
            }

            dir = next;
        }

        var fileName = parts[^1];
        var direct = FindEntryCaseInsensitive(dir, fileName, directoriesOnly: false);
        if (direct is not null)
        {
            return direct;
        }

        var ext = Path.GetExtension(fileName);
        if (FallbackExtensions.TryGetValue(ext, out var wrappedExt))
        {
            return FindEntryCaseInsensitive(dir, Path.ChangeExtension(fileName, wrappedExt), directoriesOnly: false);
        }

        return null;
    }

    private static string? FindEntryCaseInsensitive(string parentDir, string targetName, bool directoriesOnly)
    {
        var exact = Path.Combine(parentDir, targetName);
        if (directoriesOnly ? Directory.Exists(exact) : File.Exists(exact))
        {
            return exact;
        }

        if (!Directory.Exists(parentDir))
        {
            return null;
        }

        IEnumerable<string> entries = directoriesOnly
            ? Directory.EnumerateDirectories(parentDir)
            : Directory.EnumerateFiles(parentDir);

        foreach (var entry in entries)
        {
            if (string.Equals(Path.GetFileName(entry), targetName, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private static (byte[] Bytes, string ContentType) Unwrap(string filePath, byte[] raw)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".ozj" && raw.Length > OzjPrefixBytes)
        {
            return (raw[OzjPrefixBytes..], "image/jpeg");
        }

        if (ext == ".ozt" && raw.Length > OztPrefixBytes)
        {
            return (raw[OztPrefixBytes..], "image/tga");
        }

        if (ext == ".ozp" && raw.Length > OzpPrefixBytes + 4
            && raw[OzpPrefixBytes] == 0x89 && raw[OzpPrefixBytes + 1] == 0x50
            && raw[OzpPrefixBytes + 2] == 0x4E && raw[OzpPrefixBytes + 3] == 0x47)
        {
            return (raw[OzpPrefixBytes..], "image/png");
        }

        var contentType = ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".tga" => "image/tga",
            ".ktx2" => "image/ktx2",
            ".opus" => "audio/ogg",
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".json" => "application/json; charset=utf-8",
            _ => "application/octet-stream",
        };
        return (raw, contentType);
    }

    private static string ComputePackDirectorySignature(string fullPacksDir)
    {
        if (!Directory.Exists(fullPacksDir))
        {
            return string.Empty;
        }

        var files = Directory.GetFiles(fullPacksDir, "*.hpk", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder(files.Length * 48);
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            sb.Append(info.Name).Append(':').Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append('|');
        }

        var sibling = TryGetSiblingDataPacksDir(fullPacksDir);
        if (sibling is not null && Directory.Exists(sibling))
        {
            var siblingFiles = Directory.GetFiles(sibling, "*.hpk", SearchOption.TopDirectoryOnly);
            Array.Sort(siblingFiles, StringComparer.OrdinalIgnoreCase);
            sb.Append('#');
            foreach (var file in siblingFiles)
            {
                var info = new FileInfo(file);
                sb.Append(info.Name).Append(':').Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append('|');
            }
        }

        return sb.ToString();
    }

    private static string ResolvePacksDir(string dataDir, bool isSeasonNine)
    {
        var normalized = Path.GetFullPath(dataDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(normalized);
        var parent = Path.GetDirectoryName(normalized);
        if (parent is not null && string.Equals(Path.GetFileName(parent), "packs", StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        if (isSeasonNine)
        {
            if (string.Equals(name, "Data_S9", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(normalized, "packs");
            }

            if (string.Equals(name, "s9", StringComparison.OrdinalIgnoreCase) && parent is not null)
            {
                return Path.GetFullPath(Path.Combine(parent, "packs", "s9"));
            }

            return Path.Combine(normalized, "packs", "s9");
        }

        var childPacks = Path.Combine(normalized, "packs");
        if (Directory.Exists(childPacks))
        {
            return childPacks;
        }

        if (string.Equals(name, "s9", StringComparison.OrdinalIgnoreCase) && parent is not null)
        {
            var s9OverlayPacks = Path.GetFullPath(Path.Combine(parent, "packs", "s9"));
            if (Directory.Exists(s9OverlayPacks) || Directory.Exists(Path.Combine(parent, "packs")))
            {
                return s9OverlayPacks;
            }
        }

        var siblingPacks = Path.GetFullPath(Path.Combine(normalized, "..", "packs"));
        return Directory.Exists(siblingPacks) ? siblingPacks : childPacks;
    }

    private static string ResolveSeasonNineLooseDir(string serverDir)
    {
        var normalized = Path.GetFullPath(serverDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(normalized);
        var parent = Path.GetDirectoryName(normalized);

        // Already pointing at Data/packs/s9 -> loose S9 edits live in sibling Data/s9.
        if (string.Equals(name, "s9", StringComparison.OrdinalIgnoreCase)
            && parent is not null
            && string.Equals(Path.GetFileName(parent), "packs", StringComparison.OrdinalIgnoreCase))
        {
            var dataRoot = Path.GetDirectoryName(parent);
            return dataRoot is not null ? Path.Combine(dataRoot, "s9") : normalized;
        }

        // Already pointing at Data/s9 or legacy Data_S9 -> keep it directly.
        if (string.Equals(name, "s9", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Data_S9", StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        return Path.Combine(normalized, "s9");
    }

    private IEnumerable<string> ResolveReadPacksDirs(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir))
        {
            yield break;
        }

        var primaryPacksDir = ResolvePacksDir(serverDir, this._isSeasonNine);
        yield return primaryPacksDir;

        if (this._isSeasonNine && TryGetSiblingDataPacksDir(primaryPacksDir) is { } basePacksDir)
        {
            yield return basePacksDir;
        }
    }

    private static string? TryGetSiblingDataPacksDir(string fullPacksDir)
    {
        var normalized = fullPacksDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parentDir = Path.GetDirectoryName(normalized);
        if (parentDir is null)
        {
            return null;
        }

        if (string.Equals(Path.GetFileName(parentDir), "packs", StringComparison.OrdinalIgnoreCase))
        {
            // Single-host layout: Data/packs/s9 -> parent Data/packs.
            return string.Equals(parentDir, normalized, StringComparison.OrdinalIgnoreCase) ? null : parentDir;
        }

        // Legacy standalone layout: Data_S9/packs -> ../Data/packs.
        var rootFolder = Path.GetDirectoryName(parentDir);
        if (rootFolder is null)
        {
            return null;
        }

        var sibling = Path.GetFullPath(Path.Combine(rootFolder, "Data", "packs"));
        return string.Equals(sibling, normalized, StringComparison.OrdinalIgnoreCase) ? null : sibling;
    }

    private static CachedPackSet BuildCachedPackSet(string fullPacksDir, string signature)
    {
        var handles = new List<SafeFileHandle>();
        var entries = new Dictionary<string, CachedEntryRecord>(StringComparer.Ordinal);
        var localBlobs = new Dictionary<HpkSha256, LocalBlobRecord>();
        var parsedPacks = new List<(HpkParsedPack Parsed, SafeFileHandle Handle)>();

        try
        {
            if (Directory.Exists(fullPacksDir))
            {
                var packFiles = Directory.GetFiles(fullPacksDir, "*.hpk", SearchOption.TopDirectoryOnly);
                Array.Sort(packFiles, StringComparer.OrdinalIgnoreCase);

                foreach (var packFile in packFiles)
                {
                    var parsed = HpkCodec.ReadPack(packFile, verifyBodyHash: false);
                    var handle = File.OpenHandle(packFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
                    handles.Add(handle);
                    parsedPacks.Add((parsed, handle));

                    if (parsed.Format == HpkFormat.Hpk2)
                    {
                        foreach (var blob in parsed.Blobs)
                        {
                            if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                            {
                                localBlobs.TryAdd(
                                    blob.ContentHash,
                                    new LocalBlobRecord(handle, blob.Offset, blob.CompressedLength, blob.UncompressedLength, blob.Compression));
                            }
                        }
                    }
                }
            }

            Dictionary<HpkSha256, LocalBlobRecord>? siblingBlobs = null;
            var siblingLoaded = false;

            foreach (var (parsed, handle) in parsedPacks)
            {
                foreach (var entry in parsed.Entries)
                {
                    var targetHandle = handle;
                    var offset = entry.Offset;
                    var compressedLength = entry.CompressedLength;
                    var uncompressedLength = entry.UncompressedLength;
                    var compression = entry.Compression;

                    if (parsed.Format == HpkFormat.Hpk2 && entry.Flags.HasFlag(HpkBlobFlags.External))
                    {
                        if (!localBlobs.TryGetValue(entry.ContentHash, out var resolved))
                        {
                            if (!siblingLoaded)
                            {
                                siblingLoaded = true;
                                siblingBlobs = LoadSiblingLocalBlobs(fullPacksDir, handles);
                            }

                            if (siblingBlobs is null || !siblingBlobs.TryGetValue(entry.ContentHash, out resolved))
                            {
                                throw new InvalidDataException(
                                    $"Missing external CAS blob {entry.ContentHash.ToHexString()} referenced by '{entry.OriginalPath}' in '{parsed.FilePath}'.");
                            }
                        }

                        targetHandle = resolved.Handle;
                        offset = resolved.Offset;
                        compressedLength = resolved.CompressedLength;
                        uncompressedLength = resolved.UncompressedLength;
                        compression = resolved.Compression;
                    }

                    entries[entry.LowerPath] = new CachedEntryRecord(
                        targetHandle,
                        offset,
                        compressedLength,
                        uncompressedLength,
                        compression,
                        entry.ContentHash,
                        parsed.Format == HpkFormat.Hpk2,
                        entry.ContentType);
                }
            }

            return new CachedPackSet(signature, handles, entries);
        }
        catch
        {
            foreach (var handle in handles)
            {
                handle.Dispose();
            }

            throw;
        }
    }

    private static Dictionary<HpkSha256, LocalBlobRecord>? LoadSiblingLocalBlobs(
        string fullPacksDir,
        List<SafeFileHandle> handles)
    {
        var siblingDir = TryGetSiblingDataPacksDir(fullPacksDir);
        if (siblingDir is null || !Directory.Exists(siblingDir))
        {
            return null;
        }

        var files = Directory.GetFiles(siblingDir, "*.hpk", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var blobs = new Dictionary<HpkSha256, LocalBlobRecord>();

        foreach (var file in files)
        {
            var parsed = HpkCodec.ReadPack(file, verifyBodyHash: false);
            if (parsed.Format != HpkFormat.Hpk2 || !parsed.Blobs.Any(b => !b.Flags.HasFlag(HpkBlobFlags.External)))
            {
                continue;
            }

            var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
            handles.Add(handle);
            foreach (var blob in parsed.Blobs)
            {
                if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                {
                    blobs.TryAdd(
                        blob.ContentHash,
                        new LocalBlobRecord(handle, blob.Offset, blob.CompressedLength, blob.UncompressedLength, blob.Compression));
                }
            }
        }

        return blobs;
    }

    private static void ReadPackEntries(
        string packPath,
        string packsDir,
        Dictionary<string, (string OrigPath, byte[] Payload, byte ContentCode)> entries)
    {
        var parsed = HpkCodec.ReadPack(packPath, verifyBodyHash: false);
        using var handle = File.OpenHandle(packPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);

        var externalHandles = new List<SafeFileHandle>();
        Dictionary<HpkSha256, LocalBlobRecord>? externalBlobs = null;

        try
        {
            if (parsed.Format == HpkFormat.Hpk2 && parsed.Entries.Any(e => e.Flags.HasFlag(HpkBlobFlags.External)))
            {
                externalBlobs = new Dictionary<HpkSha256, LocalBlobRecord>();
                var candidates = Directory.GetFiles(packsDir, "*.hpk", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var siblingDir = TryGetSiblingDataPacksDir(Path.GetFullPath(packsDir));
                if (siblingDir is not null && Directory.Exists(siblingDir))
                {
                    candidates.AddRange(Directory.GetFiles(siblingDir, "*.hpk", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
                }

                var fullTarget = Path.GetFullPath(packPath);
                foreach (var file in candidates)
                {
                    if (string.Equals(Path.GetFullPath(file), fullTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var other = HpkCodec.ReadPack(file, verifyBodyHash: false);
                    if (other.Format != HpkFormat.Hpk2 || !other.Blobs.Any(b => !b.Flags.HasFlag(HpkBlobFlags.External)))
                    {
                        continue;
                    }

                    var otherHandle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
                    externalHandles.Add(otherHandle);
                    foreach (var blob in other.Blobs)
                    {
                        if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                        {
                            externalBlobs.TryAdd(
                                blob.ContentHash,
                                new LocalBlobRecord(otherHandle, blob.Offset, blob.CompressedLength, blob.UncompressedLength, blob.Compression));
                        }
                    }
                }
            }

            using var decompressor = new Decompressor();
            foreach (var entry in parsed.Entries)
            {
                byte[] payload;
                if (parsed.Format == HpkFormat.Hpk2 && entry.Flags.HasFlag(HpkBlobFlags.External))
                {
                    if (externalBlobs is null || !externalBlobs.TryGetValue(entry.ContentHash, out var ext))
                    {
                        throw new InvalidDataException(
                            $"Missing external CAS blob {entry.ContentHash.ToHexString()} referenced by '{entry.OriginalPath}' in '{packPath}'.");
                    }

                    payload = HpkCodec.ReadLocalBlobPayload(
                        ext.Handle,
                        ext.Offset,
                        ext.CompressedLength,
                        ext.UncompressedLength,
                        ext.Compression,
                        entry.ContentHash,
                        verifyContentHash: true,
                        decompressor: decompressor);
                }
                else
                {
                    payload = HpkCodec.ReadLocalBlobPayload(
                        handle,
                        entry.Offset,
                        entry.CompressedLength,
                        entry.UncompressedLength,
                        entry.Compression,
                        parsed.Format == HpkFormat.Hpk2 ? entry.ContentHash : null,
                        verifyContentHash: parsed.Format == HpkFormat.Hpk2,
                        decompressor: decompressor);
                }

                entries[entry.LowerPath] = (entry.OriginalPath, payload, entry.ContentTypeCode);
            }
        }
        finally
        {
            foreach (var extHandle in externalHandles)
            {
                extHandle.Dispose();
            }
        }
    }

    private static void WriteHpk2Archive(
        string packPath,
        List<(string LowerPath, string OrigPath, byte[] Payload, byte ContentCode)> items)
    {
        var blobs = new List<HpkWriteBlobSpec>();
        var blobIndexByHash = new Dictionary<HpkSha256, int>();
        var writeEntries = new List<HpkWriteEntrySpec>(items.Count);

        using var compressor = HpkCodec.CreateCompressor(HpkCodec.DefaultZstdLevel);
        foreach (var item in items)
        {
            var hash = HpkSha256.Compute(item.Payload);
            if (!blobIndexByHash.TryGetValue(hash, out var blobIndex))
            {
                var contentType = HpkCodec.DecodeContentType(item.ContentCode, item.OrigPath);
                var (stored, compression) = HpkCodec.CompressPayload(
                    item.Payload,
                    item.OrigPath,
                    contentType,
                    HpkCodec.DefaultZstdLevel,
                    compressor);
                blobIndex = blobs.Count;
                blobIndexByHash[hash] = blobIndex;
                blobs.Add(new HpkWriteBlobSpec(hash, stored, item.Payload.LongLength, compression, HpkBlobFlags.None));
            }

            writeEntries.Add(new HpkWriteEntrySpec(item.LowerPath, item.OrigPath, blobIndex, item.ContentCode));
        }

        var tempPath = $"{packPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            HpkCodec.WriteHpk2(tempPath, blobs, writeEntries);
            File.Move(tempPath, packPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception)
                {
                    // Best-effort cleanup of temp archive file.
                }
            }
        }
    }

    private void InvalidatePackCache(string packsDir)
    {
        var fullPacksDir = Path.GetFullPath(packsDir);
        lock (this._packCacheLock)
        {
            if (this._packCache.Remove(fullPacksDir, out var existing))
            {
                existing.Dispose();
            }
        }
    }

    private bool HasPackEntryCached(string packsDir, string relativePath)
    {
        var fullPacksDir = Path.GetFullPath(packsDir);
        var normalized = relativePath.Replace('\\', '/').ToLowerInvariant();
        var signature = ComputePackDirectorySignature(fullPacksDir);

        lock (this._packCacheLock)
        {
            if (this._disposed)
            {
                return false;
            }

            var cached = this.GetOrBuildCachedPackSetLocked(fullPacksDir, signature);
            return TryLookupEntry(cached, normalized, out _);
        }
    }

    private (byte[] Bytes, string ContentType)? TryReadFromPacksCached(string packsDir, string relativeLower)
    {
        var fullPacksDir = Path.GetFullPath(packsDir);
        var normalized = relativeLower.ToLowerInvariant();
        var signature = ComputePackDirectorySignature(fullPacksDir);

        CachedEntryRecord entry;
        bool hasEntry;
        var handleRefAdded = false;

        lock (this._packCacheLock)
        {
            if (this._disposed)
            {
                return null;
            }

            var cached = this.GetOrBuildCachedPackSetLocked(fullPacksDir, signature);
            hasEntry = TryLookupEntry(cached, normalized, out entry);

            if (hasEntry)
            {
                entry.Handle.DangerousAddRef(ref handleRefAdded);
            }
        }

        if (!hasEntry)
        {
            return null;
        }

        Decompressor? decompressor = null;
        try
        {
            if (entry.Compression == HpkCompression.Zstd)
            {
                decompressor = this._decompressorPool.Rent();
            }

            var bytes = HpkCodec.ReadLocalBlobPayload(
                entry.Handle,
                entry.Offset,
                entry.CompressedLength,
                entry.UncompressedLength,
                entry.Compression,
                entry.HasContentHash ? entry.ContentHash : null,
                verifyContentHash: true,
                decompressor: decompressor);

            return (bytes, entry.ContentType);
        }
        finally
        {
            if (decompressor is not null)
            {
                this._decompressorPool.Return(decompressor);
            }

            if (handleRefAdded)
            {
                entry.Handle.DangerousRelease();
            }
        }
    }

    private CachedPackSet GetOrBuildCachedPackSetLocked(string fullPacksDir, string signature)
    {
        if (!this._packCache.TryGetValue(fullPacksDir, out var cached) || !string.Equals(cached.Signature, signature, StringComparison.Ordinal))
        {
            cached?.Dispose();
            cached = BuildCachedPackSet(fullPacksDir, signature);
            this._packCache[fullPacksDir] = cached;
        }

        return cached;
    }

    private static bool TryLookupEntry(CachedPackSet cached, string normalized, out CachedEntryRecord entry)
    {
        if (cached.Entries.TryGetValue(normalized, out entry))
        {
            return true;
        }

        var ext = Path.GetExtension(normalized);
        if (FallbackExtensions.TryGetValue(ext, out var fallback))
        {
            return cached.Entries.TryGetValue(normalized[..^ext.Length] + fallback, out entry);
        }

        return false;
    }

    private static void WriteAtomic(string destinationPath, byte[] bytes)
    {
        var temp = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, destinationPath, overwrite: true);
    }

    private static string? FindFirstExistingDir(params string[] candidates)
    {
        foreach (var dir in candidates)
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                return dir;
            }
        }

        return null;
    }

    internal (string? ServerDataDir, string? WebDataDir) GetResolvedDirectories() => this.ResolveDirectories();

    private (string? ServerDataDir, string? WebDataDir) ResolveDirectories()
    {
        if (this._explicitServerDataDir is not null || this._explicitWebDataDir is not null)
        {
            return (this._explicitServerDataDir, this._explicitWebDataDir);
        }

        string? serverDir = Environment.GetEnvironmentVariable("HNMO_DATA_PATH")
            ?? this._configuration?["HNMO:DataPath"];
        string? webDir = Environment.GetEnvironmentVariable("HNMO_WEB_DATA_PATH")
            ?? this._configuration?["HNMO:WebDataPath"];

        if (this._hostSettings is not null)
        {
            var settings = this._hostSettings.Load();
            var saveDir = Path.GetDirectoryName(this._hostSettings.SettingsFilePath) ?? AppContext.BaseDirectory;
            var rootDir = Path.GetFullPath(Path.Combine(saveDir, ".."));
            var bridgeDir = Directory.Exists(Path.Combine(rootDir, "web"))
                ? Path.Combine(rootDir, "web")
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "web"));

            serverDir ??= Path.GetFullPath(Path.Combine(bridgeDir, settings.DataPath));
            webDir ??= Path.GetFullPath(Path.Combine(bridgeDir, settings.WebRoot, "data"));
        }

        serverDir ??= FindFirstExistingDir(
            Path.Combine(AppContext.BaseDirectory, "Data"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Data")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "Data")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "server", "src", "bin", "Data")));

        webDir ??= FindFirstExistingDir(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "web", "wwwroot", "data")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "client", "web", "public", "data")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "client", "web", "public", "data")));

        if (this._isSeasonNine)
        {
            // Season 9 reads Data/s9 -> Data/packs/s9 -> base Data/packs and writes exclusively to Data/s9 and Data/packs/s9.
            return (string.IsNullOrWhiteSpace(serverDir) ? null : ResolveSeasonNineLooseDir(serverDir), null);
        }

        return (serverDir, webDir);
    }

    private string? TryResolveDataFilePath(string relativePath)
    {
        var parts = SanitizePathParts(relativePath);
        if (parts is null || parts.Length == 0)
        {
            return null;
        }

        var (serverDir, webDir) = this.ResolveDirectories();

        // Check this season's update-safe overlay FIRST so reopening a map after a restart loads prior edits.
        var overlayBase = !string.IsNullOrWhiteSpace(serverDir) ? serverDir : webDir;
        if (!string.IsNullOrWhiteSpace(overlayBase))
        {
            var overlayRoot = ResolveOverlayRoot(overlayBase, this._isSeasonNine, this._season);
            if (Directory.Exists(overlayRoot) && TryResolveLooseFile(overlayRoot, parts) is { } overlayPath)
            {
                return overlayPath;
            }
        }

        foreach (var root in new[] { webDir, serverDir })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            if (TryResolveLooseFile(root, parts) is { } filePath)
            {
                return filePath;
            }
        }

        return null;
    }

    private IReadOnlyList<string> WriteWorldFileToRoots(int folder, string fileName, byte[] bytes, string? seasonOverride = null)
    {
        var relDir = $"World{folder}";
        var written = new List<string>();
        var (serverDir, webDir) = this.ResolveDirectories();

        foreach (var root in new[] { webDir, serverDir })
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            try
            {
                var targetDir = Path.Combine(root, relDir);
                Directory.CreateDirectory(targetDir);
                var targetFile = Path.Combine(targetDir, fileName);
                WriteAtomic(targetFile, bytes);
                written.Add(targetFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this._logger?.LogWarning(ex, "Could not write world editor file {FileName} under {Root}", fileName, root);
            }
        }

        // Mirror loose edits into the update-safe per-season overlay so "Save all" reaches the web game immediately.
        var overlayBase = !string.IsNullOrWhiteSpace(serverDir) ? serverDir : webDir;
        if (!string.IsNullOrWhiteSpace(overlayBase))
        {
            try
            {
                var overlayDir = Path.Combine(ResolveOverlayRoot(overlayBase, this._isSeasonNine, seasonOverride), $"world{folder}");
                Directory.CreateDirectory(overlayDir);
                var overlayFile = Path.Combine(overlayDir, fileName.ToLowerInvariant());
                WriteAtomic(overlayFile, bytes);
                written.Add(overlayFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this._logger?.LogWarning(ex, "Could not mirror world editor file {FileName} into live overlay", fileName);
            }
        }

        return written;
    }

    private readonly record struct LocalBlobRecord(
        SafeFileHandle Handle,
        long Offset,
        long CompressedLength,
        long UncompressedLength,
        HpkCompression Compression);

    private readonly record struct CachedEntryRecord(
        SafeFileHandle Handle,
        long Offset,
        long CompressedLength,
        long UncompressedLength,
        HpkCompression Compression,
        HpkSha256 ContentHash,
        bool HasContentHash,
        string ContentType);

    private sealed class CachedPackSet(
        string signature,
        List<SafeFileHandle> handles,
        Dictionary<string, CachedEntryRecord> entries) : IDisposable
    {
        public string Signature { get; } = signature;

        public Dictionary<string, CachedEntryRecord> Entries { get; } = entries;

        public void Dispose()
        {
            foreach (var handle in handles)
            {
                handle.Dispose();
            }
        }
    }
}
