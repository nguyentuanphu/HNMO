// <copyright file="RandomSourceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// Tests the decisions which are made from random draws, and how many draws they cost.
/// </summary>
[TestFixture]
internal class RandomSourceTests
{
    /// <summary>GL-COMBAT-001.</summary>
    [Test]
    public void PercentIsExclusiveAndSkipsTheDrawForZeroAndHundred()
    {
        var random = new ScriptedRandomSource(49, 50, 0, 99);
        var results = new[] { 0, 100, 50, 50, 1, 99 }.Select(percent => random.NextRandomBool(percent)).ToArray();

        Assert.That(results, Is.EqualTo(new[] { false, true, true, false, true, false }));
        Assert.That(random.Draws, Is.EqualTo(Enumerable.Repeat("int 0..100", 4)));
    }

    /// <summary>GL-COMBAT-002.</summary>
    [Test]
    public void ZeroChanceOfABasisNeverSucceeds()
    {
        var random = new ScriptedRandomSource(0, 1);

        Assert.That(random.NextRandomBool(0, 1000), Is.False);
        Assert.That(random.NextRandomBool(0, 1000), Is.False);
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1000", "int 0..1000" }));
    }

    /// <summary>GL-COMBAT-003.</summary>
    [Test]
    public void ProbabilitySkipsTheDrawOnlyForExactlyZero()
    {
        var random = new ScriptedRandomSource(0.999999, 0.0, 0.25);
        var results = new[] { 0.0, 1.0, -0.05, 0.25 }.Select(chance => random.NextRandomBool(chance)).ToArray();

        Assert.That(results, Is.EqualTo(new[] { false, true, false, false }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "double", "double" }));
    }

    [Test]
    public void EveryPercentageAgainstEveryRoll()
    {
        for (var percent = -5; percent <= 105; percent++)
        {
            for (var roll = 0; roll < 100; roll++)
            {
                var random = new ScriptedRandomSource(roll);
                var decidedWithoutDraw = percent is 0 or 100;
                var expected = decidedWithoutDraw ? percent == 100 : roll < percent;

                Assert.That(random.NextRandomBool(percent), Is.EqualTo(expected), $"{percent}% with roll {roll}");
                Assert.That(random.Draws, Has.Count.EqualTo(decidedWithoutDraw ? 0 : 1));
            }
        }
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    public void CoinFlipDrawsZeroOrOne(int roll, bool expected)
    {
        var random = new ScriptedRandomSource(roll);

        Assert.That(random.NextRandomBool(), Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..2" }));
    }

    [Test]
    public void SystemSourceStaysWithinItsBounds()
    {
        var bounds = new Random(1);
        var source = new SystemRandomSource(new Random(2));
        for (var i = 0; i < 20_000; i++)
        {
            var min = bounds.Next(-1000, 1000);
            var max = min + bounds.Next(1, 5);
            Assert.That(source.NextInt(min, max), Is.InRange(min, max - 1));

            var unsignedMin = (uint)bounds.Next(int.MaxValue - 10);
            Assert.That(source.NextUInt(unsignedMin, unsignedMin + 3), Is.InRange(unsignedMin, unsignedMin + 2));
            Assert.That(source.NextInt(5u, 8u), Is.InRange(5, 7));
            Assert.That(source.NextDouble(), Is.GreaterThanOrEqualTo(0.0).And.LessThan(1.0));
        }
    }

    [Test]
    public void SystemSourceReturnsTheOnlyValueOfAnEmptyRange()
    {
        var source = new SystemRandomSource(new Random(1));

        Assert.That(source.NextInt(7, 7), Is.EqualTo(7));
        Assert.That(source.NextInt(7u, 7u), Is.EqualTo(7));
        Assert.That(source.NextUInt(7, 7), Is.EqualTo(7u));
    }

    /// <summary>Unsigned bounds above the largest signed number turn negative, so that the range is upside down.</summary>
    [Test]
    public void UnsignedBoundsAreLimitedToTheSignedRange()
    {
        var source = new SystemRandomSource(new Random(1));

        Assert.That(source.NextInt(2_147_483_646u, 2_147_483_647u), Is.EqualTo(2_147_483_646));
        Assert.That(() => source.NextInt(0u, 2_147_483_648u), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(() => source.NextUInt(0u, 2_147_483_648u), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(source.NextInt(uint.MaxValue, 0u), Is.EqualTo(-1));
        Assert.That(source.NextUInt(3_000_000_000u, 3_000_000_001u), Is.EqualTo(3_000_000_000u));
    }

    [Test]
    public void SystemSourceReachesEveryValue()
    {
        var source = new SystemRandomSource(new Random(3));
        var seen = Enumerable.Range(0, 2000).Select(_ => source.NextInt(0, 10)).Distinct().Order();

        Assert.That(seen, Is.EqualTo(Enumerable.Range(0, 10)));
    }

    /// <summary>Long-lived objects keep the static source, and any thread may call them.</summary>
    /// <param name="drawsIntegers">Whether each value is made of two integers.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void StoredStaticSourceCanBeUsedByManyThreadsAtOnce(bool drawsIntegers)
    {
        const int threadCount = 8;
        const int drawCount = 500_000;
        var stored = Rand.GetRandomizer();
        var draws = new double[threadCount * drawCount];
        using var start = new Barrier(threadCount);
        var threads = Enumerable.Range(0, threadCount).Select(number => new Thread(() =>
        {
            for (var i = 0; i < drawCount; i++)
            {
                if (i % 5000 == 0)
                {
                    // Start together again and again, because a busy machine could run the threads one after another.
                    start.SignalAndWait();
                }

                draws[(number * drawCount) + i] = drawsIntegers
                    ? (stored.NextInt(0, int.MaxValue) + (stored.NextInt(0, int.MaxValue) / (double)int.MaxValue)) / int.MaxValue
                    : stored.NextDouble();
            }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        Array.Sort(draws);
        var repeated = Enumerable.Range(1, draws.Length - 1).Count(i => draws[i] == draws[i - 1]);
        Assert.That(repeated, Is.LessThan(5), "By chance, even one repeated value is rare");
        Assert.That(draws[0], Is.GreaterThanOrEqualTo(0.0));
        Assert.That(draws[^1], Is.LessThan(1.0));
        Assert.That(draws.Average(), Is.EqualTo(0.5).Within(0.01));
    }

    [Test]
    public void StaticAccessCoversEveryKindOfDraw()
    {
        Assert.That(Rand.NextInt(3, 4), Is.EqualTo(3));
        Assert.That(Rand.NextInt(3u, 4u), Is.EqualTo(3));
        Assert.That(Rand.NextUInt(3, 4), Is.EqualTo(3u));
        Assert.That(Rand.NextDouble(), Is.InRange(0.0, 1.0));
        Assert.That(Rand.NextRandomBool(0), Is.False);
        Assert.That(Rand.NextRandomBool(100), Is.True);
        Assert.That(Enumerable.Range(0, 2000).Average(_ => Rand.NextRandomBool(9, 10) ? 1.0 : 0.0), Is.EqualTo(0.9).Within(0.05));
        Assert.That(Rand.NextRandomBool(0.0), Is.False);
        Assert.That(Enumerable.Range(0, 200).Select(_ => Rand.NextRandomBool()).Distinct().Count(), Is.EqualTo(2));
    }
}
