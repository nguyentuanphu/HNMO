// <copyright file="TestConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Network;
using Nito.AsyncEx;

/// <summary>A connection whose client is the test.</summary>
/// <param name="endPoint">The address of the client.</param>
internal sealed class TestConnection(EndPoint? endPoint = null) : IConnection, IHasClientMachineId
{
    private readonly Pipe _pipe = new();

    /// <inheritdoc />
    public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

    /// <inheritdoc />
    public event AsyncEventHandler? Disconnected;

    /// <inheritdoc />
    public Guid Id { get; } = Guid.NewGuid();

    /// <inheritdoc />
    public bool Connected { get; private set; } = true;

    /// <inheritdoc />
    public EndPoint? EndPoint { get; } = endPoint;

    /// <inheritdoc />
    public EndPoint? LocalEndPoint => null;

    /// <inheritdoc />
    public PipeWriter Output => this._pipe.Writer;

    /// <inheritdoc />
    public AsyncLock OutputLock { get; } = new();

    /// <inheritdoc />
    public string? ClientMachineId => "machine";

    /// <summary>Gets a value indicating whether nobody can use it any more.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Gets a value indicating whether somebody handles the packets.</summary>
    public bool IsHeard => this.PacketReceived is not null;

    /// <summary>Gets who gets a copy of the packets.</summary>
    public List<IPacketCaptureSink> Sinks { get; } = [];

    /// <summary>Takes what was sent to the client since the last call.</summary>
    /// <returns>The packets.</returns>
    public List<byte[]> TakePackets()
    {
        List<byte[]> result = [];
        if (!this._pipe.Reader.TryRead(out var read))
        {
            return result;
        }

        var rest = read.Buffer.ToArray();
        while (rest.Length > 0)
        {
            var length = rest[0] is 0xC1 or 0xC3 ? rest[1] : (rest[1] << 8) + rest[2];
            Assert.That(length, Is.InRange(3, rest.Length));
            result.Add(rest[..length]);
            rest = rest[length..];
        }

        this._pipe.Reader.AdvanceTo(read.Buffer.End);
        return result;
    }

    /// <summary>Sends a packet as the client.</summary>
    /// <param name="packet">The packet.</param>
    /// <returns>A task which ends when it's handled.</returns>
    public async Task ReceiveAsync(params byte[] packet)
    {
        if (this.PacketReceived is { } handler)
        {
            await handler(new(packet)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task BeginReceiveAsync() => Task.CompletedTask;

    /// <inheritdoc />
    public async Task DisconnectAsync()
    {
        if (this.Connected)
        {
            this.Connected = false;
            if (this.Disconnected is { } handler)
            {
                await handler().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void AddCaptureSink(IPacketCaptureSink sink) => this.Sinks.Add(sink);

    /// <inheritdoc />
    public void RemoveCaptureSink(IPacketCaptureSink sink) => this.Sinks.Remove(sink);

    /// <inheritdoc />
    public void Dispose() => this.IsDisposed = true;
}
