// <copyright file="PlugInConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Fail-first concurrency, exception-isolation, and lifetime tests for Commit 3 <see cref="HNMO.PlugIns"/>
/// and <see cref="PeriodicTaskBasePlugIn{TConfiguration,TState}"/> fixes.
/// </summary>
[TestFixture]
public class PlugInConcurrencyTests
{
    /// <summary>
    /// Test plugin point exercised via runtime-generated proxy (<see cref="PlugInProxyTypeGenerator"/>).
    /// </summary>
    [PlugInPoint("Concurrency Test", "Tests plugin proxy exception isolation and reentrancy.")]
    public interface ITestAsyncConcurrencyPlugIn
    {
        /// <summary>Executes the plugin hook.</summary>
        /// <param name="trace">Execution trace log.</param>
        /// <returns>The task.</returns>
        ValueTask ExecuteAsync(List<string> trace);
    }

    [Guid("10000001-0000-0000-0000-000000000001")]
    private sealed class ThrowingReentrantPlugIn : ITestAsyncConcurrencyPlugIn
    {
        /// <summary>Gets or sets the callback to run before throwing.</summary>
        public Action? BeforeThrow { get; set; }

        /// <inheritdoc/>
        public ValueTask ExecuteAsync(List<string> trace)
        {
            trace.Add("first");
            this.BeforeThrow?.Invoke();
            throw new InvalidOperationException("Simulated plugin failure.");
        }
    }

    [Guid("10000001-0000-0000-0000-000000000002")]
    private sealed class RecordingPlugIn : ITestAsyncConcurrencyPlugIn
    {
        /// <inheritdoc/>
        public ValueTask ExecuteAsync(List<string> trace)
        {
            trace.Add("second");
            return ValueTask.CompletedTask;
        }
    }

    [Guid("10000001-0000-0000-0000-000000000003")]
    private sealed class ThrowingStateChangedPlugIn : IPlayerStateChangedPlugIn
    {
        /// <summary>Gets or sets the manager to deactivate re-entrantly.</summary>
        public PlugInManager? Manager { get; set; }

        /// <inheritdoc/>
        public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        {
            this.Manager?.DeactivatePlugIn<ThrowingStateChangedPlugIn>();
            throw new InvalidOperationException("Simulated state plugin failure.");
        }
    }

    [Guid("10000001-0000-0000-0000-000000000004")]
    private sealed class RecordingStateChangedPlugIn : IPlayerStateChangedPlugIn
    {
        /// <summary>Gets a value indicating whether the plugin ran.</summary>
        public bool WasExecuted { get; private set; }

