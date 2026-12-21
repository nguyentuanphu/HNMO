// <copyright file="SimpleModulusDecryptor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.SimpleModulus;

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;

/// <summary>
/// Pipelined SimpleModulus (<c>Variant.New</c>) decryptor for <c>C3</c>/<c>C4</c> frames; passes <c>C1</c>/<c>C2</c> through.
/// Always rejects invalid block checksums (<c>AcceptWrongBlockChecksum</c> removed per spec Q4).
/// </summary>
public sealed class PipelinedSimpleModulusDecryptor : PipelinedSimpleModulusBase, IPipelinedDecryptor
{
    private readonly Pipe outputPipe = new();
    private readonly Task pumpTask;

    /// <summary>Initializes a new instance of the <see cref="PipelinedSimpleModulusDecryptor"/> class using <see cref="DefaultServerKey"/>.</summary>
    /// <param name="source">Inbound pipe reader.</param>
    public PipelinedSimpleModulusDecryptor(PipeReader source)
        : this(source, DefaultServerKey, new Counter(0, 255))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PipelinedSimpleModulusDecryptor"/> class.</summary>
    /// <param name="source">Inbound pipe reader.</param>
    /// <param name="decryptionKeys">4-word decryption keys.</param>
    /// <param name="counter">Optional packet counter (<c>0..255</c>).</param>
    public PipelinedSimpleModulusDecryptor(PipeReader source, SimpleModulusKeys decryptionKeys, Counter? counter = null)
        : base(decryptionKeys, counter)
    {
        ArgumentNullException.ThrowIfNull(source);
        this.Source = source;
        this.pumpTask = this.BeginReceiveAsync();
    }

    /// <summary>Gets the runtime-loaded default server decryption key.</summary>
    public static SimpleModulusKeys DefaultServerKey
        => SimpleModulusKeys.CreateDecryptionKeys(ProtocolKeyStore.GetRequired().SimpleModulusServerDecryptKey);

    /// <summary>Gets the runtime-loaded default client decryption key.</summary>
    public static SimpleModulusKeys DefaultClientKey
        => SimpleModulusKeys.CreateDecryptionKeys(ProtocolKeyStore.GetRequired().SimpleModulusClientDecryptKey);

    /// <inheritdoc />
    public PipeReader Reader => this.outputPipe.Reader;

    /// <summary>Decrypts a single 11-byte SimpleModulus block into an 8-byte plaintext buffer.</summary>
    /// <param name="encryptedBlock">11-byte encrypted block.</param>
    /// <param name="keys">4-word decryption key set.</param>
    /// <param name="decryptedBlock">8-byte destination buffer.</param>
    /// <returns>Decoded payload byte count within the block (<c>0..8</c>).</returns>
    public static int DecryptBlock(ReadOnlySpan<byte> encryptedBlock, SimpleModulusKeys keys, Span<byte> decryptedBlock)
    {
        Span<uint> words = stackalloc uint[WordsPerBlock];
        Unpack18BitValues(encryptedBlock, words);

        for (var i = WordsPerBlock - 1; i >= 1; i--)
        {
            words[i - 1] = words[i - 1] ^ keys.XorKey[i - 1] ^ (words[i] & 0xFFFFu);
        }

        for (var i = 0; i < WordsPerBlock; i++)
        {
            uint recovered = unchecked((words[i] * keys.DecryptKey[i]) % keys.ModulusKey[i]);
            recovered ^= keys.XorKey[i];
            if (i > 0)
            {
                recovered ^= words[i - 1] & 0xFFFFu;
            }

            BinaryPrimitives.WriteUInt16LittleEndian(decryptedBlock.Slice(i * 2, 2), (ushort)(recovered & 0xFFFFu));
        }

        var encodedSize = encryptedBlock[EncryptedBlockSize - 2];
        var checksum = encryptedBlock[EncryptedBlockSize - 1];
        var blockSize = encodedSize ^ checksum ^ BlockSizeXorKey;
        if (blockSize > DecryptedBlockSize)
        {
            throw new InvalidBlockSizeException(blockSize, DecryptedBlockSize);
        }

        byte expectedChecksum = BlockCheckSumXorKey;
        for (var i = 0; i < DecryptedBlockSize; i++)
        {
            expectedChecksum ^= decryptedBlock[i];
        }

        if (checksum != expectedChecksum)
        {
            throw new InvalidBlockChecksumException(checksum, expectedChecksum);
        }

        return blockSize;
    }

