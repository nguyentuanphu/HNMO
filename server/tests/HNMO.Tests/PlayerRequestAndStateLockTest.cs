// <copyright file="PlayerRequestAndStateLockTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Tests that a request of a player and a change which another flow makes to this player don't block each other.
/// </summary>
[TestFixture]
public class PlayerRequestAndStateLockTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The partner closes the trade while a request of the player is handled, which changes the player's state as well.
    /// </summary>
    [Test]
    public async ValueTask StateChangeByAnotherPlayerDoesNotBlockTheOwnRequestAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new SavingPlugIn();
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false);

        var requestRuns = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stateChanges = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlayerState.StateChanges += args =>
        {
            stateChanges.TrySetResult();
            return ValueTask.CompletedTask;
        };

        var request = Task.Run(async () => await player.HandlePacketExclusiveAsync(async () =>
        {
            requestRuns.SetResult();
            await stateChanges.Task.ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeButtonPressed).ConfigureAwait(false);
        }).ConfigureAwait(false));
        await requestRuns.Task.WaitAsync(Timeout).ConfigureAwait(false);
        var closedByPartner = Task.Run(async () => await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false));

        await Task.WhenAll(request, closedByPartner).WaitAsync(Timeout).ConfigureAwait(false);
        await plugIn.Called.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// A player who leaves is saved after its running request is done, and none of the following ones is handled.
    /// </summary>
    [Test]
    public async ValueTask LeavingWaitsForTheRunningRequestAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 1000;
        var storage = player.SelectedCharacter!.Inventory!;
        var requestRuns = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = Task.Run(async () => await player.HandlePacketExclusiveAsync(async () =>
        {
            player.Money -= 700;
            requestRuns.SetResult();
            await goOn.Task.ConfigureAwait(false);
            player.Money += 700;
        }).ConfigureAwait(false));
        await requestRuns.Task.WaitAsync(Timeout).ConfigureAwait(false);

        var leaving = Task.Run(async () => await player.DisconnectAsync().ConfigureAwait(false));
        await Task.WhenAny(leaving, Task.Delay(300)).ConfigureAwait(false);
        goOn.SetResult();
        await Task.WhenAll(request, leaving).WaitAsync(Timeout).ConfigureAwait(false);

        Assert.That(storage.Money, Is.EqualTo(1000));
        Assert.That(await player.HandlePacketExclusiveAsync(() => ValueTask.CompletedTask).ConfigureAwait(false), Is.False);
    }

    [PlugIn]
    [System.Runtime.InteropServices.Guid("6E0B3C52-7C0E-4E0B-9B3F-2F1D7D8E4A61")]
    private sealed class SavingPlugIn : IPlayerStateChangedPlugIn
    {
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        {
            if (currentState == PlayerState.EnteredWorld)
            {
                await player.RunPersistenceExclusiveAsync(() => ValueTask.CompletedTask).ConfigureAwait(false);
                this.Called.TrySetResult();
            }
        }
    }
}
