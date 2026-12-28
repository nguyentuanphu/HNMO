// <copyright file="GuildsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for <see cref="GuildsPlugIn"/>.</summary>
public class GuildsConfiguration
{
    /// <summary>Gets or sets the time zone used for daily member XP caps.</summary>
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the daily guild XP cap contributed per member.</summary>
    public int DailyCapPerMember { get; set; } = 400;

    /// <summary>Gets or sets monster-kill XP configuration.</summary>
    public GuildXpSourceConfig MonsterKill { get; set; } = new() { Enabled = true, Xp = 1 };

    /// <summary>Gets or sets mini-game completion XP configuration.</summary>
    public GuildXpSourceConfig EventFinish { get; set; } = new() { Enabled = true, Xp = 30 };

    /// <summary>Gets or sets mini-game victory XP configuration.</summary>
    public GuildXpSourceConfig EventWin { get; set; } = new() { Enabled = true, Xp = 60 };

    /// <summary>Gets or sets world boss kill XP configuration.</summary>
    public GuildXpSourceConfig WorldBossKill { get; set; } = new() { Enabled = true, Xp = 50 };

    /// <summary>Gets or sets world boss damage contribution XP configuration.</summary>
    public GuildXpSourceConfig WorldBossDamage { get; set; } = new() { Enabled = true, Xp = 2 };

    /// <summary>Gets or sets mission claim XP configuration.</summary>
    public GuildXpSourceConfig Mission { get; set; } = new() { Enabled = true, Xp = 15 };

    /// <summary>Gets or sets periodic online-time XP configuration.</summary>
    public GuildXpSourceConfig OnlineTime { get; set; } = new() { Enabled = true, Xp = 5 };

    /// <summary>Gets or sets the interval in minutes between online-time guild XP ticks.</summary>
    public int OnlineMinutes { get; set; } = 10;

    /// <summary>Gets or sets Castle Siege participation/victory XP configuration.</summary>
    public GuildXpSourceConfig CastleSiege { get; set; } = new() { Enabled = true, Xp = 3000 };

    /// <summary>Gets or sets extra guild ladder score granted for Castle Siege ownership.</summary>
    public int CastleSiegeLadderBonus { get; set; } = 5000;

    /// <summary>Gets or sets the configured guild levels and blessing bonuses.</summary>
    public IList<GuildLevelConfig> Levels { get; set; } =
    [
        new() { Level = 1, Xp = 0, ExperiencePercent = 0, ZenPercent = 0, Defense = 0 },
        new() { Level = 2, Xp = 2000, ExperiencePercent = 1, ZenPercent = 0, Defense = 0 },
        new() { Level = 3, Xp = 6000, ExperiencePercent = 2, ZenPercent = 2, Defense = 0 },
        new() { Level = 4, Xp = 12000, ExperiencePercent = 2, ZenPercent = 3, Defense = 5 },
        new() { Level = 5, Xp = 25000, ExperiencePercent = 3, ZenPercent = 5, Defense = 10 },
        new() { Level = 6, Xp = 45000, ExperiencePercent = 3, ZenPercent = 5, Defense = 15 },
        new() { Level = 7, Xp = 75000, ExperiencePercent = 4, ZenPercent = 6, Defense = 20 },
        new() { Level = 8, Xp = 120000, ExperiencePercent = 4, ZenPercent = 8, Defense = 25 },
        new() { Level = 9, Xp = 180000, ExperiencePercent = 5, ZenPercent = 10, Defense = 30 },
        new() { Level = 10, Xp = 260000, ExperiencePercent = 5, ZenPercent = 10, Defense = 40 },
    ];

    /// <summary>Gets or sets a value indicating whether guild blessing buffs are active.</summary>
    public bool BuffsEnabled { get; set; } = true;

    /// <summary>Gets or sets the English guild blessing display name.</summary>
    public string BuffNameEn { get; set; } = "Guild blessing";

    /// <summary>Gets or sets the Vietnamese guild blessing display name.</summary>
    public string BuffNameVi { get; set; } = "Phúc lành bang hội";

    /// <summary>Gets or sets a value indicating whether the guild ladder is enabled.</summary>
    public bool LadderEnabled { get; set; } = true;

    /// <summary>Gets or sets the minimum XP required to qualify on the guild ladder.</summary>
    public int LadderMinimumXp { get; set; } = 100;

    /// <summary>Gets or sets guild ladder reward brackets.</summary>
    public IList<GuildLadderRewardConfig> LadderRewards { get; set; } =
    [
        new() { RankFrom = 1, RankTo = 1, CoinsPerMember = 150, MasterBonusCoins = 100, CoinType = CashShopCoinType.GoblinPoints },
        new() { RankFrom = 2, RankTo = 2, CoinsPerMember = 100, MasterBonusCoins = 50, CoinType = CashShopCoinType.GoblinPoints },
        new() { RankFrom = 3, RankTo = 3, CoinsPerMember = 60, MasterBonusCoins = 30, CoinType = CashShopCoinType.GoblinPoints },
        new() { RankFrom = 4, RankTo = 5, CoinsPerMember = 30, MasterBonusCoins = 0, CoinType = CashShopCoinType.GoblinPoints },
    ];

    /// <summary>Gets or sets a value indicating whether guild level-ups/events are announced in-game.</summary>
    public bool AnnounceInGame { get; set; } = true;

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/guilds.json";
}
