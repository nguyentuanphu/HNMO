// <copyright file="RestartH4ContainerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;

/// <summary>
/// J4 container-level tests for <see cref="ServerContainerBase.RestartAllAsync"/> and <see cref="GameServerContainer"/>:
/// manager-level concurrency lock, partial failure reporting, and readiness timeout.
/// </summary>
[TestFixture]
public class RestartH4ContainerTests
{
    [Test]
    public async Task ServerContainerBase_BlocksConcurrentRestartAllAsync_WithRestartInProgressExceptionAsync()
    {
        var tcs = new TaskCompletionSource();
        var container = new BlockingTestContainer(tcs.Task);

        var first = container.RestartAllAsync(false).AsTask();
        Assert.ThrowsAsync<RestartInProgressException>(() => container.RestartAllAsync(false).AsTask());

        tcs.SetResult();
        await first.ConfigureAwait(false);
    }

    [Test]
    public async Task GameServerContainer_TwoServers_OneFailsToStart_StillStartsSecondAndReportsPartialFailureAsync()
    {
        var gs1 = new Mock<IGameServer>();
        gs1.SetupGet(s => s.Id).Returns(0);
        gs1.SetupGet(s => s.Description).Returns("Season 6.3");
        gs1.Setup(s => s.StartAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Host=10.0.0.1;Password=secret"));

        var gs2 = new Mock<IGameServer>();
        gs2.SetupGet(s => s.Id).Returns(1);
        gs2.SetupGet(s => s.Description).Returns("Season 9");
        gs2.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        gs2.Setup(s => s.StartAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        using var container = CreateContainerWithServers(gs1.Object, gs2.Object);
        var ex = Assert.ThrowsAsync<GameServerRestartException>(() => InvokeStartListenersAsync(container));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.FailedCount, Is.EqualTo(1));
            Assert.That(ex.TotalCount, Is.EqualTo(2));
            Assert.That(ex.FailedServers, Is.EqualTo(new[] { "Season 6.3" }));
            Assert.That(ex.Message, Does.Not.Contain("secret"));
            gs2.Verify(s => s.StartAsync(It.IsAny<CancellationToken>()), Times.Once);
        });
    }

    [Test]
    public void GameServerContainer_TwoServers_OneTimesOutWaitingForStarted_ReportsTimeoutServer()
    {
        var gs1 = new Mock<IGameServer>();
        gs1.SetupGet(s => s.Id).Returns(0);
        gs1.SetupGet(s => s.Description).Returns("Season 6.3");
        gs1.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        gs1.Setup(s => s.StartAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var gs2 = new Mock<IGameServer>();
        gs2.SetupGet(s => s.Id).Returns(1);
        gs2.SetupGet(s => s.Description).Returns("Season 9");
        gs2.SetupGet(s => s.ServerState).Returns(ServerState.Starting);
        gs2.Setup(s => s.StartAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        using var container = CreateContainerWithServers(gs1.Object, gs2.Object);
        typeof(GameServerContainer).GetProperty("ReadinessTimeout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!
            .SetValue(container, TimeSpan.FromMilliseconds(120));

        var ex = Assert.ThrowsAsync<GameServerRestartException>(() => InvokeStartListenersAsync(container));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.FailedCount, Is.EqualTo(1));
            Assert.That(ex.TotalCount, Is.EqualTo(2));
            Assert.That(ex.FailedServers, Is.EqualTo(new[] { "Season 9" }));
        });
    }

    private static GameServerContainer CreateContainerWithServers(params IGameServer[] servers)
    {
        var dict = new Dictionary<int, IGameServer>();
        var list = new List<IManageableServer>();
        foreach (var s in servers)
        {
            dict[s.Id] = s;
            list.Add(s);
        }

        var persistence = new InMemoryPersistenceContextProvider();
        var plugIns = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var setupService = new SetupService(persistence, plugIns);
        var connectServerContainer = new ConnectServerContainer(
            list,
            persistence,
            NullLogger<ConnectServerContainer>.Instance,
            new ConnectServerFactory(new NullLoggerFactory()),
            setupService);
        return new GameServerContainer(
            new NullLoggerFactory(),
            list,
            dict,
            persistence,
            connectServerContainer,
            Mock.Of<IGuildServer>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            Mock.Of<IIpAddressResolver>(),
            plugIns,
            setupService,
            Mock.Of<IConfigurationChangeMediator>(),
            Array.Empty<IGameEventListener>());
    }

    private static Task InvokeStartListenersAsync(GameServerContainer container)
    {
        var method = typeof(GameServerContainer).GetMethod("StartListenersAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return (Task)method.Invoke(container, new object[] { CancellationToken.None })!;
    }

    private sealed class BlockingTestContainer : ServerContainerBase
    {
        private readonly Task _blockTask;

        public BlockingTestContainer(Task blockTask)
            : base(new SetupService(new InMemoryPersistenceContextProvider(), new PlugInManager(null, new NullLoggerFactory(), null, null)), NullLogger.Instance)
        {
            this._blockTask = blockTask;
        }

        protected override Task StartInnerAsync(CancellationToken cancellationToken) => this._blockTask;

        protected override Task StopInnerAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        protected override Task StartListenersAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
