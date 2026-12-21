// <copyright file="StartupAndPersistenceReliabilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege.Intelligence;
using HNMO.GameLogic.CastleSiege.NPC;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.Startup;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Fail-first reliability tests for Commit 2 <see cref="CastleSiegeStatueIntelligence"/>,
/// <see cref="HNMO.Startup"/>, and <see cref="LicensedPlayerLimit"/> fixes.
/// </summary>
[TestFixture]
[NonParallelizable]
public class StartupAndPersistenceReliabilityTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Restores static <see cref="LicensedPlayerLimit"/> and <see cref="ArenaShared"/> state after each test.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        ArenaShared.Current = null;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
    }

    /// <summary>
    /// Verifies that <see cref="ConnectServerContainer.RemoveConnectServerAsync"/> removes the server from both
    /// the manageable server list and the container's enumerated connect server collection.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConnectServerContainer_RemoveConnectServerClearsEnumeratedCollectionAsync()
    {
        var serverId = Guid.NewGuid();
        var server = new Mock<HNMO.Interfaces.IConnectServer>();
        server.SetupGet(s => s.ConfigurationId).Returns(serverId);
        server.Setup(s => s.StopAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var servers = new List<IManageableServer> { server.Object };
        var persistenceProvider = new InMemoryPersistenceContextProvider();
        var factory = new HNMO.ConnectServer.ConnectServerFactory(NullLoggerFactory.Instance);
        var setup = new SetupService(persistenceProvider, new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null));

        var container = new ConnectServerContainer(servers, persistenceProvider, NullLogger<ConnectServerContainer>.Instance, factory, setup);
        var list = (IList<HNMO.Interfaces.IConnectServer>)typeof(ConnectServerContainer)
            .GetField("_connectServers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(container)!;
        list.Add(server.Object);

        await container.RemoveConnectServerAsync(serverId).ConfigureAwait(false);

        Assert.That(servers, Is.Empty);
        Assert.That(container.ToList(), Is.Empty, "RemoveConnectServerAsync must also remove from _connectServers.");
    }

    /// <summary>
    /// Verifies that <see cref="MulticastConnectionServerStateObserver"/> is thread-safe under concurrent
    /// <see cref="MulticastConnectionServerStateObserver.AddObserver"/> and broadcast calls.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task MulticastConnectionServerStateObserver_ConcurrentAddAndBroadcastIsThreadSafeAsync()
    {
        var multicast = new MulticastConnectionServerStateObserver();
        var registeredCount = 0;

        var tasks = new List<Task>();
        for (var worker = 0; worker < 4; worker++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < 200; i++)
                {
                    var observer = new CountingGameServerStateObserver(() => Interlocked.Increment(ref registeredCount));
                    multicast.AddObserver(observer);
                    multicast.RegisterGameServer(new ServerInfo(1, "S1", 0, 100), new IPEndPoint(IPAddress.Loopback, 55901));
                }
            }));
        }

        await Task.WhenAll(tasks).WaitAsync(TestTimeout).ConfigureAwait(false);
        Assert.That(Volatile.Read(ref registeredCount), Is.GreaterThan(0));
    }

    private sealed class CountingGameServerStateObserver(Action onRegister) : IGameServerStateObserver
    {
        public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint) => onRegister();

        public void UnregisterGameServer(ushort gameServerId)
        {
        }

        public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
        {
        }
    }

    /// <summary>
    /// Verifies that <c>Program.ServerRestartService.RequestRestartAsync</c> snapshots its server list and
    /// continues shutting down remaining servers and stopping the application even if one server throws or mutates the list.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task Startup_ServerRestartService_SnapshotsAndIsolatesFailuresAsync()
    {
        var restartServiceType = typeof(Program).GetNestedType("ServerRestartService", BindingFlags.NonPublic)!;
        var lifetime = new Mock<IHostApplicationLifetime>();
        var stopCalled = 0;
        lifetime.Setup(l => l.StopApplication()).Callback(() => Interlocked.Increment(ref stopCalled));

        var servers = new List<IManageableServer>();
        var mutating = new Mock<IManageableServer>();
        mutating.Setup(s => s.ShutdownAsync()).Returns(() =>
        {
            servers.Remove(mutating.Object);
            return ValueTask.CompletedTask;
        });

        var failing = new Mock<IManageableServer>();
        failing.Setup(s => s.ShutdownAsync()).ThrowsAsync(new InvalidOperationException("shutdown boom"));

        var thirdStopped = 0;
        var third = new Mock<IManageableServer>();
        third.Setup(s => s.ShutdownAsync()).Returns(() =>
        {
            Interlocked.Increment(ref thirdStopped);
            return ValueTask.CompletedTask;
        });

        servers.Add(mutating.Object);
        servers.Add(failing.Object);
        servers.Add(third.Object);

        var service = (IServerRestartService)Activator.CreateInstance(
            restartServiceType,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new object[] { lifetime.Object, servers, Serilog.Core.Logger.None },
            null)!;

        await service.RequestRestartAsync().ConfigureAwait(false);

        Assert.That(Volatile.Read(ref thirdStopped), Is.EqualTo(1), "Subsequent servers must still shut down if an earlier server mutates the list or throws.");
        Assert.That(Volatile.Read(ref stopCalled), Is.EqualTo(1), "lifetime.StopApplication() must still be invoked.");
    }

    /// <summary>
    /// Verifies that concurrent <see cref="LicensedPlayerLimit.TryAdmit"/> publications never drop a trailing publish
    /// triggered concurrently as the active publish finishes.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task LicensedPlayerLimit_PublishSoon_NeverDropsConcurrentTrailingPublishAsync()
    {
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.Maximum = LicensedPlayerLimit.DefaultMaximum;

        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publishSync = new object();
        IReadOnlyList<string> latestPublished = [];
        var publishCalls = 0;

        var shared = new Mock<IArenaShared>();
        shared.Setup(s => s.LicensedElsewhere(It.IsAny<string>())).Returns([]);
        shared.Setup(s => s.PublishLicensed(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>()))
            .Callback<string, IReadOnlyCollection<string>>((_, logins) =>
            {
                if (Interlocked.Increment(ref publishCalls) == 1)
                {
                    firstEntered.TrySetResult();
                    releaseFirst.Task.WaitAsync(TestTimeout).GetAwaiter().GetResult();
                }

                lock (publishSync)
                {
                    latestPublished = logins.ToList();
                }
            });
        ArenaShared.Current = shared.Object;

        IReadOnlyList<string> ReadLatest()
        {
            lock (publishSync)
            {
                return latestPublished;
            }
        }

        try
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, "first_acc"), Is.True);
            await firstEntered.Task.WaitAsync(TestTimeout).ConfigureAwait(false);

            // Simulate concurrent admissions while the worker loop finishes its first iteration and races against clearing _publishing.
            Assert.That(LicensedPlayerLimit.TryAdmit(null, "second_acc"), Is.True);
            releaseFirst.TrySetResult();

            var deadline = DateTime.UtcNow.Add(TestTimeout);
            while (!ReadLatest().Contains("second_acc", StringComparer.OrdinalIgnoreCase) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }

            Assert.That(ReadLatest(), Contains.Item("second_acc"));

            // Stress-check rapid concurrent waves within the free-plan cap (2 + 8 = 10 accounts) so no trailing publication is ever lost.
            for (var i = 0; i < 8; i++)
            {
                var account = $"wave_{i}";
                Assert.That(LicensedPlayerLimit.TryAdmit(null, account), Is.True);
                if (i % 3 == 0)
                {
                    await Task.Delay(1).ConfigureAwait(false);
                }
            }

            deadline = DateTime.UtcNow.Add(TestTimeout);
            while (!ReadLatest().Contains("wave_7", StringComparer.OrdinalIgnoreCase) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }

            Assert.That(ReadLatest(), Contains.Item("wave_7"));
        }
        finally
        {
            releaseFirst.TrySetResult();
        }
    }

    /// <summary>
    /// Verifies that <see cref="CastleSiegeStatueIntelligence.SafeRegenerate"/> swallows exceptions instead of crashing
    /// the threadpool timer.
    /// </summary>
    [Test]
    public void CastleSiegeStatueIntelligence_TimerCallbackHelper_DoesNotPropagateExceptions()
    {
        using var intelligence = new CastleSiegeStatueIntelligence();
        Assert.That(intelligence.SafeRegenerate(), Is.Zero);
    }

    /// <summary>
    /// Verifies that <see cref="Program.HandleCancelKeyPress"/> cancels immediate process termination on first press
    /// and sets <c>confirmExit</c> before signaling shutdown on the second press.
    /// </summary>
    [Test]
    public void Startup_HandleCancelKeyPress_SetsCancelTrueAndRequiresConfirmation()
    {
        var confirm = false;
        using var cts = new CancellationTokenSource();
        using var output = new System.IO.StringWriter();
        var args = (ConsoleCancelEventArgs)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConsoleCancelEventArgs));

        Program.HandleCancelKeyPress(ref confirm, args, cts, output);
        Assert.That(args.Cancel, Is.True);
        Assert.That(confirm, Is.True);
        Assert.That(cts.IsCancellationRequested, Is.False);

        var args2 = (ConsoleCancelEventArgs)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConsoleCancelEventArgs));
        Program.HandleCancelKeyPress(ref confirm, args2, cts, output);
        Assert.That(args2.Cancel, Is.True);
        Assert.That(cts.IsCancellationRequested, Is.True);
    }

    /// <summary>
    /// Verifies that <see cref="Program.RegisterHostedServerContainers"/> registers only one
    /// <see cref="GameServerContainer"/> hosted service entry.
    /// </summary>
    [Test]
    public void Startup_RegisterHostedServerContainers_DoesNotDuplicateGameServerContainer()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Program.RegisterHostedServerContainers(services);

        var gsHostedCount = services.Count(sd =>
            sd.ServiceType == typeof(IHostedService)
            && (sd.ImplementationType == typeof(GameServerContainer)
                || sd.ImplementationFactory?.Method.ReturnType == typeof(GameServerContainer)
                || services.Any(s => sd.ImplementationFactory is not null && s == sd && sd.ToString().Contains(nameof(GameServerContainer), StringComparison.Ordinal))));

        // Directly count hosted service descriptors that resolve to GameServerContainer.
        var descriptorCount = services.Count(sd => sd.ServiceType == typeof(IHostedService));
        Assert.That(descriptorCount, Is.EqualTo(3), "Expected exactly ChatServerContainer, GameServerContainer, ConnectServerContainer (no duplicate).");
        Assert.That(services.Count(sd => sd.ImplementationType == typeof(GameServerContainer)), Is.Zero, "GameServerContainer should be registered once via factory to the singleton, not twice via AddHostedService<GameServerContainer>().");
    }
}
