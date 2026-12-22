// <copyright file="MoneySplitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the money of a kill and how a party shares it.
/// </summary>
[TestFixture]
internal class MoneySplitTests
{
    /// <summary>GL-EXP-017: the experience rate of the server doesn't raise the money.</summary>
    /// <param name="gained">The gained experience.</param>
    /// <param name="rate">The experience rate of the server.</param>
    /// <param name="expected">The experience which counts for the money.</param>
    [TestCase(45000, 100f, 450)]
    [TestCase(5, 2f, 2)]
    [TestCase(7, 2f, 4)]
    [TestCase(5, 0.5f, 10)]
    [TestCase(45000, 0f, 45000)]
    [TestCase(45000, -1f, 45000)]
    [TestCase(0, 100f, 0)]
    [TestCase(-7, 2f, -7)]
    [TestCase(110_000_000_000, 1.1f, 99_999_997_833)]
    public void ExperienceForMoney(long gained, float rate, long expected)
    {
        Assert.That(MoneySplit.ExperienceForMoney(gained, rate), Is.EqualTo(expected));
    }

    /// <summary>GL-EXP-018 and 019: units which can't be divided go to the largest fractions, then to the first ones.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="weights">The weights.</param>
    /// <param name="expected">The shares.</param>
    [TestCase(100u, new long[] { 1, 1, 1 }, new uint[] { 34, 33, 33 })]
    [TestCase(1000u, new long[] { 0, 0, 0, 0 }, new uint[] { 250, 250, 250, 250 })]
    [TestCase(2u, new long[] { 0, 0, 0 }, new uint[] { 1, 1, 0 })]
    [TestCase(10u, new long[] { 1, 0, 2 }, new uint[] { 3, 0, 7 })]
    [TestCase(10u, new long[] { -5, 1, 1 }, new uint[] { 0, 5, 5 })]
    [TestCase(10u, new long[] { -5, -1 }, new uint[] { 5, 5 })]
    [TestCase(0u, new long[] { 3, 4 }, new uint[] { 0, 0 })]
    [TestCase(7u, new long[0], new uint[0])]
    [TestCase(uint.MaxValue, new[] { long.MaxValue, long.MaxValue }, new uint[] { 2147483648, 2147483647 })]
    public void SplitByWeight(uint amount, long[] weights, uint[] expected)
    {
        Assert.That(MoneySplit.ByWeight(amount, weights), Is.EqualTo(expected));
    }

    [Test]
    public void SplitsAreExactAndFair()
    {
        var input = new Random(47);
        for (var round = 0; round < 5000; round++)
        {
            var amount = (uint)input.NextInt64(0, 1L << input.Next(1, 33));
            var weights = Enumerable.Range(0, input.Next(1, 8)).Select(_ => input.NextInt64(0, 1L << input.Next(1, 31))).ToArray();
            weights[0]++;
            var sum = weights.Sum();
            var shares = MoneySplit.ByWeight(amount, weights);

            Assert.That(shares.Sum(share => share), Is.EqualTo(amount));

            // Model: hand out the missing units one by one to the first one with the largest fraction left.
            var expected = weights.Select(weight => (uint)Math.Floor((decimal)amount * weight / sum)).ToArray();
            var fractions = weights.Select((weight, i) => ((decimal)amount * weight) - ((decimal)expected[i] * sum)).ToArray();
            while (expected.Sum(share => share) < amount)
            {
                var next = Array.IndexOf(fractions, fractions.Max());
                expected[next]++;
                fractions[next] = -1;
            }

            Assert.That(shares, Is.EqualTo(expected));
        }
    }

    /// <summary>GL-EXP-020, the numbers of the second split: the share of a member who isn't eligible goes to the others.</summary>
    [Test]
    public void TheShareOfAnIneligibleMemberIsSplitAgain()
    {
        Assert.That(MoneySplit.ForParty(1000, [500, 300, 200], [false, true, true]), Is.EqualTo(new[] { 0, 600, 400 }));
    }

    /// <summary>GL-EXP-020 with its own inputs.</summary>
    [Test]
    [Ignore("Open question: the vector gives the money of a full member to the others, the written rule doesn't.")]
    public void TheShareOfAFullMemberIsSplitAgain()
    {
        Assert.That(PayWithFullMember(), Is.EqualTo(new[] { 0, 600, 400 }));
    }

    /// <summary>The written rule for the inputs of GL-EXP-020: the payment to a full member fails, the others get no more.</summary>
    [Test]
    public void TheShareOfAFullMemberIsNotSplitAgain()
    {
        Assert.That(PayWithFullMember(), Is.EqualTo(new[] { 0, 300, 200 }));
    }

