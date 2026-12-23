// <copyright file="ClientVersionResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Buffers.Binary;
using System.Collections.Concurrent;
using HNMO.Core.PlugIns;

/// <summary>Knows which version of the client sends which five bytes when it logs in.</summary>
public static class ClientVersionResolver
{
    private const int Length = 5;

    private static readonly ConcurrentDictionary<long, ClientVersion> Versions = new();
    private static readonly ConcurrentDictionary<ClientVersion, byte[]> Bytes = new();

    /// <summary>Gets or sets the version of clients which send unknown bytes.</summary>
    public static ClientVersion DefaultVersion { get; set; } = new(6, 3, ClientLanguage.English);

    /// <summary>Makes a version known.</summary>
    /// <param name="versionBytes">The bytes. The first ones of each version are those which the server sends itself.</param>
    /// <param name="clientVersion">The version.</param>
    public static void Register(Span<byte> versionBytes, ClientVersion clientVersion)
    {
        Versions[GetKey(versionBytes)] = clientVersion;
        Bytes.TryAdd(clientVersion, versionBytes.ToArray());
    }

    /// <summary>Gets the bytes of a version.</summary>
    /// <param name="version">The version.</param>
    /// <returns>The bytes. Unconfirmed: none, if the version isn't known.</returns>
    public static byte[] Resolve(ClientVersion version) => Bytes.TryGetValue(version, out var result) ? [.. result] : [];

    /// <summary>Gets the version which belongs to bytes.</summary>
    /// <param name="version">The bytes.</param>
    /// <returns>The version; <see cref="DefaultVersion"/> for less than five bytes or unknown ones.</returns>
    public static ClientVersion Resolve(Span<byte> version)
        => version.Length >= Length && Versions.TryGetValue(GetKey(version), out var result) ? result : DefaultVersion;

    private static long GetKey(ReadOnlySpan<byte> version)
        => version.Length < Length ? 0 : (BinaryPrimitives.ReadUInt32LittleEndian(version) * 0x100L) + version[4];
}
