// <copyright file="BotWeakMonsterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// A bot which has only monsters around it that are far too weak walks on to better ones of the same map.
/// </summary>
[TestFixture]
public class BotWeakMonsterTests
{
    private static readonly Point GoodPlace = new(130, 100);

    /// <summary>Less than half of the experience is too weak; a little less isn't.</summary>
    /// <param name="level">The level of the monster.</param>
    /// <param name="expected">Whether it's too weak.</param>
    [TestCase(1, true)]
    [TestCase(10, true)]
    [TestCase(28, false)]
    [TestCase(32, false)]
    public void WeakMonsterIsRecognized(int level, bool expected)
        => Assert.That(BotNavigator.IsTooWeak(level, bestLevel: 32, ownLevel: 30), Is.EqualTo(expected));

    /// <summary>
    /// The bot leaves the weak monster next to it after a while, unless the host switched the careful fighting off, the map
    /// has nothing better, or another bot hunts there already.
    /// </summary>
    /// <param name="carefulFighting">The setting of the host.</param>
    /// <param name="bestLevel">The level of the best monster of the map.</param>
    /// <param name="isTaken">Whether another bot hunts there.</param>
    /// <param name="isLeaving">Whether the bot leaves.</param>
    /// <returns>The task.</returns>
    [TestCase(true, 90, false, true)]
    [TestCase(false, 90, false, false)]
    [TestCase(true, 1, false, false)]
    [TestCase(true, 90, true, false)]
    public async Task WalksToBetterMonstersAsync(bool carefulFighting, int bestLevel, bool isTaken, bool isLeaving)
    {
        var (bot, leader, map) = await BotTeamPlayTests.CreatePartyAsync(true, carefulFighting).ConfigureAwait(false);
        await bot.Party!.KickMySelfAsync(bot).ConfigureAwait(false);
        await map.RemoveAsync(leader).ConfigureAwait(false);
        leader.SetCurrentMapSilently(null);
        await BotTeamPlayTests.AddMonsterAsync(bot.GameContext, map, new Point(97, 100)).ConfigureAwait(false);
        var better = new MonsterDefinition { Id = Guid.NewGuid(), Number = 30004, ObjectKind = NpcObjectKind.Monster };
        better.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = bestLevel });
        better.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        map.Definition.MonsterSpawns.Add(new MonsterSpawnArea { MonsterDefinition = better, GameMap = map.Definition, X1 = GoodPlace.X, X2 = GoodPlace.X, Y1 = GoodPlace.Y, Y2 = GoodPlace.Y, Quantity = 5 });
        if (isTaken)
        {
            var other = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(bot.GameContext).ConfigureAwait(false);
            await other.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            other.Account!.IsBot = true;
            other.IsAlive = true;
            other.Position = GoodPlace;
            other.HuntingSpot = new HuntingSpot(GoodPlace, map.Definition.Number);
            await map.AddAsync(other).ConfigureAwait(false);
        }

        var time = new BotForbiddenHomeMapTests.ManualTimeProvider(new DateTimeOffset(2026, 12, 26, 6, 0, 0, TimeSpan.Zero));
        var navigator = new BotNavigator(bot, time);
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(bot.HuntingSpot, Is.Null, "not at once");

        time.Advance(TimeSpan.FromSeconds(10));
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);
        if (isLeaving)
        {
            Assert.That(bot.HuntingSpot!.Position.EuclideanDistanceTo(GoodPlace), Is.LessThan(20));
            Assert.That(bot.IsWalking, Is.True);
        }
        else
        {
            Assert.That(bot.HuntingSpot, Is.Null);
        }
    }
}
