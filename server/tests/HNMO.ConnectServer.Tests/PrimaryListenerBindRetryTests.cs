// <copyright file="PrimaryListenerBindRetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer.Tests;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// ConnectServer primary port bind retry tests (i179): a temporary port clash retries for a bounded window with a
/// warning naming the port; a permanent clash leaves <see cref="ConnectServer.ServerState"/> stopped and never logs
/// "Finished starting".
/// </summary>
[TestFixture]
[NonParallelizable]
public class PrimaryListenerBindRetryTests
{
    private IReadOnlyList<TimeSpan> _savedDelays = null!;
    private int _savedOffset;

    /// <summary>Saves static settings.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedDelays = ClientListener.BindRetryDelays;
        this._savedOffset = ProxyHeader.BridgePortOffset;
        ClientListener.BindRetryDelays =
        [
            TimeSpan.FromMilliseconds(40),
            TimeSpan.FromMilliseconds(40),
            TimeSpan.FromMilliseconds(40),
        ];
    }

    /// <summary>Restores static settings.</summary>
    [TearDown]
    public void TearDown()
    {
        ClientListener.BindRetryDelays = this._savedDelays;
        ProxyHeader.BridgePortOffset = this._savedOffset;
    }

    /// <summary>When the held port is released within the retry window, ConnectServer warns, binds, and starts.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TemporaryPortClashRetriesWithWarningAndStartsAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var blocker = new TcpListener(IPAddress.Any, port);
        blocker.Start();

        var loggerFactory = new RecordingLoggerFactory();
        var server = new ConnectServer(CreateSettings(port), loggerFactory);
        try
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(55).ConfigureAwait(false);
                blocker.Stop();
            });

            await server.StartAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.That(server.ServerState, Is.EqualTo(ServerState.Started));
            Assert.That(
                loggerFactory.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains(port.ToString())),
                Is.True,
                "expected a warning naming the clashing port");
            Assert.That(
                loggerFactory.Entries.Any(e => e.Level == LogLevel.Information && e.Message.Contains("Finished starting")),
                Is.True);
        }
        finally
        {
            blocker.Stop();
            await server.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>When the port remains held past all retries, ConnectServer stays Stopped and never logs Finished starting.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PermanentPortClashStaysStoppedWithoutFinishedStartingLogAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var blocker = new TcpListener(IPAddress.Any, port);
        blocker.Start();

        var loggerFactory = new RecordingLoggerFactory();
        var server = new ConnectServer(CreateSettings(port), loggerFactory);
        try
        {
            await server.StartAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
            Assert.That(
                loggerFactory.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains(port.ToString())),
                Is.EqualTo(ClientListener.BindRetryDelays.Count));
            Assert.That(
                loggerFactory.Entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains(port.ToString())),
                Is.True);
            Assert.That(
                loggerFactory.Entries.Any(e => e.Message.Contains("Finished starting")),
                Is.False,
                "must not log Finished starting when bind failed");
        }
        finally
        {
            blocker.Stop();
            await server.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>A port which is let go long after the start gave up is opened then, without a restart.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APortWhichIsLetGoLaterIsOpenedThenAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var blocker = new TcpListener(IPAddress.Any, port);
        blocker.Start();
        var server = new ConnectServer(CreateSettings(port), new RecordingLoggerFactory()) { StartAgainDelay = TimeSpan.FromMilliseconds(50) };
        try
        {
            await server.StartAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(server.ServerState, Is.Not.EqualTo(ServerState.Started));
            await Task.Delay(500).ConfigureAwait(false);
            EndpointSnapshot Entry() => EndpointRegistry.Snapshot().Single(e => e.Role == "ConnectServer" && e.PrimaryPort == port);
            Assert.That((Entry().PrimaryState, Entry().PrimaryError), Is.EqualTo((EndpointBindState.Stopped, "another program uses the port")), "the launcher can name the closed port");
            blocker.Stop();
            Assert.That(() => server.ServerState, Is.EqualTo(ServerState.Started).After(5000, 20));
            Assert.That((Entry().PrimaryState, Entry().PrimaryError), Is.EqualTo((EndpointBindState.Bound, (string?)null)));
        }
        finally
        {
            blocker.Stop();
            await server.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>A server which is stopped while its port is taken stays stopped.</summary>
    /// <param name="wait">How long after the start it is stopped: while the start itself waits, or after it gave up.</param>
    /// <returns>A task.</returns>
    [TestCase(20)]
    [TestCase(400)]
    public async Task AStoppedServerDoesNotOpenItsPortLaterAsync(int wait)
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var blocker = new TcpListener(IPAddress.Any, port);
        blocker.Start();
        var server = new ConnectServer(CreateSettings(port), new RecordingLoggerFactory()) { StartAgainDelay = TimeSpan.FromMilliseconds(100) };
        var start = server.StartAsync(CancellationToken.None);
        await Task.Delay(wait).ConfigureAwait(false);
        await server.ShutdownAsync().ConfigureAwait(false);
        blocker.Stop();
        await start.ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        using var free = new TcpListener(IPAddress.Any, port);
        Assert.DoesNotThrow(free.Start);
    }

    /// <summary>Default bind retry window is longer than the minute for which Linux keeps the port of a closed connection.</summary>
    [Test]
    public void DefaultBindRetryWindowCoversAtLeastThirtySeconds()
    {
        var total = this._savedDelays.Aggregate(TimeSpan.Zero, (acc, d) => acc + d);
        Assert.That(total, Is.GreaterThan(TimeSpan.FromSeconds(60)));
    }

    /// <summary>ConnectServer starts and stops 20 consecutive times on the same port without SocketException.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwentyConsecutiveStartStopCycles_RebindSamePortCleanlyAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var loggerFactory = new RecordingLoggerFactory();

        for (var i = 0; i < 20; i++)
        {
            var server = new ConnectServer(CreateSettings(port), loggerFactory);
            try
            {
                await server.StartAsync(CancellationToken.None).ConfigureAwait(false);
                Assert.That(server.ServerState, Is.EqualTo(ServerState.Started), $"cycle {i + 1}");
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
                Assert.That(probe.Connected, Is.True, $"cycle {i + 1} probe");
            }
            finally
            {
                await server.ShutdownAsync().ConfigureAwait(false);
            }
        }

        Assert.That(
            loggerFactory.Entries.Any(e => e.Level == LogLevel.Error),
            Is.False,
            "expected zero error logs across 20 consecutive start/stop cycles");
    }

    /// <summary>A second Listener on a port already actively listening must still fail with AddressAlreadyInUse.</summary>
    [Test]
    public void ActiveListenerPortClashStillFails()
    {
        var (port, _) = GetFreePortPair();
        var loggerFactory = new RecordingLoggerFactory();
        var first = new Listener(port, null, null, loggerFactory);
        var second = new Listener(port, null, null, loggerFactory);
        first.Start(10);
        try
        {
            var ex = Assert.Throws<SocketException>(() => second.Start(10));
            Assert.That(ex!.SocketErrorCode, Is.EqualTo(SocketError.AddressAlreadyInUse));
            Assert.That(second.IsBound, Is.False);
        }
        finally
        {
            second.Stop();
            first.Stop();
        }
    }

    /// <summary>
    /// Verifies ConnectServer enforces an idle timeout (including safe positive fallback when configured as
    /// <see cref="TimeSpan.Zero"/>) that disconnects half-open sockets on both primary and bridge listeners while
    /// keeping active clients connected.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task HalfOpenSockets_PrimaryAndBridge_DropAfterIdleTimeout_AndActiveClientStaysAliveAsync()
    {
        var (zeroPort, zeroBridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = zeroBridgePort - zeroPort;
        var loggerFactory = new RecordingLoggerFactory();

        // Zero Timeout must fall back to a positive idle timeout instead of 50ms immediate disconnect or null listener timeout.
        var zeroServer = new ConnectServer(CreateSettings(zeroPort, TimeSpan.Zero), loggerFactory);
        try
        {
            await zeroServer.StartAsync(CancellationToken.None).ConfigureAwait(false);
            using var zeroClient = new TcpClient();
            await zeroClient.ConnectAsync(IPAddress.Loopback, zeroPort).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            var zeroStream = zeroClient.GetStream();
            var zHello = new byte[16];
            var zLen = await zeroStream.ReadAsync(zHello).AsTask().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(zLen, Is.GreaterThanOrEqualTo(4));
            var snapshot = zeroServer.ClientListener.SnapshotClients();
            Assert.That(snapshot, Has.Count.EqualTo(1));
            Assert.That(snapshot[0].Timeout, Is.GreaterThan(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            await zeroServer.ShutdownAsync().ConfigureAwait(false);
        }

        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var settings = CreateSettings(port, TimeSpan.FromMilliseconds(350));
        var server = new ConnectServer(settings, loggerFactory);
        try
        {
            await server.StartAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(server.ServerState, Is.EqualTo(ServerState.Started));

            // 1. Half-open raw socket on primary listener sends no bytes -> dropped by idle timeout.
            using var halfOpenPrimary = new TcpClient();
            await halfOpenPrimary.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            var primaryStream = halfOpenPrimary.GetStream();
            var helloBuf = new byte[16];
            var helloLen = await primaryStream.ReadAsync(helloBuf).AsTask().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(helloLen, Is.GreaterThanOrEqualTo(4));

            var drainBuf = new byte[16];
            var primaryClosed = await primaryStream.ReadAsync(drainBuf).AsTask().WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            Assert.That(primaryClosed, Is.Zero, "Half-open primary ConnectServer socket must close after idle timeout.");

            // 2. Half-open bridge socket sends PROXY line then stalls -> dropped by idle timeout.
            using var halfOpenBridge = new TcpClient();
            await halfOpenBridge.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            var bridgeStream = halfOpenBridge.GetStream();
            var proxyBytes = System.Text.Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.10 127.0.0.1 55000 {port}\r\n");
            await bridgeStream.WriteAsync(proxyBytes).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            var bridgeHello = await bridgeStream.ReadAsync(helloBuf).AsTask().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(bridgeHello, Is.GreaterThanOrEqualTo(4));

            var bridgeClosed = await bridgeStream.ReadAsync(drainBuf).AsTask().WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            Assert.That(bridgeClosed, Is.Zero, "Half-open bridge ConnectServer socket must close after idle timeout.");

            // 3. Negative control: active client sending valid ConnectServer F4 06 keepalive packets stays alive past timeout.
            using var activeClient = new TcpClient();
            await activeClient.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            var activeStream = activeClient.GetStream();
            var activeHello = await activeStream.ReadAsync(helloBuf).AsTask().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(activeHello, Is.GreaterThanOrEqualTo(4));

            byte[] serverListReq = [0xC1, 0x04, 0xF4, 0x06];
            for (var i = 0; i < 4; i++)
            {
                await Task.Delay(150).ConfigureAwait(false);
                await activeStream.WriteAsync(serverListReq).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                var resp = new byte[64];
                var read = await activeStream.ReadAsync(resp).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                Assert.That(read, Is.GreaterThan(0), $"Active client dropped early at iteration {i + 1}");
            }
        }
        finally
        {
            await server.ShutdownAsync().ConfigureAwait(false);
        }
    }

    private static IConnectServerSettings CreateSettings(int port) => CreateSettings(port, TimeSpan.FromMinutes(5));

    private static IConnectServerSettings CreateSettings(int port, TimeSpan timeout)
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns((byte)6);
        client.SetupGet(c => c.Episode).Returns((byte)3);
        client.SetupGet(c => c.Description).Returns("Test");

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ServerId).Returns(1);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(timeout);
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.MaxConnectionsPerAddress).Returns(30);
        settings.SetupGet(s => s.CheckMaxConnectionsPerAddress).Returns(false);
        settings.SetupGet(s => s.MaxConnections).Returns(100);
        settings.SetupGet(s => s.MaxFtpRequests).Returns(10);
        settings.SetupGet(s => s.MaxIpRequests).Returns(10);
        settings.SetupGet(s => s.MaxServerListRequests).Returns(20);
        settings.SetupGet(s => s.CurrentPatchVersion).Returns([1, 3, 0x2B]);
        settings.SetupGet(s => s.PatchAddress).Returns("127.0.0.1");
        settings.SetupGet(s => s.Client).Returns(client.Object);
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());
        return settings.Object;
    }

    private static (int Port, int BridgePort) GetFreePortPair()
    {
        var first = new TcpListener(IPAddress.Loopback, 0);
        var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        try
        {
            var p1 = ((IPEndPoint)first.LocalEndpoint).Port;
            var p2 = ((IPEndPoint)second.LocalEndpoint).Port;
            return p1 < p2 ? (p1, p2) : (p2, p1);
        }
        finally
        {
            first.Stop();
            second.Stop();
        }
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.Entries);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
