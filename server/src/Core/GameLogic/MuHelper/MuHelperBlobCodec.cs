// <copyright file="MuHelperBlobCodec.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Buffers.Binary;

/// <summary>
/// Versioned, length-checked encoder/decoder for saved MU Helper configuration blobs.
/// Wire envelope: <c>magic (2 bytes: 'H','M') | version (1 byte: 1) | payloadLength (2 bytes LE) | payload</c>.
/// </summary>
public static class MuHelperBlobCodec
{
    /// <summary>Current envelope format version.</summary>
    public const byte CurrentVersion = 1;

    /// <summary>Maximum allowed payload size in bytes.</summary>
    public const int MaxPayloadBytes = 512;

    private const int HeaderBytes = 5;
    private const byte Magic0 = (byte)'H';
    private const byte Magic1 = (byte)'M';

    /// <summary>Encodes a MU Helper configuration payload into a versioned envelope.</summary>
    /// <param name="payload">Raw configuration bytes (must be &lt;= <see cref="MaxPayloadBytes"/>).</param>
    /// <returns>The encoded envelope bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="payload"/> exceeds <see cref="MaxPayloadBytes"/>.</exception>
    public static byte[] Encode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayloadBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, $"Payload exceeds {MaxPayloadBytes} bytes.");
        }

        var buffer = new byte[HeaderBytes + payload.Length];
        buffer[0] = Magic0;
        buffer[1] = Magic1;
        buffer[2] = CurrentVersion;
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(3, 2), (ushort)payload.Length);
        payload.CopyTo(buffer.AsSpan(HeaderBytes));
        return buffer;
    }

    /// <summary>Attempts to decode a versioned MU Helper configuration envelope.</summary>
    /// <param name="envelope">Encoded envelope bytes.</param>
    /// <param name="payload">Decoded payload bytes when returning <c>true</c>.</param>
    /// <returns><c>true</c> if valid; <c>false</c> if truncated, corrupted, oversized, or unsupported version.</returns>
    public static bool TryDecode(ReadOnlySpan<byte> envelope, out byte[] payload)
    {
        payload = [];
        if (envelope.Length < HeaderBytes
            || envelope[0] != Magic0
            || envelope[1] != Magic1
            || envelope[2] != CurrentVersion)
        {
            return false;
        }

        var length = BinaryPrimitives.ReadUInt16LittleEndian(envelope.Slice(3, 2));
        if (length > MaxPayloadBytes || envelope.Length < HeaderBytes + length)
        {
            return false;
        }

        payload = envelope.Slice(HeaderBytes, length).ToArray();
        return true;
    }
}
