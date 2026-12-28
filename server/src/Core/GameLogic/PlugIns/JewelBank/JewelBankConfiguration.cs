// <copyright file="JewelBankConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.JewelBank;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Configured jewel currency entry for <see cref="JewelBankPlugIn"/>.</summary>
public sealed class JewelBankEntry
{
    public string Key { get; set; } = string.Empty;

    public string NameEn { get; set; } = string.Empty;

    public string NameVi { get; set; } = string.Empty;

    public byte Group { get; set; }

    public short Number { get; set; }

    public bool Enabled { get; set; } = true;

    public int MaxCapacity { get; set; } = 10_000;
}

/// <summary>Configuration for <see cref="JewelBankPlugIn"/>.</summary>
public sealed class JewelBankConfiguration
{
    /// <summary>Gets or sets the JSON state file name.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.JewelBankConfiguration_FileName_Name), Description = nameof(PlugInResources.JewelBankConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    public bool AllowWebsite { get; set; } = true;
    public bool SafeZoneOnly { get; set; } = true;
    public long WithdrawZenFee { get; set; }
    public long DepositZenFee { get; set; }
    public bool AllowClearMasterSkills { get; set; } = true;
    public long ClearMasterZen { get; set; } = 5_000_000;
    public int ClearMasterCoins { get; set; }
    public CashShopCoinType ClearMasterCoinType { get; set; } = CashShopCoinType.GoblinPoints;

    public List<JewelBankEntry> Jewels { get; set; } = CreateDefaultJewels();

    private static List<JewelBankEntry> CreateDefaultJewels() =>
    [
        new() { Key = "bless", NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện", Group = 14, Number = 13 },
        new() { Key = "soul", NameEn = "Jewel of Soul", NameVi = "Ngọc Tâm Linh", Group = 14, Number = 14 },
        new() { Key = "life", NameEn = "Jewel of Life", NameVi = "Ngọc Sinh Mệnh", Group = 14, Number = 16 },
        new() { Key = "creation", NameEn = "Jewel of Creation", NameVi = "Ngọc Sáng Tạo", Group = 14, Number = 22 },
        new() { Key = "chaos", NameEn = "Jewel of Chaos", NameVi = "Ngọc Hỗn Nguyên", Group = 12, Number = 15 },
        new() { Key = "harmony", NameEn = "Jewel of Harmony", NameVi = "Đá Tạo Hóa", Group = 14, Number = 42 },
        new() { Key = "guardian", NameEn = "Jewel of Guardian", NameVi = "Ngọc Sinh Mệnh Cấp Cao", Group = 14, Number = 31 },
    ];
}
