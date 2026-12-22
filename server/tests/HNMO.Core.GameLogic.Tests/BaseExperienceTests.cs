// <copyright file="BaseExperienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the experience a monster is worth before rates, and the tables of the needed experience.
/// </summary>
[TestFixture]
internal class BaseExperienceTests
{
    /// <summary>GL-EXP-001 to 004: the value of a monster.</summary>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <param name="killerLevel">The total level of the killer.</param>
    /// <param name="isSummoned">Whether it's a summoned monster.</param>
    /// <param name="expected">The expected value.</param>
    [TestCase(50, 50, false, 1562.5)]
    [TestCase(100, 90, false, 6333.333333333334)]
    [TestCase(40, 80, false, 677.0833333333333)]
    [TestCase(120, 100, true, 0.0)]
    public void ValueOfAMonster(float monsterLevel, float killerLevel, bool isSummoned, double expected)
    {
        Assert.That(BaseExperience.Of(monsterLevel, killerLevel, isSummoned), Is.EqualTo(expected));
    }

    [TestCase(50, 60, 1562.5)]
    [TestCase(50, 61, 1562.5 * (60f / 61f))]
    [TestCase(64, 64, 64 * 89 / 3.0 * 1.25)]
    [TestCase(65, 65, ((65 * 90 / 3.0) + 16.25) * 1.25)]
    [TestCase(0, 10, 0.0)]
    public void TheLimitsAreExact(float monsterLevel, float killerLevel, double expected)
    {
        Assert.That(BaseExperience.Of(monsterLevel, killerLevel, false), Is.EqualTo(expected).Within(1e-9));
    }

    [Test]
    public void TheReductionForHighKillersIsSinglePrecision()
    {
        var single = ((100 * 125 / 3.0 * (110f / 130f)) + 900) * 1.25;
        var twice = ((100 * 125 / 3.0 * (110.0 / 130.0)) + 900) * 1.25;

        Assert.That(BaseExperience.Of(100, 130, false), Is.EqualTo(single));
        Assert.That(single, Is.Not.EqualTo(twice));
    }

    /// <summary>Only the sum with 25 is single precision, the product with the level isn't.</summary>
    /// <param name="monsterLevel">The level of the monster, and of the killer.</param>
    /// <param name="expected">The expected value.</param>
    [TestCase(30.3f, 698.162472788493)]
    [TestCase(70.7f, 2967.1903378804564)]
    [TestCase(100.3f, 6374.274364217126)]
    public void FractionsOfALevelCount(float monsterLevel, double expected)
    {
        Assert.That(BaseExperience.Of(monsterLevel, monsterLevel, false), Is.EqualTo(expected));
    }

    [Test]
    public void TheValueIsNeverNegative()
    {
        Assert.That(BaseExperience.Of(-10, 5, false), Is.Zero);
    }

    [Test]
    public void AHigherKillerNeverGainsMore()
    {
        for (var monsterLevel = 1; monsterLevel <= 150; monsterLevel++)
        {
            var last = double.MaxValue;
            for (var killerLevel = 1; killerLevel <= 600; killerLevel += 7)
            {
                var value = BaseExperience.Of(monsterLevel, killerLevel, false);

                Assert.That(value, Is.Positive.And.LessThanOrEqualTo(last));
                last = value;
            }
        }
    }

    /// <summary>GL-EXP-005: the normal table.</summary>
    [Test]
    public void NormalTable()
    {
        var table = ExperienceTables.CreateNormal(400);

        Assert.That(table, Has.Length.EqualTo(402));
        Assert.That(
            new[] { 0, 1, 2, 100, 255, 256, 350, 400 }.Select(level => table[level]),
            Is.EqualTo(new long[] { 0, 0, 100, 10585080, 169677080, 171666000, 1346155580, 3822148080 }));
    }

    [Test]
    public void TheNormalTableGetsSteeperAfterLevel256()
    {
        var table = ExperienceTables.CreateNormal(400);

        Assert.That(table[257], Is.EqualTo((10 * 265 * 256 * 256) + 10_000));
        Assert.That(table[401], Is.EqualTo((10L * 409 * 400 * 400) + (1000L * 154 * 145 * 145)));
    }

    /// <summary>GL-EXP-006: the master table.</summary>
    [Test]
    public void MasterTable()
    {
        var table = ExperienceTables.CreateMaster(200);

        Assert.That(table, Has.Length.EqualTo(202));
        Assert.That(
            new[] { 0, 1, 10, 100, 200 }.Select(level => table[level]),
            Is.EqualTo(new[] { 0, 35507050, 376094500, 6313300000, 20217500000 }));
    }

    [TestCase(RealmKind.SeasonSix, 402, 202)]
    [TestCase(RealmKind.SeasonNine, 402, 202)]
    [TestCase(RealmKind.Arena, 402, 202)]
    [TestCase(RealmKind.Classic, 352, 2)]
    public void TablesOfTheRealms(RealmKind realm, int normalLength, int masterLength)
    {
        var rules = LevelingRules.ForRealm(realm);
        var normal = ExperienceTables.CreateNormal(rules.MaximumLevel);
        var master = ExperienceTables.CreateMaster(rules.MaximumMasterLevel);

        Assert.That(normal, Has.Length.EqualTo(normalLength));
        Assert.That(master, Has.Length.EqualTo(masterLength));
        Assert.That(normal.Skip(1), Is.Ordered.And.Unique);
        Assert.That(master, Is.Ordered.And.Unique);
    }

    [Test]
    public void TablesNeedALevel()
    {
        Assert.That(() => ExperienceTables.CreateNormal(-1), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(() => ExperienceTables.CreateMaster(-1), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }
}
