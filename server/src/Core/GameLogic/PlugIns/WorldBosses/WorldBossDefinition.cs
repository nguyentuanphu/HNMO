// <copyright file="WorldBossDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using HNMO.DataModel.Configuration;

/// <summary>Ranking mode for world boss damage distribution.</summary>
public enum WorldBossRankBy
{
    /// <summary>Rank individual characters by damage dealt.</summary>
    Character = 0,

    /// <summary>Sum damage per party and award the party's rank to each damaging member.</summary>
    Party = 1,
}

/// <summary>Weekly ranking categories tracked by <see cref="WorldBossesPlugIn"/>.</summary>
public enum WeeklyCategory
{
    /// <summary>World boss hunt points.</summary>
    BossHunt = 0,

    /// <summary>Blood Castle weekly ranking.</summary>
    BloodCastle = 1,

    /// <summary>Devil Square weekly ranking.</summary>
    DevilSquare = 2,

    /// <summary>Chaos Castle weekly ranking.</summary>
    ChaosCastle = 3,

    /// <summary>Castle Siege weekly ranking.</summary>
    CastleSiege = 4,
}

/// <summary>Reward configuration for a world boss tier.</summary>
public sealed class WorldBossRewardTier
{
    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the coin amount.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the Zen amount.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets optional item reward (<c>group:number:level:count</c>).</summary>
    public string ItemSpec { get; set; } = string.Empty;
}

/// <summary>Definition of a scheduled world boss.</summary>
public sealed class WorldBossDefinition
{
    /// <summary>Gets or sets the unique boss identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this boss is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the English display name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese display name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the monster definition number.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the map number where the boss spawns.</summary>
    public short MapNumber { get; set; }

    /// <summary>Gets or sets the target game server ID (<c>-1</c> = lowest active server ID).</summary>
    public int GameServerId { get; set; } = -1;

    /// <summary>Gets or sets comma/semicolon-separated <c>HH:mm</c> fixed spawn times.</summary>
    public string FixedTimes { get; set; } = string.Empty;

    /// <summary>Gets or sets the interval in hours when using periodic spawns (0 = use <see cref="FixedTimes"/>).</summary>
    public int EveryHours { get; set; }

    /// <summary>Gets or sets the anchor time (<c>HH:mm</c>) for <see cref="EveryHours"/>.</summary>
    public string FromTime { get; set; } = "00:00";

    /// <summary>Gets or sets optional allowed days of week (empty = every day).</summary>
    public List<DayOfWeek> DaysOfWeek { get; set; } = [];

    /// <summary>Gets or sets the despawn timeout in minutes.</summary>
    public int DespawnMinutes { get; set; } = 30;

    /// <summary>Gets or sets how many minutes before spawn to announce.</summary>
    public int AnnounceMinutesBefore { get; set; } = 10;

    /// <summary>Gets or sets the HP scale factor (0.1..1000).</summary>
    public double LifeFactor { get; set; } = 1.0;

    /// <summary>Gets or sets optional semicolon-separated <c>x,y</c> spawn coordinates.</summary>
    public string SpawnSpots { get; set; } = string.Empty;

    /// <summary>Gets or sets fallback spawn area X1.</summary>
    public byte AreaX1 { get; set; } = 100;

    /// <summary>Gets or sets fallback spawn area Y1.</summary>
    public byte AreaY1 { get; set; } = 100;

    /// <summary>Gets or sets fallback spawn area X2.</summary>
    public byte AreaX2 { get; set; } = 150;

    /// <summary>Gets or sets fallback spawn area Y2.</summary>
    public byte AreaY2 { get; set; } = 150;

    /// <summary>Gets or sets the ranking mode.</summary>
    public WorldBossRankBy RankBy { get; set; } = WorldBossRankBy.Character;

    /// <summary>Gets or sets the hunt points awarded on kill.</summary>
    public int HuntPoints { get; set; } = 10;

    /// <summary>Gets or sets the minimum damage percent for participation rewards.</summary>
    public double ParticipationMinimumPercent { get; set; } = 1.0;

    /// <summary>Gets or sets the minimum raw damage for participation rewards.</summary>
    public long ParticipationMinimumDamage { get; set; } = 1;

    /// <summary>Gets or sets Top 1 reward.</summary>
    public WorldBossRewardTier Top1 { get; set; } = new() { Coins = 50, Zen = 1_000_000 };

    /// <summary>Gets or sets Top 2 reward.</summary>
    public WorldBossRewardTier Top2 { get; set; } = new() { Coins = 30, Zen = 500_000 };

    /// <summary>Gets or sets Top 3 reward.</summary>
    public WorldBossRewardTier Top3 { get; set; } = new() { Coins = 20, Zen = 250_000 };

    /// <summary>Gets or sets Top 4..10 reward.</summary>
    public WorldBossRewardTier Top10 { get; set; } = new() { Coins = 10 };

    /// <summary>Gets or sets participation reward.</summary>
    public WorldBossRewardTier Participation { get; set; } = new() { Coins = 5 };

    /// <summary>Gets or sets last-hit bonus reward.</summary>
    public WorldBossRewardTier LastHit { get; set; } = new() { Coins = 10 };
}

/// <summary>Weekly ranking configuration for Boss Hunt and mini-games.</summary>
public sealed class WeeklyRankingConfiguration
{
    /// <summary>Gets or sets a value indicating whether weekly payouts are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets coin payouts for ranks 1..10.</summary>
    public List<int> RankCoins { get; set; } = [200, 120, 80, 30, 30, 30, 30, 30, 30, 30];

    /// <summary>Gets or sets points awarded for finishing a mini-game.</summary>
    public int PointsFinish { get; set; } = 1;

    /// <summary>Gets or sets points awarded for winning a mini-game.</summary>
    public int PointsWin { get; set; } = 3;
}

/// <summary>Weekly Castle Siege payout configuration.</summary>
public sealed class CastleSiegeWeeklyConfiguration
{
    /// <summary>Gets or sets a value indicating whether weekly Castle Siege payouts are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the coins awarded per winning guild member.</summary>
    public int CoinsPerMember { get; set; } = 50;
}
