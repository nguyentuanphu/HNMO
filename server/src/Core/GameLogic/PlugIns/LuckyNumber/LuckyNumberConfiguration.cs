// <copyright file="LuckyNumberConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LuckyNumber;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="LuckyNumberPlugIn"/>.</summary>
public sealed class LuckyNumberConfiguration
{
    /// <summary>Gets or sets the JSON state file path.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_FileName_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets a value indicating whether picks can also be submitted from the website.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_AllowWebsite_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_AllowWebsite_Description), ResourceType = typeof(PlugInResources))]
    public bool AllowWebsite { get; set; } = true;

    /// <summary>Gets or sets the time zone ID used to determine daily rounds and draw time.</summary>
    [MaxLength(80)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_TimeZoneId_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_TimeZoneId_Description), ResourceType = typeof(PlugInResources))]
    public string TimeZoneId { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the daily draw time (<c>HH:mm</c>) in <see cref="TimeZoneId"/>.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_DrawTime_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_DrawTime_Description), ResourceType = typeof(PlugInResources))]
    public string DrawTime { get; set; } = "20:00";

    /// <summary>Gets or sets the minimum selectable number.</summary>
    [Range(0, 999)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_MinNumber_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_MinNumber_Description), ResourceType = typeof(PlugInResources))]
    public int MinNumber { get; set; }

    /// <summary>Gets or sets the maximum selectable number.</summary>
    [Range(0, 999)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_MaxNumber_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_MaxNumber_Description), ResourceType = typeof(PlugInResources))]
    public int MaxNumber { get; set; } = 99;

    /// <summary>Gets or sets the maximum picks allowed per account per daily round.</summary>
    [Range(1, 100)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Description), ResourceType = typeof(PlugInResources))]
    public int MaxPicksPerAccountPerDay { get; set; } = 1;

    /// <summary>Gets or sets the Zen entry cost per in-game pick.</summary>
    [Range(0, 2_000_000_000)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_EntryCostZen_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_EntryCostZen_Description), ResourceType = typeof(PlugInResources))]
    public int EntryCostZen { get; set; }

    /// <summary>Gets or sets the optional coin entry cost per in-game paid pick. <c>0</c> means picks do not charge coins.</summary>
    public int EntryCostCoins { get; set; }

    /// <summary>Gets or sets a value indicating whether paid picks require an active cash shop.</summary>
    public bool RequireCashShopForPaidPick { get; set; } = true;

    /// <summary>Gets or sets the coins awarded for an exact match.</summary>
    [Range(0, 1_000_000)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchCoins_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchCoins_Description), ResourceType = typeof(PlugInResources))]
    public int ExactMatchCoins { get; set; } = 100;

    /// <summary>Gets or sets the coin currency for an exact match.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchCoinType_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchCoinType_Description), ResourceType = typeof(PlugInResources))]
    public CashShopCoinType ExactMatchCoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the jewel item group for an exact match.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchJewelGroup_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchJewelGroup_Description), ResourceType = typeof(PlugInResources))]
    public byte ExactMatchJewelGroup { get; set; } = 14;

    /// <summary>Gets or sets the jewel item number for an exact match.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchJewelNumber_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchJewelNumber_Description), ResourceType = typeof(PlugInResources))]
    public short ExactMatchJewelNumber { get; set; } = 13;

    /// <summary>Gets or sets the jewel count for an exact match.</summary>
    [Range(0, 100)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchJewelCount_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_ExactMatchJewelCount_Description), ResourceType = typeof(PlugInResources))]
    public int ExactMatchJewelCount { get; set; } = 2;

    /// <summary>Gets or sets a value indicating whether non-exact last-digit matches win a prize.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_EnableLastDigitPrize_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_EnableLastDigitPrize_Description), ResourceType = typeof(PlugInResources))]
    public bool EnableLastDigitPrize { get; set; } = true;

    /// <summary>Gets or sets the coins awarded for a last-digit match.</summary>
    [Range(0, 1_000_000)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitCoins_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitCoins_Description), ResourceType = typeof(PlugInResources))]
    public int LastDigitCoins { get; set; } = 15;

    /// <summary>Gets or sets the coin currency for a last-digit match.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitCoinType_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitCoinType_Description), ResourceType = typeof(PlugInResources))]
    public CashShopCoinType LastDigitCoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the jewel item group for a last-digit match.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitJewelGroup_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitJewelGroup_Description), ResourceType = typeof(PlugInResources))]
    public byte LastDigitJewelGroup { get; set; } = 14;

    /// <summary>Gets or sets the jewel item number for a last-digit match.</summary>
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitJewelNumber_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitJewelNumber_Description), ResourceType = typeof(PlugInResources))]
    public short LastDigitJewelNumber { get; set; } = 14;

    /// <summary>Gets or sets the jewel count for a last-digit match.</summary>
    [Range(0, 100)]
    [Display(Name = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitJewelCount_Name), Description = nameof(PlugInResources.LuckyNumberConfiguration_LastDigitJewelCount_Description), ResourceType = typeof(PlugInResources))]
    public int LastDigitJewelCount { get; set; }
}
