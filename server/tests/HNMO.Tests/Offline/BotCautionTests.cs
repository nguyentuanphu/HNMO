// <copyright file="BotCautionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;

/// <summary>
/// Tests of <see cref="BotCaution"/>: a bot steps back when it is nearly dead, and learns where it dies.
/// </summary>
[TestFixture]
public class BotCautionTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 6, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Two deaths near each other make a place dangerous, three on a map the map; for a while.
    /// </summary>
    [Test]
    public void RemembersWhereItDies()
    {
        var caution = new BotCaution();
        Assert.That(caution.RegisterDeath(2, new Point(50, 50), Now), Is.False);
        Assert.That(caution.RegisterDeath(3, new Point(50, 50), Now), Is.False, "another map");
        Assert.That(caution.RegisterDeath(2, new Point(55, 50), Now.AddMinutes(5)), Is.True, "the same place");
        Assert.That(caution.IsMapAvoided(2, Now.AddMinutes(5)), Is.False);
        Assert.That(caution.RegisterDeath(2, new Point(200, 200), Now.AddMinutes(10)), Is.False, "another place");
        Assert.That(caution.IsMapAvoided(2, Now.AddMinutes(11)), Is.True);
        Assert.That(caution.IsMapAvoided(3, Now.AddMinutes(11)), Is.False);
        Assert.That(caution.IsMapAvoided(2, Now.AddMinutes(10) + BotCaution.MapAvoidance), Is.False, "it tries again");
    }

    /// <summary>
    /// Old deaths don't count.
    /// </summary>
    [Test]
    public void OldDeathsDoNotCount()
    {
        var caution = new BotCaution();
        caution.RegisterDeath(2, new Point(50, 50), Now);
        Assert.That(caution.RegisterDeath(2, new Point(50, 50), Now + BotCaution.DeathMemory + TimeSpan.FromMinutes(1)), Is.False);
    }

    /// <summary>
    /// A bot steps back from the monster which nearly killed it, but not while it's healthy, and not again and again.
    /// </summary>
    /// <param name="health">The health in percent.</param>
    /// <param name="damage">The damage of the monster: 100 is too much for this bot.</param>
    /// <param name="stepsBack">Whether it steps back.</param>
    /// <returns>The task.</returns>
    [TestCase(80, 100, false)]
    [TestCase(40, 100, true)]
    [TestCase(40, 5, false)]
    [TestCase(20, 5, true)]
    public async Task StepsBackWhenNearlyDeadAsync(int health, int damage, bool stepsBack)
    {
        var (bot, _, map) = await BotTeamPlayTests.CreatePartyAsync(true).ConfigureAwait(false);
        var monster = await BotTeamPlayTests.AddMonsterAsync(bot.GameContext, map, new Point(97, 100), damage).ConfigureAwait(false);
        Assert.That(bot.Caution.BeginRetreat(bot, map, DateTime.UtcNow), Is.Null, "nothing attacks it");

        await bot.AttackByAsync(monster, null, false).ConfigureAwait(false);
        Assert.That(bot.GetRecentMonsterAttacker(TimeSpan.FromSeconds(3)), Is.SameAs(monster));
        bot.Attributes![Stats.CurrentHealth] = bot.Attributes[Stats.MaximumHealth] * health / 100;
        var place = bot.Caution.BeginRetreat(bot, map, DateTime.UtcNow);
        Assert.That(place is not null, Is.EqualTo(stepsBack));
        Assert.That(bot.Caution.IsRetreating, Is.EqualTo(stepsBack));
        if (place is { } point)
        {
            Assert.That(point.EuclideanDistanceTo(monster.Position), Is.GreaterThan(bot.Position.EuclideanDistanceTo(monster.Position)));
            Assert.That(bot.Caution.BeginRetreat(bot, map, DateTime.UtcNow + BotCaution.RetreatDuration + TimeSpan.FromSeconds(1)), Is.Null, "it fights again first");
        }
    }

    /// <summary>
    /// In a faster test run a bot steps back for a shorter time, so it fights again after the same amount of play.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ATestRunStepsBackForAShorterTimeAsync()
    {
        var (bot, _, map) = await BotTeamPlayTests.CreatePartyAsync(true).ConfigureAwait(false);
        var monster = await BotTeamPlayTests.AddMonsterAsync(bot.GameContext, map, new Point(97, 100), 100).ConfigureAwait(false);
        await bot.AttackByAsync(monster, null, false).ConfigureAwait(false);
        bot.Attributes![Stats.CurrentHealth] = bot.Attributes[Stats.MaximumHealth] / 5;
        var clock = new ManualClock();
        var caution = new BotCaution(clock);

        Assert.That(caution.BeginRetreat(bot, map, caution.UtcNow), Is.Not.Null);
        Assert.That(caution.IsRetreating, Is.True);
        clock.Now += BotCaution.RetreatDuration;
        Assert.That(caution.IsRetreating, Is.False, "it counts with the clock of the run");
    }

    /// <summary>
    /// The death by a monster reaches the memory, unless the host switched it off.
    /// </summary>
    /// <param name="carefulFighting">The setting of the host.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DeathsByMonstersAreNotedAsync(bool carefulFighting)
    {
        var (bot, _, map) = await BotTeamPlayTests.CreatePartyAsync(true, carefulFighting).ConfigureAwait(false);
        var monster = await BotTeamPlayTests.AddMonsterAsync(bot.GameContext, map, new Point(97, 100)).ConfigureAwait(false);
        var plugIn = new BotRevengePlugIn();
        for (var i = 0; i < BotCaution.DeathsUntilMapIsAvoided; i++)
        {
            await plugIn.AttackableGotKilledAsync(bot, monster).ConfigureAwait(false);
        }

        Assert.That(BotHourReport.Of(bot.GameContext).DeathCount, Is.EqualTo(BotCaution.DeathsUntilMapIsAvoided));
        Assert.That(bot.TryGetDeathSiteToAvoid(map.Definition, out var place), Is.EqualTo(carefulFighting));
        Assert.That(place, Is.EqualTo(carefulFighting ? bot.Position : default));
        Assert.That(bot.Caution.IsMapAvoided(map.Definition.Number, DateTime.UtcNow), Is.EqualTo(carefulFighting));
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
