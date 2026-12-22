// <copyright file="GuidV7.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Buffers.Binary;
using System.Security.Cryptography;

/// <summary>Creates identifiers which start with the time.</summary>
/// <remarks>
/// They have the version 7, but not the layout of its standard: the lowest byte of the time comes first, its lowest 16 bits
/// are missing, and the variant is random. So they aren't sorted by their time.
/// </remarks>
public static class GuidV7
{
    private const int LostBytes = 2;
    private const int TimeBytes = sizeof(long) - LostBytes;
    private const int Size = 16;

    /// <summary>Creates an identifier with the current time.</summary>
    /// <returns>The identifier.</returns>
    public static Guid NewGuid() => NewGuid(DateTimeOffset.UtcNow);

    /// <summary>Creates an identifier.</summary>
    /// <param name="timestamp">The time.</param>
    /// <returns>The identifier.</returns>
    public static Guid NewGuid(DateTimeOffset timestamp)
    {
        Span<byte> buffer = stackalloc byte[LostBytes + Size];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, timestamp.ToUnixTimeMilliseconds());
        var identifier = buffer[LostBytes..];
        RandomNumberGenerator.Fill(identifier[TimeBytes..]);
        identifier[TimeBytes] = (byte)((identifier[TimeBytes] & 0x0F) | 0x70);
        return new Guid(identifier, bigEndian: true);
    }
}
