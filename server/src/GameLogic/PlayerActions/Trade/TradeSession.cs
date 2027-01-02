// <copyright file="TradeSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Threading;

/// <summary>
/// Represents an active trade session between a requester and an invited target.
/// </summary>
public sealed class TradeSession
{
    private const int StatePending = 0;
    private const int StateAccepted = 1;
    private const int StateClosed = 2;
    private const int StateCommitting = 3;

    private readonly object _sync = new();
    private int _state = StatePending;
    private TaskCompletionSource? _commitDone;

    /// <summary>
    /// Gets or sets the maximum time cancellation or shutdown waits for an in-flight commit before
    /// disconnecting the player without saving.
    /// </summary>
    internal static TimeSpan DefaultCommitWaitTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Initializes a new instance of the <see cref="TradeSession"/> class.
    /// </summary>
    /// <param name="requester">The trader who initiated the trade request.</param>
    /// <param name="invitedTarget">The trader who was invited to the trade.</param>
    public TradeSession(ITrader requester, ITrader invitedTarget)
    {
        this.Requester = requester ?? throw new ArgumentNullException(nameof(requester));
        this.InvitedTarget = invitedTarget ?? throw new ArgumentNullException(nameof(invitedTarget));
    }

    /// <summary>
    /// Gets the unique identifier of this trade session.
    /// </summary>
    public Guid SessionId { get; } = Guid.NewGuid();

    /// <summary>
    /// Gets the trader who initiated the trade request.
    /// </summary>
    public ITrader Requester { get; }

    /// <summary>
    /// Gets the trader who was invited to the trade.
    /// </summary>
    public ITrader InvitedTarget { get; }

    /// <summary>
    /// Gets a value indicating whether this session is still pending acceptance.
    /// </summary>
    public bool IsPending
    {
        get
        {
            lock (this._sync)
            {
                return this._state == StatePending;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether this session has been closed.
    /// </summary>
    public bool IsClosed
    {
        get
        {
            lock (this._sync)
            {
                return this._state == StateClosed;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether this session is currently committing its items and Zen to storage.
    /// </summary>
    public bool IsCommitting
    {
        get
        {
            lock (this._sync)
            {
                return this._state == StateCommitting;
            }
        }
    }

    /// <summary>
    /// Gets the other trader in this session for <paramref name="trader"/>, or <c>null</c> if <paramref name="trader"/> does not belong to this session.
    /// </summary>
    /// <param name="trader">The trader.</param>
    /// <returns>The partner trader, or <c>null</c>.</returns>
    public ITrader? GetPartner(ITrader trader)
    {
        if (ReferenceEquals(trader, this.Requester))
        {
            return this.InvitedTarget;
        }

        if (ReferenceEquals(trader, this.InvitedTarget))
        {
            return this.Requester;
        }

        return null;
    }

    /// <summary>
    /// Atomically transitions this session from pending to accepted if and only if <paramref name="accepter"/>
    /// is the invited target and both traders still own this session.
    /// </summary>
    /// <param name="accepter">The trader attempting to accept the trade.</param>
    /// <returns><c>true</c> if acceptance succeeded; otherwise <c>false</c>.</returns>
    public bool TryBeginAccept(ITrader accepter)
    {
        if (!ReferenceEquals(accepter, this.InvitedTarget))
        {
            return false;
        }

        if (!ReferenceEquals(this.Requester.TradeSession, this)
            || !ReferenceEquals(this.InvitedTarget.TradeSession, this))
        {
            return false;
        }

        lock (this._sync)
        {
            if (this._state != StatePending)
            {
                return false;
            }

            if (!ReferenceEquals(this.Requester.TradeSession, this)
                || !ReferenceEquals(this.InvitedTarget.TradeSession, this))
            {
                this._state = StateClosed;
                return false;
            }

            this._state = StateAccepted;
            return true;
        }
    }

    /// <summary>
    /// Atomically transitions this session from pending to closed if and only if <paramref name="decliner"/>
    /// is the invited target.
    /// </summary>
    /// <param name="decliner">The trader attempting to decline the trade request.</param>
    /// <returns><c>true</c> if declining succeeded; otherwise <c>false</c>.</returns>
    public bool TryDecline(ITrader decliner)
    {
        if (!ReferenceEquals(decliner, this.InvitedTarget))
        {
            return false;
        }

        lock (this._sync)
        {
            if (this._state != StatePending)
            {
                return false;
            }

            this._state = StateClosed;
            return true;
        }
    }

    /// <summary>
    /// Marks this session as closed unless a commit is already in progress.
    /// Returns <c>true</c> only for the first caller that closes it.
    /// </summary>
    /// <returns><c>true</c> if this call closed the session; <c>false</c> if it was already closed or committing.</returns>
    public bool TryClose()
    {
        lock (this._sync)
        {
            if (this._state is StateClosed or StateCommitting)
            {
                return false;
            }

            this._state = StateClosed;
            return true;
        }
    }

    /// <summary>
    /// Atomically transitions this session from a non-closed state to committing so concurrent cancellations or
    /// shutdown hooks cannot return offered items while the trade transaction is in flight. Only the winner sets
    /// the completion signal.
    /// </summary>
    /// <returns><c>true</c> if the commit phase was acquired; <c>false</c> if the session was already closed or committing.</returns>
    public bool TryBeginCommit()
    {
        lock (this._sync)
        {
            if (this._state is StateClosed or StateCommitting)
            {
                return false;
            }

            this._state = StateCommitting;
            this._commitDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    /// <summary>
    /// Releases the commit phase without closing the session after a pre-commit failure or rollback,
    /// allowing normal cancellation to return the offered items and Zen.
    /// </summary>
    public void AbortCommit()
    {
        TaskCompletionSource? tcs = null;
        lock (this._sync)
        {
            if (this._state == StateCommitting)
            {
                this._state = StateAccepted;
                tcs = this._commitDone;
                this._commitDone = null;
            }
        }

        tcs?.TrySetResult();
    }

    /// <summary>
    /// Completes the commit phase and closes the session permanently.
    /// </summary>
    public void CompleteCommit()
    {
        TaskCompletionSource? tcs;
        lock (this._sync)
        {
            this._state = StateClosed;
            tcs = this._commitDone;
            this._commitDone = null;
        }

        tcs?.TrySetResult();
    }

    /// <summary>
    /// Waits for an in-flight commit phase to finish, bounded by <paramref name="timeout"/>.
    /// </summary>
    /// <param name="timeout">Maximum duration to wait before reporting timeout.</param>
    /// <returns><c>true</c> if the commit finished (or none was active); <c>false</c> if the timeout elapsed.</returns>
    public async Task<bool> WaitForCommitCompletionAsync(TimeSpan timeout)
    {
        Task? waitTask;
        lock (this._sync)
        {
            waitTask = this._state == StateCommitting ? this._commitDone?.Task : null;
        }

        if (waitTask is null)
        {
            return true;
        }

        try
        {
            await waitTask.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
