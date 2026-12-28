// <copyright file="WorldBossesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="WorldBossesPlugIn"/>.</summary>
public sealed class WorldBossesConfiguration
{
    /// <summary>Gets or sets the time zone ID used for boss schedules and weekly rollovers.</summary>
    [MaxLength(64)]
    [Display(Name = nameof(PlugInResources.WorldBossesConfiguration_TimeZone_Name), Description = nameof(PlugInResources.WorldBossesConfiguration_TimeZone_Description), ResourceType = typeof(PlugInResources))]
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets a value indicating whether boss notices are broadcast in game.</summary>
    [Display(Name = nameof(PlugInResources.WorldBossesConfiguration_AnnounceInGame_Name), Description = nameof(PlugInResources.WorldBossesConfiguration_AnnounceInGame_Description), ResourceType = typeof(PlugInResources))]
    public bool AnnounceInGame { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether boss notices are posted to Discord.</summary>
    [Display(Name = nameof(PlugInResources.WorldBossesConfiguration_AnnounceOnDiscord_Name), Description = nameof(PlugInResources.WorldBossesConfiguration_AnnounceOnDiscord_Description), ResourceType = typeof(PlugInResources))]
    public bool AnnounceOnDiscord { get; set; } = true;

    /// <summary>Gets or sets the JSON state file path (empty = in-memory).</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.WorldBossesConfiguration_FileName_Name), Description = nameof(PlugInResources.WorldBossesConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "../save/world-bosses.json";

    /// <summary>Gets or sets the configured world bosses.</summary>
    public List<WorldBossDefinition> Bosses { get; set; } = CreateDefaultBosses();

    /// <summary>Gets or sets the weekly Boss Hunt ranking settings.</summary>
    public WeeklyRankingConfiguration BossHunt { get; set; } = new()
    {
        Enabled = true,
        CoinType = CashShopCoinType.GoblinPoints,
        RankCoins = [300, 200, 120, 50, 50, 50, 50, 50, 50, 50],
    };

    /// <summary>Gets or sets the weekly Blood Castle ranking settings.</summary>
    public WeeklyRankingConfiguration BloodCastle { get; set; } = new();

    /// <summary>Gets or sets the weekly Devil Square ranking settings.</summary>
    public WeeklyRankingConfiguration DevilSquare { get; set; } = new();

    /// <summary>Gets or sets the weekly Chaos Castle ranking settings.</summary>
    public WeeklyRankingConfiguration ChaosCastle { get; set; } = new();

    /// <summary>Gets or sets the weekly Castle Siege payout settings.</summary>
    public CastleSiegeWeeklyConfiguration CastleSiege { get; set; } = new();

    private static List<WorldBossDefinition> CreateDefaultBosses() =>
    [
        new()
        {
            Id = "ice-queen",
            NameEn = "Ice Queen",
            NameVi = "Nữ Hoàng Băng",
            MonsterNumber = 25,
            MapNumber = 2,
            EveryHours = 4,
            FromTime = "02:00",
            HuntPoints = 10,
        },
        new()
        {
            Id = "red-dragon",
            NameEn = "Red Dragon",
            NameVi = "Rồng Đỏ",
            MonsterNumber = 44,
            MapNumber = 0,
            FixedTimes = "12:00, 20:00",
            HuntPoints = 20,
        },
        new()
        {
            Id = "dark-phoenix",
            NameEn = "Dark Phoenix",
            NameVi = "Phượng Hoàng Bóng Tối",
            MonsterNumber = 77,
            MapNumber = 10,
            FixedTimes = "21:00",
            DaysOfWeek = [DayOfWeek.Saturday, DayOfWeek.Sunday],
            DespawnMinutes = 45,
            AnnounceMinutesBefore = 15,
            RankBy = WorldBossRankBy.Party,
            HuntPoints = 50,
        },
    ];
}
