// <copyright file="DiscordFloodGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Threading;

/// <summary>Per-user 60-second sliding-window flood guard for Discord-to-game chat (§5.8).</summary>
public sealed class DiscordFloodGuard
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Lock _sync = new();
    private readonly Dictionary<ulong, Queue<DateTime>> _timestamps = new();
    private int _maxPerMinute;
    private int _calls;

    /// <summary>Initializes a new instance of the <see cref="DiscordFloodGuard"/> class.</summary>
    /// <param name="maxMessagesPerMinute">Maximum messages per 60 seconds (clamped &gt;= 1).</param>
    public DiscordFloodGuard(int maxMessagesPerMinute = 10)
    {
        this._maxPerMinute = Math.Max(maxMessagesPerMinute, 1);
    }

    /// <summary>Updates the limit (clamped &gt;= 1).</summary>
    /// <param name="maxMessagesPerMinute">The new limit.</param>
    public void UpdateLimit(int maxMessagesPerMinute)
    {
        lock (this._sync)
        {
            this._maxPerMinute = Math.Max(maxMessagesPerMinute, 1);
        }
    }

    /// <summary>Attempts to register a message from <paramref name="userId"/> at <paramref name="utcNow"/>.</summary>
    /// <param name="userId">The Discord user ID.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public bool TryRegister(ulong userId, DateTime utcNow)
    {
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        lock (this._sync)
        {
            this._calls++;
            if (this._calls % 100 == 0)
            {
                this.SweepExpired(now);
            }

            if (!this._timestamps.TryGetValue(userId, out var queue))
            {
                queue = new Queue<DateTime>();
                this._timestamps[userId] = queue;
            }

            while (queue.Count > 0 && now - queue.Peek() >= Window)
            {
                queue.Dequeue();
            }

            if (queue.Count >= this._maxPerMinute)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }

    private void SweepExpired(DateTime now)
    {
        List<ulong>? emptyUsers = null;
        foreach (var (id, queue) in this._timestamps)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window)
            {
                queue.Dequeue();
            }

            if (queue.Count == 0)
            {
                emptyUsers ??= [];
                emptyUsers.Add(id);
            }
        }

        if (emptyUsers is not null)
        {
            foreach (var id in emptyUsers)
            {
                this._timestamps.Remove(id);
            }
        }
    }
}
