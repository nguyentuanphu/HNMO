// <copyright file="FrameReaderBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.IO.Pipelines;
using Microsoft.Extensions.Logging;

/// <summary>
/// Abstract <see cref="PipeReader"/> frame parser for <c>C1</c>-<c>C4</c> packets.
/// </summary>
public abstract class PacketPipeReaderBase
{
    /// <summary>Default maximum inbound packet size in bytes (16 KiB).</summary>
    public const int DefaultMaxPacketSize = 16384;

    private static readonly byte[] RdpProbePrefix = [0x03, 0x00, 0x00];

    /// <summary>Gets or sets the source pipe reader.</summary>
    protected PipeReader Source { get; set; } = null!;

    /// <summary>Gets the maximum allowed frame size for this reader.</summary>
    protected virtual int MaxPacketSize => DefaultMaxPacketSize;

    /// <summary>Gets an optional logger for diagnostic warnings (for example RDP probe detection).</summary>
    protected virtual ILogger? ReaderLogger => null;

    /// <summary>
    /// Validates framing rules on a buffered header of at least 3 bytes.
    /// </summary>
    /// <param name="header">First 3 bytes of the candidate frame.</param>
    /// <param name="maxPacketSize">Maximum permitted frame length.</param>
    /// <param name="packetLength">Outputs the parsed length when valid.</param>
    /// <returns><see langword="true"/> when the header satisfies framing rules.</returns>
    internal static bool TryParseFrameHeader(ReadOnlySpan<byte> header, int maxPacketSize, out int packetLength)
    {
        packetLength = 0;
        if (header.Length < 3)
        {
            return false;
        }

        var prefix = header[0];
        var parsedLength = header.GetPacketSize();
        var minLength = (prefix & 1) == 0 ? 4 : 3;
        if (parsedLength == 0 || parsedLength < minLength || parsedLength > maxPacketSize)
        {
            return false;
        }

        packetLength = parsedLength;
        return true;
    }

    /// <summary>
    /// Continuously reads complete frames from <see cref="Source"/> until completed, canceled, or faulted.
    /// </summary>
    /// <returns>A task representing the receive loop lifetime.</returns>
    public virtual async Task BeginReceiveAsync()
    {
        Exception? completionError = null;
        try
        {
            await this.ReadFramesLoopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            completionError = ex;
        }
        finally
        {
            await this.OnCompleteAsync(completionError).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles a single complete validated frame.
    /// </summary>
    /// <param name="packet">The sliced frame sequence.</param>
    /// <returns>A task completing when frame handling finishes.</returns>
    protected abstract ValueTask ReadPacketAsync(ReadOnlySequence<byte> packet);

    /// <summary>
    /// Invoked once when the frame reader loop exits.
    /// </summary>
    /// <param name="exception">Terminal exception if faulted, otherwise <see langword="null"/>.</param>
    /// <returns>A task representing cleanup work.</returns>
    protected virtual ValueTask OnCompleteAsync(Exception? exception) => ValueTask.CompletedTask;

    /// <summary>
    /// Called immediately before invoking <see cref="ReadPacketAsync"/>.
    /// </summary>
    /// <param name="packet">The incoming frame.</param>
    protected virtual void OnBeforePacketRead(ReadOnlySequence<byte> packet)
    {
    }

    private async Task ReadFramesLoopAsync()
    {
        var reader = this.Source;
        while (true)
        {
            var result = await reader.ReadAsync().ConfigureAwait(false);
            var buffer = result.Buffer;

            var advanceBuffer = true;
            try
            {
                while (buffer.Length > 2)
                {
                    Span<byte> header = stackalloc byte[3];
                    buffer.Slice(0, 3).CopyTo(header);

                    if (!TryParseFrameHeader(header, this.MaxPacketSize, out var packetSize))
                    {
                        if (header.SequenceEqual(RdpProbePrefix))
                        {
                            this.ReaderLogger?.LogWarning("Rejected RDP handshake probe (03 00 00) on packet reader.");
                        }

                        var snapshot = buffer.ToArray();
                        var position = (int)buffer.Start.GetInteger();
                        throw new InvalidPacketHeaderException(header.ToArray(), snapshot, position);
                    }

                    if (buffer.Length < packetSize)
                    {
                        break;
                    }

                    var frame = buffer.Slice(0, packetSize);
                    this.OnBeforePacketRead(frame);
                    await this.ReadPacketAsync(frame).ConfigureAwait(false);
                    buffer = buffer.Slice(frame.End);
                }

                if (result.IsCanceled || result.IsCompleted)
                {
                    reader.AdvanceTo(buffer.Start, buffer.End);
                    advanceBuffer = false;
                    break;
                }
            }
            catch
            {
                advanceBuffer = false;
                try
                {
                    reader.AdvanceTo(buffer.Start, buffer.End);
                }
                catch (InvalidOperationException)
                {
                    // Reader was completed concurrently while unwinding.
                }

                throw;
            }
            finally
            {
                if (advanceBuffer)
                {
                    reader.AdvanceTo(buffer.Start, buffer.End);
                }
            }
        }
    }
}
