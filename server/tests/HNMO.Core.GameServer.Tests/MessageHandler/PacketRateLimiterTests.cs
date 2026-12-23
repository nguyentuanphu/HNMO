// <copyright file="PacketRateLimiterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.Core.Network.Tests;
using HNMO.GameLogic;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.MessageHandler;

/// <summary>Tests how often a player can ask for something.</summary>
[TestFixture]
internal class PacketRateLimiterTests
{
    private readonly PlayerWorld _world = new();

    /// <summary>The vectors VP-RL-01 and VP-RL-02.</summary>
    /// <param name="burst">The requests at once.</param>
    /// <param name="perSecond">How many come back in a second.</param>
    /// <param name="start">The time of the first request in milliseconds.</param>
    /// <param name="enough">After how many milliseconds the next one is possible.</param>
    [TestCase(40, 20.0, 0, 50)]
    [TestCase(6, 2.0, 1000, 500)]
    public void Vectors(int burst, double perSecond, int start, int enough)
    {
        ManualTimerProvider time = new();
        HnmoPacketRateLimiter limiter = new(burst, perSecond, time);
        var player = this.Player();
        time.Advance(start / 1000.0);
        Assert.That(Enumerable.Range(0, burst + 1).Select(_ => limiter.TryTake(player)), Is.EqualTo(Enumerable.Repeat(true, burst).Append(false)));
        time.Advance((enough - 1) / 1000.0);
        Assert.That(limiter.TryTake(player), Is.False);
        time.Advance(0.001);
        Assert.That((limiter.TryTake(player), limiter.TryTake(player)), Is.EqualTo((true, false)));
    }

    /// <summary>Everybody has an own limit, and a long time without requests doesn't raise it.</summary>
    [Test]
    public void OwnLimit()
    {
        ManualTimerProvider time = new();
        HnmoPacketRateLimiter limiter = new(2, 5, time);
        var (first, second) = (this.Player(), this.Player());
        Assert.That((Count(limiter, first), Count(limiter, second)), Is.EqualTo((2, 2)));
        time.Advance(3600);
        Assert.That(Count(limiter, first), Is.EqualTo(2));
    }

    /// <summary>In any time, nobody gets more than the burst and what has come back.</summary>
    /// <param name="seed">The seed.</param>
    [Test]
    public void NeverMore([Range(1, 20)] int seed)
    {
        Random random = new(seed);
        var (burst, perSecond) = (random.Next(1, 40), random.Next(1, 20));
        ManualTimerProvider time = new();
        HnmoPacketRateLimiter limiter = new(burst, perSecond, time);
        var player = this.Player();
        var (elapsed, taken) = (0, 0);
        for (var i = 0; i < 500; i++)
        {
            var wait = random.Next(3) == 0 ? random.Next(300) : 0;
            time.Advance(wait / 1000.0);
            elapsed += wait;
            taken += limiter.TryTake(player) ? 1 : 0;
            Assert.That(taken, Is.LessThanOrEqualTo(burst + (elapsed * perSecond / 1000.0) + 0.0001));
        }

        Assert.That(taken, Is.GreaterThanOrEqualTo(burst));
    }

    private static int Count(HnmoPacketRateLimiter limiter, Player player) => Enumerable.Range(0, 100).Count(_ => limiter.TryTake(player));

    private Player Player() => new(this._world, new PlayerViews());
}
