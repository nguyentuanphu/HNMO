// <copyright file="CapturedPacketReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.IO.Pipelines;
using System.Threading;

/// <summary>Splits bytes which are sent into packets. If they aren't packets, only the capture ends, not the connection.</summary>
public sealed class CapturedPacketReader : PacketPipeReaderBase
{
    private readonly Pipe _pipe = new(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false));
    private readonly Action<ReadOnlyMemory<byte>> _packetConsumer;
    private readonly Action _completed;
    private int _isCompleted;

    /// <summary>Initializes a new instance of the <see cref="CapturedPacketReader"/> class.</summary>
    /// <param name="packetConsumer">Gets each packet. The bytes are only valid during the call.</param>
    /// <param name="completed">Is called once at the end, or at the first mistake in the bytes.</param>
    public CapturedPacketReader(Action<ReadOnlyMemory<byte>> packetConsumer, Action completed)
    {
        this._packetConsumer = packetConsumer;
        this._completed = completed;
        this.Source = this._pipe.Reader;
        _ = this.BeginReceiveAsync();
    }

    /// <inheritdoc />
    protected override int MaxPacketSize => ushort.MaxValue;

    /// <summary>Adds bytes. After the end, they are ignored.</summary>
    /// <param name="data">The bytes, which can be a part of a packet, or several packets.</param>
    /// <returns>The result.</returns>
#pragma warning disable VSTHRD200 // The name is part of the contract.
    public ValueTask<FlushResult> Write(ReadOnlySpan<byte> data)
#pragma warning restore VSTHRD200
    {
        if (Volatile.Read(ref this._isCompleted) != 0)
        {
            return new(new FlushResult(isCanceled: false, isCompleted: true));
        }

        this._pipe.Writer.Write(data);
        return this._pipe.Writer.FlushAsync();
    }

    /// <summary>Ends the capture. The packets before are still handled.</summary>
    /// <param name="exception">The error because of which it ends.</param>
    /// <returns>A task.</returns>
    public ValueTask CompleteAsync(Exception? exception = null) => this._pipe.Writer.CompleteAsync(exception);

    /// <inheritdoc />
    protected override ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        this._packetConsumer(packet.IsSingleSegment ? packet.First : packet.ToArray());
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    protected override async ValueTask OnCompleteAsync(Exception? exception)
    {
        if (Interlocked.Exchange(ref this._isCompleted, 1) == 0)
        {
            await this._pipe.Reader.CompleteAsync().ConfigureAwait(false);
            this._completed();
        }
    }
}
