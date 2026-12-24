// <copyright file="GensConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

using HNMO.DataModel.Entities;

/// <summary>The settings of the gens. They are stored under these names.</summary>
public class GensConfiguration
{
    /// <summary>Gets or sets the lowest level to join.</summary>
    public int MinimumLevel { get; set; } = 50;

    /// <summary>Gets or sets the contribution of a new member.</summary>
    public int StartingContribution { get; set; } = 10;

    /// <summary>Gets or sets the rank of a new member.</summary>
    public byte StartingRank { get; set; } = 14;

    /// <summary>Gets or sets how long somebody who has left can't join again.</summary>
    public TimeSpan RejoinWaitTime { get; set; }

    /// <summary>Gets or sets the number of the NPC of Duprian.</summary>
    public short DuprianNpcNumber { get; set; } = 543;

    /// <summary>Gets or sets the number of the NPC of Vanert.</summary>
    public short VanertNpcNumber { get; set; } = 544;

    /// <summary>Gets or sets the numbers of the maps where the gens fight.</summary>
    public IList<short> BattleZoneMapNumbers { get; set; } = [63];

    /// <summary>Gets or sets a value indicating whether there can be parties in the battle zone.</summary>
    public bool AllowPartyInBattleZone { get; set; }

    /// <summary>Gets or sets a value indicating whether members of both gens can be in one party.</summary>
    public bool AllowPartyWithOtherGens { get; set; }

    /// <summary>Gets or sets a value indicating whether guilds are only for members of one gens.</summary>
    public bool GuildRequiresGens { get; set; }

    /// <summary>Gets or sets a value indicating whether alliances are only for guilds whose masters belong to the same gens.</summary>
    public bool AllianceRequiresSameGens { get; set; }

    /// <summary>Gets or sets what a kill counts.</summary>
    public IList<GensKillContribution> KillContributions { get; set; } = [];

    /// <summary>Gets or sets what a kill of somebody with a better rank counts in addition.</summary>
    public IList<GensRankBonus> RankBonuses { get; set; } = [];

    /// <summary>Gets or sets the best rank which gets the bonus for low ranks.</summary>
    public byte LowRankBonusFromRank { get; set; } = 9;

    /// <summary>Gets or sets which contribution a victim needs at least, so that the killer gains something.</summary>
    public int MinimumVictimContribution { get; set; } = 1;

    /// <summary>Gets or sets after how much time without a kill the kills of the same victim are counted anew.</summary>
    public TimeSpan AbuseResetTime { get; set; } = TimeSpan.FromMinutes(60);

    /// <summary>Gets or sets from which kill of the same victim on the killer is warned.</summary>
    public int AbuseWarningKillCount { get; set; } = 3;

    /// <summary>Gets or sets from which kill of the same victim on nothing counts any more.</summary>
    public int AbuseLimitKillCount { get; set; } = 6;

    /// <summary>Gets or sets how often the ranking is made.</summary>
    public TimeSpan RankingInterval { get; set; } = TimeSpan.FromHours(2);

    /// <summary>Gets or sets the ranks.</summary>
    public IList<GensRankDefinition> Ranks { get; set; } = [];

    /// <summary>Gets or sets the first day of a month (UTC) on which there are rewards.</summary>
    public int RewardStartDay { get; set; } = 1;

    /// <summary>Gets or sets the last day of a month (UTC) on which there are rewards.</summary>
    public int RewardEndDay { get; set; } = 7;

    /// <summary>Gets or sets the rewards.</summary>
    public IList<GensRankReward> Rewards { get; set; } = [];

