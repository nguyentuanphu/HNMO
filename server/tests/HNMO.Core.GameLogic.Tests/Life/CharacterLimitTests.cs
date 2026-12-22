// <copyright file="CharacterLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the fruit points, the warp levels and the content of the Classic realm.
/// </summary>
[TestFixture]
internal class CharacterLimitTests
{
    private static readonly int[] ClassicClasses = [0, 2, 4, 6, 8, 10, 12];

    /// <summary>GL-LIFE-017.</summary>
    /// <param name="family">The class family.</param>
    /// <param name="expected">The points at level 1, 10, 100 and 400.</param>
    [TestCase(CharacterFamily.DarkWizard, new[] { 2, 4, 22, 127 })]
    [TestCase(CharacterFamily.DarkKnight, new[] { 2, 4, 22, 127 })]
    [TestCase(CharacterFamily.FairyElf, new[] { 2, 4, 22, 127 })]
    [TestCase(CharacterFamily.Summoner, new[] { 2, 4, 22, 127 })]
    [TestCase(CharacterFamily.RageFighter, new[] { 2, 4, 22, 127 })]
    [TestCase(CharacterFamily.DarkLord, new[] { 2, 4, 22, 115 })]
    [TestCase(CharacterFamily.MagicGladiator, new[] { 2, 4, 22, 100 })]
    public void MaximumFruitPoints(CharacterFamily family, int[] expected)
    {
        Assert.That(new[] { 1, 10, 100, 400 }.Select(level => FruitPoints.GetMaximum(family, level)), Is.EqualTo(expected));
    }

    [Test]
    public void FruitPointsOfAllLevels()
    {
        foreach (var family in Enum.GetValues<CharacterFamily>())
        {
            var divisor = family == CharacterFamily.DarkLord ? 500m : family == CharacterFamily.MagicGladiator ? 700m : 400m;
            for (var level = 1; level <= 400; level++)
            {
                var expected = 2 + Enumerable.Range(1, level / 10).Sum(step => 2 + Math.Floor(((30 * step) + 30) / divisor));
                Assert.That(FruitPoints.GetMaximum(family, level), Is.EqualTo(expected), $"{family} {level}");
            }
        }
    }

    [Test]
    public void FruitPointsOfOtherLevelsThrow([Values] CharacterFamily family, [Values(int.MinValue, -1, 0, 401, int.MaxValue)] int level)
    {
        Assert.That(() => FruitPoints.GetMaximum(family, level), Throws.TypeOf<IndexOutOfRangeException>());
    }

    /// <summary>GL-LIFE-018.</summary>
    [Test]
    public void SpecialClassesWarpEarlier()
    {
        Assert.That(new[] { 50, 150, 300, 400 }.Select(level => WarpLevelRules.GetEffectiveRequirement(level, 33)), Is.EqualTo(new[] { 33, 100, 201, 400 }));
    }

    [Test]
    public void WarpLevelsOfAllRequirements()
    {
        for (var level = 0; level <= 1000; level++)
        {
            Assert.That(WarpLevelRules.GetEffectiveRequirement(level, 33), Is.EqualTo(level == 400 ? 400 : Math.Floor(level * 0.67m)));
            Assert.That(WarpLevelRules.GetEffectiveRequirement(level, 0), Is.EqualTo(level));
            Assert.That(WarpLevelRules.GetEffectiveRequirement(level, -10), Is.EqualTo(level));
        }
    }

    [Test]
    public void ThreeFamiliesHaveAReduction()
    {
        CharacterFamily[] special = [CharacterFamily.MagicGladiator, CharacterFamily.DarkLord, CharacterFamily.RageFighter];
        foreach (var family in Enum.GetValues<CharacterFamily>())
        {
            Assert.That(WarpLevelRules.GetReduction(family), Is.EqualTo(special.Contains(family) ? 33 : 0));
        }
    }

    /// <summary>GL-LIFE-020.</summary>
    [Test]
    public void ClassicClassesAndMaps()
    {
        Assert.That(new[] { 0, 2, 3, 12, 16, 20, 24 }.Select(ClassicContent.IsClassAllowed), Is.EqualTo(new[] { true, true, false, true, false, false, false }));
        Assert.That(
            new[] { (0, 0), (9, 4), (9, 5), (16, 0), (17, 0) }.Select(map => ClassicContent.IsMapAllowed(map.Item1, map.Item2)),
            Is.EqualTo(new[] { true, true, false, true, false }));
    }

    [Test]
    public void AllOtherClassicNumbersAreRefused()
    {
        Assert.That(Enumerable.Range(-300, 600).Where(ClassicContent.IsClassAllowed), Is.EqualTo(ClassicClasses));
        Assert.That(Enumerable.Range(-300, 600).Where(map => ClassicContent.IsMapAllowed(map, 1)), Is.EqualTo(Enumerable.Range(0, 17)));
        Assert.That(Enumerable.Range(-300, 600).Where(variant => ClassicContent.IsMapAllowed(9, variant)), Is.EqualTo(new[] { 1, 2, 3, 4 }));
    }
}
