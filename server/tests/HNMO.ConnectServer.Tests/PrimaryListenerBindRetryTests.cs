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

    /// <summary>Default bind retry window covers at least 30 seconds for transient ephemeral port holds.</summary>
    [Test]
    public void DefaultBindRetryWindowCoversAtLeastThirtySeconds()
    {
        var total = this._savedDelays.Aggregate(TimeSpan.Zero, (acc, d) => acc + d);
        Assert.That(total, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(30)));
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
    public void ActiveListenerPortClashStillFails_EvenWithReuseAddress()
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

    private static IConnectServerSettings CreateSettings(int port)
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns((byte)6);
        client.SetupGet(c => c.Episode).Returns((byte)3);
        client.SetupGet(c => c.Description).Returns("Test");

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ServerId).Returns(1);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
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
            return (((IPEndPoint)first.LocalEndpoint).Port, ((IPEndPoint)second.LocalEndpoint).Port);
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
