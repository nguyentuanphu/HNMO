// <copyright file="LastPacketTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using HNMO.Network;
using HNMO.Network.Xor;
using Microsoft.Extensions.Logging.Abstractions;
using Pipelines.Sockets.Unofficial;

/// <summary>Tests that a client still gets the last packets before its connection is closed, and that it can't delay the closing for long.</summary>
[TestFixture]
[NonParallelizable]
internal class LastPacketTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private Socket _client = null!;
    private SocketPipe _pipe = null!;

    /// <summary>Connects two sockets.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        this._client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ReceiveBufferSize = 8192 };
        var accepting = listener.AcceptSocketAsync();
        await this._client.ConnectAsync(listener.LocalEndpoint).ConfigureAwait(false);
        var socket = await accepting.ConfigureAwait(false);
        socket.SendBufferSize = 8192;
        this._pipe = new SocketPipe(SocketConnection.Create(socket));
    }

    /// <summary>Closes the sockets.</summary>
    [TearDown]
    public void TearDown()
    {
        this._client.Dispose();
        this._pipe.Dispose();
    }

    /// <summary>Everything arrives which was sent before the end, also with an encryption between.</summary>
    /// <param name="isEncrypted">If set, the packets go through an encryption.</param>
    /// <param name="count">The number of packets.</param>
    [Test]
    public async Task EverythingArrivesAsync([Values] bool isEncrypted, [Values(1, 5000)] int count)
    {
        using var connection = this.Connect(isEncrypted);
        var reading = this.ReadAllAsync();
        for (var i = 0; i < count; i++)
        {
            await SendAsync(connection).ConfigureAwait(false);
        }

        var watch = Stopwatch.StartNew();
        await connection.DisconnectAsync().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(0.9)));
        Assert.That(await reading.WaitAsync(Patience).ConfigureAwait(false), Is.EqualTo(200L * count));
    }

    /// <summary>A client which reads nothing delays the end by one second, not longer.</summary>
    [Test]
    public async Task SilentClientIsNotAwaitedLongAsync()
    {
        using var connection = this.Connect(false);
        var isClosed = false;
        connection.Disconnected += () =>
        {
            isClosed = true;
            return default;
        };

        // The buffers of the system take a part of it, so it's far more than they have.
        await FillSendBufferAsync(connection).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var end = connection.DisconnectAsync();

        // Another timer tells what is too long, so that a slow machine delays both.
        var isInTime = await Task.WhenAny(end, Task.Delay(TimeSpan.FromSeconds(1.9))).ConfigureAwait(false) == end;
        await end.WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(watch.Elapsed, Is.GreaterThan(TimeSpan.FromSeconds(0.95)));
        Assert.That((isInTime, isClosed), Is.EqualTo((true, true)));
    }

    /// <summary>Nobody waits for a client which is gone.</summary>
    [Test]
    public async Task GoneClientIsNotAwaitedAsync()
    {
        using var connection = this.Connect(false);
        await FillSendBufferAsync(connection).ConfigureAwait(false);

        // It closes with unread data, so the other side gets an error.
        await Task.Delay(100).ConfigureAwait(false);
        this._client.Close(0);
        var watch = Stopwatch.StartNew();
        await connection.DisconnectAsync().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(0.9)));
    }

    /// <summary>Without any packet, there is nothing to wait for.</summary>
    [Test]
    public async Task NothingToSendAsync()
    {
        using var connection = this.Connect(false);
        var watch = Stopwatch.StartNew();
        await connection.DisconnectAsync().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(0.9)));
        Assert.That(await this.ReadAllAsync().WaitAsync(Patience).ConfigureAwait(false), Is.Zero);
    }

    private static async Task FillSendBufferAsync(Connection connection)
    {
        // On Windows loopback, Winsock/AFD accepts an entire single scatter-gather WSASend into
        // the kernel buffer even with 8 KB SendBufferSize/ReceiveBufferSize. Flush one chunk first
        // to saturate the buffers so the second chunk genuinely blocks in the socket send loop.
        var chunk = new byte[100_000];
        connection.Output.Write(chunk);
        await Task.WhenAny(connection.Output.FlushAsync().AsTask(), Task.Delay(500)).ConfigureAwait(false);
        connection.Output.Write(chunk);
        _ = connection.Output.FlushAsync().AsTask();
    }

    private static ValueTask SendAsync(Connection connection) => connection.SendAsync(() =>
    {
        var packet = connection.Output.GetSpan(200)[..200];
        packet[0] = 0xC1;
        packet[1] = 200;
        packet[2] = 0xF1;
        packet[3] = 0x02;
        return 200;
    });

    private Connection Connect(bool isEncrypted)
    {
        var result = new Connection(this._pipe, null, isEncrypted ? new PipelinedXor32Encryptor(this._pipe.Output, [.. Enumerable.Range(1, 32).Select(x => (byte)x)]) : null, NullLogger<Connection>.Instance);
        _ = result.BeginReceiveAsync();
        return result;
    }

    private async Task<long> ReadAllAsync()
    {
        var buffer = new byte[65536];
        var result = 0L;
        while (await this._client.ReceiveAsync(buffer).ConfigureAwait(false) is > 0 and var count)
        {
            result += count;
        }

        return result;
    }
}
