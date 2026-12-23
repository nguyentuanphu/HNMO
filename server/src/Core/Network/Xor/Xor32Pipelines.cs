// <copyright file="Xor32Pipelines.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Xor;

using System.Buffers;
using System.IO.Pipelines;

/// <summary>
/// Pipelined <c>Xor32</c> inbound frame decryptor (max inbound size 16384 per spec Q14).
/// </summary>
public sealed class PipelinedXor32Decryptor : PacketPipeReaderBase, IPipelinedDecryptor
{
    private readonly byte[] key;
    private readonly Pipe outputPipe = new();
    private readonly Task pumpTask;

    /// <summary>Initializes a new instance of the <see cref="PipelinedXor32Decryptor"/> class using <see cref="DefaultKeys.Xor32Key"/>.</summary>
    /// <param name="source">Upstream raw/SimpleModulus-decrypted pipe reader.</param>
    public PipelinedXor32Decryptor(PipeReader source)
        : this(source, DefaultKeys.Xor32Key)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PipelinedXor32Decryptor"/> class.</summary>
    /// <param name="source">Upstream pipe reader.</param>
    /// <param name="key">Exact 32-byte key.</param>
    public PipelinedXor32Decryptor(PipeReader source, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 32)
        {
            throw new ArgumentException("Xor32 key must be exactly 32 bytes.", nameof(key));
        }

        this.Source = source;
        this.key = (byte[])key.Clone();
        this.pumpTask = this.BeginReceiveAsync();
    }

    /// <inheritdoc />
    public PipeReader Reader => this.outputPipe.Reader;

    /// <summary>Decrypts a single framed packet in place (backward XOR chain seeded by the opcode byte).</summary>
    /// <param name="packet">Packet buffer containing header, opcode, and payload.</param>
    /// <param name="key">Exact 32-byte key.</param>
    public static void DecryptInPlace(Span<byte> packet, ReadOnlySpan<byte> key)
    {
        if (key.Length != 32)
        {
            throw new ArgumentException("Xor32 key must be exactly 32 bytes.", nameof(key));
        }

        var headerSize = packet.GetPacketHeaderSize();
        if (headerSize == 0)
        {
            return;
        }

        for (var i = packet.Length - 1; i >= headerSize + 1; i--)
        {
            packet[i] = (byte)(packet[i] ^ packet[i - 1] ^ key[i & 31]);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        var length = (int)packet.Length;
        var target = this.outputPipe.Writer.GetSpan(length)[..length];
        packet.CopyTo(target);
        DecryptInPlace(target, this.key);
        this.outputPipe.Writer.Advance(length);
        await this.outputPipe.Writer.FlushAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        await this.outputPipe.Writer.CompleteAsync(exception).ConfigureAwait(false);
    }
}

/// <summary>
/// Pipelined <c>Xor32</c> outbound frame encryptor (max outbound size 65535 per spec Q14).
/// </summary>
public sealed class PipelinedXor32Encryptor : PacketPipeReaderBase, IPipelinedEncryptor
{
    private readonly byte[] key;
    private readonly Pipe inputPipe = new();
    private readonly PipeWriter target;
    private readonly Task pumpTask;

    /// <summary>Initializes a new instance of the <see cref="PipelinedXor32Encryptor"/> class using <see cref="DefaultKeys.Xor32Key"/>.</summary>
    /// <param name="target">Downstream wire/SimpleModulus pipe writer.</param>
    public PipelinedXor32Encryptor(PipeWriter target)
        : this(target, DefaultKeys.Xor32Key)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PipelinedXor32Encryptor"/> class.</summary>
    /// <param name="target">Downstream pipe writer.</param>
    /// <param name="key">Exact 32-byte key.</param>
    public PipelinedXor32Encryptor(PipeWriter target, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 32)
        {
            throw new ArgumentException("Xor32 key must be exactly 32 bytes.", nameof(key));
        }

        this.target = target;
        this.Source = this.inputPipe.Reader;
        this.key = (byte[])key.Clone();
        this.pumpTask = this.BeginReceiveAsync();
    }

    /// <inheritdoc />
    public PipeWriter Writer => this.inputPipe.Writer;

    /// <inheritdoc />
    protected override int MaxPacketSize => ushort.MaxValue;

    /// <summary>Encrypts a single framed packet in place (forward XOR chain seeded by the opcode byte).</summary>
    /// <param name="packet">Packet buffer containing header, opcode, and payload.</param>
    /// <param name="key">Exact 32-byte key.</param>
    public static void EncryptInPlace(Span<byte> packet, ReadOnlySpan<byte> key)
    {
        if (key.Length != 32)
        {
            throw new ArgumentException("Xor32 key must be exactly 32 bytes.", nameof(key));
        }

        var headerSize = packet.GetPacketHeaderSize();
        if (headerSize == 0)
        {
            return;
        }

        for (var i = headerSize + 1; i < packet.Length; i++)
        {
            packet[i] = (byte)(packet[i] ^ packet[i - 1] ^ key[i & 31]);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        var length = (int)packet.Length;
        var span = this.target.GetSpan(length)[..length];
        packet.CopyTo(span);
        EncryptInPlace(span, this.key);
        this.target.Advance(length);
        await this.target.FlushAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        await this.target.CompleteAsync(exception).ConfigureAwait(false);
    }
}
