// <copyright file="Batch47TradeLockOrderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;

/// <summary>
/// Deterministic regression tests proving state-change plug-ins run off <see cref="StateMachine"/>'s lock
/// and without caller persistence context across trade exit and respawn paths.
/// </summary>
[TestFixture]
internal sealed class Batch47TradeLockOrderTests : ActionTestBase
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// On trade cancel, a partner request holding the persistence lock and acquiring the state lock completes
    /// while the partner's EnteredWorld state-change plug-in is waiting to acquire the persistence lock.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeCancelExitHookRunsOffStateLockWithoutDeadlockAsync()
    {
        using var plugInEntered = new ManualResetEventSlim();
        using var plugInDone = new ManualResetEventSlim();
        var plugIn = new BlockingStateChangedPlugIn(
            (player, prev, curr) => prev == PlayerState.TradeOpened && curr == PlayerState.EnteredWorld,
            player =>
            {
                plugInEntered.Set();
                player.RunPersistenceExclusiveAsync(() => default).AsTask().GetAwaiter().GetResult();
                plugInDone.Set();
            });
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);

        var (initiator, _) = await this.EnterAsync("InitCancel47").ConfigureAwait(false);
        var (partner, _) = await this.EnterAsync("PartCancel47").ConfigureAwait(false);
        await using var di = initiator.ConfigureAwait(false);
        await using var dp = partner.ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(initiator, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await this.UntilAsync(() => partner.PlayerState.CurrentState == PlayerState.TradeOpened).ConfigureAwait(false);

        // Hold partner's persistence lock while partner waits to acquire its state lock after the exit hook enters.
        var partnerHeld = new ManualResetEventSlim();
        var allowPartnerStateAdvance = new ManualResetEventSlim();
        var partnerRequest = Task.Run(async () =>
        {
            await partner.RunPersistenceExclusiveAsync(async () =>
            {
                partnerHeld.Set();
                Assert.That(allowPartnerStateAdvance.Wait(Timeout), Is.True);
                _ = await partner.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
            }).ConfigureAwait(false);
        });

        using (partnerHeld)
        using (allowPartnerStateAdvance)
        {
            Assert.That(partnerHeld.Wait(Timeout), Is.True);

            var cancelTask = Task.Run(() => new TradeCancelAction().CancelTradeAsync(initiator).AsTask());
            // Let partner enter its state transition while the trade cancellation waits on partner's persistence turn.
            allowPartnerStateAdvance.Set();
            await cancelTask.WaitAsync(Timeout).ConfigureAwait(false);
            await partnerRequest.WaitAsync(Timeout).ConfigureAwait(false);
        }

        Assert.That(plugInEntered.Wait(Timeout), Is.True);
        Assert.That(plugInDone.Wait(Timeout), Is.True);
        Assert.That(initiator.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(partner.TradeSession, Is.Null);
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// On trade cancel, trade completion, and initiator disconnect, the partner's EnteredWorld state-change plug-in
    /// runs outside StateMachine's lock so a concurrent persistence-locked state transition succeeds before the plug-in finishes.
    /// </summary>
    /// <param name="exitMode">The trade exit path.</param>
    /// <returns>The task.</returns>
    [TestCase("cancel")]
    [TestCase("complete")]
    [TestCase("disconnect")]
    public async Task TradeExitPathsDoNotInvertStateAndPersistenceLocksAsync(string exitMode)
    {
        using var plugInEntered = new ManualResetEventSlim();
        using var allowPlugInToAcquirePersistence = new ManualResetEventSlim();
        using var plugInFinished = new ManualResetEventSlim();
        var observedPartnerId = Guid.Empty;
        var plugIn = new BlockingStateChangedPlugIn(
            (player, prev, curr) => player.SelectedCharacter?.Id == observedPartnerId
                && (prev == PlayerState.TradeOpened || prev == PlayerState.TradeButtonPressed)
                && curr == PlayerState.EnteredWorld,
            player =>
            {
                plugInEntered.Set();
                allowPlugInToAcquirePersistence.Wait(Timeout);
                player.RunPersistenceExclusiveAsync(() => default).AsTask().GetAwaiter().GetResult();
                plugInFinished.Set();
            });
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);

        var (initiator, _) = await this.EnterAsync($"Init_{exitMode}").ConfigureAwait(false);
        var (partner, _) = await this.EnterAsync($"Part_{exitMode}").ConfigureAwait(false);
        observedPartnerId = partner.SelectedCharacter!.Id;
        await using var di = initiator.ConfigureAwait(false);
        await using var dp = partner.ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(initiator, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await this.UntilAsync(() => partner.PlayerState.CurrentState == PlayerState.TradeOpened).ConfigureAwait(false);

        Task exitTask;
        switch (exitMode)
        {
            case "cancel":
                exitTask = Task.Run(() => new TradeCancelAction().CancelTradeAsync(initiator).AsTask());
                break;
            case "complete":
                var buttonAction = new TradeButtonAction();
                await buttonAction.TradeButtonChangedAsync(initiator, TradeButtonState.Checked).ConfigureAwait(false);
                exitTask = Task.Run(() => buttonAction.TradeButtonChangedAsync(partner, TradeButtonState.Checked).AsTask());
                break;
            case "disconnect":
                exitTask = Task.Run(() => initiator.DisconnectAsync().AsTask());
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(exitMode));
        }

        Assert.That(plugInEntered.Wait(Timeout), Is.True);

        // Deterministically acquire persistence lock -> state lock while the state-change plug-in is blocked.
        // If StateMachine._turn were still held by the plug-in, this would deadlock.
        await partner.RunPersistenceExclusiveAsync(async () =>
        {
            Assert.That(
                await partner.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false),
                Is.True);
            Assert.That(
                await partner.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false),
                Is.True);
        }).AsTask().WaitAsync(Timeout).ConfigureAwait(false);

        allowPlugInToAcquirePersistence.Set();
        await exitTask.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(plugInFinished.Wait(Timeout), Is.True);
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(partner.TradeSession, Is.Null);
    }

    /// <summary>
    /// Nested state transitions fire StateChangedAfterRelease in exact commit order after the outer state-machine lock is released.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NestedStateChangedPlugInsRunInCommitOrderOutsideStateLockAsync()
    {
        var recorded = new List<(State Previous, State Current)>();
        var plugIn = new BlockingStateChangedPlugIn(
            (_, prev, curr) => prev == PlayerState.NpcDialogOpened || curr == PlayerState.NpcDialogOpened || curr == PlayerState.TradeRequested,
            (_, prev, curr) => recorded.Add((prev, curr)));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);

        var (player, _) = await this.EnterAsync("FifoCtx47").ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        var nestedDone = false;
        player.PlayerState.StateChanging += (_, e) =>
        {
            if (!nestedDone && e.Next == PlayerState.NpcDialogOpened)
            {
                nestedDone = true;
                // Trigger a transition to TradeRequested while in the nested handler; it runs after the outer lock releases.
                Assert.That(player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).AsTask().Wait(Timeout), Is.True);
            }
        };

        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
        Assert.That(recorded, Is.EqualTo(new[]
        {
            (PlayerState.EnteredWorld, PlayerState.TradeRequested),
            (PlayerState.EnteredWorld, PlayerState.NpcDialogOpened),
        }));
    }

    /// <summary>
    /// Respawn state transitions do not deadlock with a concurrent request holding the persistence lock
    /// even when the state-change plug-in blocks waiting for that persistence lock.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RespawnStateTransitionDoesNotDeadlockWithConcurrentRequestAsync()
    {
        using var plugInEntered = new ManualResetEventSlim();
        using var allowPlugInToAcquirePersistence = new ManualResetEventSlim();
        using var plugInFinished = new ManualResetEventSlim();
        var plugIn = new BlockingStateChangedPlugIn(
            (_, prev, curr) => prev == PlayerState.Dead && curr == PlayerState.ChangingMap,
            player =>
            {
                plugInEntered.Set();
                allowPlugInToAcquirePersistence.Wait(Timeout);
                player.RunPersistenceExclusiveAsync(() => default).AsTask().GetAwaiter().GetResult();
                plugInFinished.Set();
            });
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);

        var (player, _) = await this.EnterAsync("RespawnLock47").ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MaximumHealth);
        player.Attributes[Stats.CurrentHealth] = 100f;

        await player.TakeHitAsync(new HitResult(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        await this.UntilAsync(() => player.PlayerState.CurrentState == PlayerState.Dead).ConfigureAwait(false);

        this.World.Clock.Advance(10_000);
        Assert.That(plugInEntered.Wait(Timeout), Is.True);

        // Concurrent request acquires persistence lock -> state lock while the respawn state-change plug-in is blocked.
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            Assert.That(
                await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false)
                || player.PlayerState.CurrentState == PlayerState.EnteredWorld,
                Is.True);
        }).AsTask().WaitAsync(Timeout).ConfigureAwait(false);

        allowPlugInToAcquirePersistence.Set();
        Assert.That(plugInFinished.Wait(Timeout), Is.True);
        await this.UntilAsync(() => player.PlayerState.CurrentState == PlayerState.EnteredWorld && player.IsAlive).ConfigureAwait(false);
        Assert.That(player.IsAlive, Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(5).ConfigureAwait(false);
        }
    }

    [Guid("D7E4A6C1-4B28-4F92-9A61-3C8B2E7F4701")]
    private sealed class BlockingStateChangedPlugIn : IPlayerStateChangedPlugIn
    {
        private readonly Func<Player, State, State, bool> _predicate;
        private readonly Action<Player, State, State> _onMatch;

        public BlockingStateChangedPlugIn(Func<Player, State, State, bool> predicate, Action<Player> onMatch)
            : this(predicate, (player, _, _) => onMatch(player))
        {
        }

        public BlockingStateChangedPlugIn(Func<Player, State, State, bool> predicate, Action<Player, State, State> onMatch)
        {
            this._predicate = predicate;
            this._onMatch = onMatch;
        }

        public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        {
            if (this._predicate(player, previousState, currentState))
            {
                this._onMatch(player, previousState, currentState);
            }

            return default;
        }
    }
}
