// <copyright file="PartyExperienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests how a party shares the experience of a kill.
/// </summary>
[TestFixture]
internal class PartyExperienceTests
{
    /// <summary>GL-EXP-011: two members share by their total level, with one draw for the whole party.</summary>
    [Test]
    public void TwoMembers()
    {
        var random = new ScriptedRandomSource(15000);
        var members = new[] { Member(100, gameRate: 5), Member(150, gameRate: 5) };

        Assert.That(BaseExperience.Of(120, 125, false) * PartyExperience.DefaultBonus(2, false), Is.EqualTo(14960.0));
        Assert.That(PartyExperience.Split(new(120, false, 1.0), members, 1.0, random), Is.EqualTo(new[] { 30000, 45000 }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 11968..17952" }));
    }

    /// <summary>GL-EXP-012 to 014: a party of different classes has a higher bonus.</summary>
    /// <param name="classes">The numbers of the classes.</param>
    /// <param name="isSetParty">Whether the bonus for different classes applies.</param>
    /// <param name="bonus">The expected bonus.</param>
    [TestCase(new[] { 2, 6, 10 }, true, 2.3)]
    [TestCase(new[] { 0, 2, 4, 8 }, false, 2.0)]
    [TestCase(new[] { 1, 5, 9, 13, 17 }, true, 3.0)]
    [TestCase(new[] { 0 }, false, 1.0)]
    [TestCase(new[] { 0, 4 }, false, 1.6)]
    [TestCase(new[] { 0, 4, 6 }, false, 1.8)]
    [TestCase(new[] { 20, 24, 8, 12 }, true, 2.7)]
    [TestCase(new[] { 22, 23, 8, 12, 0 }, false, 2.2)]
    [TestCase(new[] { 0, 4, 8, 12, 16, 20 }, true, 3.0)]
    [TestCase(new[] { 0, 4, 8, 12, 16, 17 }, false, 2.2)]
    public void Bonus(int[] classes, bool isSetParty, double bonus)
    {
        Assert.That(PartyExperience.IsSetParty(classes), Is.EqualTo(isSetParty));
        Assert.That(PartyExperience.DefaultBonus(classes.Length, isSetParty), Is.EqualTo(bonus));
    }

    [Test]
    public void ClassLines()
    {
        // The numbers 0 to 26; those which belong to no line stand for themselves.
        var expected = new[] { 0, 0, 0, 3, 4, 4, 4, 7, 8, 8, 8, 11, 12, 12, 14, 15, 16, 16, 18, 19, 20, 21, 20, 20, 24, 24, 26 };

        Assert.That(Enumerable.Range(0, 27).Select(PartyExperience.GetClassLine), Is.EqualTo(expected));
    }

    [Test]
    public void TheAverageLevelIsAnInteger()
    {
        // The levels count as 45 and 46, and their average as 45. A higher average would reduce the experience.
        var random = new ScriptedRandomSource();
        var members = new[] { Member(45.9f, range: new(0, 0)), Member(46.9f, range: new(0, 0)) };
        var perLevel = (float)(int)(BaseExperience.Of(35, 45, false) * 1.6) / 91;

        Assert.That(PartyExperience.Split(new(35, false, 1.0), members, 1.0, random), Is.EqualTo(new[] { (int)(perLevel * 45.9f), (int)(perLevel * 46.9f) }));
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>GL-EXP-024: the first member decides about the random range, here that there is none.</summary>
    [Test]
    public void TheFirstMemberHasNoRandomRange()
    {
        var random = new ScriptedRandomSource();
        var members = new[] { Member(100, 0, range: new(1f, 1f)), Member(100, 4, range: new(0.5f, 2f)) };

        var pool = BaseExperience.Of(120, 100, false) * PartyExperience.DefaultBonus(2, PartyExperience.IsSetParty([0, 4]));

        Assert.That(pool, Is.EqualTo(14960.0));
        Assert.That(members[0].Range.Roll(pool, random), Is.EqualTo(14960));
        Assert.That(PartyExperience.Split(new(120, false, 1.0), members, 1.0, random), Is.EqualTo(new[] { 7480, 7480 }));
        Assert.That(random.Draws, Is.Empty);
    }

    [Test]
    public void TheFirstMemberDecidesTheRandomRange()
    {
        var random = new ScriptedRandomSource(1562, 3000);
        var first = Member(50, range: new(0.5f, 1f));
        var second = Member(50, range: new(1f, 2f));

        PartyExperience.Split(new(50, false, 1.0), [first, second], 1.0, random);
        PartyExperience.Split(new(50, false, 1.0), [second, first], 1.0, random);

        Assert.That(random.Draws, Is.EqualTo(new[] { "int 1250..2500", "int 2500..5000" }));
    }

    [Test]
    public void EachMemberHasOwnRatesAndAdjustment()
    {
        var random = new ScriptedRandomSource(2000);
        var members = new[]
        {
            Member(50, gameRate: 2) with { CharacterRate = 1.5f },
            Member(50, gameRate: 3) with { Adjust = exp => (exp * 1.5) + 0.75 },
        };

        Assert.That(PartyExperience.Split(new(50, false, 1.0), members, 1.0, random), Is.EqualTo(new[] { 3000, 4500 }));
    }

    [Test]
    public void TheMapMultiplierBelongsToTheSharedAmount()
    {
        var random = new ScriptedRandomSource(4000);

        PartyExperience.Split(new(50, false, 2.0), [Member(50), Member(50)], 1.0, random);

        Assert.That(random.Draws, Is.EqualTo(new[] { "int 4000..6000" }));
    }

    [Test]
    public void TheBonusCanBeReplaced()
    {
        var random = new ScriptedRandomSource(2600, 7000);

        PartyExperience.Split(new(50, false, 1.0), [Member(50), Member(50)], 1.0, random, (count, isSetParty) => count + (isSetParty ? 1 : 0));
        PartyExperience.Split(new(50, false, 1.0), [Member(50), Member(50, 4), Member(50, 8)], 1.0, random, (count, isSetParty) => count + (isSetParty ? 1 : 0));

        Assert.That(random.Draws, Is.EqualTo(new[] { "int 2500..3750", "int 5000..7500" }));
    }

    [TestCase(0.25, 250)]
    [TestCase(1.5, 1000)]
    [TestCase(-1.0, 0)]
    public void TheDamageShareScalesAllMembers(double share, int expected)
    {
        var random = new ScriptedRandomSource(2000);

        Assert.That(PartyExperience.Split(new(50, false, 1.0), [Member(50), Member(50)], share, random), Is.EqualTo(new[] { expected, expected }));
    }

    [Test]
    public void NothingToShareCostsNoDraw()
    {
        var random = new ScriptedRandomSource();

        Assert.That(PartyExperience.Split(new(120, true, 1.0), [Member(50), Member(50)], 1.0, random), Is.EqualTo(new[] { 0, 0 }));
        Assert.That(PartyExperience.Split(new(120, false, 1.0), [], 1.0, random), Is.Empty);
        Assert.That(random.Draws, Is.Empty);
    }

    [Test]
    public void TheMapMultiplierIsDoublePrecision()
    {
        var random = new ScriptedRandomSource(30000);

        PartyExperience.Split(new(150, false, 1.3), [Member(100), Member(100)], 1.0, random);

        Assert.That(random.Draws, Is.EqualTo(new[] { "int 24908..37362" }));
    }

    [Test]
    public void AShareAboveTheIntegerRangeBecomesTheHighestInteger()
    {
        var random = new ScriptedRandomSource(6000);

        Assert.That(PartyExperience.Split(new(100, false, 1.0), [Member(90, gameRate: 1_000_000)], 1.0, random), Is.EqualTo(new[] { int.MaxValue }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 5066..7600" }));
    }

    /// <summary>
    /// The numbers come from a separate calculation. With any step in double precision, or in another order, at least
    /// one of the shares differs.
    /// </summary>
    [Test]
    public void SharesAreSinglePrecision()
    {
        AssertShares(100, 1200.5, 0.86, 6_386_352, "int 6082533..9123800", (97, 0, 7, 1.65f, 63_435_636));
        AssertShares(100, 1200.5, 0.76, 9_085_321, "int 7096809..10645214", (274, 0, 10, 1.8f, 103_509_688), (55, 4, 2, 1.94f, 4_478_704));
        AssertShares(
            100,
            250.25,
            0.93,
            3_736_126,
            "int 2916246..4374370",
            (106, 0, 10, 1.12f, 17_045_628),
            (50, 4, 4, 1.77f, 5_082_675),
            (86, 8, 12, 1.25f, 18_521_614));
        AssertShares(
            120,
            2500.5,
            0.77,
            55_729_571,
            "int 43018602..64527905",
            (127, 0, 4, 1.28f, 146_088_736),
            (42, 4, 2, 1.71f, 32_271_450),
            (22, 8, 4, 1.05f, 20_759_410));
        AssertShares(
            80,
            1200.5,
            0.81,
            4_554_073,
            "int 4440649..6660974",
            (195, 0, 12, 1.26f, 11_329_224),
            (444, 4, 12, 1.16f, 23_748_490),
            (31, 8, 4, 1.95f, 929_116),
            (290, 12, 6, 1.15f, 7_688_840));
        AssertShares(
            100,
            1200.5,
            0.84,
            11_756_217,
            "int 10119214..15178822",
            (462, 0, 2, 1.7f, 12_926_666),
            (153, 4, 9, 1.37f, 15_524_589),
            (105, 8, 6, 1.77f, 9_176_550),
            (292, 12, 9, 1.78f, 38_495_588),
            (188, 16, 11, 1.22f, 20_762_326));
    }

    [TestCase(true, true, true, false, true)]
    [TestCase(true, true, false, true, true)]
    [TestCase(true, true, false, false, false)]
    [TestCase(false, true, false, true, false)]
    [TestCase(true, false, true, true, false)]
    public void Recipients(bool isPlayer, bool hasAttributes, bool isKiller, bool observesKiller, bool expected)
    {
        Assert.That(PartyExperience.IsRecipient(isPlayer, hasAttributes, isKiller, observesKiller), Is.EqualTo(expected));
    }

    /// <summary>A member who can't gain the experience still has a share, which the money is based on.</summary>
    [Test]
    public void AMemberWithoutGainKeepsTheShare()
    {
        var shares = PartyExperience.Split(new(50, false, 1.0), [Member(400), Member(400)], 1.0, new ScriptedRandomSource(400));
        var award = new ExperienceAward(LevelingRules.ForRealm(RealmKind.SeasonSix));

        Assert.That(shares, Is.EqualTo(new[] { 200, 200 }));
        Assert.That(award.Add(new(400, 0, 0, 0, false, 5, 1f), shares[0], 50).AddedExperience, Is.Zero);
        Assert.That(award.Add(new(400, 0, 0, 0, true, 5, 1f), shares[1], 50).AddedExperience, Is.Zero);
    }

    private static void AssertShares(
        float monsterLevel,
        double mapMultiplier,
        double damageShare,
        int roll,
        string draw,
        params (float Level, int Class, float GameRate, float CharacterRate, int Share)[] members)
    {
        var random = new ScriptedRandomSource(roll);
        var shares = PartyExperience.Split(
            new(monsterLevel, false, mapMultiplier),
            members.Select(member => Member(member.Level, member.Class, member.GameRate) with { CharacterRate = member.CharacterRate }).ToArray(),
            damageShare,
            random);

        Assert.That(random.Draws, Is.EqualTo(new[] { draw }));
        Assert.That(shares, Is.EqualTo(members.Select(member => member.Share)));
    }

    private static PartyExperienceMember Member(float totalLevel, int classNumber = 0, float gameRate = 1, RandomExperienceRange? range = null)
    {
        return new(classNumber, totalLevel, gameRate, 1f, range ?? RandomExperienceRange.Default);
    }
}
