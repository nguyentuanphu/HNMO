// <copyright file="ResetOptionsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for <see cref="ResetOptionsPlugIn"/> matching all four season profiles.</summary>
public class ResetOptionsConfiguration
{
    /// <summary>Gets or sets the IANA or OS time zone identifier used for daily reset counts.</summary>
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the local hour (0..23) when the reset day rolls over.</summary>
    public int DayStartHour { get; set; }

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/resets.json";

    /// <summary>Gets or sets the maximum resets per character (0 or negative for unlimited).</summary>
    public int MaximumResets { get; set; }

    /// <summary>Gets or sets a value indicating whether resetting moves the character to its safezone home.</summary>
    public bool MoveHome { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether resetting logs the client back to character selection.</summary>
    public bool LogOut { get; set; }

    /// <summary>Gets or sets the tiered reset cost and reward configuration.</summary>
    public IList<ResetTierConfig> Tiers { get; set; } =
    [
        new() { FromResets = 0, ToResets = 49, RequiredLevel = 350, LevelAfterReset = 1, Zen = 5_000_000, ZenTimesResetNumber = false, Coins = 0, CoinType = CashShopCoinType.GoblinPoints, Points = 500, PointsMode = 0, ClearStats = true, DailyLimit = 20 },
        new() { FromResets = 50, ToResets = 99, RequiredLevel = 380, LevelAfterReset = 1, Zen = 10_000_000, ZenTimesResetNumber = false, Coins = 0, CoinType = CashShopCoinType.GoblinPoints, Points = 600, PointsMode = 0, ClearStats = true, DailyLimit = 10 },
        new() { FromResets = 100, ToResets = -1, RequiredLevel = 400, LevelAfterReset = 1, Zen = 20_000_000, ZenTimesResetNumber = false, Coins = 10, CoinType = CashShopCoinType.GoblinPoints, Points = 700, PointsMode = 0, ClearStats = true, DailyLimit = 5 },
    ];

    /// <summary>Gets or sets VIP benefits for reset and relife.</summary>
    public ResetVipConfig Vip { get; set; } = new();

    /// <summary>Gets or sets relife (grand reset) configuration.</summary>
    public ResetRelifeConfig Relife { get; set; } = new();

    /// <summary>Gets or sets delegated auto-reset configuration.</summary>
    public ResetDelegatedConfig Delegated { get; set; } = new();

    /// <summary>Gets or sets website portal configuration.</summary>
    public ResetWebsiteConfig Website { get; set; } = new();

    /// <summary>Gets or sets the ranking size stored for reset/relife leaderboards.</summary>
    public int RankingSize { get; set; } = 50;

    /// <summary>Gets or sets the maximum number of log entries retained.</summary>
    public int LogKept { get; set; } = 5000;
}
