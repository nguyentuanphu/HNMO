// <copyright file="LevelingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Views.Character;

/// <summary>
/// Tests how gained experience raises the normal and the master level.
/// </summary>
[TestFixture]
internal class LevelingTests
{
    private static readonly LevelingRules SeasonSix = LevelingRules.ForRealm(RealmKind.SeasonSix);

    private static IEnumerable<RealmKind> Realms => Enum.GetValues<RealmKind>();

    [TestCase(RealmKind.SeasonSix, 400, 200, 95)]
    [TestCase(RealmKind.SeasonNine, 400, 200, 95)]
    [TestCase(RealmKind.Arena, 400, 200, 95)]
    [TestCase(RealmKind.Classic, 350, 0, 255)]
    public void RulesOfTheRealms(RealmKind realm, int level, int masterLevel, int monsterLevel)
    {
        Assert.That(LevelingRules.ForRealm(realm), Is.EqualTo(new LevelingRules(level, masterLevel, monsterLevel)));
        Assert.That(LevelingRules.ForRealm(realm).EffectiveMaximumLevel, Is.EqualTo(level));
    }

    /// <summary>A death takes a share of what lies between the levels, but no level.</summary>
    /// <param name="level">The level.</param>
    /// <param name="above">The experience above that of the level.</param>
    /// <param name="percentage">The percentage.</param>
    /// <param name="left">What is left of it.</param>
    [TestCase(1, 100, 3, 97)]
    [TestCase(1, 99, 3.5, 96)]
    [TestCase(1, 2, 3, 0)]
    [TestCase(1, 0, 20, 0)]
    [TestCase(1, 50, 0, 50)]
    [TestCase(1, -5, 3, -5)]
    [TestCase(11, 5000, 10, 4480)]
    [TestCase(400, 5000, 20, 5000)]
    public void Lose(int level, long above, double percentage, long left)
    {
        var award = new ExperienceAward(SeasonSix);
        var start = level == 1 ? 0 : award.GetExperienceOfNextLevel(level - 1);
        var state = new LevelingState(level, start + above, 7, 123, false, 5, 1);
        Assert.That(award.Lose(state, percentage), Is.EqualTo(state with { Experience = start + left }));
    }

    /// <summary>A master loses master experience, except on the highest master level.</summary>
    /// <param name="masterLevel">The master level.</param>
    /// <param name="left">What is left of 30,000,000.</param>
    [TestCase(0, 29_644_930)]
    [TestCase(200, 30_000_000)]
    public void LoseMaster(int masterLevel, long left)
        => Assert.That(new ExperienceAward(SeasonSix).Lose(Master(masterLevel, 30_000_000), 1), Is.EqualTo(Master(masterLevel, left)));

    /// <summary>GL-EXP-008: one call raises the master level at most once and loses the rest.</summary>
    [Test]
    public void MasterLevelUp()
    {
        var progress = Add(SeasonSix, Master(0, 35_000_000), 100_000_000, 100);

        Assert.That(progress.Type, Is.EqualTo(ExperienceType.Master));
        Assert.That(progress.AddedExperience, Is.EqualTo(507_050));
        Assert.That(progress.DiscardedExperience, Is.EqualTo(99_492_950));
        Assert.That(progress.GainedLevels, Is.EqualTo(1));
        Assert.That(progress.GainedPoints, Is.EqualTo(1));
        Assert.That(progress.RefillsVitals, Is.True);
        Assert.That(progress.State, Is.EqualTo(Master(1, 35_507_050)));
    }

    [TestCase(94, ExperienceType.MonsterLevelTooLowForMasterExperience)]
    [TestCase(95, ExperienceType.Master)]
    [TestCase(null, ExperienceType.Master)]
    public void MasterExperienceNeedsAHighMonster(int? monsterLevel, ExperienceType expected)
    {
        var progress = Add(SeasonSix, Master(0, 0), 1000, monsterLevel);

        Assert.That(progress.Type, Is.EqualTo(expected));
        Assert.That(progress.AddedExperience, Is.EqualTo(expected == ExperienceType.Master ? 1000 : 0));
        Assert.That(progress.DiscardedExperience, Is.EqualTo(1000 - progress.AddedExperience));
    }

