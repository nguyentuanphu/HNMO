// <copyright file="SimpleModulusKeySerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.SimpleModulus;

using System.Buffers.Binary;
using System.IO;

/// <summary>
/// Serializes and parses SimpleModulus single-key <c>.dat</c> binary files (magic <c>0x12 0x11</c>).
/// Mask bytes are supplied at runtime via <see cref="ProtocolKeyStore"/> or an explicit parameter (spec Q6).
/// </summary>
public static class SimpleModulusKeySerializer
{
    private const byte Magic0 = 0x12;
    private const byte Magic1 = 0x11;
    private const int MaxKeyWords = 16;

    /// <summary>Serializes <paramref name="keyWords"/> using the runtime-configured file mask.</summary>
    /// <param name="destination">Output stream.</param>
    /// <param name="keyWords">Key words ordered <c>[Modulus[0..K-1], Crypt[0..K-1], Xor[0..K-1]]</c>.</param>
    public static void Serialize(Stream destination, uint[] keyWords)
        => Serialize(destination, keyWords, ProtocolKeyStore.GetRequired().FileKeyMask);

    /// <summary>Serializes <paramref name="keyWords"/> using an explicit XOR mask.</summary>
    /// <param name="destination">Output stream.</param>
    /// <param name="keyWords">Key words ordered <c>[Modulus[0..K-1], Crypt[0..K-1], Xor[0..K-1]]</c>.</param>
    /// <param name="fileKeyMask">XOR mask array containing at least <c>keyWords.Length / 3</c> elements.</param>
    public static void Serialize(Stream destination, uint[] keyWords, ReadOnlySpan<uint> fileKeyMask)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(keyWords);

        if (keyWords.Length == 0 || keyWords.Length % 3 != 0)
        {
            throw new ArgumentException("Key word array length must be a positive multiple of 3.", nameof(keyWords));
        }

        var wordCount = keyWords.Length / 3;
        if (wordCount > MaxKeyWords)
        {
            throw new ArgumentOutOfRangeException(nameof(keyWords), wordCount, $"Key word count cannot exceed {MaxKeyWords}.");
        }

        if (fileKeyMask.Length < wordCount)
        {
            throw new ArgumentException($"File key mask must contain at least {wordCount} words.", nameof(fileKeyMask));
        }

        Span<byte> header = stackalloc byte[6];
        header[0] = Magic0;
        header[1] = Magic1;
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(2, 4), (uint)(keyWords.Length * 4));
        destination.Write(header);

        Span<byte> wordBytes = stackalloc byte[4];
        for (var section = 0; section < 3; section++)
        {
            var baseOffset = section * wordCount;
            for (var i = 0; i < wordCount; i++)
            {
                var masked = keyWords[baseOffset + i] ^ fileKeyMask[i];
                BinaryPrimitives.WriteUInt32LittleEndian(wordBytes, masked);
                destination.Write(wordBytes);
            }
        }
    }

    /// <summary>Serializes a <see cref="SimpleModulusKeys"/> instance using the runtime file mask.</summary>
    /// <param name="destination">Output stream.</param>
    /// <param name="modulusKey">Modulus words.</param>
    /// <param name="cryptKey">Encryption or decryption words.</param>
    /// <param name="xorKey">XOR words.</param>
    public static void Serialize(Stream destination, uint[] modulusKey, uint[] cryptKey, uint[] xorKey)
    {
        ArgumentNullException.ThrowIfNull(modulusKey);
        ArgumentNullException.ThrowIfNull(cryptKey);
        ArgumentNullException.ThrowIfNull(xorKey);
        if (modulusKey.Length != cryptKey.Length || modulusKey.Length != xorKey.Length)
        {
            throw new ArgumentException("All key sections must have equal length.");
        }

        var combined = new uint[modulusKey.Length * 3];
        Array.Copy(modulusKey, 0, combined, 0, modulusKey.Length);
        Array.Copy(cryptKey, 0, combined, modulusKey.Length, cryptKey.Length);
        Array.Copy(xorKey, 0, combined, modulusKey.Length * 2, xorKey.Length);
        Serialize(destination, combined);
    }

    /// <summary>Attempts to deserialize a single-key <c>.dat</c> stream using the runtime file mask.</summary>
    /// <param name="source">Input stream.</param>
    /// <param name="keys">Outputs the unmasked word array <c>[Modulus, Crypt, Xor]</c> when successful.</param>
    /// <returns><see langword="true"/> when the stream matches the format; otherwise <see langword="false"/>.</returns>
    public static bool TryDeserialize(Stream source, out uint[]? keys)
        => TryDeserialize(source, ProtocolKeyStore.GetRequired().FileKeyMask, out keys);

    /// <summary>Attempts to deserialize a single-key <c>.dat</c> stream using an explicit XOR mask.</summary>
    /// <param name="source">Input stream.</param>
    /// <param name="fileKeyMask">XOR mask words.</param>
    /// <param name="keys">Outputs the unmasked word array <c>[Modulus, Crypt, Xor]</c> when successful.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryDeserialize(Stream source, ReadOnlySpan<uint> fileKeyMask, out uint[]? keys)
    {
        ArgumentNullException.ThrowIfNull(source);
        keys = null;

        Span<byte> magic = stackalloc byte[2];
        if (!TryReadExact(source, magic) || magic[0] != Magic0 || magic[1] != Magic1)
        {
            return false;
        }

        if (source.CanSeek && source.Length - source.Position < 4)
        {
            return false;
        }

        Span<byte> lengthBytes = stackalloc byte[4];
        if (!TryReadExact(source, lengthBytes))
        {
            return false;
        }

        var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(lengthBytes);
        if (declaredLength == 0 || declaredLength % 12 != 0)
        {
            return false;
        }

        var wordCount = (int)(declaredLength / 12);
        if (wordCount is < 1 or > MaxKeyWords || fileKeyMask.Length < wordCount)
        {
            return false;
        }

        if (source.CanSeek && declaredLength > source.Length - source.Position)
        {
            return false;
        }

        var buffer = new byte[declaredLength];
        if (!TryReadExact(source, buffer))
        {
            return false;
        }

        var totalWords = wordCount * 3;
        var result = new uint[totalWords];
        for (var section = 0; section < 3; section++)
        {
            var wordBase = section * wordCount;
            for (var i = 0; i < wordCount; i++)
            {
                var byteOffset = (wordBase + i) * 4;
                var masked = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(byteOffset, 4));
                result[wordBase + i] = masked ^ fileKeyMask[i];
            }
        }

        keys = result;
        return true;
    }

    private static bool TryReadExact(Stream stream, Span<byte> destination)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = stream.Read(destination[total..]);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }
}
