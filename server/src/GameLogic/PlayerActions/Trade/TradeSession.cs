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

    private int _state = StatePending;
    private TaskCompletionSource? _commitDone;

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
    public bool IsPending => Volatile.Read(ref this._state) == StatePending;

    /// <summary>
    /// Gets a value indicating whether this session has been closed.
    /// </summary>
    public bool IsClosed => Volatile.Read(ref this._state) == StateClosed;

    /// <summary>
    /// Gets a value indicating whether this session is currently committing its items and Zen to storage.
    /// </summary>
    public bool IsCommitting => Volatile.Read(ref this._state) == StateCommitting;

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

        if (Interlocked.CompareExchange(ref this._state, StateAccepted, StatePending) != StatePending)
        {
            return false;
        }

        if (!ReferenceEquals(this.Requester.TradeSession, this)
            || !ReferenceEquals(this.InvitedTarget.TradeSession, this))
        {
            Interlocked.Exchange(ref this._state, StateClosed);
            return false;
        }

        return true;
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

        return Interlocked.CompareExchange(ref this._state, StateClosed, StatePending) == StatePending;
    }

    /// <summary>
    /// Marks this session as closed unless a commit is already in progress.
    /// Returns <c>true</c> only for the first caller that closes it.
    /// </summary>
    /// <returns><c>true</c> if this call closed the session; <c>false</c> if it was already closed or committing.</returns>
    public bool TryClose()
    {
        while (true)
        {
            var current = Volatile.Read(ref this._state);
            if (current is StateClosed or StateCommitting)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref this._state, StateClosed, current) == current)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Atomically transitions this session from accepted to committing so concurrent cancellations or
    /// shutdown hooks cannot return offered items while the trade transaction is in flight.
    /// </summary>
    /// <returns><c>true</c> if the commit phase was acquired; <c>false</c> if the session was already closed or committing.</returns>
    public bool TryBeginCommit()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            var current = Volatile.Read(ref this._state);
            if (current is StateClosed or StateCommitting)
            {
                return false;
            }

            Volatile.Write(ref this._commitDone, tcs);
            if (Interlocked.CompareExchange(ref this._state, StateCommitting, current) == current)
            {
                return true;
            }

            Interlocked.CompareExchange(ref this._commitDone, null, tcs);
        }
    }

    /// <summary>
    /// Releases the commit phase without closing the session after a pre-commit failure or rollback,
    /// allowing normal cancellation to return the offered items and Zen.
    /// </summary>
    public void AbortCommit()
    {
        if (Interlocked.CompareExchange(ref this._state, StateAccepted, StateCommitting) == StateCommitting)
        {
            Interlocked.Exchange(ref this._commitDone, null)?.TrySetResult();
        }
    }

    /// <summary>
    /// Completes the commit phase and closes the session permanently.
    /// </summary>
    public void CompleteCommit()
    {
        Interlocked.Exchange(ref this._state, StateClosed);
        Interlocked.Exchange(ref this._commitDone, null)?.TrySetResult();
    }

    /// <summary>
    /// Waits for an in-flight commit phase to finish, if one is currently active.
    /// </summary>
    /// <returns>A task that completes when the commit finishes (or immediately if not committing).</returns>
    public Task WaitForCommitCompletionAsync()
    {
        var tcs = Volatile.Read(ref this._commitDone);
        return tcs is null ? Task.CompletedTask : tcs.Task;
    }
}