        /// <inheritdoc/>
        public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        {
            this.WasExecuted = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Verifies that concurrent <see cref="PlugInManager.ActivatePlugIn{T}"/> and
    /// <see cref="PlugInManager.DeactivatePlugIn{T}"/> transitions leave the active list synchronized without duplicates.
    /// </summary>
    [Test]
    public async Task PlugInContainerBase_ConcurrentToggle_NeverDuplicatesOrDesyncsAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var plugIn = new RecordingPlugIn();
        manager.RegisterPlugInAtPlugInPoint<ITestAsyncConcurrencyPlugIn>(plugIn);
        var point = manager.GetPlugInPoint<ITestAsyncConcurrencyPlugIn>()!;

        var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                if ((i & 1) == 0)
                {
                    manager.DeactivatePlugIn<RecordingPlugIn>();
                }
                else
                {
                    manager.ActivatePlugIn<RecordingPlugIn>();
                }
            }
        })).ToArray();

        await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        manager.ActivatePlugIn<RecordingPlugIn>();
        var activeTrace = new List<string>();
        await point.ExecuteAsync(activeTrace).ConfigureAwait(false);
        Assert.That(activeTrace, Is.EqualTo(new[] { "second" }), "Active plugin must run once (no duplicate registration).");

        manager.DeactivatePlugIn<RecordingPlugIn>();
        var inactiveTrace = new List<string>();
        await point.ExecuteAsync(inactiveTrace).ConfigureAwait(false);
        Assert.That(inactiveTrace, Is.Empty, "Deactivated plugin must not remain active.");
    }

    /// <summary>
    /// Verifies that the dynamic proxy (<see cref="PlugInProxyTypeGenerator"/>) snapshots active plugins outside the
    /// lock so re-entrant deactivation does not deadlock, and isolates exceptions so subsequent plugins still run.
    /// </summary>
    [Test]
    public async Task DynamicPlugInProxy_ReentrancyAndException_DoesNotDeadlockOrSkipNextPlugInAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var first = new ThrowingReentrantPlugIn();
        var second = new RecordingPlugIn();
        first.BeforeThrow = () => manager.DeactivatePlugIn<ThrowingReentrantPlugIn>();

        manager.RegisterPlugInAtPlugInPoint<ITestAsyncConcurrencyPlugIn>(first);
        manager.RegisterPlugInAtPlugInPoint<ITestAsyncConcurrencyPlugIn>(second);

        var dynamicProxy = new PlugInProxyTypeGenerator().GenerateProxy<ITestAsyncConcurrencyPlugIn>(manager);
        dynamicProxy.AddPlugIn(first, true);
        dynamicProxy.AddPlugIn(second, true);
        Assert.That(dynamicProxy.GetType().Assembly, Is.Not.SameAs(typeof(ITestAsyncConcurrencyPlugIn).Assembly));

        var trace = new List<string>();
        await Task.Run(() => ((ITestAsyncConcurrencyPlugIn)dynamicProxy).ExecuteAsync(trace).AsTask())
            .WaitAsync(TimeSpan.FromSeconds(2))
            .ConfigureAwait(false);

        Assert.That(trace, Is.EqualTo(new[] { "first", "second" }));
    }

    /// <summary>
    /// Verifies that the Roslyn-free dynamic proxy (<see cref="PlugInDynamicProxy"/>) snapshots active plugins outside
    /// the lock so re-entrant deactivation does not deadlock, and isolates exceptions so subsequent plugins still run.
    /// </summary>
    [Test]
    public async Task EmitDynamicPlugInProxy_ReentrancyAndException_DoesNotDeadlockOrSkipNextPlugInAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var first = new ThrowingReentrantPlugIn();
        var second = new RecordingPlugIn();
        first.BeforeThrow = () => manager.DeactivatePlugIn<ThrowingReentrantPlugIn>();

        manager.RegisterPlugInAtPlugInPoint<ITestAsyncConcurrencyPlugIn>(first);
        manager.RegisterPlugInAtPlugInPoint<ITestAsyncConcurrencyPlugIn>(second);

        var dynamicProxy = PlugInDynamicProxy.GenerateProxy<ITestAsyncConcurrencyPlugIn>(manager);
        dynamicProxy.AddPlugIn(first, true);
        dynamicProxy.AddPlugIn(second, true);
        Assert.That(dynamicProxy.GetType().Assembly.IsDynamic, Is.True);

        var trace = new List<string>();
        await Task.Run(() => ((ITestAsyncConcurrencyPlugIn)dynamicProxy).ExecuteAsync(trace).AsTask())
            .WaitAsync(TimeSpan.FromSeconds(2))
            .ConfigureAwait(false);

        Assert.That(trace, Is.EqualTo(new[] { "first", "second" }));
    }

    /// <summary>
    /// Verifies that compile-time generated proxies (<see cref="PlugInProxyRegistry"/>) snapshot active plugins outside
    /// the lock so re-entrant deactivation does not deadlock, and isolate exceptions across sibling plugins.
    /// </summary>
    [Test]
    public async Task GeneratedPlugInProxy_ReentrancyAndException_DoesNotDeadlockOrSkipNextPlugInAsync()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var first = new ThrowingStateChangedPlugIn { Manager = manager };
        var second = new RecordingStateChangedPlugIn();
        manager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(first);
        manager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(second);

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var point = manager.GetPlugInPoint<IPlayerStateChangedPlugIn>()!;

        await Task.Run(() => point.PlayerStateChangedAsync(player, PlayerState.Initial, PlayerState.LoginScreen).AsTask())
            .WaitAsync(TimeSpan.FromSeconds(2))
            .ConfigureAwait(false);

        Assert.That(second.WasExecuted, Is.True, "Second plugin must still execute when first plugin throws.");
    }

    /// <summary>
    /// Verifies that <see cref="PeriodicTaskBasePlugIn{TConfiguration,TState}"/> does not strongly pin disposed
    /// <see cref="IGameContext"/> instances in its static state table across garbage collections.
    /// </summary>
    [Test]
    public async Task PeriodicTaskBasePlugIn_DisposedGameContext_IsGarbageCollectedAsync()
    {
        var plugIn = new TestPeriodicTaskPlugIn();
        var weakMockContext = CreateAndTrackStateWithMockContext(plugIn);
        await CollectibleAssert.IsCollectedAsync(weakMockContext, "periodic task mock IGameContext", TimeSpan.FromSeconds(3)).ConfigureAwait(false);

        var weakRealContext = await CreateRunAndDisposeGameContextAsync().ConfigureAwait(false);
        await CollectibleAssert.IsCollectedAsync(weakRealContext, "disposed GameContext", TimeSpan.FromSeconds(3)).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that <see cref="HappyHourPlugIn"/> does not strongly pin disposed
    /// <see cref="IGameContext"/> instances in its instance or static multiplier tables.
    /// </summary>
    [Test]
    public async Task HappyHourPlugIn_DisposedGameContext_IsGarbageCollectedAsync()
    {
        var plugIn = new TestHappyHourPlugIn();
        var weakContext = CreateAndTrackHappyHourContext(plugIn);
        await CollectibleAssert.IsCollectedAsync(weakContext, "HappyHourPlugIn mock IGameContext", TimeSpan.FromSeconds(3)).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that <see cref="MiniGameStartBasePlugIn{TConfiguration,TGameState}"/> does not strongly pin disposed
    /// <see cref="IGameContext"/> instances in its static announcement table.
    /// </summary>
    [Test]
    public async Task MiniGameStartBasePlugIn_DisposedGameContext_IsGarbageCollectedAsync()
    {
        var plugIn = new TestMiniGameStartPlugIn();
        var weakContext = await CreateAndTrackMiniGameStartContextAsync(plugIn).ConfigureAwait(false);
        await CollectibleAssert.IsCollectedAsync(weakContext, "MiniGameStartBasePlugIn mock IGameContext", TimeSpan.FromSeconds(3)).ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndTrackStateWithMockContext(TestPeriodicTaskPlugIn plugIn)
    {
        var context = new Mock<IGameContext>().Object;
        plugIn.TouchState(context);
        return new WeakReference(context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<WeakReference> CreateRunAndDisposeGameContextAsync()
    {
        var gameConfig = new BasicModel.GameConfiguration
        {
            RecoveryInterval = int.MaxValue,
            DuelConfiguration = new BasicModel.DuelConfiguration(),
        };
        gameConfig.Maps.Add(new BasicModel.GameMapDefinition { Number = 0, TerrainData = new byte[ushort.MaxValue + 3] });

        var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            gameConfig,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager(new List<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var invasion = new GoldenInvasionPlugIn();
        invasion.ForceStart();
        await invasion.ExecuteTaskAsync(gameContext).ConfigureAwait(false);

        var weakRef = new WeakReference(gameContext);
        await gameContext.DisposeAsync().ConfigureAwait(false);
        return weakRef;
    }

    private sealed class TestPeriodicTaskPlugIn : PeriodicTaskBasePlugIn<PeriodicTaskConfiguration, PeriodicTaskGameServerState>
    {
        public void TouchState(IGameContext gameContext) => _ = this.GetStateByGameContext(gameContext);

        protected override PeriodicTaskGameServerState CreateState(IGameContext gameContext) => new(gameContext);

        protected override ValueTask OnPrepareEventAsync(PeriodicTaskGameServerState state) => ValueTask.CompletedTask;

        protected override ValueTask OnPreparedAsync(PeriodicTaskGameServerState state) => ValueTask.CompletedTask;

        protected override ValueTask OnStartedAsync(PeriodicTaskGameServerState state) => ValueTask.CompletedTask;

        protected override ValueTask OnFinishedAsync(PeriodicTaskGameServerState state) => ValueTask.CompletedTask;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndTrackHappyHourContext(TestHappyHourPlugIn plugIn)
    {
        var context = new Mock<IGameContext>().Object;
        plugIn.TriggerStart(context);
        return new WeakReference(context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<WeakReference> CreateAndTrackMiniGameStartContextAsync(TestMiniGameStartPlugIn plugIn)
    {
        var definition = new MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            MapCreationPolicy = MiniGameMapCreationPolicy.Shared,
            EnterDuration = TimeSpan.FromSeconds(30),
            IsActive = true,
            Entrance = new ExitGate
            {
                Map = new GameMapDefinition { IsActive = true },
            },
        };

        var configMock = new Mock<GameConfiguration>();
        configMock.SetupGet(c => c.MiniGameDefinitions).Returns(new List<MiniGameDefinition> { definition });

        var miniGamesMock = new Mock<IMiniGameManager>();
        miniGamesMock.Setup(m => m.GetRunningMiniGames(It.IsAny<MiniGameType>()))
            .Returns(Array.Empty<MiniGameContext>());
        miniGamesMock.Setup(m => m.GetOrCreateAsync(It.IsAny<MiniGameDefinition>(), It.IsAny<Player>()))
            .Returns(ValueTask.FromResult<MiniGameContext>(null!));

        var contextMock = new Mock<IGameContext>();
        contextMock.SetupGet(c => c.Configuration).Returns(configMock.Object);
        contextMock.SetupGet(c => c.MiniGames).Returns(miniGamesMock.Object);

        var context = contextMock.Object;
        await plugIn.TriggerStartAsync(context).ConfigureAwait(false);
        return new WeakReference(context);
    }

    private sealed class TestHappyHourPlugIn : HappyHourPlugIn
    {
        public void TriggerStart(IGameContext gameContext)
        {
            this.Configuration = HappyHourConfiguration.Default;
            _ = this.GetMultiplierElement(gameContext);
            var task = this.OnStartedAsync(new PeriodicTaskGameServerState(gameContext));
            if (!task.IsCompletedSuccessfully)
            {
                task.AsTask().GetAwaiter().GetResult();
            }
        }
    }

    private sealed class TestMiniGameStartConfiguration : MiniGameStartConfiguration
    {
    }

    private sealed class TestMiniGameStartPlugIn : MiniGameStartBasePlugIn<TestMiniGameStartConfiguration, PeriodicTaskGameServerState>
    {
        public override MiniGameType Key => MiniGameType.BloodCastle;

        public override object CreateDefaultConfig() => new TestMiniGameStartConfiguration();

        public ValueTask TriggerStartAsync(IGameContext gameContext)
        {
            this.Configuration = new TestMiniGameStartConfiguration();
            return this.OnStartedAsync(new PeriodicTaskGameServerState(gameContext));
        }

        protected override PeriodicTaskGameServerState CreateState(IGameContext gameContext) => new(gameContext);
    }
}