    /// <summary>Makes the usual settings.</summary>
    /// <returns>The settings.</returns>
    public static GensConfiguration CreateDefault() => new()
    {
        KillContributions =
        [
            new() { MinimumLevelDifference = int.MinValue, KillerContribution = 7, VictimContributionLoss = 3 },
            new() { MinimumLevelDifference = -50, KillerContribution = 6, VictimContributionLoss = 3 },
            new() { MinimumLevelDifference = -10, KillerContribution = 5, VictimContributionLoss = 3 },
            new() { MinimumLevelDifference = 11, KillerContribution = 3, VictimContributionLoss = 3 },
            new() { MinimumLevelDifference = 31, KillerContribution = 2, VictimContributionLoss = 1 },
            new() { MinimumLevelDifference = 51, KillerContribution = 1, VictimContributionLoss = 1 },
        ],
        RankBonuses =
        [
            new() { MinimumRankDifference = 1, Bonus = 3, LowRankBonus = 1 },
            new() { MinimumRankDifference = 2, Bonus = 4, LowRankBonus = 2 },
            new() { MinimumRankDifference = 3, Bonus = 5, LowRankBonus = 3 },
        ],
        Ranks =
        [
            new() { Rank = 1, MinimumContribution = 10_000, MaximumRankingPosition = 1 },
            new() { Rank = 2, MinimumContribution = 10_000, MaximumRankingPosition = 5 },
            new() { Rank = 3, MinimumContribution = 10_000, MaximumRankingPosition = 10 },
            new() { Rank = 4, MinimumContribution = 10_000, MaximumRankingPosition = 30 },
            new() { Rank = 5, MinimumContribution = 10_000, MaximumRankingPosition = 50 },
            new() { Rank = 6, MinimumContribution = 10_000, MaximumRankingPosition = 100 },
            new() { Rank = 7, MinimumContribution = 10_000, MaximumRankingPosition = 200 },
            new() { Rank = 8, MinimumContribution = 10_000, MaximumRankingPosition = 300 },
            new() { Rank = 9, MinimumContribution = 10_000 },
            new() { Rank = 10, MinimumContribution = 6_000 },
            new() { Rank = 11, MinimumContribution = 3_000 },
            new() { Rank = 12, MinimumContribution = 1_500 },
            new() { Rank = 13, MinimumContribution = 500 },
            new() { Rank = 14 },
        ],
        Rewards =
        [
            new() { Rank = 1, ItemGroup = 14, ItemNumber = 141, Count = 30 },
            new() { Rank = 2, ItemGroup = 14, ItemNumber = 141, Count = 20 },
            new() { Rank = 3, ItemGroup = 14, ItemNumber = 142, Count = 20 },
            new() { Rank = 4, ItemGroup = 14, ItemNumber = 142, Count = 10 },
            new() { Rank = 5, ItemGroup = 14, ItemNumber = 143, Count = 10 },
            new() { Rank = 6, ItemGroup = 14, ItemNumber = 143, Count = 5 },
            new() { Rank = 7, ItemGroup = 14, ItemNumber = 144, Count = 5 },
            new() { Rank = 8, ItemGroup = 14, ItemNumber = 144, Count = 3 },
        ],
    };

    /// <summary>Determines whether the gens fight on a map.</summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns><c>true</c>, if they do.</returns>
    public bool IsBattleZone(short mapNumber) => this.BattleZoneMapNumbers.Contains(mapNumber);

    /// <summary>Gets to which gens an NPC belongs.</summary>
    /// <param name="npcNumber">The number of the NPC.</param>
    /// <returns>The gens; <see cref="GensType.None"/> for any other NPC.</returns>
    public GensType GetGensOfNpc(short npcNumber)
        => npcNumber == this.DuprianNpcNumber ? GensType.Duprian
            : npcNumber == this.VanertNpcNumber ? GensType.Vanert
            : GensType.None;

    /// <summary>Gets what a kill counts.</summary>
    /// <param name="killerLevel">The level of the killer, without master levels.</param>
    /// <param name="victimLevel">The level of the victim, without master levels.</param>
    /// <param name="killerRank">The rank of the killer.</param>
    /// <param name="victimRank">The rank of the victim.</param>
    /// <returns>What the killer gains, and what the victim loses if it has as much.</returns>
    public (int KillerContribution, int VictimContributionLoss) GetKillContribution(int killerLevel, int victimLevel, byte killerRank, byte victimRank)
    {
        var levels = killerLevel - victimLevel;
        var ranks = killerRank - victimRank;
        if (this.KillContributions.Where(x => x.MinimumLevelDifference <= levels).MaxBy(x => x.MinimumLevelDifference) is not { } kill)
        {
            return (0, 0);
        }

        var bonus = this.RankBonuses.Where(x => x.MinimumRankDifference <= ranks).MaxBy(x => x.MinimumRankDifference);
        return (kill.KillerContribution + ((killerRank >= this.LowRankBonusFromRank ? bonus?.LowRankBonus : bonus?.Bonus) ?? 0), kill.VictimContributionLoss);
    }

    /// <summary>Gets the best rank which a member has earned.</summary>
    /// <param name="contribution">The contribution.</param>
    /// <param name="rankingPosition">The place in the ranking; 0 if there is none yet.</param>
    /// <returns>The rank. It's the one of new members if none fits.</returns>
    public byte GetRank(int contribution, int rankingPosition)
        => this.Ranks
            .Where(x => contribution >= x.MinimumContribution && (x.MaximumRankingPosition == 0 || (rankingPosition > 0 && rankingPosition <= x.MaximumRankingPosition)))
            .MinBy(x => x.Rank)?.Rank ?? this.StartingRank;

    /// <summary>Gets the contribution which is missing for the next better rank.</summary>
    /// <param name="contribution">The contribution so far.</param>
    /// <param name="rank">The rank.</param>
    /// <returns>The missing contribution. It's 0 if there is no better rank, or if the next one also needs a place in the ranking.</returns>
    public int GetMissingContributionForNextRank(int contribution, byte rank)
        => this.Ranks.Where(x => x.Rank < rank).MaxBy(x => x.Rank) is { MaximumRankingPosition: 0 } next ? Math.Max(0, next.MinimumContribution - contribution) : 0;
}
