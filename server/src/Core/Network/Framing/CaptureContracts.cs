// <copyright file="CaptureContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.IO.Pipelines;

/// <summary>
/// Callback sink receiving live decrypted inbound and outbound packet frames.
/// </summary>
public interface IPacketCaptureSink
{
    /// <summary>
    /// Invoked synchronously on the network thread with a packet frame valid only during this call.
    /// </summary>
    /// <param name="packet">The packet bytes.</param>
    /// <param name="sent"><see langword="true"/> for outbound frames, <see langword="false"/> for inbound frames.</param>
    void PacketCaptured(ReadOnlySpan<byte> packet, bool sent);
}

/// <summary>
/// Non-blocking outbound frame re-framer backing live packet capture (max 65535 bytes per spec Q14).
/// </summary>
internal sealed class CaptureFrameReader : PacketPipeReaderBase
{
    private readonly Action<ReadOnlySequence<byte>> onCaptured;
    private readonly Action<Exception?> onFaulted;

    internal CaptureFrameReader(PipeReader source, Action<ReadOnlySequence<byte>> onCaptured, Action<Exception?> onFaulted)
    {
        this.Source = source;
        this.onCaptured = onCaptured;
        this.onFaulted = onFaulted;
    }

    protected override int MaxPacketSize => ushort.MaxValue;

    protected override ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet)
    {
        this.onCaptured(packet);
        return ValueTask.CompletedTask;
    }

    protected override ValueTask OnCompleteAsync(Exception? exception)
    {
        if (exception is not null)
        {
            this.onFaulted(exception);
        }

        return ValueTask.CompletedTask;
    }
}
