// <copyright file="VipConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>A purchasable VIP duration offer.</summary>
public sealed class VipOffer
{
    public int Days { get; set; }
    public int Price { get; set; }
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;
}

/// <summary>A VIP tier definition.</summary>
public sealed class VipLevelDefinition
{
    public int LevelId { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public int ExperiencePercent { get; set; }
    public int ZenPercent { get; set; }
    public int DailyCoins { get; set; }
    public CashShopCoinType DailyCoinType { get; set; } = CashShopCoinType.WCoinC;
    public List<VipOffer> Offers { get; set; } = [];
}

/// <summary>Configuration for <see cref="VipPlugIn"/>.</summary>
public sealed class VipConfiguration
{
    [Display(Name = nameof(PlugInResources.VipConfiguration_Enabled_Name), Description = nameof(PlugInResources.VipConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    public bool ShowChatBadge { get; set; } = true;

    [MaxLength(260)]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    public List<VipLevelDefinition> Levels { get; set; } = CreateDefaultLevels();

    private static List<VipLevelDefinition> CreateDefaultLevels() =>
    [
        new()
        {
            LevelId = 1, NameEn = "Bronze", NameVi = "Đồng", ExperiencePercent = 5, ZenPercent = 5, DailyCoins = 10,
            Offers = [new() { Days = 7, Price = 100 }, new() { Days = 30, Price = 400 }, new() { Days = 90, Price = 1100 }],
        },
        new()
        {
            LevelId = 2, NameEn = "Silver", NameVi = "Bạc", ExperiencePercent = 10, ZenPercent = 10, DailyCoins = 20,
            Offers = [new() { Days = 7, Price = 200 }, new() { Days = 30, Price = 800 }, new() { Days = 90, Price = 2200 }],
        },
        new()
        {
            LevelId = 3, NameEn = "Gold", NameVi = "Vàng", ExperiencePercent = 15, ZenPercent = 15, DailyCoins = 30,
            Offers = [new() { Days = 7, Price = 300 }, new() { Days = 30, Price = 1200 }, new() { Days = 90, Price = 3300 }],
        },
    ];
}
