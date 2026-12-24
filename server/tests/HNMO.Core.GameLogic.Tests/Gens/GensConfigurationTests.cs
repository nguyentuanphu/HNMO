// <copyright file="GensConfigurationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Gens;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests what the usual settings of the gens say, with the examples GGW-04 to GGW-15 of the specification.</summary>
[TestFixture]
internal class GensConfigurationTests
{
    private readonly GensConfiguration _settings = (GensConfiguration)new GensFeaturePlugIn().CreateDefaultConfig();

    /// <summary>GGW-04, and the limits of the specification.</summary>
    /// <param name="killerLevel">The level of the killer; the victim has 300.</param>
    /// <param name="gain">What the killer gains.</param>
    /// <param name="loss">What the victim loses.</param>
    [TestCase(1, 7, 3)]
    [TestCase(249, 7, 3)]
    [TestCase(250, 6, 3)]
    [TestCase(289, 6, 3)]
    [TestCase(290, 5, 3)]
    [TestCase(310, 5, 3)]
    [TestCase(311, 3, 3)]
    [TestCase(330, 3, 3)]
    [TestCase(331, 2, 1)]
    [TestCase(350, 2, 1)]
    [TestCase(351, 1, 1)]
    public void LevelDifference(int killerLevel, int gain, int loss)
        => Assert.That(this._settings.GetKillContribution(killerLevel, 300, 14, 14), Is.EqualTo((gain, loss)));

    /// <summary>GGW-05 and GGW-06.</summary>
    /// <param name="killerRank">The rank of the killer.</param>
    /// <param name="victimRank">The rank of the victim.</param>
    /// <param name="gain">What the killer gains.</param>
    [TestCase(12, 11, 6)]
    [TestCase(12, 10, 7)]
    [TestCase(12, 9, 8)]
    [TestCase(12, 1, 8)]
    [TestCase(12, 13, 5)]
    [TestCase(9, 8, 6)]
    [TestCase(8, 7, 8)]
    [TestCase(8, 6, 9)]
    [TestCase(8, 5, 10)]
    [TestCase(8, 1, 10)]
    [TestCase(8, 9, 5)]
    public void RankDifference(int killerRank, int victimRank, int gain)
        => Assert.That(this._settings.GetKillContribution(400, 400, (byte)killerRank, (byte)victimRank), Is.EqualTo((gain, 3)));

    /// <summary>GGW-11 and GGW-12.</summary>
    /// <param name="contribution">The contribution.</param>
    /// <param name="position">The place in the ranking.</param>
    /// <param name="rank">The rank.</param>
    [TestCase(0, 301, 14)]
    [TestCase(499, 301, 14)]
    [TestCase(500, 301, 13)]
    [TestCase(1_500, 301, 12)]
    [TestCase(3_000, 301, 11)]
    [TestCase(6_000, 301, 10)]
    [TestCase(9_999, 1, 10)]
    [TestCase(10_000, 301, 9)]
    [TestCase(10_000, 0, 9)]
    [TestCase(10_000, 1, 1)]
    [TestCase(10_000, 2, 2)]
    [TestCase(10_000, 5, 2)]
    [TestCase(10_000, 6, 3)]
    [TestCase(10_000, 10, 3)]
    [TestCase(10_000, 30, 4)]
    [TestCase(10_000, 31, 5)]
    [TestCase(10_000, 50, 5)]
    [TestCase(10_000, 100, 6)]
    [TestCase(10_000, 200, 7)]
    [TestCase(10_000, 300, 8)]
    public void Rank(int contribution, int position, int rank) => Assert.That(this._settings.GetRank(contribution, position), Is.EqualTo(rank));