    [Test]
    public void TheSecondSplitUsesTheFirstShares()
    {
        Assert.That(MoneySplit.ForParty(8, [80, 15, 5], [true, true, true]), Is.EqualTo(new[] { 7, 1, 0 }));

        // By experience, the last member would get 2 of the 7 units.
        Assert.That(MoneySplit.ForParty(8, [80, 15, 5], [false, true, true]), Is.EqualTo(new[] { 0, 8, 0 }));
        Assert.That(MoneySplit.ForParty(3, [10, 10, 9], [false, true, true]), Is.EqualTo(new[] { 0, 2, 1 }));

        // First shares of 0 count equally again.
        Assert.That(MoneySplit.ForParty(10, [1, 0, 0], [false, true, true]), Is.EqualTo(new[] { 0, 5, 5 }));
    }

    [Test]
    public void WithoutEligibleMembersNobodyGetsMoney()
    {
        Assert.That(MoneySplit.ForParty(100, [1, 2], [false, false]), Is.EqualTo(new[] { 0, 0 }));
        Assert.That(() => MoneySplit.ForParty(100, [1, 2], [true]), Throws.ArgumentException);
    }

    [Test]
    public void NothingIsLostWhileSomebodyIsEligible()
    {
        var input = new Random(48);
        for (var round = 0; round < 3000; round++)
        {
            var amount = (uint)input.NextInt64(0, 1L << 32);
            var weights = Enumerable.Range(0, input.Next(1, 6)).Select(_ => input.NextInt64(0, 100_000)).ToArray();
            var eligible = weights.Select(_ => input.Next(3) > 0).ToArray();
            var shares = MoneySplit.ForParty(amount, weights, eligible);

            Assert.That(shares.Sum(share => share), Is.EqualTo(eligible.Contains(true) ? amount : 0));
            Assert.That(shares.Where((_, i) => !eligible[i]), Is.All.Zero);
        }
    }

    [TestCase(true, true, false, true, false, true)]
    [TestCase(false, true, false, true, false, false)]
    [TestCase(true, false, false, true, false, false)]
    [TestCase(true, true, true, true, false, false)]
    [TestCase(true, true, false, false, false, false)]
    [TestCase(false, false, true, false, true, true)]
    public void EligibleMembers(bool isInParty, bool isOnMap, bool isInSafezone, bool hasAttributes, bool isPicking, bool expected)
    {
        Assert.That(MoneySplit.IsEligible(isInParty, isOnMap, isInSafezone, hasAttributes, isPicking), Is.EqualTo(expected));
    }

    /// <summary>GL-EXP-021: with the clamp on, the player is filled up and the rest is lost.</summary>
    [Test]
    public void PaymentUpToTheLimit()
    {
        const int currentMoney = 1_999_980_000;
        var payment = new MoneyLimit(2_000_000_000, true).GetPayment(50000, 1f, currentMoney);
        var paid = payment > 0;
        var newMoney = currentMoney + payment;

        Assert.That(payment, Is.EqualTo(20000));
        Assert.That(paid, Is.True);
        Assert.That(newMoney, Is.EqualTo(2_000_000_000));
    }

    [TestCase(false, 50000u, 1f, 1_999_950_000, 50000)]
    [TestCase(false, 50001u, 1f, 1_999_950_000, 0)]
    [TestCase(true, 50001u, 1f, 1_999_950_000, 50000)]
    [TestCase(true, 5u, 1f, 2_000_000_000, 0)]
    [TestCase(true, 5u, 1f, 2_000_000_005, 0)]
    [TestCase(false, 15u, 1.5f, 0, 22)]
    [TestCase(true, 100_000_001u, 1.1f, 0, 110_000_003)]
    [TestCase(true, 4_000_000_000u, 3f, 0, 2_000_000_000)]
    [TestCase(false, 100u, 0f, 5, 0)]
    [TestCase(false, 100u, -1f, 5, 0)]
    public void Payment(bool clamp, uint share, float rate, int currentMoney, int expected)
    {
        Assert.That(new MoneyLimit(2_000_000_000, clamp).GetPayment(share, rate, currentMoney), Is.EqualTo(expected));
    }

    [Test]
    public void ThePaymentStaysAnInteger()
    {
        Assert.That(new MoneyLimit(int.MaxValue, false).GetPayment(uint.MaxValue, 2f, 0), Is.EqualTo(int.MaxValue));
        Assert.That(new MoneyLimit(int.MaxValue, false).GetPayment(uint.MaxValue, 2f, 1), Is.Zero);
    }

    private static int[] PayWithFullMember()
    {
        var limit = new MoneyLimit(2_000_000_000, false);
        var money = new[] { 2_000_000_000, 1000, 1000 };
        return MoneySplit.ForParty(1000, [500, 300, 200], [true, true, true])
            .Select((share, i) => limit.GetPayment(share, 1f, money[i]))
            .ToArray();
    }
}
