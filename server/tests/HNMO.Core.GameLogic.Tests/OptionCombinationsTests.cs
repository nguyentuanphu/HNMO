// <copyright file="OptionCombinationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests bonuses for combinations of options.
/// </summary>
[TestFixture]
internal class OptionCombinationsTests
{
    private static readonly OptionRequirement<string>[] OneOfEach = [new("fire"), new("ice"), new("water")];

    [TestCase(new[] { "ice", "water", "fire" }, 1)]
    [TestCase(new[] { "ice", "water", "fire", "ice", "water", "fire" }, 1)]
    [TestCase(new[] { "ice", "water", "ice" }, 0)]
    [TestCase(new string[0], 0)]
    public void EveryRequirementMustBeMet(string[] options, int expected)
    {
        Assert.That(OptionCombinations.Count(OneOfEach, false, options), Is.EqualTo(expected));
    }

    [TestCase(2, 0)]
    [TestCase(3, 1)]
    [TestCase(6, 1)]
    public void ARequirementCanNeedSeveralOptions(int water, int expected)
    {
        Assert.That(OptionCombinations.Count([new("water", 3)], false, Enumerable.Repeat("water", water)), Is.EqualTo(expected));
    }

    [TestCase(2, 0)]
    [TestCase(5, 1)]
    [TestCase(6, 2)]
    [TestCase(9, 3)]
    public void ABonusCanApplyAgainWhileOptionsRemain(int water, int expected)
    {
        Assert.That(OptionCombinations.Count([new("water", 3)], true, Enumerable.Repeat("water", water)), Is.EqualTo(expected));
    }

    /// <summary>An option which one requirement has used up doesn't count for the next one.</summary>
    /// <param name="water">The number of options.</param>
    /// <param name="expected">The number of times.</param>
    [TestCase(2, 0)]
    [TestCase(3, 1)]
    [TestCase(6, 2)]
    public void OptionsAreUsedUpWithinABonus(int water, int expected)
    {
        Assert.That(OptionCombinations.Count([new("water"), new("water", 2)], true, Enumerable.Repeat("water", water)), Is.EqualTo(expected));
    }

    [Test]
    public void ABonusWithoutNeedsAppliesOnce()
    {
        Assert.That(OptionCombinations.Count<string>([], true, ["water"]), Is.EqualTo(1));
        Assert.That(OptionCombinations.Count<string>([new("fire", 0)], true, ["water"]), Is.EqualTo(1));
    }
}
