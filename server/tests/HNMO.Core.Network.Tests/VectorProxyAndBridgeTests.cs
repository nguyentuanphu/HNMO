// <copyright file="VectorProxyAndBridgeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;

[TestFixture]
public sealed class VectorProxyAndBridgeTests
{
    [Test]
    public void ProxyHeaderVectorsPass()
    {
        using var doc = VectorLoader.Load("proxy-header.json");
        var root = doc.RootElement;

        var constants = root.GetProperty("constants");
        Assert.That(ProxyHeader.MaximumLength, Is.EqualTo(constants.GetProperty("maximum_length_bytes").GetInt32()));
        Assert.That(ProxyHeader.DefaultBridgePortOffset, Is.EqualTo(constants.GetProperty("default_bridge_port_offset").GetInt32()));
        Assert.That(ProxyHeader.MaximumBridgePortOffset, Is.EqualTo(constants.GetProperty("maximum_bridge_port_offset").GetInt32()));
        Assert.That(ProxyHeader.BridgePortOffsetVariable, Is.EqualTo(constants.GetProperty("bridge_port_offset_env").GetString()));
        Assert.That(ProxyHeader.RequiredDeadline, Is.EqualTo(TimeSpan.FromSeconds(constants.GetProperty("required_deadline_seconds").GetInt32())));

        foreach (var vec in root.GetProperty("parse_cases").EnumerateArray())
        {
            var input = vec.GetProperty("input").GetString()!;
            var expected = vec.GetProperty("expected").ValueKind == JsonValueKind.Null ? null : vec.GetProperty("expected").GetString();
            var actual = ProxyHeader.Parse(input)?.ToString();
            Assert.That(actual, Is.EqualTo(expected), input);
        }

        foreach (var vec in root.GetProperty("line_format_cases").EnumerateArray())
        {
            var src = IPEndPoint.Parse(vec.GetProperty("source").GetString()!);
            var dst = IPEndPoint.Parse(vec.GetProperty("destination").GetString()!);
            Assert.That(ProxyHeader.Line(src, dst), Is.EqualTo(vec.GetProperty("expected_ascii").GetString()));
        }

        foreach (var vec in root.GetProperty("parse_offset_cases").EnumerateArray())
        {
            var env = vec.GetProperty("env").ValueKind == JsonValueKind.Null ? null : vec.GetProperty("env").GetString();
            var setting = ProxyHeader.ParseOffset(env);
            Assert.That(setting.Offset, Is.EqualTo(vec.GetProperty("offset").GetInt32()), $"env={env}");
            Assert.That(setting.Error is not null, Is.EqualTo(vec.GetProperty("has_error").GetBoolean()), $"env={env}");
            Assert.That(setting.Enabled, Is.EqualTo(vec.GetProperty("enabled").GetBoolean()), $"env={env}");
        }

        foreach (var vec in root.GetProperty("bridge_port_for_cases").EnumerateArray())
        {
            var port = vec.GetProperty("port").GetInt32();
            var offset = vec.GetProperty("offset").GetInt32();
            int? expected = vec.GetProperty("expected").ValueKind == JsonValueKind.Null ? null : vec.GetProperty("expected").GetInt32();
            Assert.That(ProxyHeader.BridgePortFor(port, offset), Is.EqualTo(expected), $"port={port}, offset={offset}");
        }
    }