    /// <summary>Decrypts a complete <c>C3</c>/<c>C4</c> frame, verifying block alignment, sizes, checksums, and counter.</summary>
    /// <param name="packet">Complete wire frame.</param>
    /// <param name="keys">4-word decryption keys.</param>
    /// <param name="counter">Optional packet counter incremented only if all blocks succeed.</param>
    /// <param name="maxPacketSize">Maximum accepted wire frame size.</param>
    /// <returns>The decrypted plaintext packet.</returns>
    public static byte[] DecryptPacket(ReadOnlySpan<byte> packet, SimpleModulusKeys keys, Counter? counter = null, int maxPacketSize = DefaultMaxPacketSize)
    {
        if (packet.Length < 3)
        {
            throw new InvalidPacketHeaderException(packet.ToArray(), packet.ToArray(), 0);
        }

        var headerSize = packet.GetPacketHeaderSize();
        var declaredSize = packet.GetPacketSize();
        if (headerSize == 0 || declaredSize < headerSize || packet.Length != declaredSize || declaredSize > maxPacketSize)
        {
            throw new InvalidPacketHeaderException(packet[..Math.Min(3, packet.Length)].ToArray(), packet.ToArray(), 0);
        }

        var contentSize = packet.Length - headerSize;
        if (contentSize == 0)
        {
            throw new InvalidBlockSizeException("Encrypted SimpleModulus frame contains no content blocks.");
        }

        if (contentSize % EncryptedBlockSize != 0)
        {
            throw new ArgumentException($"SimpleModulus content size {contentSize} is not a multiple of {EncryptedBlockSize}.", nameof(packet));
        }

        var blockCount = contentSize / EncryptedBlockSize;
        var counterSize = counter is null ? 0 : 1;
        var assembled = new byte[blockCount * DecryptedBlockSize];
        Span<byte> blockPlain = stackalloc byte[DecryptedBlockSize];
        var sizeCounter = 0;

        for (var blockIndex = 0; blockIndex < blockCount; blockIndex++)
        {
            var encryptedBlock = packet.Slice(headerSize + (blockIndex * EncryptedBlockSize), EncryptedBlockSize);
            var blockSize = DecryptBlock(encryptedBlock, keys, blockPlain);

            // Preserves Variant.New quirk: while sizeCounter stays 0 (e.g. blockSize == 0), counter is checked again (spec Q12).
            if (counter is not null && sizeCounter == 0 && blockPlain[0] != counter.Count)
            {
                throw new InvalidPacketCounterException(blockPlain[0], counter.Count);
            }

            if (blockSize > 0)
            {
                blockPlain[..blockSize].CopyTo(assembled.AsSpan(sizeCounter));
                sizeCounter += blockSize;
            }
        }

        if (sizeCounter <= counterSize)
        {
            throw new InvalidBlockSizeException(sizeCounter, DecryptedBlockSize * blockCount);
        }

        var payloadLength = sizeCounter - counterSize;
        var totalLength = headerSize + payloadLength;
        var result = new byte[totalLength];
        result[0] = packet[0];
        assembled.AsSpan(counterSize, payloadLength).CopyTo(result.AsSpan(headerSize));
        result.SetPacketSize();

        counter?.Increase();
        return result;
    }

    /// <inheritdoc />
    protected override async ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        var prefix = packet.FirstSpan[0];
        if (prefix is 0xC1 or 0xC2)
        {
            var length = (int)packet.Length;
            var target = this.outputPipe.Writer.GetSpan(length)[..length];
            packet.CopyTo(target);
            this.outputPipe.Writer.Advance(length);
            await this.outputPipe.Writer.FlushAsync().ConfigureAwait(false);
            return;
        }

        var raw = packet.ToArray();
        var decrypted = DecryptPacket(raw, this.Keys, this.Counter, this.MaxPacketSize);
        var outSpan = this.outputPipe.Writer.GetSpan(decrypted.Length)[..decrypted.Length];
        decrypted.CopyTo(outSpan);
        this.outputPipe.Writer.Advance(decrypted.Length);
        await this.outputPipe.Writer.FlushAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        await this.outputPipe.Writer.CompleteAsync(exception).ConfigureAwait(false);
    }
}
