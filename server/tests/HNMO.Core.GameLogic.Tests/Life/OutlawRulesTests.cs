// <copyright file="OutlawRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;

/// <summary>
/// Tests the outlaw points in all four realms.
/// </summary>
[TestFixture]
internal class OutlawRulesTests
{
    private const HeroState Warning = HeroState.PlayerKillWarning;
    private const HeroState First = HeroState.PlayerKiller1stStage;
    private const HeroState Second = HeroState.PlayerKiller2ndStage;

    /// <summary>GL-LIFE-013 for the three realms with the shared rules and GL-LIFE-014 for the Season 9 realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="expectedPoints">The points after each kill.</param>
    /// <param name="decay">The points which one second removes.</param>
    [TestCase(RealmKind.SeasonSix, new[] { 10_800, 21_600, 32_400, 43_200 }, 1)]
    [TestCase(RealmKind.Arena, new[] { 10_800, 21_600, 32_400, 43_200 }, 1)]
    [TestCase(RealmKind.Classic, new[] { 10_800, 21_600, 32_400, 43_200 }, 1)]
    [TestCase(RealmKind.SeasonNine, new[] { 21_600, 64_800, 90_000, 93_600 }, 0)]
    public void FourKills(RealmKind realm, int[] expectedPoints, int decay)
    {
        var rules = OutlawRules.For(realm);
        var steps = new List<HeroStatus> { new(HeroState.Normal) };
        for (var i = 0; i < 4; i++)
        {
            steps.Add(rules.AddUnprovokedKill(steps[^1]));
        }

        var last = steps[^1];
        Assert.That(steps.Skip(1).Select(step => step.RemainingSeconds), Is.EqualTo(expectedPoints));
        Assert.That(steps.Skip(1).Select(step => step.State), Is.EqualTo(new[] { Warning, First, Second, Second }));
        Assert.That(steps.Select(step => step.KillCount), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
        Assert.That(last.RemainingSeconds - rules.AddMonsterKill(last, 95).RemainingSeconds, Is.EqualTo(47));
        Assert.That(last.RemainingSeconds - rules.Elapse(last, 1).RemainingSeconds, Is.EqualTo(decay));
    }

    /// <summary>A command which makes somebody an ordinary player or a hero gives no points.</summary>
    /// <param name="realm">The realm.</param>
    [TestCase(RealmKind.SeasonSix)]
    [TestCase(RealmKind.SeasonNine)]
    public void NoPointsOfCommand(RealmKind realm)
        => Assert.That(new[] { HeroState.Hero, HeroState.Normal }.Select(OutlawRules.For(realm).GetPointsOfCommand), Has.All.Zero);

    [TestCase(RealmKind.SeasonSix, 10_800, 10_801, 21_600, 21_601)]
    [TestCase(RealmKind.Arena, 10_800, 10_801, 21_600, 21_601)]
    [TestCase(RealmKind.Classic, 10_800, 10_801, 21_600, 21_601)]
    [TestCase(RealmKind.SeasonNine, 43_199, 43_200, 86_399, 86_400)]
    public void Limits(RealmKind realm, int lastWarning, int firstOfFirst, int lastOfFirst, int firstOfSecond)
    {
        var points = new[] { -1, 0, 1, lastWarning, firstOfFirst, lastOfFirst, firstOfSecond, int.MaxValue };

        Assert.That(points.Select(OutlawRules.For(realm).GetState), Is.EqualTo(new[] { HeroState.Normal, HeroState.Normal, Warning, Warning, First, First, Second, Second }));
    }

    [TestCase(RealmKind.SeasonSix, Warning, 5, 21_600)]
    [TestCase(RealmKind.SeasonSix, Warning, 30_000, 30_000)]
    [TestCase(RealmKind.SeasonSix, First, 10_801, 32_400)]
    [TestCase(RealmKind.SeasonSix, First, 40_000, 40_000)]
    [TestCase(RealmKind.SeasonSix, Second, 21_601, 32_401)]
    [TestCase(RealmKind.SeasonNine, Warning, 5, 64_800)]
    [TestCase(RealmKind.SeasonNine, Warning, 43_199, 64_800)]
    [TestCase(RealmKind.SeasonNine, Warning, 43_201, 64_801)]
    [TestCase(RealmKind.SeasonNine, First, 43_200, 90_000)]
    [TestCase(RealmKind.SeasonNine, First, 90_000, 93_600)]
    [TestCase(RealmKind.SeasonNine, Second, 86_400, 90_000)]
    public void KillOfAnOutlaw(RealmKind realm, HeroState state, int points, int expected)
    {
        Assert.That(OutlawRules.For(realm).AddUnprovokedKill(new(state, points, 3)).RemainingSeconds, Is.EqualTo(expected));
    }

    /// <summary>A hero, or a character without a state, becomes an outlaw like a normal one. The seconds of its old state don't count.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="state">The state.</param>
    [Test]
    public void KillOfAHero([Values] RealmKind realm, [Values(HeroState.New, HeroState.Hero, HeroState.LightHero)] HeroState state)
    {
        var expected = new HeroStatus(Warning, realm == RealmKind.SeasonNine ? 21_600 : 10_800, 1);
        Assert.That(OutlawRules.For(realm).AddUnprovokedKill(new(state, 3000)), Is.EqualTo(expected));
    }

    [Test]
    public void OutlawWithoutPointsBecomesNormal([Values] RealmKind realm)
    {
        var rules = OutlawRules.For(realm);

        Assert.That(rules.AddMonsterKill(new(Warning, 30, 7), 100), Is.EqualTo(new HeroStatus(HeroState.Normal)));
        Assert.That(rules.AddMonsterKill(new(Warning, 50, 7), 100), Is.EqualTo(new HeroStatus(HeroState.Normal)));
        Assert.That(rules.AddMonsterKill(new(Warning, 51, 7), 101), Is.EqualTo(new HeroStatus(Warning, 1, 7)));
    }

    [TestCase(-5, 0)]
    [TestCase(1, 0)]
    [TestCase(2, 1)]
    [TestCase(95, 47)]
    public void PointsForAMonster(int level, int points)
    {
        Assert.That(OutlawRules.GetPointsForMonster(level), Is.EqualTo(points));
    }

    [Test]
    public void OnlyRealMonstersAndOutlawsCount([Values] RealmKind realm)
    {
        var rules = OutlawRules.For(realm);
        var hero = new HeroStatus(HeroState.Hero, 100);

        Assert.That(rules.AddMonsterKill(new(Second, 90_000, 1), 100, true), Is.EqualTo(new HeroStatus(Second, 90_000, 1)));
        Assert.That(rules.AddMonsterKill(hero, 100), Is.EqualTo(hero));
    }

    [Test]
    public void SeasonNinePointsNeverFade()
    {
        var status = new HeroStatus(First, 50_000, 2);

        Assert.That(OutlawRules.For(RealmKind.SeasonNine).Elapse(status, 1_000_000), Is.EqualTo(status));
        Assert.That(OutlawRules.For(RealmKind.SeasonSix).Elapse(status, 1_000_000), Is.EqualTo(new HeroStatus(HeroState.Normal)));
    }

    [Test]
    public void OnlyOutlawsLosePointsWithTime([Values] RealmKind realm, [Values(HeroState.New, HeroState.Hero, HeroState.LightHero, HeroState.Normal)] HeroState state)
    {
        var status = new HeroStatus(state, 10, 1);

        Assert.That(OutlawRules.For(realm).Elapse(status, 15), Is.EqualTo(status));
    }

    [Test]
    public void RandomLivesKeepTheRules([Values] RealmKind realm)
    {
        var isSeasonNine = realm == RealmKind.SeasonNine;
        var limits = isSeasonNine ? new[] { 1, 43_200, 86_400 } : [1, 10_801, 21_601];
        var random = new Random(603);
        var rules = OutlawRules.For(realm);
        var status = new HeroStatus(HeroState.Normal);
        for (var i = 0; i < 20_000; i++)
        {
            var before = status;
            switch (random.Next(20))
            {
                case 0:
                    status = rules.AddUnprovokedKill(status);
                    Assert.That(status.RemainingSeconds, Is.GreaterThan(before.RemainingSeconds));
                    Assert.That(status.State, Is.EqualTo((HeroState)Math.Min((int)before.State + 1, (int)Second)));
                    break;
                case < 10:
                    var level = random.Next(0, 150);
                    status = rules.AddMonsterKill(status, level);
                    Assert.That(status.RemainingSeconds, Is.EqualTo(Math.Max(0, before.RemainingSeconds - (level / 2))));
                    break;
                default:
                    var seconds = random.Next(0, 3000);
                    status = rules.Elapse(status, seconds);
                    Assert.That(status.RemainingSeconds, Is.EqualTo(isSeasonNine ? before.RemainingSeconds : Math.Max(0, before.RemainingSeconds - seconds)));
                    break;
            }

            Assert.That((int)status.State - (int)HeroState.Normal, Is.EqualTo(limits.Count(limit => status.RemainingSeconds >= limit)));
        }
    }
}