    [Test]
    public void TheHighestMasterLevelGainsNothing()
    {
        Assert.That(Add(SeasonSix, Master(199, 0), 1000, 100).Type, Is.EqualTo(ExperienceType.Master));

        var progress = Add(SeasonSix, Master(200, 5), 1000, 100);
        Assert.That(progress.Type, Is.EqualTo(ExperienceType.MaxMasterLevelReached));
        Assert.That(progress.State, Is.EqualTo(Master(200, 5)));
    }

    /// <summary>GL-EXP-023: the level only rises with more experience than what is missing.</summary>
    /// <param name="gained">The gained experience.</param>
    /// <param name="level">The expected level.</param>
    /// <param name="experience">The expected experience.</param>
    [TestCase(100, 1, 100)]
    [TestCase(101, 2, 101)]
    public void TheExactExperienceIsNotEnough(int gained, int level, long experience)
    {
        var progress = Add(SeasonSix, Normal(1, 0), gained);

        Assert.That(progress.State, Is.EqualTo(Normal(level, experience)));
        Assert.That(progress.RefillsVitals, Is.EqualTo(level == 2));
    }

    /// <summary>GL-EXP-023: the master level only rises with more experience than what is missing.</summary>
    /// <param name="gained">The gained experience.</param>
    /// <param name="level">The expected master level.</param>
    [TestCase(507_050, 0)]
    [TestCase(507_051, 1)]
    public void TheExactMasterExperienceIsNotEnough(int gained, int level)
    {
        var progress = Add(SeasonSix, Master(0, 35_000_000), gained, 100);

        Assert.That(progress.State, Is.EqualTo(Master(level, 35_507_050)));
        Assert.That(progress.AddedExperience, Is.EqualTo(507_050));
        Assert.That(progress.RefillsVitals, Is.EqualTo(level == 1));
    }

    [Test]
    public void TheNextGainAfterTheExactExperienceRaisesTheLevel()
    {
        var normal = Add(SeasonSix, Normal(1, 100), 1);
        Assert.That(normal.State, Is.EqualTo(Normal(2, 101)));
        Assert.That(normal.GainedPoints, Is.EqualTo(5));

        var master = Add(SeasonSix, Master(0, 35_507_050), 1, 100);
        Assert.That(master.State, Is.EqualTo(Master(1, 35_507_050)));
        Assert.That(master.AddedExperience, Is.Zero);
        Assert.That(master.DiscardedExperience, Is.EqualTo(1));
    }

    /// <summary>A loss below the threshold discards nothing.</summary>
    [Test]
    public void ALossDiscardsNothing()
    {
        Assert.That(Add(SeasonSix, Master(200, 1000), -5, 100).DiscardedExperience, Is.Zero);
        Assert.That(Add(SeasonSix, Master(0, 1000), -5, 1).DiscardedExperience, Is.Zero);
    }

    [Test]
    public void OneCallRaisesSeveralLevels()
    {
        var table = ExperienceTables.CreateNormal(400);
        var progress = Add(SeasonSix, Normal(1, 0), (int)table[10] + 1);

        Assert.That(progress.Type, Is.EqualTo(ExperienceType.Normal));
        Assert.That(progress.State, Is.EqualTo(Normal(10, table[10] + 1)));
        Assert.That(progress.GainedLevels, Is.EqualTo(9));
        Assert.That(progress.GainedPoints, Is.EqualTo(45));
        Assert.That(progress.DiscardedExperience, Is.Zero);
    }

    [Test]
    public void WithOverflowPreventionOneLevelIsTheLimitAndTheRestIsLost()
    {
        var progress = Add(LevelingRules.ForRealm(RealmKind.SeasonSix, preventExperienceOverflow: true), Normal(1, 40), 100_000);

        Assert.That(progress.State, Is.EqualTo(Normal(2, 100)));
        Assert.That(progress.AddedExperience, Is.EqualTo(60));
        Assert.That(progress.DiscardedExperience, Is.EqualTo(99_940));
        Assert.That(progress.GainedPoints, Is.EqualTo(5));
    }

