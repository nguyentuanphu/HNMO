// <copyright file="MissionsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for <see cref="MissionsPlugIn"/>.</summary>
public class MissionsConfiguration
{
    /// <summary>Gets or sets the time zone identifier for daily/weekly resets.</summary>
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the local hour of day when daily/weekly missions reset.</summary>
    public int ResetHour { get; set; }

    /// <summary>Gets or sets the configured mission definitions.</summary>
    public IList<MissionDefinitionConfig> Missions { get; set; } =
    [
        new()
        {
            Id = "daily-kill",
            Period = "Daily",
            Kind = "KillMonsters",
            Target = 300,
            TitleEn = "Defeat 300 monsters",
            TitleVi = "Hạ gục 300 quái vật",
            Reward = new() { Zen = 500_000, Coins = 10, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "daily-event",
            Period = "Daily",
            Kind = "FinishEvent",
            Target = 1,
            TitleEn = "Take part in an event to the end (Blood Castle, Devil Square or Chaos Castle)",
            TitleVi = "Tham gia một sự kiện đến cuối (Huyết Lâu, Quảng Trường Quỷ hoặc Hỗn Nguyên Lâu)",
            Reward = new()
            {
                Items = [new() { Group = 14, Number = 13, Level = 0, Count = 1 }],
                Coins = 10,
                CoinType = CashShopCoinType.GoblinPoints,
            },
        },
        new()
        {
            Id = "daily-mix",
            Period = "Daily",
            Kind = "ChaosMachineMix",
            Target = 3,
            TitleEn = "Make 3 successful mixes at the chaos machine",
            TitleVi = "Pha chế thành công 3 lần ở máy Chaos",
            Reward = new() { Zen = 300_000, Coins = 5, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "daily-zen",
            Period = "Daily",
            Kind = "PickUpZen",
            Target = 1_000_000,
            TitleEn = "Pick up 1,000,000 zen",
            TitleVi = "Nhặt 1.000.000 Zen",
            Reward = new() { Coins = 5, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "daily-online",
            Period = "Daily",
            Kind = "PlayMinutes",
            Target = 60,
            TitleEn = "Play for 60 minutes",
            TitleVi = "Chơi 60 phút",
            Reward = new() { Zen = 200_000, Coins = 5, CoinType = CashShopCoinType.GoblinPoints },
        },
        new()
        {
            Id = "weekly-kill",
            Period = "Weekly",
            Kind = "KillMonsters",
            Target = 3000,
            TitleEn = "Defeat 3,000 monsters",
            TitleVi = "Hạ gục 3.000 quái vật",
            Reward = new()
            {
                Items = [new() { Group = 14, Number = 14, Level = 0, Count = 2 }],
                Coins = 40,
                CoinType = CashShopCoinType.GoblinPoints,
            },
        },
        new()
        {
            Id = "weekly-win",
            Period = "Weekly",
            Kind = "WinEvent",
            Target = 1,
            TitleEn = "Win an event",
            TitleVi = "Chiến thắng một sự kiện",
            Reward = new()
            {
                Items = [new() { Group = 12, Number = 15, Level = 0, Count = 1 }],
                Coins = 40,
                CoinType = CashShopCoinType.GoblinPoints,
            },
        },
        new()
        {
            Id = "weekly-mix",
            Period = "Weekly",
            Kind = "ChaosMachineMix",
            Target = 15,
            TitleEn = "Make 15 successful mixes at the chaos machine",
            TitleVi = "Pha chế thành công 15 lần ở máy Chaos",
            Reward = new()
            {
                Items = [new() { Group = 14, Number = 16, Level = 0, Count = 1 }],
                Coins = 30,
                CoinType = CashShopCoinType.GoblinPoints,
            },
        },
        new()
        {
            Id = "weekly-level",
            Period = "Weekly",
            Kind = "LevelUp",
            Target = 30,
            TitleEn = "Gain 30 levels",
            TitleVi = "Lên 30 cấp",
            Reward = new() { Zen = 2_000_000, Coins = 30, CoinType = CashShopCoinType.GoblinPoints },
        },
    ];

    /// <summary>Gets or sets minimum daily missions required for streak progress (0 = any claimed daily mission).</summary>
    public int StreakMissionsRequired { get; set; }

    /// <summary>Gets or sets the consecutive day threshold that grants <see cref="StreakBonus"/>.</summary>
    public int StreakBonusDay { get; set; } = 7;

    /// <summary>Gets or sets the streak bonus reward.</summary>
    public HnmoRewardConfig StreakBonus { get; set; } = new()
    {
        Items = [new() { Group = 14, Number = 13, Level = 0, Count = 1 }],
        Coins = 50,
        CoinType = CashShopCoinType.GoblinPoints,
    };

    /// <summary>Gets or sets hourly play-time reward configuration.</summary>
    public MissionOnlineTimeConfig OnlineTime { get; set; } = new();

    /// <summary>Gets or sets level and reset milestone reward configuration.</summary>
    public MissionMilestonesConfig Milestones { get; set; } = new();

    /// <summary>Gets or sets invite/referral reward configuration.</summary>
    public MissionInviteConfig Invite { get; set; } = new();

    /// <summary>Gets or sets login calendar reward configuration.</summary>
    public MissionLoginCalendarConfig LoginCalendar { get; set; } = new();

    /// <summary>Gets or sets the daily cap of earned coins across missions and engagement rewards.</summary>
    public int EarnedDailyCap { get; set; } = 300;

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/missions.json";
}
