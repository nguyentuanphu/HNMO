// <copyright file="EventChannels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;

/// <summary>
/// Thread-safe, named event channel registry allowing game events to publish status notifications
/// to subscribed listeners without coupling publishers to listeners.
/// </summary>
public sealed class EventChannels
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<Action<string>>> _subscribers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Subscribes a handler to <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel name.</param>
    /// <param name="handler">Callback invoked with published messages.</param>
    /// <returns>An <see cref="IDisposable"/> that unsubscribes the handler when disposed.</returns>
    public IDisposable Subscribe(string channel, Action<string> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        ArgumentNullException.ThrowIfNull(handler);

        lock (this._gate)
        {
            if (!this._subscribers.TryGetValue(channel, out var list))
            {
                list = [];
                this._subscribers[channel] = list;
            }

            list.Add(handler);
        }

        return new Subscription(this, channel, handler);
    }

    /// <summary>Publishes <paramref name="message"/> to all current subscribers of <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel name.</param>
    /// <param name="message">The message payload.</param>
    /// <returns>The number of subscribers notified.</returns>
    public int Publish(string channel, string message)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return 0;
        }

        Action<string>[] snapshot;
        lock (this._gate)
        {
            if (!this._subscribers.TryGetValue(channel, out var list) || list.Count == 0)
            {
                return 0;
            }

            snapshot = [.. list];
        }

        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i](message);
        }

        return snapshot.Length;
    }

    /// <summary>Gets the current number of subscribers on <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel name.</param>
    /// <returns>Subscriber count.</returns>
    public int GetSubscriberCount(string channel)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return 0;
        }

        lock (this._gate)
        {
            return this._subscribers.TryGetValue(channel, out var list) ? list.Count : 0;
        }
    }

    private void Unsubscribe(string channel, Action<string> handler)
    {
        lock (this._gate)
        {
            if (this._subscribers.TryGetValue(channel, out var list))
            {
                list.Remove(handler);
                if (list.Count == 0)
                {
                    this._subscribers.Remove(channel);
                }
            }
        }
    }

    private sealed class Subscription(EventChannels owner, string channel, Action<string> handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                owner.Unsubscribe(channel, handler);
            }
        }
    }
}
