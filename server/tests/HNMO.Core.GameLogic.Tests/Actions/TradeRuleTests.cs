// <copyright file="TradeRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.Limits;

/// <summary>Tests the rules for trades, stores, duels and gates.</summary>
[TestFixture]
internal class TradeRuleTests
{
    private const int MaximumMoney = 2_000_000_000;

    /// <summary>A new offer replaces the old one (TRADE-MONEY-001).</summary>
    [Test]
    public void ANewOfferReplacesTheOldOne()
        => Assert.That(new TradeOffer(4_000_000, 1_000_000).Change(3_500_000, MaximumMoney), Is.EqualTo(new TradeOffer(1_500_000, 3_500_000)));

    /// <summary>Each player gets what the other one offered.</summary>
    [Test]
    public void FinishedTrade()
    {
        Assert.That(TradeOffer.Finish(new(100, 20), new(500, 3), MaximumMoney), Is.EqualTo((true, new TradeOffer(103, 0), new TradeOffer(520, 0))));
        Assert.That(TradeOffer.Finish(new(1_500_000_000, 0), new(0, 500_000_000), MaximumMoney), Is.EqualTo((true, new TradeOffer(MaximumMoney, 0), new TradeOffer(0, 0))));
        Assert.That(TradeOffer.Finish(new(0, 500_000_000), new(1_500_000_000, 0), MaximumMoney), Is.EqualTo((true, new TradeOffer(0, 0), new TradeOffer(MaximumMoney, 0))));
    }

    /// <summary>If one player would get too much, nothing changes, and both can take back their offers (TRADE-FINISH-OVERFLOW-001).</summary>
    [Test]
    public void TradeWithTooMuchMoney()
    {
        var sender = new TradeOffer(10_000_000, 500_000_000);
        var receiver = new TradeOffer(1_700_000_000, 0);
        Assert.That(TradeOffer.Finish(sender, receiver, MaximumMoney), Is.EqualTo((false, sender, receiver)));
        Assert.That(TradeOffer.Finish(receiver, sender, MaximumMoney), Is.EqualTo((false, receiver, sender)));
        Assert.That(sender.TakeBack(), Is.EqualTo(new TradeOffer(510_000_000, 0)));
        Assert.That(receiver.TakeBack(), Is.EqualTo(receiver));

        Assert.That(TradeOffer.Finish(new(1_500_000_001, 0), new(0, 500_000_000), MaximumMoney).Succeeded, Is.False);
        Assert.That(TradeOffer.Finish(new(MaximumMoney, 0), new(0, MaximumMoney), MaximumMoney).Succeeded, Is.False);
    }

    /// <summary>A refused trade never leads to wrong amounts, however much money is involved.</summary>
    [Test]
    public void RefusedTradeWithHugeAmounts()
    {
        var rich = new TradeOffer(MaximumMoney, 1_000_000_000);
        var other = new TradeOffer(1_500_000_000, 0);
        Assert.That(TradeOffer.Finish(rich, other, MaximumMoney), Is.EqualTo((false, rich, other)));
        Assert.That(TradeOffer.Finish(other, rich, MaximumMoney), Is.EqualTo((false, other, rich)));
        Assert.That(TradeOffer.Finish(rich, rich, MaximumMoney), Is.EqualTo((false, rich, rich)));
    }

    /// <summary>Unconfirmed: what doesn't fit into the money of a player stays in the offer, so that nothing is lost.</summary>
    [Test]
    public void TakingBackMoreThanFits()
    {
        Assert.That(new TradeOffer(MaximumMoney, 1_000_000_000).TakeBack(), Is.EqualTo(new TradeOffer(int.MaxValue, 852_516_353)));
        Assert.That(new TradeOffer(MaximumMoney, 147_483_647).TakeBack(), Is.EqualTo(new TradeOffer(int.MaxValue, 0)));
        Assert.That(new TradeOffer(int.MaxValue, 5).TakeBack(), Is.EqualTo(new TradeOffer(int.MaxValue, 5)));
    }

    /// <summary>Taking back an offer never changes the sum, not even with a debt.</summary>
    [Test]
    public void TakingBackKeepsTheSum()
    {
        int[] amounts = [int.MinValue, -5, -1, 0, 1, 10, MaximumMoney, int.MaxValue];
        foreach (var money in amounts)
        {
            foreach (var offered in amounts.Where(amount => amount >= 0))
            {
                var result = new TradeOffer(money, offered).TakeBack();
                Assert.That((long)result.Money + result.TradingMoney, Is.EqualTo((long)money + offered));
                Assert.That(result.TradingMoney, Is.EqualTo(Math.Max(0, (long)money + offered - int.MaxValue)));
            }
        }
    }

    /// <summary>The limit also counts for a player who gets nothing.</summary>
    [Test]
    public void TradeAboveTheLimit()
    {
        Assert.That(TradeOffer.Finish(new(MaximumMoney + 1, 5), new(0, 0), MaximumMoney).Succeeded, Is.False);
        Assert.That(TradeOffer.Finish(new(0, 0), new(MaximumMoney + 1, 5), MaximumMoney).Succeeded, Is.False);
    }

