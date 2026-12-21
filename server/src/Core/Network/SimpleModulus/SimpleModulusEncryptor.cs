// <copyright file="SimpleModulusEncryptor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.SimpleModulus;

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;

/// <summary>
/// Pipelined SimpleModulus (<c>Variant.New</c>) encryptor for <c>C3</c>/<c>C4</c> frames; passes <c>C1</c>/<c>C2</c> through.
/// Max frame size is <c>65535</c> (spec Q14); throws <see cref="InvalidOperationException"/> on <c>C3</c> overflow &gt; 255 (spec Q2).
/// </summary>
public sealed class PipelinedSimpleModulusEncryptor : PipelinedSimpleModulusBase, IPipelinedEncryptor
{
    private readonly Pipe inputPipe = new();
    private readonly PipeWriter target;
    private readonly Task pumpTask;

    /// <summary>Initializes a new instance of the <see cref="PipelinedSimpleModulusEncryptor"/> class using <see cref="DefaultClientKey"/>.</summary>
    /// <param name="target">Downstream wire pipe writer.</param>
    public PipelinedSimpleModulusEncryptor(PipeWriter target)
        : this(target, DefaultClientKey, new Counter(0, 255))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PipelinedSimpleModulusEncryptor"/> class.</summary>
    /// <param name="target">Downstream pipe writer.</param>
    /// <param name="encryptionKeys">4-word encryption keys.</param>
    /// <param name="counter">Optional packet counter (<c>0..255</c>).</param>
    public PipelinedSimpleModulusEncryptor(PipeWriter target, SimpleModulusKeys encryptionKeys, Counter? counter = null)
        : base(encryptionKeys, counter)
    {
        ArgumentNullException.ThrowIfNull(target);
        this.target = target;
        this.Source = this.inputPipe.Reader;
        this.pumpTask = this.BeginReceiveAsync();
    }

    /// <summary>Gets the runtime-loaded default server encryption key.</summary>
    public static SimpleModulusKeys DefaultServerKey
        => SimpleModulusKeys.CreateEncryptionKeys(ProtocolKeyStore.GetRequired().SimpleModulusServerEncryptKey);

    /// <summary>Gets the runtime-loaded default client encryption key.</summary>
    public static SimpleModulusKeys DefaultClientKey
        => SimpleModulusKeys.CreateEncryptionKeys(ProtocolKeyStore.GetRequired().SimpleModulusClientEncryptKey);

    /// <inheritdoc />
    public PipeWriter Writer => this.inputPipe.Writer;

    /// <inheritdoc />
    protected override int MaxPacketSize => ushort.MaxValue;

    /// <summary>Computes the encrypted wire size for a plaintext frame, throwing on <c>C3</c>/<c>C4</c> length overflow (spec Q2).</summary>
    /// <param name="headerPrefix">Frame prefix (<c>0xC3</c> or <c>0xC4</c>).</param>
    /// <param name="plaintextTotalSize">Total plaintext packet size including header.</param>
    /// <param name="hasCounter">Whether a 1-byte counter is prepended.</param>
    /// <returns>Encrypted wire frame length in bytes.</returns>
    public static int GetEncryptedSize(byte headerPrefix, int plaintextTotalSize, bool hasCounter)
    {
        var headerSize = headerPrefix.GetPacketHeaderSize();
        if (headerPrefix is not (0xC3 or 0xC4))
        {
            return plaintextTotalSize;
        }

        var contentSize = plaintextTotalSize - headerSize + (hasCounter ? 1 : 0);
        if (contentSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(plaintextTotalSize), plaintextTotalSize, "Plaintext content must be positive.");
        }

        var blockCount = (contentSize + DecryptedBlockSize - 1) / DecryptedBlockSize;
        var encryptedSize = (blockCount * EncryptedBlockSize) + headerSize;

        // FIX-NOW (spec Q2): throw instead of silently truncating C3 length > 255 or C4 length > 65535.
        if ((headerPrefix == 0xC3 && encryptedSize > byte.MaxValue) ||
            (headerPrefix == 0xC4 && encryptedSize > ushort.MaxValue))
        {
            throw new InvalidOperationException(
                $"Encrypted 0x{headerPrefix:X2} packet size {encryptedSize} exceeds the maximum allowed frame size ({(headerPrefix == 0xC3 ? byte.MaxValue : ushort.MaxValue)}).");
        }

