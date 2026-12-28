// <copyright file="TopUpMilestonesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopUpMilestones;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>A single cumulative VND top-up milestone step.</summary>
public sealed class TopUpMilestoneStep
{
    public string Id { get; set; } = string.Empty;
    public long ThresholdVnd { get; set; }
    public string TitleEn { get; set; } = string.Empty;
    public string TitleVi { get; set; } = string.Empty;
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;
    public int Coins { get; set; }
    public long Zen { get; set; }
    public byte ItemGroup { get; set; }
    public short ItemNumber { get; set; }
    public int ItemQuantity { get; set; }
}

/// <summary>Configuration for <see cref="TopUpMilestonesPlugIn"/>.</summary>
public sealed class TopUpMilestonesConfiguration
{
    [Display(Name = nameof(PlugInResources.TopUpMilestonesConfiguration_AllowWebsite_Name), Description = nameof(PlugInResources.TopUpMilestonesConfiguration_AllowWebsite_Description), ResourceType = typeof(PlugInResources))]
    public bool AllowWebsite { get; set; } = true;

    [MaxLength(64)]
    public string TimeZone { get; set; } = "Australia/Sydney";

    [MaxLength(260)]
    public string FileName { get; set; } = "../save/topup-milestones.json";

    public List<TopUpMilestoneStep> Steps { get; set; } = CreateDefaultSteps();

    private static List<TopUpMilestoneStep> CreateDefaultSteps() =>
    [
        new() { Id = "step-100k", ThresholdVnd = 100_000, TitleEn = "100k VND", TitleVi = "100k VND", Coins = 200, ItemGroup = 14, ItemNumber = 13, ItemQuantity = 2 },
        new() { Id = "step-500k", ThresholdVnd = 500_000, TitleEn = "500k VND", TitleVi = "500k VND", Coins = 1_200, ItemGroup = 14, ItemNumber = 14, ItemQuantity = 5 },
        new() { Id = "step-1m", ThresholdVnd = 1_000_000, TitleEn = "1M VND", TitleVi = "1M VND", Coins = 3_000, ItemGroup = 14, ItemNumber = 16, ItemQuantity = 5 },
        new() { Id = "step-2m", ThresholdVnd = 2_000_000, TitleEn = "2M VND", TitleVi = "2M VND", Coins = 7_500, ItemGroup = 14, ItemNumber = 22, ItemQuantity = 5 },
        new() { Id = "step-5m", ThresholdVnd = 5_000_000, TitleEn = "5M VND", TitleVi = "5M VND", Coins = 20_000, ItemGroup = 14, ItemNumber = 14, ItemQuantity = 15 },
    ];
}