    /// <summary>GGW-13, and ranks which don't exist.</summary>
    /// <param name="contribution">The contribution.</param>
    /// <param name="rank">The rank.</param>
    /// <param name="expected">What is missing.</param>
    [TestCase(10, 14, 490)]
    [TestCase(1_200, 13, 300)]
    [TestCase(10_000, 9, 0)]
    [TestCase(15_000, 2, 0)]
    [TestCase(1_500, 12, 1_500)]
    [TestCase(3_000, 11, 3_000)]
    [TestCase(6_000, 10, 4_000)]
    [TestCase(9_000, 9, 0)]
    [TestCase(9_000, 2, 0)]
    [TestCase(0, 1, 0)]
    [TestCase(0, 0, 0)]
    [TestCase(0, 16, 0)]
    public void MissingContribution(int contribution, int rank, int expected)
        => Assert.That(this._settings.GetMissingContributionForNextRank(contribution, (byte)rank), Is.EqualTo(expected));

    /// <summary>GGW-15.</summary>
    [Test]
    public void Rewards()
        => Assert.That(
            this._settings.Rewards.Select(x => ((int)x.Rank, (int)x.ItemGroup, (int)x.ItemNumber, x.Count)),
            Is.EqualTo(new[] { (1, 14, 141, 30), (2, 14, 141, 20), (3, 14, 142, 20), (4, 14, 142, 10), (5, 14, 143, 10), (6, 14, 143, 5), (7, 14, 144, 5), (8, 14, 144, 3) }));

    /// <summary>The names are stored, so they stay.</summary>
    [Test]
    public void Names()
    {
        Assert.That(Names(typeof(GensConfiguration)), Is.EqualTo("AbuseLimitKillCount AbuseResetTime AbuseWarningKillCount AllianceRequiresSameGens AllowPartyInBattleZone AllowPartyWithOtherGens BattleZoneMapNumbers DuprianNpcNumber GuildRequiresGens KillContributions LowRankBonusFromRank MinimumLevel MinimumVictimContribution RankBonuses RankingInterval Ranks RejoinWaitTime RewardEndDay RewardStartDay Rewards StartingContribution StartingRank VanertNpcNumber"));
        Assert.That(Names(typeof(GensKillContribution)), Is.EqualTo("KillerContribution MinimumLevelDifference VictimContributionLoss"));
        Assert.That(Names(typeof(GensRankBonus)), Is.EqualTo("Bonus LowRankBonus MinimumRankDifference"));
        Assert.That(Names(typeof(GensRankDefinition)), Is.EqualTo("MaximumRankingPosition MinimumContribution Rank"));
        Assert.That(Names(typeof(GensRankReward)), Is.EqualTo("Count ItemGroup ItemNumber Rank"));

        static string Names(Type type) => string.Join(' ', type.GetProperties().Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>Without an entry for the levels there is no bonus either.</summary>
    [Test]
    public void NoKillEntry()
        => Assert.That(new GensConfiguration { RankBonuses = this._settings.RankBonuses }.GetKillContribution(1, 1, 14, 1), Is.EqualTo((0, 0)));

    /// <summary>The other numbers.</summary>
    [Test]
    public void Numbers()
    {
        var x = this._settings;
        Assert.That((x.MinimumLevel, x.StartingContribution, x.StartingRank, x.RejoinWaitTime, x.RewardStartDay, x.RewardEndDay), Is.EqualTo((50, 10, (byte)14, TimeSpan.Zero, 1, 7)));
        Assert.That((x.AbuseWarningKillCount, x.AbuseLimitKillCount, x.AbuseResetTime, x.RankingInterval), Is.EqualTo((3, 6, TimeSpan.FromHours(1), TimeSpan.FromHours(2))));
        Assert.That((x.IsBattleZone(63), x.IsBattleZone(62), x.AllowPartyInBattleZone, x.AllowPartyWithOtherGens), Is.EqualTo((true, false, false, false)));
        Assert.That((x.GuildRequiresGens, x.AllianceRequiresSameGens, x.LowRankBonusFromRank, x.MinimumVictimContribution), Is.EqualTo((false, false, (byte)9, 1)));
        Assert.That(new short[] { 543, 544, 545 }.Select(x.GetGensOfNpc), Is.EqualTo(new[] { GensType.Duprian, GensType.Vanert, GensType.None }));
        Assert.That((new GensConfiguration().GetRank(5, 1), new GensConfiguration().GetKillContribution(1, 1, 14, 1)), Is.EqualTo(((byte)14, (0, 0))));
    }
}
