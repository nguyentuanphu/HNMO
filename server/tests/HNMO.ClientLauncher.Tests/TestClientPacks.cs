// <copyright file="TestClientPacks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Small data packs with the manifest which names them, as <c>pack-client-data.py</c> writes them.
/// </summary>
internal static class TestClientPacks
{
    /// <summary>Gets the packs beside <c>hnmo.pak</c>, which tests of a single pack leave as they are.</summary>
    public static IReadOnlyDictionary<string, byte[]> Others { get; } =
        ClientPacks.Names.Skip(1).ToDictionary(name => name, name => BuildPack(Encoding.UTF8.GetBytes("content of " + name)));

    /// <summary>Builds a pack.</summary>
    /// <param name="payload">What it holds.</param>
    /// <returns>The file.</returns>
    public static byte[] BuildPack(byte[] payload)
    {
        var index = "INDEX-RECORD-BYTES"u8;
        var pack = new byte[24 + payload.Length + index.Length];
        "HNMOPAK1"u8.CopyTo(pack);
        BinaryPrimitives.WriteUInt32LittleEndian(pack.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(pack.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(pack.AsSpan(16), (ulong)(24 + payload.Length));
        payload.CopyTo(pack, 24);
        index.CopyTo(pack.AsSpan(24 + payload.Length));
        return pack;
    }

    /// <summary>Builds the manifest of a release with this <c>hnmo.pak</c> and <see cref="Others"/>.</summary>
    /// <param name="firstPack">The content of <c>hnmo.pak</c>.</param>
    /// <returns>The manifest.</returns>
    public static byte[] BuildManifest(byte[] firstPack) =>
        BuildManifest(new Dictionary<string, byte[]>(Others) { [ClientPacks.Names[0]] = firstPack });

    /// <summary>Builds the manifest of a release.</summary>
    /// <param name="packs">All packs by name.</param>
    /// <returns>The manifest.</returns>
    public static byte[] BuildManifest(IReadOnlyDictionary<string, byte[]> packs)
    {
        var lines = ClientPacks.Names.Select(name =>
        {
            var pack = packs[name];
            var indexOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(pack.AsSpan(16));
            return new
            {
                name,
                size = pack.LongLength,
                sha256 = Sha256(pack),
                entryCount = BinaryPrimitives.ReadUInt32LittleEndian(pack.AsSpan(12)),
                indexOffset,
                indexSha256 = Sha256(pack[(int)indexOffset..]),
            };
        }).ToArray();

        // The fields beside the list are what the launchers of 1.0.9 read.
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            format = "HNMOPAK1",
            lines[0].entryCount,
            lines[0].indexOffset,
            lines[0].indexSha256,
            pakSize = lines[0].size,
            packs = lines,
        });
    }

    /// <summary>Writes <see cref="Others"/> into a client.</summary>
    /// <param name="clientDir">The folder of the client.</param>
    public static void WriteOthers(string clientDir) => Write(clientDir, Others);

    /// <summary>Writes packs into a client.</summary>
    /// <param name="clientDir">The folder of the client.</param>
    /// <param name="packs">The packs by name.</param>
    public static void Write(string clientDir, IReadOnlyDictionary<string, byte[]> packs)
    {
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        foreach (var (name, content) in packs)
        {
            File.WriteAllBytes(Path.Combine(clientDir, "Data", name), content);
        }
    }

    private static string Sha256(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
}
