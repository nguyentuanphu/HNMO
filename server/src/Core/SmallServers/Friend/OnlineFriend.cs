// <copyright file="OnlineFriend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.FriendServer;

using System.Threading;
using Nito.AsyncEx.Synchronous;

/// <summary>
/// Tracks an online character's presence state and bidirectional observer subscriptions within <see cref="FriendServer"/>.
/// </summary>
public sealed class OnlineFriend : IObservable<OnlineFriend>, IObserver<OnlineFriend>, IDisposable
{
    private readonly IFriendNotifier _notifier;
    private readonly Lock _syncGate = new();
    private readonly HashSet<IObserver<OnlineFriend>> _watchers = [];
    private readonly List<IDisposable> _outboundLinks = [];
    private bool _terminated;

    /// <summary>
    /// Initializes a new instance of the <see cref="OnlineFriend"/> class.
    /// </summary>
    /// <param name="notifier">The friend notifier sink.</param>
    public OnlineFriend(IFriendNotifier notifier)
        : this(notifier, string.Empty, FriendServer.OfflineServerId)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OnlineFriend"/> class.
    /// </summary>
    /// <param name="notifier">The friend notifier sink.</param>
    /// <param name="playerName">The character name.</param>
    /// <param name="serverId">The initial server identifier.</param>
    public OnlineFriend(IFriendNotifier notifier, string playerName, int serverId)
    {
        ArgumentNullException.ThrowIfNull(notifier);
        this._notifier = notifier;
        this.PlayerName = playerName;
        this.ServerId = serverId;
    }

    /// <summary>
    /// Gets or sets the character name represented by this presence node.
    /// </summary>
    public string PlayerName { get; set; }

    /// <summary>
    /// Gets or sets the current server identifier (or special offline/invisible state).
    /// </summary>
    public int ServerId { get; set; }

    /// <summary>
    /// Gets a value indicating whether this character is marked invisible or offline.
    /// </summary>
    public bool IsInvisibleOrOffline =>
        this.ServerId == FriendServer.InvisibleServerId || this.ServerId == FriendServer.OfflineServerId;

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<OnlineFriend> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (this._syncGate)
        {
            if (!this._terminated)
            {
                this._watchers.Add(observer);
            }
        }

        return new WatcherReleaseHandle(this, observer);
    }

    /// <summary>
    /// Registers an outbound subscription handle so it is disposed when this player logs out.
    /// </summary>
    /// <param name="subscription">The subscription handle to retain.</param>
    public void AddSubscription(IDisposable subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        var disposeImmediately = false;
        lock (this._syncGate)
        {
            if (this._terminated)
            {
                disposeImmediately = true;
            }
            else
            {
                this._outboundLinks.Add(subscription);
            }
        }

        if (disposeImmediately)
        {
            subscription.Dispose();
        }
    }

    /// <summary>
    /// Determines whether the specified peer is currently subscribed to this player's presence changes.
    /// </summary>
    /// <param name="peer">The candidate subscriber.</param>
    /// <returns><see langword="true"/> if subscribed; otherwise <see langword="false"/>.</returns>
    public bool HasSubscriber(OnlineFriend peer)
    {
        lock (this._syncGate)
        {
            return this._watchers.Contains(peer);
        }
    }

    /// <summary>
    /// Detaches a peer subscriber and pushes an offline notification to that peer.
    /// </summary>
    /// <param name="subscriber">The peer subscriber to remove.</param>
    public void RemoveSubscriber(OnlineFriend subscriber)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        bool removed;
        lock (this._syncGate)
        {
            removed = this._watchers.Remove(subscriber);
        }

        if (removed)
        {
            this.DeliverMaskedStateQuietly(subscriber.ServerId, subscriber.PlayerName, this.PlayerName, FriendServer.OfflineServerId);
        }
    }

    /// <summary>
    /// Updates <see cref="ServerId"/> and notifies all active subscribers when it changes.
    /// </summary>
    /// <param name="updatedServerId">The updated server identifier.</param>
    public void ChangeServer(int updatedServerId)
    {
        IObserver<OnlineFriend>[] snapshot;
        lock (this._syncGate)
        {
            if (this._terminated || this.ServerId == updatedServerId)
            {
                return;
            }

            this.ServerId = updatedServerId;
            snapshot = [.. this._watchers];
        }

        foreach (var watcher in snapshot)
        {
            watcher.OnNext(this);
        }
    }

    /// <inheritdoc />
    public void OnNext(OnlineFriend value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var effectiveState = value.ServerId == FriendServer.InvisibleServerId
            ? FriendServer.OfflineServerId
            : value.ServerId;
        this.DeliverMaskedStateQuietly(this.ServerId, this.PlayerName, value.PlayerName, effectiveState);
    }

    /// <inheritdoc />
    public void OnError(Exception error)
    {
    }

    /// <inheritdoc />
    public void OnCompleted()
    {
        IDisposable[] linksToDispose;
        lock (this._syncGate)
        {
            if (this._terminated)
            {
                return;
            }

            this._terminated = true;
            linksToDispose = [.. this._outboundLinks];
            this._outboundLinks.Clear();
            this._watchers.Clear();
        }

        foreach (var link in linksToDispose)
        {
            link.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.OnCompleted();
    }

    private void DetachWatcher(IObserver<OnlineFriend> observer)
    {
        lock (this._syncGate)
        {
            this._watchers.Remove(observer);
        }
    }

    private void DeliverMaskedStateQuietly(int targetServerId, string observerName, string changedFriendName, int reportedState)
    {
        try
        {
            var pending = this._notifier.FriendOnlineStateChangedAsync(targetServerId, observerName, changedFriendName, reportedState);
            if (!pending.IsCompletedSuccessfully)
            {
                pending.AsTask().WaitWithoutException();
            }
        }
        catch
        {
            // Observer notifications intentionally swallow downstream transport errors.
        }
    }

    private sealed class WatcherReleaseHandle(OnlineFriend owner, IObserver<OnlineFriend> target) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._released, 1) == 0)
            {
                owner.DetachWatcher(target);
            }
        }
    }
}
