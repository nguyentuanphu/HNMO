// <copyright file="ClientPacks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

/// <summary>
/// The data packs of an installed game: <c>Data/hnmo*.pak</c> and the one signed manifest which names all of them.
/// The same names and rules as <c>HnmoPak.cpp</c> (game) and <c>pack-client-data.py</c> (packer).
/// </summary>
public static class ClientPacks
{
    /// <summary>The file which names every pack with its size and hash.</summary>
    public const string ManifestName = "hnmo.pak.manifest.json";

    /// <summary>The detached signature of <see cref="ManifestName"/>.</summary>
    public const string SignatureName = "hnmo.pak.manifest.json.sig";

    private const int HeaderSize = 24;
    private const int MaxParallelHashes = 4;
    private const int HashBufferSize = 1024 * 1024;

    private static readonly string[] PackNames =
    [
        "hnmo.pak",
        "hnmo-monster.pak",
        "hnmo-character.pak",
        "hnmo-map.pak",
        "hnmo-sound.pak",
        "hnmo-season9.pak",
    ];

    /// <summary>Gets the file names of all packs, in the order of the manifest.</summary>
    public static IReadOnlyList<string> Names => PackNames;

    /// <summary>
    /// Reads the manifest, whose signature the caller has checked. It must name exactly the known packs: the manifest of
    /// 1.0.9 and older, which describes one pack only, is refused.
    /// </summary>
    /// <param name="manifestBytes">The content of <see cref="ManifestName"/>.</param>
    /// <returns>The packs, or <c>null</c> if the manifest is not valid.</returns>
    public static IReadOnlyList<ClientPack>? TryParseManifest(byte[] manifestBytes)
    {
        ArgumentNullException.ThrowIfNull(manifestBytes);
        try
        {
            using var document = JsonDocument.Parse(manifestBytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("schemaVersion", out var schema)
                || schema.ValueKind != JsonValueKind.Number
                || !schema.TryGetInt32(out var schemaVersion)
                || schemaVersion != 1
                || TextOf(root, "format") != "HNMOPAK1"
                || !root.TryGetProperty("packs", out var packs)
                || packs.ValueKind != JsonValueKind.Array
                || packs.GetArrayLength() != PackNames.Length)
            {
                return null;
            }

            var result = new List<ClientPack>(PackNames.Length);
            foreach (var line in packs.EnumerateArray())
            {
                if (line.ValueKind != JsonValueKind.Object
                    || TextOf(line, "name") is not { } name
                    || name != PackNames[result.Count]
                    || TextOf(line, "sha256") is not { } sha256
                    || !IsSha256(sha256)
                    || TextOf(line, "indexSha256") is not { } indexSha256
                    || !IsSha256(indexSha256)
                    || NumberOf(line, "size") is not { } size
                    || NumberOf(line, "indexOffset") is not { } indexOffset
                    || NumberOf(line, "entryCount") is not { } entryCount
                    || entryCount is < 0 or > uint.MaxValue
                    || indexOffset < HeaderSize
                    || size < indexOffset)
                {
                    return null;
                }

                result.Add(new ClientPack(name, size, sha256, (uint)entryCount, indexOffset, indexSha256));
            }

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Compares size, header and index of a pack with the manifest, without reading the whole pack.</summary>
    /// <param name="path">The pack.</param>
    /// <param name="pack">Its line of the manifest.</param>
    /// <returns>What doesn't match, or <c>null</c>.</returns>
    public static string? FindQuickMismatch(string path, ClientPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, HashBufferSize);
        if (stream.Length != pack.Size)
        {
            return "size mismatch";
        }

        Span<byte> header = stackalloc byte[HeaderSize];
        if (stream.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) != HeaderSize
            || !header[..8].SequenceEqual("HNMOPAK1"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) != 1
            || BinaryPrimitives.ReadUInt32LittleEndian(header[12..]) != pack.EntryCount
            || BinaryPrimitives.ReadUInt64LittleEndian(header[16..]) != (ulong)pack.IndexOffset)
        {
            return "header mismatch";
        }

        stream.Position = pack.IndexOffset;
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), pack.IndexSha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : "index checksum mismatch";
    }

    /// <summary>
    /// Reads the files and returns their hashes, a few files at the same time and the largest first: the packs are nearly all
    /// of the game, and one after the other they would take as long as the single pack did.
    /// </summary>
    /// <param name="paths">The files.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result of each path.</returns>
    public static IReadOnlyDictionary<string, ClientFileHash> HashFiles(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var results = new ConcurrentDictionary<string, ClientFileHash>(StringComparer.Ordinal);
        var largestFirst = paths.Distinct(StringComparer.Ordinal).OrderByDescending(SizeOf).ToList();
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, MaxParallelHashes),
            CancellationToken = cancellationToken,
        };
        Parallel.ForEach(
            Partitioner.Create(largestFirst, EnumerablePartitionerOptions.NoBuffering),
            options,
            path => results[path] = HashFile(path, cancellationToken));
        return results;
    }

    private static ClientFileHash HashFile(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[HashBufferSize];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }

            return new ClientFileHash(Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ClientFileHash(null, exception);
        }
    }

    private static long SizeOf(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string? TextOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? NumberOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static bool IsSha256(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigit);
}
