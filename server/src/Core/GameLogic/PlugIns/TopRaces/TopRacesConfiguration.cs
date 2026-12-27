// <copyright file="TopRacesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopRaces;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Metric tracked by a top race.</summary>
public enum TopRaceKind
{
    ResetsGained = 0,
    LevelsGained = 1,
    LevelReached = 2,
    BossHuntPoints = 3,
    PkKills = 4,
    EventWins = 5,
    GuildPoints = 6,
    MonsterKills = 7,
    OnlineMinutes = 8,
}

/// <summary>Recurrence period for a top race.</summary>
public enum TopRacePeriod
{
    Daily = 0,
    Weekly = 1,
    Monthly = 2,
    Custom = 3,
}

/// <summary>Leaderboard class grouping scope.</summary>
public enum TopRaceScope
{
    AllClasses = 0,
    OneClass = 1,
    PerClass = 2,
}

/// <summary>Mini-game filter for <see cref="TopRaceKind.EventWins"/>.</summary>
public enum TopRaceEvent
{
    Any = 0,
    BloodCastle = 1,
    DevilSquare = 2,
    ChaosCastle = 3,
}

/// <summary>Prize tier for a rank range inside a <see cref="TopRaceDefinition"/>.</summary>
public sealed class TopRacePrize
{
    /// <summary>Gets or sets the starting rank (1-based).</summary>
    public int RankFrom { get; set; } = 1;

    /// <summary>Gets or sets the ending rank (inclusive).</summary>
    public int RankTo { get; set; } = 1;

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the coin amount.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the Zen amount.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets optional item reward spec.</summary>
    public string ItemSpec { get; set; } = string.Empty;
}

/// <summary>Definition of a single competitive race.</summary>
public sealed class TopRaceDefinition
{
    /// <summary>Gets or sets the unique race ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this race is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the English title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the tracked metric.</summary>
    public TopRaceKind Kind { get; set; }

    /// <summary>Gets or sets the race period.</summary>
    public TopRacePeriod Period { get; set; } = TopRacePeriod.Weekly;

    /// <summary>Gets or sets the class grouping scope.</summary>
    public TopRaceScope Scope { get; set; } = TopRaceScope.AllClasses;

    /// <summary>Gets or sets the base class index (0..6) when <see cref="Scope"/> is <see cref="TopRaceScope.OneClass"/>.</summary>
    public int TargetClass { get; set; }

    /// <summary>Gets or sets the event filter for <see cref="TopRaceKind.EventWins"/>.</summary>
    public TopRaceEvent EventFilter { get; set; } = TopRaceEvent.Any;

    /// <summary>Gets or sets custom start (<c>yyyy-MM-dd HH:mm</c> in <see cref="TopRacesConfiguration.TimeZone"/>).</summary>
    public string Start { get; set; } = string.Empty;

    /// <summary>Gets or sets custom end (<c>yyyy-MM-dd HH:mm</c> in <see cref="TopRacesConfiguration.TimeZone"/>).</summary>
    public string End { get; set; } = string.Empty;

    /// <summary>Gets or sets the minimum score required to win a prize.</summary>
    public long Minimum { get; set; } = 1;

    /// <summary>Gets or sets the rank prize tiers.</summary>
    public List<TopRacePrize> Prizes { get; set; } = [];
}

