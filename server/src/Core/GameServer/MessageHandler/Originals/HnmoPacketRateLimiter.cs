// <copyright file="HnmoPacketRateLimiter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.CompilerServices;
using HNMO.GameLogic;

/// <summary>Limits how often a player can ask for something. A stand-in for the file of HNMO, which stays as it is.</summary>
/// <param name="burst">How many requests are possible at once.</param>
/// <param name="perSecond">How many come back in a second.</param>
/// <param name="time">The time; by default the one of the system.</param>
public sealed class HnmoPacketRateLimiter(int burst, double perSecond, TimeProvider? time = null)
{
    private readonly ConditionalWeakTable<Player, Bucket> _buckets = [];
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private long Now => (long)this._time.GetElapsedTime(0).TotalMilliseconds;

    /// <summary>Takes one request of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if there have been too many.</returns>
    public bool TryTake(Player player)
    {
        var bucket = this._buckets.GetValue(player, _ => new(burst, this.Now));
        lock (bucket)
        {
            var now = this.Now;
            bucket.Tokens = Math.Min(burst, bucket.Tokens + ((now - bucket.LastTime) * perSecond / 1000));
            bucket.LastTime = now;
            if (bucket.Tokens < 1)
            {
                return false;
            }

            bucket.Tokens--;
            return true;
        }
    }

    private sealed class Bucket(double tokens, long lastTime)
    {
        public double Tokens { get; set; } = tokens;

        public long LastTime { get; set; } = lastTime;
    }
}
