// <copyright file="TradeSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Threading;

/// <summary>One trade of two players, from the question to the end. It never begins again.</summary>
public sealed class TradeSession
{
    /// <summary>Cooldown during which trade confirmations are refused after confirmations are withdrawn.</summary>
    public static readonly TimeSpan ConfirmationCooldown = TimeSpan.FromSeconds(2);

    private readonly Lock _lock = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private Phase _phase = Phase.Pending;
    private bool _isCloseWanted;
    private DateTimeOffset? _confirmBlockedUntilUtc;

    /// <summary>Initializes a new instance of the <see cref="TradeSession"/> class.</summary>
    /// <param name="requester">The one who asks.</param>
    /// <param name="invitedTarget">The one who is asked.</param>
    /// <param name="timeProvider">Optional clock used for confirmation cooldowns.</param>
    public TradeSession(ITrader requester, ITrader invitedTarget, TimeProvider? timeProvider = null)
    {
        this.Requester = requester;
        this.InvitedTarget = invitedTarget;
        var provider = timeProvider ?? TimeProvider.System;
        this._utcNow = provider.GetUtcNow;
    }

    /// <summary>Initializes a new instance of the <see cref="TradeSession"/> class using a game <see cref="IClock"/>.</summary>
    /// <param name="requester">The one who asks.</param>
    /// <param name="invitedTarget">The one who is asked.</param>
    /// <param name="clock">The game clock used for confirmation cooldowns.</param>
    internal TradeSession(ITrader requester, ITrader invitedTarget, IClock clock)
    {
        this.Requester = requester;
        this.InvitedTarget = invitedTarget;
        this._utcNow = () => new DateTimeOffset(DateTime.SpecifyKind(clock.UtcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }

    private enum Phase
    {
        Pending,
        Accepted,
        Finishing,
        Closed,
    }

    /// <summary>Gets the id.</summary>
    public Guid SessionId { get; } = Guid.NewGuid();

    /// <summary>Gets the one who asked.</summary>
    public ITrader Requester { get; }

    /// <summary>Gets the one who was asked.</summary>
    public ITrader InvitedTarget { get; }

    /// <summary>Gets a value indicating whether there is no answer yet.</summary>
    public bool IsPending => this.Is(Phase.Pending);

    /// <summary>Gets a value indicating whether the trade has ended.</summary>
    public bool IsClosed => this.Is(Phase.Closed);

    /// <summary>Gets the other one.</summary>
    /// <param name="trader">One of both.</param>
    /// <returns>The other one; <c>null</c> for somebody who doesn't belong to this trade.</returns>
    public ITrader? GetPartner(ITrader trader)
        => ReferenceEquals(trader, this.Requester) ? this.InvitedTarget
            : ReferenceEquals(trader, this.InvitedTarget) ? this.Requester
            : null;

    /// <summary>Answers with yes.</summary>
    /// <param name="accepter">The one who answers.</param>
    /// <returns><c>false</c> if it's not the asked one, or if there is an answer already.</returns>
    public bool TryBeginAccept(ITrader accepter) => ReferenceEquals(accepter, this.InvitedTarget) && this.TryMove(Phase.Pending, Phase.Accepted);

    /// <summary>Answers with no.</summary>
    /// <param name="decliner">The one who answers.</param>
    /// <returns><c>false</c> if it's not the asked one, or if there is an answer already.</returns>
    public bool TryDecline(ITrader decliner) => ReferenceEquals(decliner, this.InvitedTarget) && this.TryMove(Phase.Pending, Phase.Closed);

    /// <summary>Ends the trade. Whoever does it has to give back the offers.</summary>
    /// <returns><c>false</c> if somebody else does it. That's also the one who is just finishing the trade.</returns>
    public bool TryClose()
    {
        lock (this._lock)
        {
            if (this._phase is Phase.Closed or Phase.Finishing)
            {
                this._isCloseWanted = true;
                return false;
            }

            this._phase = Phase.Closed;
            return true;
        }
    }

    /// <summary>Begins to exchange the offers. Nobody else can end the trade until <see cref="EndFinish"/>.</summary>
    /// <returns><c>false</c> if somebody else does it, or if the trade isn't open.</returns>
    internal bool TryBeginFinish() => this.TryMove(Phase.Accepted, Phase.Finishing);

    /// <summary>Starts the 2-second confirmation cooldown after confirmations are withdrawn.</summary>
    internal void StartConfirmationCooldown()
    {
        lock (this._lock)
        {
            this._confirmBlockedUntilUtc = this._utcNow() + ConfirmationCooldown;
        }
    }

    /// <summary>Returns whether confirmations are currently blocked by the withdrawal cooldown.</summary>
    /// <returns><c>true</c> when confirmations must be refused.</returns>
    internal bool IsConfirmationBlocked()
    {
        lock (this._lock)
        {
            return this._confirmBlockedUntilUtc is { } until && this._utcNow() < until;
        }
    }

    /// <summary>Ends what <see cref="TryBeginFinish"/> began.</summary>
    /// <param name="closes">Whether the trade ends. Otherwise it goes on, unless somebody wanted to end it meanwhile.</param>
    /// <returns><c>true</c> if the trade has ended.</returns>
    internal bool EndFinish(bool closes)
    {
        lock (this._lock)
        {
            this._phase = closes || this._isCloseWanted ? Phase.Closed : Phase.Accepted;
            return this._phase == Phase.Closed;
        }
    }

    private bool Is(Phase phase)
    {
        lock (this._lock)
        {
            return this._phase == phase;
        }
    }

    private bool TryMove(Phase from, Phase to)
    {
        lock (this._lock)
        {
            if (this._phase != from)
            {
                return false;
            }

            this._phase = to;
            return true;
        }
    }
}