/// <summary>Configuration for <see cref="TopRacesPlugIn"/>.</summary>
public sealed class TopRacesConfiguration
{
    /// <summary>Gets or sets the time zone ID used for race windows.</summary>
    [MaxLength(64)]
    [Display(Name = nameof(PlugInResources.TopRacesConfiguration_TimeZone_Name), Description = nameof(PlugInResources.TopRacesConfiguration_TimeZone_Description), ResourceType = typeof(PlugInResources))]
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets a value indicating whether start/end notices are sent in game.</summary>
    [Display(Name = nameof(PlugInResources.TopRacesConfiguration_AnnounceInGame_Name), Description = nameof(PlugInResources.TopRacesConfiguration_AnnounceInGame_Description), ResourceType = typeof(PlugInResources))]
    public bool AnnounceInGame { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether start/end notices are sent to community channels.</summary>
    [Display(Name = nameof(PlugInResources.TopRacesConfiguration_AnnounceOnCommunity_Name), Description = nameof(PlugInResources.TopRacesConfiguration_AnnounceOnCommunity_Description), ResourceType = typeof(PlugInResources))]
    public bool AnnounceOnCommunity { get; set; } = true;

    /// <summary>Gets or sets how many finished race records are kept (1..500).</summary>
    [Range(1, 500)]
    [Display(Name = nameof(PlugInResources.TopRacesConfiguration_HistoryKept_Name), Description = nameof(PlugInResources.TopRacesConfiguration_HistoryKept_Description), ResourceType = typeof(PlugInResources))]
    public int HistoryKept { get; set; } = 40;

    /// <summary>Gets or sets the JSON state file path.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.TopRacesConfiguration_FileName_Name), Description = nameof(PlugInResources.TopRacesConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "../save/top-races.json";

    /// <summary>Gets or sets the English race start announcement template.</summary>
    public string StartTextEn { get; set; } = "[Top Race] {0} has started!";

    /// <summary>Gets or sets the Vietnamese race start announcement template.</summary>
    public string StartTextVi { get; set; } = "[Đua Top] {0} đã bắt đầu!";

    /// <summary>Gets or sets the English race end announcement template.</summary>
    public string EndTextEn { get; set; } = "[Top Race] {0} has ended!";

    /// <summary>Gets or sets the Vietnamese race end announcement template.</summary>
    public string EndTextVi { get; set; } = "[Đua Top] {0} đã kết thúc!";

    /// <summary>Gets or sets the configured competitive races.</summary>
    public List<TopRaceDefinition> Races { get; set; } = CreateDefaultRaces();

    private static List<TopRaceDefinition> CreateDefaultRaces() =>
    [
        new() { Id = "weekly-resets", TitleEn = "Weekly Resets", TitleVi = "Đua Top Reset Tuần", Kind = TopRaceKind.ResetsGained, Period = TopRacePeriod.Weekly, Prizes = [new() { RankFrom = 1, RankTo = 1, Coins = 300 }, new() { RankFrom = 2, RankTo = 3, Coins = 150 }] },
        new() { Id = "weekly-boss-hunt", TitleEn = "Weekly Boss Hunt", TitleVi = "Săn Boss Tuần", Kind = TopRaceKind.BossHuntPoints, Period = TopRacePeriod.Weekly, Prizes = [new() { RankFrom = 1, RankTo = 1, Coins = 300 }] },
        new() { Id = "monthly-levels", TitleEn = "Monthly Class Levels", TitleVi = "Đua Top Cấp Độ Tháng", Kind = TopRaceKind.LevelReached, Period = TopRacePeriod.Monthly, Scope = TopRaceScope.PerClass, Prizes = [new() { RankFrom = 1, RankTo = 1, Coins = 500 }] },
        new() { Id = "daily-monsters", TitleEn = "Daily Monster Slayer", TitleVi = "Diệt Quái Ngày", Kind = TopRaceKind.MonsterKills, Period = TopRacePeriod.Daily, Prizes = [new() { RankFrom = 1, RankTo = 1, Coins = 50 }] },
        new() { Id = "weekly-events", TitleEn = "Weekly Event Champions", TitleVi = "Vô Địch Sự Kiện Tuần", Kind = TopRaceKind.EventWins, Period = TopRacePeriod.Weekly, Prizes = [new() { RankFrom = 1, RankTo = 1, Coins = 200 }] },
        new() { Id = "weekly-pk", Enabled = false, TitleEn = "Weekly PK Champions", TitleVi = "Đua Top PK Tuần", Kind = TopRaceKind.PkKills, Period = TopRacePeriod.Weekly, Prizes = [new() { RankFrom = 1, RankTo = 1, Coins = 200 }] },
    ];
}
