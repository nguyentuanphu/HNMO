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
        Assert.That(TradeOffer.Finish(new(100, 20), new(500, 3), MaximumMoney), Is.EqualTo((true, 103, 520)));
        Assert.That(TradeOffer.Finish(new(1_500_000_000, 0), new(0, 500_000_000), MaximumMoney), Is.EqualTo((true, MaximumMoney, 0)));
    }

    /// <summary>If one player would get too much, both keep their money (TRADE-FINISH-OVERFLOW-001).</summary>
    [Test]
    public void TradeWithTooMuchMoney()
    {
        var sender = new TradeOffer(10_000_000, 500_000_000);
        var receiver = new TradeOffer(1_700_000_000, 0);
        Assert.That(TradeOffer.Finish(sender, receiver, MaximumMoney), Is.EqualTo((false, 510_000_000, 1_700_000_000)));
        Assert.That(TradeOffer.Finish(receiver, sender, MaximumMoney), Is.EqualTo((false, 1_700_000_000, 510_000_000)));
        Assert.That(TradeOffer.Finish(new(1_500_000_001, 0), new(0, 500_000_000), MaximumMoney), Is.EqualTo((false, 1_500_000_001, 500_000_000)));
        Assert.That(TradeOffer.Finish(new(MaximumMoney, 0), new(0, MaximumMoney), MaximumMoney).Succeeded, Is.False);
    }

    /// <summary>A store needs level 6, a price for each item and no item with a harmony option (STORE-OPEN-001). It can be empty.</summary>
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
    }

    /// <summary>The first player with 10 points ends the duel (DUEL-SCORE-WIN-001).</summary>
    [Test]
    public void ScoreOfADuel()
    {
        var score = new DuelScore(9, 7);
        Assert.That(score.IsOver, Is.False);
        Assert.That(score.Add(true), Is.EqualTo(new DuelScore(10, 7)));
        Assert.That(score.Add(true).IsOver, Is.True);
        Assert.That(score.Add(false), Is.EqualTo(new DuelScore(9, 8)));
        Assert.That(score.Add(false).IsOver, Is.False);
        Assert.That(new DuelScore(0, 9).Add(false).IsOver, Is.True);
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
