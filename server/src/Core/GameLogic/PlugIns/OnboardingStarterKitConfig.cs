// <copyright file="OnboardingStarterKitConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for the starter items, Zen, coins, and buff awarded to new players.</summary>
public class OnboardingStarterKitConfig
{
    /// <summary>Gets or sets a value indicating whether starter kit delivery is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether starter items are granted once per account rather than per character.</summary>
    public bool PerAccount { get; set; }

    /// <summary>Gets or sets a value indicating whether starter Zen/coins are granted once per account.</summary>
    public bool MoneyPerAccount { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether starter items are delivered.</summary>
    public bool ItemsEnabled { get; set; } = true;

    /// <summary>Gets or sets the starter items list.</summary>
    public IList<HnmoRewardItemConfig> Items { get; set; } =
    [
        new() { Group = 14, Number = 1, Level = 0, Count = 3, Durability = 3, ClassNumber = -1 },
        new() { Group = 14, Number = 4, Level = 0, Count = 2, Durability = 3, ClassNumber = -1 },
        new() { Group = 14, Number = 10, Level = 0, Count = 1, Durability = 0, ClassNumber = -1 },
        new() { Group = 5, Number = 0, Level = 0, Count = 1, Luck = true, ClassNumber = 0, StatsFirst = true },
        new() { Group = 0, Number = 1, Level = 0, Count = 1, Luck = true, ClassNumber = 4 },
        new() { Group = 4, Number = 0, Level = 0, Count = 1, Skill = true, Luck = true, ClassNumber = 8 },
        new() { Group = 4, Number = 15, Level = 0, Count = 1, Durability = 255, ClassNumber = 8 },
        new() { Group = 0, Number = 1, Level = 0, Count = 1, Luck = true, ClassNumber = 12 },
        new() { Group = 0, Number = 1, Level = 0, Count = 1, Luck = true, ClassNumber = 16 },
        new() { Group = 1, Number = 0, Level = 0, Count = 1, Luck = true, ClassNumber = 20 },
        new() { Group = 0, Number = 1, Level = 0, Count = 1, Luck = true, ClassNumber = 24 },
    ];

    /// <summary>Gets or sets a value indicating whether starter Zen is awarded.</summary>
    public bool ZenEnabled { get; set; } = true;

    /// <summary>Gets or sets the starter Zen amount.</summary>
    public int Zen { get; set; } = 50_000;

    /// <summary>Gets or sets a value indicating whether starter coins are awarded.</summary>
    public bool CoinsEnabled { get; set; } = true;

    /// <summary>Gets or sets the starter coin amount.</summary>
    public int Coins { get; set; } = 20;

    /// <summary>Gets or sets the starter coin currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets a value indicating whether starter stat points are awarded.</summary>
    public bool PointsEnabled { get; set; }

    /// <summary>Gets or sets the starter bonus level-up points.</summary>
    public int LevelUpPoints { get; set; } = 15;

    /// <summary>Gets or sets the starter experience buff configuration.</summary>
    public OnboardingExperienceBuffConfig ExperienceBuff { get; set; } = new();
}
