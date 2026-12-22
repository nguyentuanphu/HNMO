// <copyright file="MoneyLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests what a character receives when the money in the inventory is limited.
/// </summary>
[TestFixture]
internal class MoneyLimitTests
{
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
}
