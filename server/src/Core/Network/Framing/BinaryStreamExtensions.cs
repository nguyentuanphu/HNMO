// <copyright file="BinaryStreamExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers.Binary;
using System.IO;

/// <summary>
/// Binary stream reading helpers.
/// </summary>
public static class StreamExtensions
{
    /// <summary>
    /// Reads a 4-byte little-endian unsigned integer from <paramref name="stream"/>.
    /// Throws <see cref="EndOfStreamException"/> if fewer than 4 bytes remain.
    /// </summary>
    /// <param name="stream">Input stream.</param>
    /// <returns>Decoded 32-bit unsigned integer.</returns>
    public static uint ReadInteger(this Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Span<byte> buffer = stackalloc byte[4];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadUInt32LittleEndian(buffer);
    }
}
