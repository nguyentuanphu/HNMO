// <copyright file="OfferedItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>
/// Items and Zen which a player put into a trade or into a crafting window belong to no stored inventory until the
/// window is closed. A save in this time would write the inventory without them. So whatever can wait, waits until
/// the window is closed; a player who leaves gets everything back first and is saved then.
/// </summary>
/// <param name="player">The player.</param>
internal sealed class OfferedItems(Player player)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);

    private readonly ConcurrentDictionary<string, Func<ValueTask>> _waiting = new();

    private int _isRunning;

    /// <summary>
    /// Gets a value indicating whether the player has a trade or a crafting window open, or things lie in it.
    /// </summary>
    public bool HasOpenOffer
        => player.BackupInventory is not null
           || (player.PlayerState.CurrentState != PlayerState.EnteredWorld && player.TemporaryStorage?.Items.Any() is true);

    /// <summary>
    /// Runs the action once the window is closed, if one is open.
    /// </summary>
    /// <param name="key">The kind of the action; it runs once, however often it's asked for.</param>
    /// <param name="action">The action.</param>
    /// <returns><c>true</c>, if it waits; <c>false</c>, if nothing is open and the caller does it itself.</returns>
    public bool TryPostpone(string key, Func<ValueTask> action)
    {
        if (!this.HasOpenOffer)
        {
            return false;
        }

        this.RunOnceClosed(key, action);
        return true;
    }

    /// <summary>
    /// Runs the action in the background: at once, or when the open window is closed.
    /// </summary>
    /// <param name="key">The kind of the action; it runs once, however often it's asked for.</param>
    /// <param name="action">The action.</param>
    public void RunOnceClosed(string key, Func<ValueTask> action)
    {
        this._waiting[key] = action;
        if (Interlocked.Exchange(ref this._isRunning, 1) == 0)
        {
            // Without the flow of the caller, which may hold the player's persistence lock: this one has to wait for it.
            ThreadPool.UnsafeQueueUserWorkItem(_ => _ = this.RunWhenClosedAsync(), null);
        }
    }

    /// <summary>Gets a value indicating whether the player has a trade window open.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if it has.</returns>
    internal static bool IsTrading(Player player)
        => player.PlayerState.CurrentState == PlayerState.TradeOpened || player.PlayerState.CurrentState == PlayerState.TradeButtonPressed;

    private async Task RunWhenClosedAsync()
    {
        do
        {
            try
            {
                while (!HasLeft(player) && (this.HasOpenOffer || IsTrading(player)))
                {
                    await Task.Delay(CheckInterval).ConfigureAwait(false);
                }

                foreach (var key in this._waiting.Keys)
                {
                    // A player who left was saved already, and what is stored on its own is applied at the next login.
                    if (this._waiting.TryRemove(key, out var action) && !HasLeft(player))
                    {
                        await RunAsync(key, action).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref this._isRunning, 0);
            }
        }
        while (!this._waiting.IsEmpty && Interlocked.Exchange(ref this._isRunning, 1) == 0);

        async ValueTask RunAsync(string key, Func<ValueTask> action)
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Couldn't do '{Key}' for {Player} after the window was closed.", key, player.Name);
            }
        }
    }

    private static bool HasLeft(Player player)
        => player.PlayerState.CurrentState == PlayerState.Disconnected || player.PlayerState.CurrentState == PlayerState.Finished;
}
