// <copyright file="HnmoPacketRateLimiter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using HNMO.GameLogic;

/// <summary>Limits how often a player can ask for something. A stand-in for the file of HNMO, which stays as it is.</summary>
/// <param name="burst">How many requests are possible at once.</param>
/// <param name="perSecond">How many come back in a second.</param>
/// <param name="time">The clock; <c>null</c> for the one of the game.</param>
public sealed class HnmoPacketRateLimiter(int burst, double perSecond, TimeProvider? time = null)
{
    private readonly int _burst = Math.Max(0, burst);
    private readonly double _perSecond = double.IsFinite(perSecond) && perSecond > 0 ? perSecond : 0.0;
    private readonly ConditionalWeakTable<Player, Bucket> _buckets = [];
    private readonly TimeProvider? _time = time;

    /// <summary>Takes one request of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if there have been too many.</returns>
    public bool TryTake(Player player)
    {
        if (this._burst <= 0)
        {
            return false;
        }

        var bucket = this._buckets.GetValue(player, x => new(this._burst, this.GetNow(x)));
        lock (bucket)
        {
            var now = this.GetNow(player);
            if (now >= bucket.LastTime)
            {
                var elapsed = now - bucket.LastTime;
                var refill = this._perSecond > 0 ? elapsed * this._perSecond / 1000.0 : 0.0;
                bucket.Tokens = Math.Min(this._burst, bucket.Tokens + refill);
                bucket.LastTime = now;
            }

            if (bucket.Tokens < 1)
            {
                return false;
            }

            bucket.Tokens--;
            return true;
        }
    }

    private long GetNow(Player player)
        => (long)(this._time?.GetElapsedTime(0) ?? Stopwatch.GetElapsedTime(0, player.GameContext.Clock.GetTimestamp())).TotalMilliseconds;

    private sealed class Bucket(double tokens, long lastTime)
    {
        public double Tokens { get; set; } = tokens;

        public long LastTime { get; set; } = lastTime;
    }
}