    /// <summary>Money never appears or disappears, whichever side has more, and nobody gets more than the limit.</summary>
    [Test]
    public void ATradeKeepsTheSumOfTheMoney()
    {
        var random = new Random(808);
        for (var i = 0; i < 20_000; i++)
        {
            var first = new TradeOffer(random.Next(MaximumMoney + 1), random.Next(MaximumMoney + 1));
            var second = new TradeOffer(random.Next(MaximumMoney + 1), random.Next(MaximumMoney + 1));
            var result = TradeOffer.Finish(first, second, MaximumMoney);
            var mirrored = TradeOffer.Finish(second, first, MaximumMoney);

            Assert.That(mirrored, Is.EqualTo((result.Succeeded, result.Second, result.First)));
            Assert.That(result.Succeeded, Is.EqualTo((long)first.Money + second.TradingMoney <= MaximumMoney && (long)second.Money + first.TradingMoney <= MaximumMoney));
            Assert.That(Sum(result.First) + Sum(result.Second), Is.EqualTo(Sum(first) + Sum(second)));
            if (!result.Succeeded)
            {
                Assert.That((result.First, result.Second), Is.EqualTo((first, second)));
            }
        }

        static long Sum(TradeOffer offer) => (long)offer.Money + offer.TradingMoney;
    }

    /// <summary>
    /// A store needs level 6, a price for each item and no item with a harmony option (STORE-OPEN-001). It can be empty.
    /// The vector also asks for a name, but the text says that an empty name isn't refused, and the code follows the text.
    /// </summary>
    [Test]
    public void OpeningAStore()
    {
        StoreItem priced = new(true, false, true);
        Assert.That(StoreOpening.Check(6, [priced, priced]), Is.EqualTo(StoreOpeningResult.Allowed));
        Assert.That(StoreOpening.Check(6, []), Is.EqualTo(StoreOpeningResult.Allowed));
        Assert.That(StoreOpening.Check(5, [priced]), Is.EqualTo(StoreOpeningResult.Refused));
        Assert.That(StoreOpening.Check(10, [priced, priced with { HasPrice = false }]), Is.EqualTo(StoreOpeningResult.Refused));
        Assert.That(StoreOpening.Check(10, [priced, priced with { HasHarmonyOption = true }]), Is.EqualTo(StoreOpeningResult.Refused));
        Assert.That(StoreOpening.Check(10, [priced, priced with { HasAllowedCurrency = false }]), Is.EqualTo(StoreOpeningResult.CurrencyNotAllowed));
        Assert.That(StoreOpening.Check(10, [priced with { HasAllowedCurrency = false }, priced with { HasHarmonyOption = true }]), Is.EqualTo(StoreOpeningResult.Refused));
        Assert.That(StoreOpening.Check(10, [new(true, true, false)]), Is.EqualTo(StoreOpeningResult.Refused));
    }

    /// <summary>The first player with the maximum score ends the duel (DUEL-SCORE-WIN-001).</summary>
    [Test]
    public void ScoreOfADuel()
    {
        var score = new DuelScore(9, 7);
        Assert.That(score.IsOver(10), Is.False);
        Assert.That(score.Add(true), Is.EqualTo(new DuelScore(10, 7)));
        Assert.That(score.Add(true).IsOver(10), Is.True);
        Assert.That(score.Add(false), Is.EqualTo(new DuelScore(9, 8)));
        Assert.That(score.Add(false).IsOver(10), Is.False);
        Assert.That(new DuelScore(0, 9).Add(false).IsOver(10), Is.True);
        Assert.That(new DuelScore(3, 0).IsOver(3), Is.True);
    }

    /// <summary>Both pay for a duel, or nobody does (DUEL-FEE-REFUND-001).</summary>
    /// <param name="requester">The money of the player who asked for the duel.</param>
    /// <param name="accepter">The money of the other one.</param>
    /// <param name="succeeded">The expected answer.</param>
    /// <param name="requesterAfter">The expected money of the first player.</param>
    /// <param name="accepterAfter">The expected money of the second player.</param>
    [TestCase(10_000, 50_000, false, 10_000, 50_000)]
    [TestCase(50_000, 10_000, false, 50_000, 10_000)]
    [TestCase(30_000, 30_000, true, 0, 0)]
    [TestCase(40_000, 50_000, true, 10_000, 20_000)]
    public void FeeOfADuel(int requester, int accepter, bool succeeded, int requesterAfter, int accepterAfter)
        => Assert.That(DuelScore.PayFee(requester, accepter, 30_000), Is.EqualTo((succeeded, requesterAfter, accepterAfter)));

    /// <summary>The client can be up to 12 tiles away from the gate (WARP-GATE-TOLERANCE-001).</summary>
    /// <param name="x">The x-coordinate.</param>
    /// <param name="y">The y-coordinate.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(134, 134, true)]
    [TestCase(135, 134, false)]
    [TestCase(134, 135, false)]
    [TestCase(108, 108, true)]
    [TestCase(107, 108, false)]
    [TestCase(108, 107, false)]
    public void ReachOfAGate(byte x, byte y, bool expected)
        => Assert.That(new GateArea(120, 120, 122, 122).IsInReach(new(x, y)), Is.EqualTo(expected));

    /// <summary>At the border of the map the area doesn't wrap around.</summary>
    [Test]
    public void ReachOfAGateAtTheBorder()
    {
        Assert.That(new GateArea(2, 250, 3, 255).IsInReach(new(0, 255)), Is.True);
        Assert.That(new GateArea(2, 250, 3, 255).IsInReach(new(250, 2)), Is.False);
    }
}
