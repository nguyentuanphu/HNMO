// <copyright file="RateBalanceTuningConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;

/// <summary>Configuration for <see cref="RateBalanceTuningPlugIn"/>.</summary>
public class RateBalanceTuningConfiguration
{
    /// <summary>Gets or sets a value indicating whether rate tuning overrides are active.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Jewel of Soul rates override the default handler configuration.</summary>
    public bool OverrideSoulRates { get; set; }

    /// <summary>Gets or sets the Jewel of Soul base success percentage (0..100).</summary>
    [Range(0, 100)]
    public int SoulSuccessRatePercent { get; set; } = 50;

    /// <summary>Gets or sets the extra percentage added by Luck when upgrading with Jewel of Soul (0..100).</summary>
    [Range(0, 100)]
    public int SoulLuckBonusPercent { get; set; } = 25;

    /// <summary>Gets or sets a value indicating whether Jewel of Life success rate overrides the default handler configuration.</summary>
    public bool OverrideLifeRate { get; set; }

    /// <summary>Gets or sets the Jewel of Life success percentage (0..100).</summary>
    [Range(0, 100)]
    public int LifeSuccessRatePercent { get; set; } = 50;

    /// <summary>Gets or sets the maximum Jewel of Life option level (4 = +16 / 4% rec, 7 = +28 / 7% rec).</summary>
    public int MaxLifeOptionLevel { get; set; } = 7;

    /// <summary>Gets or sets a value indicating whether high-level Chaos Mix successes are broadcast globally.</summary>
    public bool BroadcastHighLevelChaosMix { get; set; } = true;

    /// <summary>Gets or sets the minimum resulting item level that triggers the global Chaos Mix announcement (10..15).</summary>
    [Range(10, 15)]
    public int BroadcastMinChaosMixLevel { get; set; } = 15;

    /// <summary>Gets or sets a value indicating whether host Chaos Machine rate overrides and bonuses are applied.</summary>
    public bool OverrideChaosRates { get; set; }

    /// <summary>Gets or sets the global percentage-point adjustment added to Chaos Machine success rates (-100..100).</summary>
    [Range(-100, 100)]
    public int ChaosRateBonusPercent { get; set; }

    /// <summary>Gets or sets optional per-recipe percentage overrides keyed by Chaos Machine recipe number (0..100).</summary>
    public Dictionary<byte, int> ChaosRecipeRateOverrides { get; set; } = [];

    /// <summary>Gets or sets Chaos Machine recipe numbers locked by the current season stage.</summary>
    public HashSet<byte> StageLockedCraftingNumbers { get; set; } = [];

    /// <summary>Gets or sets the global monster Zen drop multiplier percentage (10..1000, 100 = 1.0x).</summary>
    [Range(10, 1000)]
    public int ZenDropMultiplierPercent { get; set; } = 100;

    /// <summary>Gets or sets a value indicating whether monster Zen drops use <see cref="ZenTable"/> on listed maps.</summary>
    public bool ZenTableEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="ZenTable"/> amounts are multiplied by monster level.</summary>
    public bool ZenTableMultiplyByMonsterLevel { get; set; }

    /// <summary>Gets or sets the chance per 10,000 that <see cref="ZenTable"/> Zen is multiplied by monster level.</summary>
    [Range(0, 10000)]
    public int ZenTableMultiplyChancePerTenThousand { get; set; } = 10000;

    /// <summary>Gets or sets per-map monster Zen drop ranges.</summary>
    public List<RateZenTableEntry> ZenTable { get; set; } = [];

    /// <summary>Gets or sets party EXP bonus percentages by party size.</summary>
    public List<PartyExpBonusEntry> PartyExpBonuses { get; set; } = [];

    /// <summary>Gets or sets per-class PvP and PvM damage multiplier entries.</summary>
    public List<ClassDamageRateEntry> ClassDamageRates { get; set; } =
    [
        new() { ClassLine = 0, NameEn = "Dark Wizard / Soul Master / Grand Master", NameVi = "Phù Thủy (DW / SM / GM)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
        new() { ClassLine = 4, NameEn = "Dark Knight / Blade Knight / Blade Master", NameVi = "Chiến Binh (DK / BK / BM)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
        new() { ClassLine = 8, NameEn = "Fairy Elf / Muse Elf / High Elf", NameVi = "Tiên Nữ (Elf / ME / HE)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
        new() { ClassLine = 12, NameEn = "Magic Gladiator / Duel Master", NameVi = "Đấu Sĩ (MG / DM)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
        new() { ClassLine = 16, NameEn = "Dark Lord / Lord Emperor", NameVi = "Chúa Tể (DL / LE)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
        new() { ClassLine = 20, NameEn = "Summoner / Bloody Summoner / Dimension Master", NameVi = "Thuật Sĩ (SUM / BS / DimM)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
        new() { ClassLine = 24, NameEn = "Rage Fighter / Fist Master", NameVi = "Thiết Binh (RF / FM)", PvpDamagePercent = 100, PvmDamagePercent = 100 },
    ];
}
