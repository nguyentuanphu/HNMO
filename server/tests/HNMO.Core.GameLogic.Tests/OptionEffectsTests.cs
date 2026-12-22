// <copyright file="OptionEffectsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests which effect of an item option is active.
/// </summary>
[TestFixture]
internal class OptionEffectsTests
{
    private static readonly OptionEffectOfLevel<string>[] Levels = [new(2, 0, "two"), new(3, 9, "three"), new(4, 9, null), new(3, 0, "never")];

    [TestCase(0, "own")]
    [TestCase(1, "own")]
    [TestCase(2, "two")]
    [TestCase(3, "three")]
    [TestCase(4, "own")]
    [TestCase(5, null)]
    public void TheLevelSelectsTheEffect(int level, string? expected)
    {
        Assert.That(OptionEffects.Select("own", Levels, level, 9), Is.EqualTo(expected));
    }

    [TestCase(2, "two")]
    [TestCase(3, null)]
    [TestCase(4, null)]
    public void AnEffectCanNeedAnItemLevel(int level, string? expected)
    {
        Assert.That(OptionEffects.Select("own", Levels, level, 8), Is.EqualTo(expected));
    }

    [Test]
    public void AFixedOptionHasItsOwnEffectAtEveryLevel()
    {
        Assert.That(Enumerable.Range(0, 16).Select(level => OptionEffects.Select("own", [], level, 0)), Is.All.EqualTo("own"));
    }

    [Test]
    public void AnOptionCanHaveNoEffect()
    {
        Assert.That(OptionEffects.Select<string>(null, [], 0, 0), Is.Null);
        Assert.That(OptionEffects.Select(null, Levels, 4, 9), Is.Null);
    }
}