    [Test]
    public async Task ProxyReadRequiredAllEightFailuresAndExactConsume()
    {
        var loopback = new IPEndPoint(IPAddress.Loopback, 12345);
        var remote = new IPEndPoint(IPAddress.Parse("203.0.113.10"), 12345);

        // 1. NotLoopback
        var pipe1 = new Pipe();
        var r1 = await ProxyHeader.ReadRequiredAsync(pipe1.Reader, remote, TimeSpan.FromMilliseconds(200));
        Assert.That(r1.Failure, Is.EqualTo(ProxyHeader.Failure.NotLoopback));

        // 2. Missing (0 bytes at timeout)
        var pipe2 = new Pipe();
        var r2 = await ProxyHeader.ReadRequiredAsync(pipe2.Reader, loopback, TimeSpan.FromMilliseconds(60));
        Assert.That(r2.Failure, Is.EqualTo(ProxyHeader.Failure.Missing));

        // 3. Incomplete (partial bytes without CRLF at timeout)
        var pipe3 = new Pipe();
        await pipe3.Writer.WriteAsync("PROXY TCP4 203.0.113.7"u8.ToArray());
        var r3 = await ProxyHeader.ReadRequiredAsync(pipe3.Reader, loopback, TimeSpan.FromMilliseconds(60));
        Assert.That(r3.Failure, Is.EqualTo(ProxyHeader.Failure.Incomplete));

        // 4. Malformed prefix mismatch (game packet sent to bridge port)
        var pipe4 = new Pipe();
        await pipe4.Writer.WriteAsync(new byte[] { 0xC1, 0x03, 0xF1 });
        var r4 = await ProxyHeader.ReadRequiredAsync(pipe4.Reader, loopback, TimeSpan.FromSeconds(1));
        Assert.That(r4.Failure, Is.EqualTo(ProxyHeader.Failure.Malformed));

        // 5. Malformed CRLF line
        var pipe5 = new Pipe();
        await pipe5.Writer.WriteAsync("PROXY UNKNOWN\r\n"u8.ToArray());
        var r5 = await ProxyHeader.ReadRequiredAsync(pipe5.Reader, loopback, TimeSpan.FromSeconds(1));
        Assert.That(r5.Failure, Is.EqualTo(ProxyHeader.Failure.Malformed));

        // 6. TooLong (107 bytes without CRLF)
        var pipe6 = new Pipe();
        var longLine = Encoding.ASCII.GetBytes("PROXY " + new string('A', ProxyHeader.MaximumLength));
        await pipe6.Writer.WriteAsync(longLine);
        var r6 = await ProxyHeader.ReadRequiredAsync(pipe6.Reader, loopback, TimeSpan.FromSeconds(1));
        Assert.That(r6.Failure, Is.EqualTo(ProxyHeader.Failure.TooLong));

        // 7. Closed before CRLF
        var pipe7 = new Pipe();
        await pipe7.Writer.WriteAsync("PROXY TCP4"u8.ToArray());
        await pipe7.Writer.CompleteAsync();
        var r7 = await ProxyHeader.ReadRequiredAsync(pipe7.Reader, loopback, TimeSpan.FromSeconds(1));
        Assert.That(r7.Failure, Is.EqualTo(ProxyHeader.Failure.Closed));

        // 8. Cancelled via stop token
        var pipe8 = new Pipe();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r8 = await ProxyHeader.ReadRequiredAsync(pipe8.Reader, loopback, TimeSpan.FromSeconds(5), cts.Token);
        Assert.That(r8.Failure, Is.EqualTo(ProxyHeader.Failure.Cancelled));

        // Valid line + trailing game packet leaves exact trailing bytes untouched.
        var pipeOk = new Pipe();
        var headerBytes = "PROXY TCP4 203.0.113.7 127.0.0.1 51234 44405\r\n"u8.ToArray();
        var gameBytes = new byte[] { 0xC1, 0x04, 0xF4, 0x06 };
        await pipeOk.Writer.WriteAsync(headerBytes.Concat(gameBytes).ToArray());
        var ok = await ProxyHeader.ReadRequiredAsync(pipeOk.Reader, loopback, TimeSpan.FromSeconds(1));
        Assert.That(ok.Failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(ok.EndPoint?.ToString(), Is.EqualTo("203.0.113.7:51234"));
        var remaining = await pipeOk.Reader.ReadAsync();
        var trailing = remaining.Buffer.FirstSpan.ToArray();
        pipeOk.Reader.AdvanceTo(remaining.Buffer.End);
        Assert.That(trailing, Is.EqualTo(gameBytes));
    }

    [Test]
    public async Task ListenerBridgeAcceptsLoopbackProxyAndPreservesGameBytes()
    {
        var listener = new Listener(0, NullLoggerFactory.Instance, bridge: true);
        var acceptedTcs = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var packetTcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        listener.ClientAccepted += (_, args) =>
        {
            args.AcceptedConnection.PacketReceived += packet =>
            {
                packetTcs.TrySetResult(packet.ToArray());
                return ValueTask.CompletedTask;
            };
            acceptedTcs.TrySetResult(args.AcceptedConnection);
            _ = args.AcceptedConnection.BeginReceiveAsync();
        };

        listener.Start();
        try
        {
            Assert.That(listener.IsBound, Is.True);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort);
            var stream = client.GetStream();
            await stream.WriteAsync("PROXY TCP4 198.51.100.77 127.0.0.1 45000 44405\r\n"u8.ToArray());
            await stream.WriteAsync(new byte[] { 0xC1, 0x04, 0xF4, 0x06 });
            await stream.FlushAsync();

            var conn = await acceptedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(conn.EndPoint?.ToString(), Is.EqualTo("198.51.100.77:45000"));
            var frame = await packetTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(frame, Is.EqualTo(new byte[] { 0xC1, 0x04, 0xF4, 0x06 }));
            await conn.DisconnectAsync();
        }
        finally
        {
            listener.Stop();
        }
    }

