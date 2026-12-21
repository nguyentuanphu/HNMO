// <copyright file="DiscordFloodGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Per-Discord-user sliding 60-second rate limiter checked before any database lookup.
/// </summary>
public sealed class DiscordFloodGuard
{
    /// <summary>Sliding window duration (60 seconds).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Number of registrations between inactive-user dictionary sweeps.</summary>
    public const int SweepInterval = 100;

    private readonly int _maxMessagesPerMinute;
    private readonly TimeProvider _timeProvider;
    private readonly object _lock = new();
    private readonly Dictionary<ulong, Queue<DateTimeOffset>> _buckets = [];
    private int _callCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordFloodGuard"/> class.
    /// </summary>
    /// <param name="maxMessagesPerMinute">Configured limit (clamped to at least 1).</param>
    /// <param name="timeProvider">Optional time provider for deterministic testing.</param>
    public DiscordFloodGuard(int maxMessagesPerMinute, TimeProvider? timeProvider = null)
    {
        this._maxMessagesPerMinute = Math.Max(maxMessagesPerMinute, 1);
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets the number of user buckets currently tracked (useful for sweep verification).</summary>
    public int TrackedUserCount
    {
        get
        {
            lock (this._lock)
            {
                return this._buckets.Count;
            }
        }
    }

    /// <summary>
    /// Attempts to register a chat post from <paramref name="userId"/>.
    /// </summary>
    /// <param name="userId">Discord user snowflake ID.</param>
    /// <returns><see langword="true"/> if within rate limit; <see langword="false"/> if throttled.</returns>
    public bool TryRegister(ulong userId)
    {
        var now = this._timeProvider.GetUtcNow();
        lock (this._lock)
        {
            this._callCount++;
            if (this._callCount % SweepInterval == 0)
            {
                this.SweepExpiredLocked(now);
            }

            if (!this._buckets.TryGetValue(userId, out var queue))
            {
                queue = new Queue<DateTimeOffset>();
                this._buckets[userId] = queue;
            }

            while (queue.Count > 0 && now - queue.Peek() >= Window)
            {
                queue.Dequeue();
            }

            if (queue.Count >= this._maxMessagesPerMinute)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }

    private void SweepExpiredLocked(DateTimeOffset now)
    {
        List<ulong>? emptyUsers = null;
        foreach (var (userId, queue) in this._buckets)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window)
            {
                queue.Dequeue();
            }

            if (queue.Count == 0)
            {
                emptyUsers ??= [];
                emptyUsers.Add(userId);
            }
        }

        if (emptyUsers is not null)
        {
            foreach (var userId in emptyUsers)
            {
                this._buckets.Remove(userId);
            }
        }
    }
}
