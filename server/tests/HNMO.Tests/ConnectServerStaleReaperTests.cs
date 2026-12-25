// <copyright file="ConnectServerStaleReaperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ConnectServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for the background stale remote game server reaper loop in <see cref="ConnectServerContainer"/> (AN-1).
/// </summary>
[TestFixture]
public sealed class ConnectServerStaleReaperTests
{
    /// <summary>
    /// Verifies the background <see cref="PeriodicTimer"/> loop expires stale remote registrations while preserving
    /// fresh remote registrations and local in-process registrations.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BackgroundReaperExpiresOnlyStaleRemoteRegistrationsAsync()
    {
        var logger = new RecordingLogger<ConnectServerContainer>();
        using var container = CreateContainer(logger);
        container.ReaperInterval = TimeSpan.FromMilliseconds(20);
        container.ReaperLeaseTtl = ConnectServer.DefaultLeaseTtl;

        var connectServer = CreateConnectServer();
        var endpoint = new IPEndPoint(IPAddress.Parse("203.0.113.10"), 55901);

        // Remote stale (id 1), remote fresh (id 2), and local in-process (id 3).
        connectServer.Register(new ConnectServerRegisterRequest(1, "Remote Stale", 1, 100, "203.0.113.10", 55901));
        connectServer.Register(new ConnectServerRegisterRequest(2, "Remote Fresh", 2, 100, "203.0.113.10", 55902));
        connectServer.RegisterGameServer(new ServerInfo(3, "Local AllInOne", 3, 100), endpoint);
        var registeredAt = connectServer.GetLastSeenUtc(1)!.Value;
        Assert.That(connectServer.RecordHeartbeat(2, 5, registeredAt.AddSeconds(25)), Is.True);

        AddConnectServer(container, connectServer);
        var nowTicks = registeredAt.AddSeconds(40).Ticks;
        container.UtcNowProvider = () => new DateTime(Interlocked.Read(ref nowTicks), DateTimeKind.Utc);

        await container.StartAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await WaitUntilAsync(
                () => !connectServer.ConnectInfos.ContainsKey(1),
                TimeSpan.FromSeconds(3),
                "Expected stale remote server 1 to be expired by the background reaper.").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(connectServer.ConnectInfos.ContainsKey(1), Is.False, "Stale remote server must be removed.");
                Assert.That(connectServer.ConnectInfos.ContainsKey(2), Is.True, "Fresh remote server must remain registered.");
                Assert.That(connectServer.ConnectInfos.ContainsKey(3), Is.True, "Local AllInOne server must never expire.");
            });
        }
        finally
        {
            await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }

        Assert.That(GetReaperTask(container), Is.Null, "StopAsync must clear and finish the reaper loop.");
    }

    /// <summary>
    /// Verifies non-cancellation exceptions inside a reaper tick are caught, logged, and do not terminate the loop.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BackgroundReaperLogsAndContinuesAfterTransientExceptionAsync()
    {
        var logger = new RecordingLogger<ConnectServerContainer>();
        using var container = CreateContainer(logger);
        container.ReaperInterval = TimeSpan.FromMilliseconds(20);
        container.ReaperLeaseTtl = ConnectServer.DefaultLeaseTtl;

        var connectServer = CreateConnectServer();
        connectServer.Register(new ConnectServerRegisterRequest(7, "Remote Stale", 0, 100, "203.0.113.7", 55907));
        var registeredAt = connectServer.GetLastSeenUtc(7)!.Value;
        AddConnectServer(container, connectServer);

        var attempts = 0;
        container.UtcNowProvider = () =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new InvalidOperationException("Simulated transient reaper failure.");
            }

            return registeredAt.AddMinutes(5);
        };

        await container.StartAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await WaitUntilAsync(
                () => !connectServer.ConnectInfos.ContainsKey(7),
                TimeSpan.FromSeconds(3),
                "Expected reaper loop to continue after transient exception and expire server 7.").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(Volatile.Read(ref attempts), Is.GreaterThanOrEqualTo(2));
                Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException), Is.True);
            });
        }
        finally
        {
            await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies <see cref="ConnectServerContainer.StopAsync"/> and <see cref="ConnectServerContainer.Dispose"/> cancel
    /// and dispose the background loop cleanly across restarts and repeated dispose calls.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BackgroundReaperStopsRestartsAndDisposesCleanlyAsync()
    {
        var container = CreateContainer(new RecordingLogger<ConnectServerContainer>());
        container.ReaperInterval = TimeSpan.FromMilliseconds(25);
        var ticks = 0;
        var connectServer = CreateConnectServer();
        AddConnectServer(container, connectServer);
        container.UtcNowProvider = () =>
        {
            Interlocked.Increment(ref ticks);
            return DateTime.UtcNow;
        };

        await container.StartAsync(CancellationToken.None).ConfigureAwait(false);
        await WaitUntilAsync(() => Volatile.Read(ref ticks) >= 1, TimeSpan.FromSeconds(3), "Expected first reaper tick.").ConfigureAwait(false);

        await container.StopAsync(CancellationToken.None).ConfigureAwait(false);
        var ticksAfterStop = Volatile.Read(ref ticks);
        await Task.Delay(120).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(GetReaperTask(container), Is.Null);
            Assert.That(Volatile.Read(ref ticks), Is.EqualTo(ticksAfterStop), "Reaper must not run after StopAsync.");
        });

        // Re-add server after StopAsync cleared _connectServers, restart, then clean up via Dispose().
        AddConnectServer(container, connectServer);
        await container.StartAsync(CancellationToken.None).ConfigureAwait(false);
        var secondLoop = GetReaperTask(container);
        Assert.That(secondLoop, Is.Not.Null);

        container.Dispose();
        container.Dispose();
        Assert.Multiple(() =>
        {
            Assert.That(secondLoop!.IsCompleted, Is.True);
            Assert.That(GetReaperTask(container), Is.Null);
        });
    }

    private static ConnectServerContainer CreateContainer(ILogger<ConnectServerContainer> logger)
    {
        var servers = new List<IManageableServer>();
        var persistenceProvider = new InMemoryPersistenceContextProvider();
        var factory = new ConnectServerFactory(NullLoggerFactory.Instance);
        var setup = new SetupService(persistenceProvider, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        return new ConnectServerContainer(servers, persistenceProvider, logger, factory, setup);
    }

    private static ConnectServer CreateConnectServer()
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns((byte)6);
        client.SetupGet(c => c.Episode).Returns((byte)3);
        client.SetupGet(c => c.Description).Returns("Test");

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(0);
        settings.SetupGet(s => s.ServerId).Returns(1);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.Client).Returns(client.Object);
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());

        return new ConnectServer(settings.Object, new NullLoggerFactory());
    }

    private static void AddConnectServer(ConnectServerContainer container, HNMO.Interfaces.IConnectServer server)
    {
        var list = (IList<HNMO.Interfaces.IConnectServer>)typeof(ConnectServerContainer)
            .GetField("_connectServers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(container)!;
        list.Add(server);
    }

    private static Task? GetReaperTask(ConnectServerContainer container)
        => (Task?)typeof(ConnectServerContainer)
            .GetField("_reaperTask", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(container);

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout, string failureMessage)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.Fail(failureMessage);
    }

    private sealed record LogEntry(LogLevel Level, Exception? Exception, string Message);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        private readonly Lock _lock = new();
        private readonly List<LogEntry> _entries = new();

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (this._lock)
                {
                    return this._entries.ToList();
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (this._lock)
            {
                this._entries.Add(new LogEntry(logLevel, exception, formatter(state, exception)));
            }
        }
    }
}