    [Test]
    public async Task ListenerRejectsSpoofedProxyOnPublicPortAndRunsCleanupOnce()
    {
        var listener = new Listener(0, NullLoggerFactory.Instance, bridge: false);
        var cleanupCount = 0;
        var rejectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        listener.ClientAccepting += (_, args) =>
        {
            args.RegisterCleanup(() => Interlocked.Increment(ref cleanupCount));
            args.Cancel = true;
            rejectedTcs.TrySetResult(true);
        };

        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort);
            await rejectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(50);
            Assert.That(cleanupCount, Is.EqualTo(1));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Test]
    public void BridgeListenerHostStatesAndEndpointRegistryOrdering()
    {
        Assert.That(BridgeListenerHost.RetryDelay(1), Is.EqualTo(TimeSpan.FromMilliseconds(250)));
        Assert.That(BridgeListenerHost.RetryDelay(2), Is.EqualTo(TimeSpan.FromMilliseconds(500)));
        Assert.That(BridgeListenerHost.RetryDelay(3), Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(BridgeListenerHost.RetryDelay(4), Is.EqualTo(TimeSpan.FromSeconds(2)));
        Assert.That(BridgeListenerHost.RetryDelay(5), Is.EqualTo(TimeSpan.FromSeconds(4)));
        Assert.That(BridgeListenerHost.RetryDelay(6), Is.EqualTo(TimeSpan.FromSeconds(5)));
        Assert.That(BridgeListenerHost.RetryDelay(99), Is.EqualTo(TimeSpan.FromSeconds(5)));

        using (var offHost = new BridgeListenerHost(44405, 0, null, p => new Listener(p, NullLoggerFactory.Instance, true), NullLogger.Instance))
        {
            offHost.Start();
            Assert.That(offHost.State, Is.EqualTo(EndpointBindState.Off));
            Assert.That(offHost.BridgePort, Is.Null);
        }

        using (var errHost = new BridgeListenerHost(55536, 10000, null, p => new Listener(p, NullLoggerFactory.Instance, true), NullLogger.Instance))
        {
            errHost.Start();
            Assert.That(errHost.State, Is.EqualTo(EndpointBindState.ConfigError));
            Assert.That(errHost.Error, Is.Not.Null.And.Not.Empty);
        }

        using (var badEnvHost = new BridgeListenerHost(44405, 0, "bad env", p => new Listener(p, NullLoggerFactory.Instance, true), NullLogger.Instance))
        {
            badEnvHost.Start();
            Assert.That(badEnvHost.State, Is.EqualTo(EndpointBindState.ConfigError));
            Assert.That(badEnvHost.Error, Is.EqualTo("bad env"));
        }

        using (var boundHost = new BridgeListenerHost(0, 10000, null, _ => new Listener(0, NullLoggerFactory.Instance, true), NullLogger.Instance))
        {
            Assert.That(boundHost.State, Is.EqualTo(EndpointBindState.ConfigError)); // port 0 rejected by BridgePortFor
        }

        using (var liveHost = new BridgeListenerHost(44405, 10000, null, _ => new Listener(0, NullLoggerFactory.Instance, true), NullLogger.Instance))
        {
            liveHost.Start();
            Assert.That(liveHost.State, Is.EqualTo(EndpointBindState.Bound));
            Assert.That(liveHost.IsBound, Is.True);
            Assert.That(liveHost.BoundUtc, Is.Not.Null);
            liveHost.Stop();
            Assert.That(liveHost.State, Is.EqualTo(EndpointBindState.Stopped));
        }

        using var reg1 = EndpointRegistry.Register(() => new EndpointSnapshot("GameServer", 1, null, "0.0.0.0", 45901, EndpointBindState.Bound, "127.0.0.1", 45901, "127.0.0.1", 55901, EndpointBindState.Bound, null, 0, null));
        using var reg2 = EndpointRegistry.Register(() => new EndpointSnapshot("ConnectServer", 0, null, "0.0.0.0", 44406, EndpointBindState.Bound, "127.0.0.1", 44406, "127.0.0.1", 54406, EndpointBindState.Bound, null, 0, null));
        using var reg3 = EndpointRegistry.Register(() => new EndpointSnapshot("ChatServer", null, null, "0.0.0.0", 45980, EndpointBindState.Bound, "127.0.0.1", 45980, "127.0.0.1", 55980, EndpointBindState.Bound, null, 0, null));
        using var reg4 = EndpointRegistry.Register(() => new EndpointSnapshot("ConnectServer", 0, null, "0.0.0.0", 44405, EndpointBindState.Bound, "127.0.0.1", 44405, "127.0.0.1", 54405, EndpointBindState.Bound, null, 0, null));

        var snapshot = EndpointRegistry.Snapshot();
        Assert.That(snapshot.Select(s => (s.Role, s.PrimaryPort)), Is.EqualTo(new[]
        {
            ("ChatServer", 45980),
            ("ConnectServer", 44405),
            ("ConnectServer", 44406),
            ("GameServer", 45901),
        }));
    }
}
