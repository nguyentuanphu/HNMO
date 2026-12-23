// <copyright file="IConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using HNMO.Core.PlugIns;
using Nito.AsyncEx;

/// <summary>
/// Abstraction over a bidirectional framed packet connection.
/// </summary>
public interface IConnection : IDisposable
{
    /// <summary>Raised when a complete decrypted packet frame arrives.</summary>
    event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

    /// <summary>Raised once when the connection finishes disconnecting.</summary>
    event AsyncEventHandler? Disconnected;

    /// <summary>Gets the unique identifier of this connection instance.</summary>
    Guid Id { get; }

    /// <summary>Gets a value indicating whether the connection is still active.</summary>
    bool Connected { get; }

    /// <summary>Gets the remote endpoint of the peer (after optional <c>PROXY</c> resolution).</summary>
    EndPoint? EndPoint { get; }

    /// <summary>Gets the local endpoint bound for this connection.</summary>
    EndPoint? LocalEndPoint { get; }

    /// <summary>Gets the writer for outbound plaintext packets. Guard access with <see cref="OutputLock"/>.</summary>
    PipeWriter Output { get; }

    /// <summary>Gets the asynchronous lock serializing writes to <see cref="Output"/>.</summary>
    AsyncLock OutputLock { get; }

    /// <summary>Starts the asynchronous inbound receive loop.</summary>
    /// <returns>A task representing the receive loop lifetime.</returns>
    Task BeginReceiveAsync();

    /// <summary>Idempotently closes the connection and fires <see cref="Disconnected"/> once.</summary>
    /// <returns>A task completing after disconnect handlers finish.</returns>
    Task DisconnectAsync();

    /// <summary>Registers a live packet capture sink (lock-free deduplicated update).</summary>
    /// <param name="sink">Sink instance.</param>
    void AddCaptureSink(IPacketCaptureSink sink);

    /// <summary>Unregisters a previously added packet capture sink.</summary>
    /// <param name="sink">Sink instance.</param>
    void RemoveCaptureSink(IPacketCaptureSink sink);
}