    [Test]
    public void LevelingStopsAtTheMaximumOfEachRealm([ValueSource(nameof(Realms))] RealmKind realm)
    {
        var rules = LevelingRules.ForRealm(realm);
        var table = ExperienceTables.CreateNormal(rules.MaximumLevel);
        var last = rules.MaximumLevel - 1;
        var progress = Add(rules, Normal(last, table[last]), int.MaxValue);

        Assert.That(progress.State, Is.EqualTo(Normal(rules.MaximumLevel, table[rules.MaximumLevel])));
        Assert.That(progress.GainedLevels, Is.EqualTo(1));

        var next = Add(rules, progress.State, 1000);
        Assert.That(next.Type, Is.EqualTo(ExperienceType.MaxLevelReached));
        Assert.That(next.State, Is.EqualTo(progress.State));
        Assert.That(next.DiscardedExperience, Is.EqualTo(1000));
    }

    /// <summary>GL-EXP-009: there is no master experience in Classic.</summary>
    [Test]
    public void ClassicHasNoMasterExperience()
    {
        var rules = LevelingRules.ForRealm(RealmKind.Classic);
        var state = Normal(350, 0);

        Assert.That(ExperienceAward.IsMasterExperience(rules, state), Is.False);
        var progress = Add(rules, state, 1000, 100);
        Assert.That(progress.Type, Is.EqualTo(ExperienceType.MaxLevelReached));
        Assert.That(progress.AddedExperience, Is.Zero);

        // A master class would gain none either.
        progress = Add(rules, state with { IsMasterClass = true }, 1000, 255);
        Assert.That(progress.Type, Is.EqualTo(ExperienceType.MaxMasterLevelReached));
        Assert.That(progress.AddedExperience, Is.Zero);
    }

    /// <summary>GL-EXP-010: the effective maximum level stops normal experience, and doesn't open master experience.</summary>
    [Test]
    public void EffectiveMaximumLevel()
    {
        var rules = LevelingRules.ForRealm(RealmKind.SeasonSix, 320);
        var state = Normal(320, 0) with { IsMasterClass = true };
        var progress = Add(rules, state, 1000, 100);

        Assert.That(ExperienceAward.IsMasterExperience(rules, state), Is.False);
        Assert.That(progress.Type, Is.EqualTo(ExperienceType.MaxLevelReached));
        Assert.That(progress.AddedExperience, Is.Zero);
        Assert.That(Add(rules, state with { Level = 319 }, int.MaxValue).State.Level, Is.EqualTo(320));
    }

    [TestCase(400, true, true)]
    [TestCase(400, false, false)]
    [TestCase(399, true, false)]
    [TestCase(401, true, true)]
    public void MasterExperienceNeedsClassAndLevel(int level, bool isMasterClass, bool expected)
    {
        var state = Normal(level, 0) with { IsMasterClass = isMasterClass };

        Assert.That(ExperienceAward.IsMasterExperience(SeasonSix, state), Is.EqualTo(expected));
    }

