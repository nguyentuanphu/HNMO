// <copyright file="LimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.Limits;

/// <summary>Tests small limits and prices.</summary>
[TestFixture]
internal class LimitTests
{
    /// <summary>There are only bundles of 10, 20 and 30 jewels (LAHAP-STACK-001, LAHAP-INVALID-STACK-001).</summary>
    /// <param name="size">The number of jewels.</param>
    /// <param name="level">The expected level, or -1.</param>
    /// <param name="price">The expected price.</param>
    [TestCase(10, 0, 500_000)]
    [TestCase(20, 1, 1_000_000)]
    [TestCase(30, 2, 1_500_000)]
    [TestCase(0, -1, 0)]
    [TestCase(-10, -1, 0)]
    [TestCase(15, -1, 0)]
    [TestCase(40, -1, 0)]
    public void Bundles(int size, int level, int price)
        => Assert.That(JewelBundle.Create(size), Is.EqualTo(level < 0 ? null : ((byte, int)?)((byte)level, price)));

    /// <summary>The price is the same for all sizes (LAHAP-UNSTACK-001).</summary>
    [Test]
    public void PriceToOpenABundle() => Assert.That(JewelBundle.OpeningPrice, Is.EqualTo(1_000_000));

    /// <summary>The level of a bundle tells its size (LAHAP-UNSTACK-001).</summary>
    /// <param name="level">The level.</param>
    /// <param name="expected">The expected size, or 0.</param>
    [TestCase(-1, 0)]
    [TestCase(0, 10)]
    [TestCase(1, 20)]
    [TestCase(2, 30)]
    [TestCase(3, 0)]
    public void SizeOfABundle(int level, int expected) => Assert.That(JewelBundle.GetSize(level) ?? 0, Is.EqualTo(expected));

    /// <summary>A new offer replaces the old one, and no Zen gets lost.</summary>
    /// <param name="amount">The offer.</param>
    /// <param name="money">The expected money, or -1.</param>
    [TestCase(0u, 1000)]
    [TestCase(700u, 300)]
    [TestCase(1000u, 0)]
    [TestCase(1001u, -1)]
    [TestCase(uint.MaxValue, -1)]
    public void Offers(uint amount, int money)
        => Assert.That(new TradeOffer(600, 400).Change(amount, 2_000_000_000), Is.EqualTo(money < 0 ? null : (TradeOffer?)new TradeOffer(money, (int)amount)));

    /// <summary>The offer can't exceed what a player can have, though both amounts together can.</summary>
    [Test]
    public void LargeOffers()
    {
        var offer = new TradeOffer(2_000_000_000, 1_500_000_000);
        Assert.That(offer.Change(2_000_000_001, 2_000_000_000), Is.Null);
        Assert.That(offer.Change(2_000_000_000, 2_000_000_000), Is.EqualTo(new TradeOffer(1_500_000_000, 2_000_000_000)));

        // Unconfirmed: the money which is left wouldn't fit any more, so the offer is refused.
        Assert.That(offer.Change(0, 2_000_000_000), Is.Null);
        Assert.That(offer.Change(1_352_516_353, 2_000_000_000), Is.EqualTo(new TradeOffer(int.MaxValue, 1_352_516_353)));
        Assert.That(offer.Change(1_352_516_352, 2_000_000_000), Is.Null);
    }

    /// <summary>
    /// Outlaws pay 50 times as much, in a battle zone twice as much. WARP-PK-COST-001 expects 1,000,000 Zen for 10,000
    /// in a battle zone, which is 100 times as much. The formula in the text gives twice as much, and the code follows it.
    /// </summary>
    /// <param name="costs">The normal price.</param>
    /// <param name="isOutlaw">If set to <c>true</c>, the player is an outlaw.</param>
    /// <param name="isBattleZone">If set to <c>true</c>, it is a battle zone.</param>
    /// <param name="expected">The expected price.</param>
    [TestCase(2000, false, false, 2000)]
    [TestCase(2000, false, true, 2000)]
    [TestCase(2000, true, false, 100_000)]
    [TestCase(2000, true, true, 4000)]
    [TestCase(50_000_000, true, false, 2_500_000_000)]
    public void Warps(int costs, bool isOutlaw, bool isBattleZone, long expected) => Assert.That(WarpCosts.GetPrice(costs, isOutlaw, isBattleZone), Is.EqualTo(expected));

    /// <summary>Points can't exceed the free points or the maximum of the stat (CHAR-STAT-UP-001).</summary>
    /// <param name="requested">The requested points.</param>
    /// <param name="available">The free points.</param>
    /// <param name="stat">The stat.</param>
    /// <param name="expected">The expected points.</param>
    [TestCase(500, 120, 1000, 120)]
    [TestCase(5, 10, 100, 5)]
    [TestCase(50, 10, 100, 10)]
    [TestCase(50, 100, 65_500, 35)]
    [TestCase(1, 1, 65_535, 0)]
    [TestCase(1, 1, 70_000, 0)]
    [TestCase(-5, 10, 100, 0)]
    public void StatPoints(int requested, int available, int stat, int expected)
        => Assert.That(PointLimits.GetStatPoints(requested, available, stat, 65_535), Is.EqualTo(expected));

    /// <summary>Learning a master skill takes all points of its first level, later it is one (CHAR-MASTER-SKILL-001).</summary>
    /// <param name="level">The level.</param>
    /// <param name="minimum">The first level.</param>
    /// <param name="expected">The expected points.</param>
    [TestCase(0, 1, 1)]
    [TestCase(0, 2, 2)]
    [TestCase(0, 20, 20)]
    [TestCase(1, 20, 1)]
    [TestCase(19, 1, 1)]
    public void MasterPoints(int level, int minimum, int expected) => Assert.That(PointLimits.GetMasterPoints(level, minimum), Is.EqualTo(expected));

    /// <summary>From the second rank on, a skill of the previous one needs level 10.</summary>
    /// <param name="rank">The rank.</param>
    /// <param name="levels">The levels of the previous rank.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(1, new int[0], true)]
    [TestCase(2, new int[0], false)]
    [TestCase(2, new[] { 9, 9 }, false)]
    [TestCase(2, new[] { 10 }, true)]
    [TestCase(2, new[] { 3, 10 }, true)]
    [TestCase(5, new[] { 20 }, true)]
    public void Ranks(int rank, int[] levels, bool expected) => Assert.That(PointLimits.IsRankReached(rank, levels), Is.EqualTo(expected));

    /// <summary>The quest gives points for the levels which the character has already (QUEST-MARLON-RETRO-001).</summary>
    /// <param name="level">The level.</param>
    /// <param name="expected">The expected points.</param>
    [TestCase(300, 80)]
    [TestCase(220, 0)]
    [TestCase(100, 0)]
    public void PointsOfAQuest(int level, int expected) => Assert.That(PointLimits.GetPointsOfQuest(level, 220, 1), Is.EqualTo(expected));

    [Test]
    public void SeveralPointsForEachLevel() => Assert.That(PointLimits.GetPointsOfQuest(300, 220, 3), Is.EqualTo(240));
}
