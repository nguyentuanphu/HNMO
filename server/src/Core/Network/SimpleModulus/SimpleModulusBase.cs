// <copyright file="SimpleModulusBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.SimpleModulus;

using System.Buffers.Binary;

/// <summary>
/// Shared constants, validation, and 18-bit packing helpers for SimpleModulus (<c>Variant.New</c>).
/// <c>Variant.Old</c> (0.75) is retired in Core v1 per spec Q6.
/// </summary>
public abstract class PipelinedSimpleModulusBase : PacketPipeReaderBase
{
    /// <summary>XOR constant applied when encoding/decoding block size in the trailer.</summary>
    public const byte BlockSizeXorKey = 0x3D;

    /// <summary>XOR constant applied when computing block checksums in the trailer.</summary>
    public const byte BlockCheckSumXorKey = 0xF8;

    /// <summary>Bit width per packed encrypted word.</summary>
    protected const int BitsPerValue = 18;

    /// <summary>Plaintext bytes per <c>Variant.New</c> block.</summary>
    protected const int DecryptedBlockSize = 8;

    /// <summary>Encrypted wire bytes per <c>Variant.New</c> block.</summary>
    protected const int EncryptedBlockSize = 11;

    /// <summary>Number of 16-bit words per <c>Variant.New</c> block.</summary>
    protected const int WordsPerBlock = 4;

    /// <summary>Initializes a new instance of the <see cref="PipelinedSimpleModulusBase"/> class.</summary>
    /// <param name="keys">4-word SimpleModulus key set.</param>
    /// <param name="counter">Optional packet counter (<c>0..255</c>).</param>
    protected PipelinedSimpleModulusBase(SimpleModulusKeys keys, Counter? counter)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ValidateNewVariantKeys(keys);
        this.Keys = keys;
        this.Counter = counter;
    }

    /// <summary>Gets the key set used by this pipeline stage.</summary>
    protected SimpleModulusKeys Keys { get; }

    /// <summary>Gets the cyclic packet counter (when enabled).</summary>
    protected Counter? Counter { get; }

    /// <summary>Packs four 18-bit values into bytes <c>[0..8]</c> of <paramref name="output"/>.</summary>
    /// <param name="values">Four unsigned integers whose lower 18 bits are packed.</param>
    /// <param name="output">Target buffer of at least 9 bytes (cleared before writing).</param>
    internal static void Pack18BitValues(ReadOnlySpan<uint> values, Span<byte> output)
    {
        output[..9].Clear();
        for (var i = 0; i < WordsPerBlock; i++)
        {
            var value = values[i];
            var bitIndex = i * BitsPerValue;
            var byteOffset = bitIndex >> 3;
            var bitOffset = bitIndex & 7;
            var firstMask = 0xFF >> bitOffset;
            var remainderMask = ((0xFF << (6 - bitOffset)) & 0xFF) - ((0xFF << (8 - bitOffset)) & 0xFF);
            var reversed = BinaryPrimitives.ReverseEndianness(value);

            output[byteOffset] |= (byte)((reversed >> (24 + bitOffset)) & (uint)firstMask);
            output[byteOffset + 1] = (byte)((reversed >> (16 + bitOffset)) & 0xFFu);
            var highTail = (reversed >> (8 + bitOffset)) & (uint)((0xFF << (8 - bitOffset)) & 0xFF);
            var extraBits = ((value >> 16) << (6 - bitOffset)) & (uint)remainderMask;
            output[byteOffset + 2] = (byte)(highTail | extraBits);
        }
    }

    /// <summary>Unpacks four 18-bit values from bytes <c>[0..8]</c> of <paramref name="input"/>.</summary>
    /// <param name="input">Source buffer of at least 9 bytes.</param>
    /// <param name="values">Destination span of 4 unsigned integers.</param>
    internal static void Unpack18BitValues(ReadOnlySpan<byte> input, Span<uint> values)
    {
        for (var i = 0; i < WordsPerBlock; i++)
        {
            var bitIndex = i * BitsPerValue;
            var byteOffset = bitIndex >> 3;
            var bitOffset = bitIndex & 7;
            var firstMask = 0xFF >> bitOffset;
            var remainderMask = ((0xFF << (6 - bitOffset)) & 0xFF) - ((0xFF << (8 - bitOffset)) & 0xFF);

            var b0 = (uint)(input[byteOffset] & firstMask);
            var b1 = (uint)input[byteOffset + 1];
            var b2 = (uint)(input[byteOffset + 2] & ((0xFF << (8 - bitOffset)) & 0xFF));
            var reversed = (b0 << (24 + bitOffset)) | (b1 << (16 + bitOffset)) | (b2 << (8 + bitOffset));
            var low16 = BinaryPrimitives.ReverseEndianness(reversed);
            var top2 = ((uint)(input[byteOffset + 2] & remainderMask) >> (6 - bitOffset)) << 16;
            values[i] = low16 | top2;
        }
    }

    /// <summary>Ensures key lengths match <c>Variant.New</c>, rejecting retired <c>Variant.Old</c> (spec Q3 &amp; Q6).</summary>
    /// <param name="keys">Key set to validate.</param>
    private static void ValidateNewVariantKeys(SimpleModulusKeys keys)
    {
        // Preserves legacy Variant selector quirk checking DecryptKey.Length == 4 (spec Q3).
        if (keys.DecryptKey.Length != WordsPerBlock)
        {
            throw new NotSupportedException("Only SimpleModulus Variant.New (DecryptKey.Length == 4) is supported; Variant.Old is retired (spec Q6).");
        }

        if (keys.ModulusKey.Length != WordsPerBlock || keys.XorKey.Length != WordsPerBlock || keys.EncryptKey.Length != WordsPerBlock)
        {
            throw new ArgumentException("SimpleModulus Variant.New keys must have length 4.", nameof(keys));
        }

        for (var i = 0; i < WordsPerBlock; i++)
        {
            if (keys.ModulusKey[i] == 0)
            {
                throw new ArgumentException("SimpleModulus modulus words must be non-zero.", nameof(keys));
            }
        }
    }
}
