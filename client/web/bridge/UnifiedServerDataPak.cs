// <copyright file="UnifiedServerDataPak.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ZstdSharp;

namespace HNMO.Web;

/// <summary>Summary metrics produced when packing <c>Data/</c> and <c>Data_S9/</c> into a unified <c>app/data.pak</c>.</summary>
internal sealed record UnifiedDataPakBuildResult(
    string OutputPath,
    int EntryCount,
    int UniqueBlobCount,
    long RawTotalBytes,
    long DedupSavedBytes,
    long PakSizeBytes);

/// <summary>
/// Packs both <c>Data/</c> (layer 0) and <c>Data_S9/</c> (layer 1) into a single <c>app/data.pak</c>
/// with SHA-256 content-hash deduplication and Zstd compression while keeping S6.3 and S9 layers isolated.
/// </summary>
internal sealed class UnifiedServerDataPak : IDisposable
{
    public const int LayerBase = 0;
    public const int LayerS9 = 1;
    private const uint FormatVersion = 1;
    private const byte FlagZstdCompressed = 1;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("HNMOPAK2");

    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "thumbs.db", "desktop.ini", "descript.ion", ".ds_store",
    };

    private static readonly string[] ExcludedExtensions =
    [
        ".psd", ".attbak", ".bak", ".tmp", ".xcf", ".pdn", ".orig",
    ];

    private readonly FileStream _stream;
    private readonly Dictionary<(int Layer, string NormalizedPath), PakIndexEntry> _entries;

    private UnifiedServerDataPak(FileStream stream, Dictionary<(int Layer, string NormalizedPath), PakIndexEntry> entries)
    {
        this._stream = stream;
        this._entries = entries;
    }

    private sealed record PakIndexEntry(
        int Layer,
        byte Flags,
        string NormalizedPath,
        long Offset,
        long CompressedSize,
        long RawSize,
        byte[] Sha256);

    public int EntryCount => this._entries.Count;

    /// <summary>Packs <paramref name="baseDataDir"/> (layer 0) and optional <paramref name="s9DataDir"/> (layer 1) into <paramref name="outputPakPath"/>.</summary>
    public static UnifiedDataPakBuildResult Pack(
        string baseDataDir,
        string? s9DataDir,
        string outputPakPath)
    {
        if (string.IsNullOrWhiteSpace(baseDataDir) || !Directory.Exists(baseDataDir))
        {
            throw new DirectoryNotFoundException($"Base Data directory not found: '{baseDataDir}'.");
        }

        string fullOut = Path.GetFullPath(outputPakPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOut)!);

        var candidates = new List<(int Layer, string RelPath, string FullPath)>();
        CollectFiles(baseDataDir, LayerBase, candidates);
        if (!string.IsNullOrWhiteSpace(s9DataDir) && Directory.Exists(s9DataDir))
        {
            CollectFiles(s9DataDir, LayerS9, candidates);
        }

        candidates.Sort((a, b) =>
        {
            int cmp = a.Layer.CompareTo(b.Layer);
            return cmp != 0 ? cmp : string.Compare(a.RelPath, b.RelPath, StringComparison.Ordinal);
        });

        var seenBlobs = new Dictionary<string, (long Offset, long CompSize, long RawSize, byte Flags)>(StringComparer.Ordinal);
        var indexEntries = new List<PakIndexEntry>(candidates.Count);
        long rawTotalBytes = 0;
        long dedupSavedBytes = 0;

        using var compressor = new Compressor(3);
        using var fs = new FileStream(fullOut, FileMode.Create, FileAccess.Write, FileShare.None);

        // Header: Magic(8) + Version(4) + EntryCount(4) + IndexOffset(8) = 24 bytes.
        fs.Write(new byte[24]);

        foreach (var (layer, relPath, fullPath) in candidates)
        {
            byte[] raw = File.ReadAllBytes(fullPath);
            rawTotalBytes += raw.Length;
            byte[] sha = SHA256.HashData(raw);
            string shaKey = Convert.ToHexString(sha);

            long offset;
            long compSize;
            long rawSize = raw.Length;
            byte flags;

            if (seenBlobs.TryGetValue(shaKey, out var cached))
            {
                offset = cached.Offset;
                compSize = cached.CompSize;
                flags = cached.Flags;
                dedupSavedBytes += raw.Length;
            }
            else
            {
                byte[] compressed = compressor.Wrap(raw).ToArray();
                byte[] payload;
                if (compressed.Length < raw.Length)
                {
                    payload = compressed;
                    flags = FlagZstdCompressed;
                }
                else
                {
                    payload = raw;
                    flags = 0;
                }

                offset = fs.Position;
                fs.Write(payload, 0, payload.Length);
                compSize = payload.Length;
                seenBlobs[shaKey] = (offset, compSize, rawSize, flags);
            }

            indexEntries.Add(new PakIndexEntry(layer, flags, relPath, offset, compSize, rawSize, sha));
        }

        long indexOffset = fs.Position;
        using var indexMs = new MemoryStream();
        Span<byte> entryHeader = stackalloc byte[60];
        foreach (var entry in indexEntries)
        {
            byte[] pathBytes = Encoding.UTF8.GetBytes(entry.NormalizedPath);
            entryHeader[0] = (byte)entry.Layer;
            entryHeader[1] = entry.Flags;
            BinaryPrimitives.WriteUInt16LittleEndian(entryHeader.Slice(2, 2), (ushort)pathBytes.Length);
            BinaryPrimitives.WriteInt64LittleEndian(entryHeader.Slice(4, 8), entry.Offset);
            BinaryPrimitives.WriteInt64LittleEndian(entryHeader.Slice(12, 8), entry.CompressedSize);
            BinaryPrimitives.WriteInt64LittleEndian(entryHeader.Slice(20, 8), entry.RawSize);
            entry.Sha256.CopyTo(entryHeader.Slice(28, 32));
            indexMs.Write(entryHeader);
            indexMs.Write(pathBytes);
        }

        byte[] indexBytes = indexMs.ToArray();
        fs.Write(indexBytes, 0, indexBytes.Length);

        Span<byte> header = stackalloc byte[24];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(8, 4), FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(12, 4), (uint)indexEntries.Count);
        BinaryPrimitives.WriteInt64LittleEndian(header.Slice(16, 8), indexOffset);
        fs.Seek(0, SeekOrigin.Begin);
        fs.Write(header);
        fs.Flush();

        return new UnifiedDataPakBuildResult(
            fullOut,
            indexEntries.Count,
            seenBlobs.Count,
            rawTotalBytes,
            dedupSavedBytes,
            fs.Length);
    }

    /// <summary>Opens an existing <c>data.pak</c> archive for layer-isolated reads.</summary>
    public static UnifiedServerDataPak Open(string pakPath)
    {
        var fs = new FileStream(pakPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Span<byte> header = stackalloc byte[24];
            if (fs.Read(header) != 24 || !header.Slice(0, 8).SequenceEqual(Magic))
            {
                throw new InvalidDataException("Invalid data.pak header magic.");
            }

            uint version = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(8, 4));
            if (version != FormatVersion)
            {
                throw new InvalidDataException($"Unsupported data.pak version {version}.");
            }

            uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(12, 4));
            long indexOffset = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(16, 8));
            if (indexOffset < 24 || indexOffset > fs.Length)
            {
                throw new InvalidDataException("Invalid data.pak index offset.");
            }

            fs.Seek(indexOffset, SeekOrigin.Begin);
            var entries = new Dictionary<(int Layer, string NormalizedPath), PakIndexEntry>((int)entryCount);
            Span<byte> entryHeader = stackalloc byte[60];
            for (uint i = 0; i < entryCount; i++)
            {
                if (fs.Read(entryHeader) != 60)
                {
                    throw new InvalidDataException("Truncated data.pak index entry.");
                }

                int layer = entryHeader[0];
                byte flags = entryHeader[1];
                ushort pathLen = BinaryPrimitives.ReadUInt16LittleEndian(entryHeader.Slice(2, 2));
                long offset = BinaryPrimitives.ReadInt64LittleEndian(entryHeader.Slice(4, 8));
                long compSize = BinaryPrimitives.ReadInt64LittleEndian(entryHeader.Slice(12, 8));
                long rawSize = BinaryPrimitives.ReadInt64LittleEndian(entryHeader.Slice(20, 8));
                byte[] sha = entryHeader.Slice(28, 32).ToArray();

                byte[] pathBytes = new byte[pathLen];
                if (fs.Read(pathBytes) != pathLen)
                {
                    throw new InvalidDataException("Truncated data.pak entry path.");
                }

                string normPath = Encoding.UTF8.GetString(pathBytes);
                entries[(layer, normPath)] = new PakIndexEntry(layer, flags, normPath, offset, compSize, rawSize, sha);
            }

            return new UnifiedServerDataPak(fs, entries);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    public bool Contains(int layer, string relativePath)
        => this._entries.ContainsKey((layer, NormalizePath(relativePath)));

    public byte[]? TryReadFile(int layer, string relativePath)
    {
        if (!this._entries.TryGetValue((layer, NormalizePath(relativePath)), out var entry))
        {
            return null;
        }

        byte[] stored = new byte[entry.CompressedSize];
        this._stream.Seek(entry.Offset, SeekOrigin.Begin);
        this._stream.ReadExactly(stored);

        if ((entry.Flags & FlagZstdCompressed) != 0)
        {
            using var decompressor = new Decompressor();
            return decompressor.Unwrap(stored).ToArray();
        }

        return stored;
    }

    public bool VerifyIntegrity()
    {
        try
        {
            foreach (var entry in this._entries.Values)
            {
                byte[]? raw = this.TryReadFile(entry.Layer, entry.NormalizedPath);
                if (raw is null || raw.Length != entry.RawSize)
                {
                    return false;
                }

                if (!SHA256.HashData(raw).AsSpan().SequenceEqual(entry.Sha256))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is ZstdException or InvalidDataException)
        {
            return false;
        }
    }

    public void Dispose() => this._stream.Dispose();

    private static string NormalizePath(string relativePath)
        => relativePath.Replace('\\', '/').TrimStart('/').ToLowerInvariant();

    private static void CollectFiles(string rootDir, int layer, List<(int Layer, string RelPath, string FullPath)> output)
    {
        string fullRoot = Path.GetFullPath(rootDir);
        foreach (string file in Directory.EnumerateFiles(fullRoot, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
            string lower = rel.ToLowerInvariant();
            string name = Path.GetFileName(lower);
            if (ExcludedFileNames.Contains(name))
            {
                continue;
            }

            bool skipExt = false;
            foreach (string ext in ExcludedExtensions)
            {
                if (name.EndsWith(ext, StringComparison.Ordinal))
                {
                    skipExt = true;
                    break;
                }
            }

            if (skipExt)
            {
                continue;
            }

            output.Add((layer, lower, file));
        }
    }
}