    [Test]
    public void OnlyWholePointsAreGivenForEachLevel()
    {
        var master = Master(0, 0) with { MasterPointsPerLevelUp = 2.9f };
        Assert.That(Add(SeasonSix, master, int.MaxValue, 100).GainedPoints, Is.EqualTo(2));

        var normal = Add(SeasonSix, Normal(1, 0) with { PointsPerLevelUp = 5.9f }, 100_000);
        Assert.That(normal.GainedLevels, Is.GreaterThan(9));
        Assert.That(normal.GainedPoints, Is.EqualTo(5 * normal.GainedLevels));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(int.MinValue)]
    public void OnlyMasterExperienceCanBeTakenAway(int experience)
    {
        var normal = Add(SeasonSix, Normal(1, 40), experience);
        Assert.That(normal.State, Is.EqualTo(Normal(1, 40)));
        Assert.That((normal.AddedExperience, normal.DiscardedExperience), Is.EqualTo((0L, 0L)));

        var master = Add(SeasonSix, Master(3, 40), experience, 100);
        Assert.That(master.State, Is.EqualTo(Master(3, 40L + experience)));
        Assert.That((master.AddedExperience, master.DiscardedExperience, master.RefillsVitals), Is.EqualTo(((long)experience, 0L, false)));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void StoredExperienceAboveTheNeededOneCountsOnlyWithAGain(int experience)
    {
        var normal = Add(SeasonSix, Normal(1, 40_000_000), experience);
        Assert.That(normal.State, Is.EqualTo(Normal(1, 40_000_000)));
        Assert.That(normal.RefillsVitals, Is.False);

        // The first level needs 100, the second one 440. What was stored above that moves on to the next level.
        normal = Add(SeasonSix, Normal(1, 300), 10);
        Assert.That(normal.State, Is.EqualTo(Normal(2, 310)));
        Assert.That((normal.AddedExperience, normal.DiscardedExperience), Is.EqualTo((10L, 0L)));
    }

    /// <summary>Here the level even rises without a gain, and the stored experience above the needed one is lost.</summary>
    /// <param name="experience">The gained experience.</param>
    /// <param name="stored">The stored experience; the first master level needs 35,507,050.</param>
    /// <param name="level">The expected master level.</param>
    [TestCase(0, 35_507_051, 1)]
    [TestCase(0, 35_507_050, 0)]
    [TestCase(-1, 35_507_052, 1)]
    [TestCase(-1, 35_507_051, 0)]
    public void StoredMasterExperienceAboveTheNeededOneRaisesTheLevel(int experience, long stored, int level)
    {
        var master = Add(SeasonSix, Master(0, stored), experience, 100);

        Assert.That(master.State, Is.EqualTo(Master(level, 35_507_050)));
        Assert.That(master.GainedLevels, Is.EqualTo(level));
    }

    [Test]
    public void TheEffectiveMaximumLevelCannotBeAboveTheMaximumLevel([ValueSource(nameof(Realms))] RealmKind realm)
    {
        var maximum = LevelingRules.ForRealm(realm).MaximumLevel;

        Assert.That(LevelingRules.ForRealm(realm, maximum), Is.EqualTo(LevelingRules.ForRealm(realm)));
        Assert.That(
            () => LevelingRules.ForRealm(realm, maximum + 1),
            Throws.InstanceOf<ArgumentOutOfRangeException>().With.Message.Contains($"above the maximum level {maximum}"));
    }

    [Test]
    public void RandomGainsMatchASimpleModel([ValueSource(nameof(Realms))] RealmKind realm)
    {
        var rules = LevelingRules.ForRealm(realm);
        var table = ExperienceTables.CreateNormal(rules.MaximumLevel);
        var input = new Random(44);
        for (var round = 0; round < 2000; round++)
        {
            var level = input.Next(1, rules.MaximumLevel);
            var experience = input.NextInt64(table[level], table[level + 1] + 1);
            var gained = (int)Math.Pow(10, input.NextDouble() * 9.3);
            var progress = Add(rules, Normal(level, experience), gained);

            // Model: the sum belongs to the highest level whose requirement is below it. The last level cuts it off.
            var sum = experience + gained;
            var expected = Enumerable.Range(level, rules.MaximumLevel - level + 1).Last(l => l == level || table[l] < sum);

            Assert.That(progress.State, Is.EqualTo(Normal(expected, Math.Min(sum, table[rules.MaximumLevel]))));
            Assert.That(progress.AddedExperience + progress.DiscardedExperience, Is.EqualTo(gained));
            Assert.That(progress.GainedPoints, Is.EqualTo(5 * (expected - level)));
        }
    }

    [Test]
    public void RandomMasterGainsRaiseOneLevelAtMost()
    {
        var table = ExperienceTables.CreateMaster(200);
        var input = new Random(45);
        for (var round = 0; round < 2000; round++)
        {
            var level = input.Next(0, 200);
            var experience = input.NextInt64(table[level], table[level + 1] + 1);
            var gained = input.Next(1, int.MaxValue);
            var progress = Add(SeasonSix, Master(level, experience), gained, 120);

            var rises = experience + gained > table[level + 1];
            Assert.That(progress.State, Is.EqualTo(Master(rises ? level + 1 : level, Math.Min(experience + gained, table[level + 1]))));
            Assert.That(progress.AddedExperience + progress.DiscardedExperience, Is.EqualTo(gained));
        }
    }

    private static LevelingState Normal(int level, long experience) => new(level, experience, 0, 0, false, 5, 1f);

    private static LevelingState Master(int masterLevel, long masterExperience) => new(400, 0, masterLevel, masterExperience, true, 5, 1f);

    private static LevelingProgress Add(LevelingRules rules, LevelingState state, int experience, int? monsterLevel = null)
    {
        return new ExperienceAward(rules).Add(state, experience, monsterLevel);
    }
}