        return encryptedSize;
    }

    /// <summary>Encrypts a single up-to-8-byte plaintext block into an 11-byte wire block.</summary>
    /// <param name="plainBlock">Input bytes (<c>0..8</c> bytes; caller-supplied length is encoded in the trailer).</param>
    /// <param name="keys">4-word encryption key set.</param>
    /// <param name="encryptedBlock">11-byte destination buffer.</param>
    public static void EncryptBlock(ReadOnlySpan<byte> plainBlock, SimpleModulusKeys keys, Span<byte> encryptedBlock)
    {
        if (plainBlock.Length > DecryptedBlockSize)
        {
            throw new ArgumentOutOfRangeException(nameof(plainBlock), plainBlock.Length, $"Block length cannot exceed {DecryptedBlockSize}.");
        }

        Span<byte> padded = stackalloc byte[DecryptedBlockSize];
        padded.Clear();
        plainBlock.CopyTo(padded);

        Span<uint> words = stackalloc uint[WordsPerBlock];
        for (var i = 0; i < WordsPerBlock; i++)
        {
            var word = BinaryPrimitives.ReadUInt16LittleEndian(padded.Slice(i * 2, 2));
            uint value = keys.XorKey[i] ^ word;
            if (i > 0)
            {
                value ^= words[i - 1] & 0xFFFFu;
            }

            words[i] = unchecked((value * keys.EncryptKey[i]) % keys.ModulusKey[i]);
        }

        for (var i = 0; i < WordsPerBlock - 1; i++)
        {
            words[i] = words[i] ^ keys.XorKey[i] ^ (words[i + 1] & 0xFFFFu);
        }

        Pack18BitValues(words, encryptedBlock);

        byte checksum = BlockCheckSumXorKey;
        for (var i = 0; i < plainBlock.Length; i++)
        {
            checksum ^= plainBlock[i];
        }

        encryptedBlock[EncryptedBlockSize - 2] = (byte)(plainBlock.Length ^ BlockSizeXorKey ^ checksum);
        encryptedBlock[EncryptedBlockSize - 1] = checksum;
    }

    /// <summary>Encrypts a complete <c>C3</c>/<c>C4</c> plaintext frame.</summary>
    /// <param name="packet">Plaintext frame.</param>
    /// <param name="keys">4-word encryption keys.</param>
    /// <param name="counter">Optional packet counter incremented once on success.</param>
    /// <returns>Encrypted wire frame.</returns>
    public static byte[] EncryptPacket(ReadOnlySpan<byte> packet, SimpleModulusKeys keys, Counter? counter = null)
    {
        if (packet.Length < 3)
        {
            throw new ArgumentException("Packet must be at least 3 bytes.", nameof(packet));
        }

        var prefix = packet[0];
        var headerSize = prefix.GetPacketHeaderSize();
        if (prefix is not (0xC3 or 0xC4))
        {
            return packet.ToArray();
        }

        var hasCounter = counter is not null;
        var encryptedSize = GetEncryptedSize(prefix, packet.Length, hasCounter);
        var contentSize = packet.Length - headerSize + (hasCounter ? 1 : 0);
        var content = new byte[contentSize];
        var contentOffset = 0;
        if (counter is not null)
        {
            content[0] = (byte)counter.Count;
            contentOffset = 1;
        }

        packet[headerSize..].CopyTo(content.AsSpan(contentOffset));

        var result = new byte[encryptedSize];
        result[0] = prefix;
        var outOffset = headerSize;
        for (var inOffset = 0; inOffset < content.Length; inOffset += DecryptedBlockSize)
        {
            var chunkLength = Math.Min(DecryptedBlockSize, content.Length - inOffset);
            EncryptBlock(content.AsSpan(inOffset, chunkLength), keys, result.AsSpan(outOffset, EncryptedBlockSize));
            outOffset += EncryptedBlockSize;
        }

        result.SetPacketSize(encryptedSize);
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
            var span = this.target.GetSpan(length)[..length];
            packet.CopyTo(span);
            this.target.Advance(length);
            await this.target.FlushAsync().ConfigureAwait(false);
            return;
        }

        var raw = packet.ToArray();
        var encrypted = EncryptPacket(raw, this.Keys, this.Counter);
        var outSpan = this.target.GetSpan(encrypted.Length)[..encrypted.Length];
        encrypted.CopyTo(outSpan);
        this.target.Advance(encrypted.Length);
        await this.target.FlushAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        await this.target.CompleteAsync(exception).ConfigureAwait(false);
    }
}
