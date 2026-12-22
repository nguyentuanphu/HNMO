// <copyright file="RandomSelectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the random selection from lists.
/// </summary>
[TestFixture]
internal class RandomSelectionTests
{
    private static readonly string[] Letters = ["a", "b", "c"];

    [Test]
    public void SelectRandomDrawsAnIndex()
    {
        var random = new ScriptedRandomSource(2);

        Assert.That(Letters.SelectRandom(random), Is.EqualTo("c"));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..3" }));
    }

    [Test]
    public void SelectRandomOfAnEmptyListCostsNoDraw()
    {
        var random = new ScriptedRandomSource();

        Assert.That(Array.Empty<string>().SelectRandom(random), Is.Null);
        Assert.That(random.Draws, Is.Empty);
    }

    [TestCase(0, "a")]
    [TestCase(1, "c")]
    [TestCase(3, "c")]
    public void SelectWeightedRandomSkipsElementsWithoutWeight(int roll, string expected)
    {
        var random = new ScriptedRandomSource(roll);

        Assert.That(Letters.SelectWeightedRandom([1, 0, 3], random), Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..4" }));
    }

    [Test]
    public void SelectWeightedRandomDrawsTwiceWhenNothingHasWeight()
    {
        var random = new ScriptedRandomSource(0, 1);

        Assert.That(Letters.SelectWeightedRandom([0, 0, 0], random), Is.EqualTo("b"));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..0", "int 0..3" }));
    }

    /// <summary>GL-COMBAT-033: lists which are empty or don't match select nothing and cost no draw.</summary>
    /// <param name="elements">The number of elements.</param>
    /// <param name="weights">The number of weights.</param>
    [TestCase(0, 0)]
    [TestCase(0, 2)]
    [TestCase(3, 2)]
    [TestCase(3, 4)]
    public void SelectWeightedRandomNeedsOneWeightForEachElement(int elements, int weights)
    {
        var random = new ScriptedRandomSource();

        Assert.That(Enumerable.Repeat("a", elements).SelectWeightedRandom(Enumerable.Repeat(1, weights), random), Is.Null);
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>GL-COMBAT-033, with its own numbers.</summary>
    [Test]
    public void WeightsWhichDoNotFitOrAreAllZero()
    {
        var random = new ScriptedRandomSource(0, 1);

        Assert.That(Array.Empty<string>().SelectWeightedRandom([], random), Is.Null);
        Assert.That(new[] { "a", "b", "c" }.SelectWeightedRandom([10, 20], random), Is.Null);
        Assert.That(random.Draws, Is.Empty);
        Assert.That(new[] { "a", "b" }.SelectWeightedRandom([0, 0], random), Is.EqualTo("b"));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..0", "int 0..2" }));
    }

    [Test]
    public void EachElementIsSelectedAsOftenAsItsWeight()
    {
        var input = new Random(4);
        for (var round = 0; round < 200; round++)
        {
            var list = Enumerable.Range(0, input.Next(1, 8)).ToArray();
            var weights = list.Select(_ => input.Next(0, 6)).ToArray();
            var sum = weights.Sum();
            var counts = new int[list.Length];
            for (var roll = 0; roll < sum; roll++)
            {
                counts[list.SelectWeightedRandom(weights, new ScriptedRandomSource(roll))]++;
            }

            Assert.That(counts, Is.EqualTo(sum == 0 ? new int[list.Length] : weights));
        }
    }

    [Test]
    public void TheStaticSourceIsUsedWhenNoneIsGiven()
    {
        Assert.That(Letters, Does.Contain(Letters.SelectRandom()));
        Assert.That(Letters.SelectWeightedRandom([0, 5, 0]), Is.EqualTo("b"));
    }
}
