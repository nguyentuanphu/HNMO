// <copyright file="Batch54FollowUp2AShutdownTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Reflection;
using HNMO.GameLogic;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>Deterministic regression tests for Batch #54 Group 2 Follow-Up Track F2A (Items 9 and 12).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54FollowUp2AShutdownTests : GameServerTestBase
{
    /// <summary>Clears operator status before each test.</summary>
    [SetUp]
    public void ResetStatus() => SharedCoinRecoveryStatus.ResetForTests();

    /// <summary>Clears operator status after each test.</summary>
    [TearDown]
    public void ClearStatus() => SharedCoinRecoveryStatus.ResetForTests();

    /// <summary>
    /// Item 9: Server shutdown report includes (a) saves returning <c>false</c>, (b) saves throwing an exception,
    /// and (c) players disconnected without saving before shutdown, and publishes the report for the operator in EN and VI.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item9_ShutdownReportIncludesFalseThrowAndDisconnectWithoutSaveAsync()
    {
        var created = 0;
        this.World.PersistenceContextProvider = SelectiveProvider.Create(
            () => ++created,
            idx => idx switch
            {
                2 => SaveMode.ReturnFalse,
                3 => SaveMode.Throw,
                _ => SaveMode.Succeed,
            });
        var server = this.CreateServer(this.CreateDefinition(9));
        await using var ds = server.ConfigureAwait(false);
        var listener = new FakeListener(this.Events);
        server.AddListener(listener);

        await server.StartAsync().ConfigureAwait(false);
        var (goodPlayer, _) = await this.JoinOnAsync(server, listener, "GoodHero", "goodacc").ConfigureAwait(false);
        var (falsePlayer, _) = await this.JoinOnAsync(server, listener, "FalseHero", "falseacc").ConfigureAwait(false);
        var (throwPlayer, _) = await this.JoinOnAsync(server, listener, "ThrowHero", "throwacc").ConfigureAwait(false);
        var (unsavedPlayer, _) = await this.JoinOnAsync(server, listener, "UnsavedHero", "unsavedacc").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(goodPlayer, Is.Not.Null);
            Assert.That(falsePlayer, Is.Not.Null);
            Assert.That(throwPlayer, Is.Not.Null);
            Assert.That(unsavedPlayer, Is.Not.Null);
        });

        await unsavedPlayer.DisconnectWithoutSaveAsync().ConfigureAwait(false);

        var failed = await server.ShutdownWithReportAsync().ConfigureAwait(false);
        var warning = SharedCoinRecoveryStatus.BuildShutdownFailureWarning();

        Assert.Multiple(() =>
        {
            Assert.That(failed, Is.EquivalentTo(new[] { "FalseHero", "ThrowHero", "UnsavedHero" }));
            Assert.That(server.FailedShutdownSaves, Is.EquivalentTo(new[] { "FalseHero", "ThrowHero", "UnsavedHero" }));
            Assert.That(warning, Is.Not.Null);
            Assert.That(warning!.Value.TextEn, Does.Contain("3").And.Contain("FalseHero").And.Contain("ThrowHero").And.Contain("UnsavedHero"));
            Assert.That(warning.Value.TextVi, Does.Contain("3").And.Contain("FalseHero").And.Contain("ThrowHero").And.Contain("UnsavedHero"));
            Assert.That(
                this.World.Logger.Messages.Any(m => m.Contains("3", StringComparison.Ordinal)
                    && m.Contains("FalseHero", StringComparison.Ordinal)
                    && m.Contains("ThrowHero", StringComparison.Ordinal)
                    && m.Contains("UnsavedHero", StringComparison.Ordinal)
                    && !m.Contains("GoodHero", StringComparison.Ordinal)),
                Is.True);
        });
    }

    /// <summary>
    /// Item 12: Server shutdown waits for an in-flight repeated-conflict localized disconnect notification task to finish.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item12_ShutdownAwaitsInFlightConflictDisconnectNotificationAsync()
    {
        this.World.PersistenceContextProvider = SelectiveProvider.Create(_ => SaveMode.ThrowConflict);
        var server = this.CreateServer(this.CreateDefinition(12));
        await using var ds = server.ConfigureAwait(false);
        var listener = new FakeListener(this.Events);
        server.AddListener(listener);

        await server.StartAsync().ConfigureAwait(false);
        var messageStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseMessage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var views = new GatedMessageViews(messageStarted, releaseMessage);
        var player = new Player(server.Context, views);
        await listener.ConnectAsync(player).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "conflicthero", LanguageIsoCode = "vi" };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var character = this.World.Character();
        character.Name = "ConflictHero";
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        for (var i = 0; i < PlayerPersistence.MaxConsecutiveConflicts; i++)
        {
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False);
        }

        await messageStarted.Task.WaitAsync(Limit).ConfigureAwait(false);

        var shutdownTask = server.ShutdownWithReportAsync().AsTask();
        await Task.Delay(100).ConfigureAwait(false);
        var completedWhileBlocked = shutdownTask.IsCompleted;

        releaseMessage.TrySetResult();
        var failed = await shutdownTask.WaitAsync(Limit).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(completedWhileBlocked, Is.False);
            Assert.That(views.LastMessage, Does.Contain("xung đột dữ liệu liên tiếp"));
            Assert.That(failed, Is.EqualTo(new[] { "ConflictHero" }));
        });
    }

    private enum SaveMode
    {
        Succeed,
        ReturnFalse,
        Throw,
        ThrowConflict,
    }

    private async Task<(Player Player, ServerViews Views)> JoinOnAsync(GameServer server, FakeListener listener, string name, string loginName)
    {
        var views = new ServerViews();
        var player = new Player(server.Context, views);
        await listener.ConnectAsync(player).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = loginName, LanguageIsoCode = "en" };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var character = this.World.Character();
        character.Name = name;
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        views.TakeLog();
        return (player, views);
    }

    private sealed class GatedMessageViews(TaskCompletionSource started, TaskCompletionSource release)
        : HNMO.Core.PlugIns.ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn>, IShowMessagePlugIn
    {
        private readonly ServerViews _inner = new();

        public string? LastMessage { get; private set; }

        public T? GetPlugIn<T>()
            where T : class, HNMO.Core.PlugIns.IViewPlugIn
            => typeof(T) == typeof(IShowMessagePlugIn) ? (T)(object)this : this._inner.GetPlugIn<T>();

        public async ValueTask ShowMessageAsync(string message, MessageType messageType)
        {
            if (message.Contains("xung đột dữ liệu", StringComparison.OrdinalIgnoreCase))
            {
                this.LastMessage = message;
                started.TrySetResult();
                await release.Task.ConfigureAwait(false);
            }

            await this._inner.ShowMessageAsync(message, messageType).ConfigureAwait(false);
        }
    }

    private class SelectiveProvider : DispatchProxy
    {
        private InMemoryPersistenceContextProvider _inner = null!;
        private Func<int>? _nextIndex;
        private Func<int, SaveMode> _modeForIndex = null!;

        public static IPersistenceContextProvider Create(Func<int, SaveMode> modeForIndex)
        {
            var proxy = Create<IPersistenceContextProvider, SelectiveProvider>();
            var instance = (SelectiveProvider)(object)proxy;
            instance._inner = new InMemoryPersistenceContextProvider();
            instance._modeForIndex = modeForIndex;
            return proxy;
        }

        public static IPersistenceContextProvider Create(Func<int> nextIndex, Func<int, SaveMode> modeForIndex)
        {
            var proxy = Create<IPersistenceContextProvider, SelectiveProvider>();
            var instance = (SelectiveProvider)(object)proxy;
            instance._inner = new InMemoryPersistenceContextProvider();
            instance._nextIndex = nextIndex;
            instance._modeForIndex = modeForIndex;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                var idx = this._nextIndex?.Invoke() ?? 1;
                return SelectiveContext.Wrap((IPlayerContext)targetMethod.Invoke(this._inner, args)!, this._modeForIndex(idx));
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    private class SelectiveContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private SaveMode _mode;

        public static IPlayerContext Wrap(IPlayerContext inner, SaveMode mode)
        {
            var proxy = Create<IPlayerContext, SelectiveContext>();
            var instance = (SelectiveContext)(object)proxy;
            instance._inner = inner;
            instance._mode = mode;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync))
            {
                return this._mode switch
                {
                    SaveMode.ReturnFalse => new ValueTask<bool>(false),
                    SaveMode.Throw => throw new InvalidOperationException("Simulated shutdown save exception."),
                    SaveMode.ThrowConflict => throw new PersistenceConflictException("Simulated repeated conflict."),
                    _ => targetMethod.Invoke(this._inner, args),
                };
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
