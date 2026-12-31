// <copyright file="LiveConfigFactSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AiGm;

/// <summary>
/// Immutable snapshot of authoritative live server configuration facts extracted from <c>GameConfiguration</c>.
/// </summary>
public sealed record LiveConfigFactSnapshot
{
    /// <summary>Gets the base experience rate.</summary>
    public float ExperienceRate { get; init; }

    /// <summary>Gets the master experience rate.</summary>
    public float MasterExperienceRate { get; init; }

    /// <summary>Gets the maximum normal character level.</summary>
    public short MaximumLevel { get; init; }

    /// <summary>Gets the maximum master character level.</summary>
    public short MaximumMasterLevel { get; init; }

    /// <summary>Gets the reset system facts, or <see langword="null"/> if not configured.</summary>
    public ResetFactSnapshot? Reset { get; init; }

    /// <summary>Gets the drop and jewel rate facts, or <see langword="null"/> if not configured.</summary>
    public DropAndJewelFactSnapshot? DropAndJewels { get; init; }

    /// <summary>Gets the Cash Shop status facts.</summary>
    public CashShopFactSnapshot CashShop { get; init; } = new();

    /// <summary>Gets the active merchant NPC locations and stocked items.</summary>
    public IReadOnlyList<MerchantNpcFact> Merchants { get; init; } = [];

    /// <summary>Gets the UTC timestamp when this snapshot was extracted.</summary>
    public DateTimeOffset ExtractedAtUtc { get; init; }
}

/// <summary>
/// Live reset system configuration facts.
/// </summary>
public sealed record ResetFactSnapshot
{
    /// <summary>Gets a value indicating whether resets are enabled.</summary>
    public bool IsEnabled { get; init; }

    /// <summary>Gets the required character level to reset.</summary>
    public int RequiredLevel { get; init; }

    /// <summary>Gets the character level after a reset.</summary>
    public int LevelAfterReset { get; init; }

    /// <summary>Gets the base Zen cost required to reset.</summary>
    public int RequiredZen { get; init; }

    /// <summary>Gets a value indicating whether Zen cost is multiplied by the current reset count.</summary>
    public bool MultiplyZenByResetCount { get; init; }

    /// <summary>Gets the stat points granted per reset.</summary>
    public int PointsPerReset { get; init; }

    /// <summary>Gets a value indicating whether points per reset are multiplied by the current reset count.</summary>
    public bool MultiplyPointsByResetCount { get; init; }

    /// <summary>Gets a value indicating whether character stats are cleared on reset.</summary>
    public bool ClearStats { get; init; }

    /// <summary>Gets the optional maximum reset limit.</summary>
    public int? ResetLimit { get; init; }
}

/// <summary>
/// Live item drop and jewel upgrade rate facts.
/// </summary>
public sealed record DropAndJewelFactSnapshot
{
    /// <summary>Gets the configured base item drop chance (0.0 to 1.0), if present.</summary>
    public double? BaseItemDropChance { get; init; }

    /// <summary>Gets the configured jewel drop chance (0.0 to 1.0), if present.</summary>
    public double? JewelDropChance { get; init; }

    /// <summary>Gets a value indicating whether <c>RateTuningPlugIn</c> overrides are enabled.</summary>
    public bool RateTuningEnabled { get; init; }

    /// <summary>Gets a value indicating whether Jewel of Soul rates are overridden.</summary>
    public bool OverrideSoulRates { get; init; }

    /// <summary>Gets the Jewel of Soul base success percentage (0..100), if overridden.</summary>
    public int? SoulSuccessRatePercent { get; init; }

    /// <summary>Gets the Jewel of Soul Luck bonus percentage (0..100), if overridden.</summary>
    public int? SoulLuckBonusPercent { get; init; }

    /// <summary>Gets a value indicating whether Jewel of Life rate is overridden.</summary>
    public bool OverrideLifeRate { get; init; }

    /// <summary>Gets the Jewel of Life success percentage (0..100), if overridden.</summary>
    public int? LifeSuccessRatePercent { get; init; }

    /// <summary>Gets the maximum Jewel of Life option level (e.g. 4 = +16, 7 = +28), if rate tuning is enabled.</summary>
    public int? MaxLifeOptionLevel { get; init; }

    /// <summary>Gets the global monster Zen drop multiplier percentage (100 = 1.0x), if rate tuning is enabled.</summary>
    public int? ZenDropMultiplierPercent { get; init; }
}

/// <summary>
/// Live Cash Shop status and currency facts.
/// </summary>
public sealed record CashShopFactSnapshot
{
    /// <summary>Gets a value indicating whether the Cash Shop is enabled.</summary>
    public bool IsEnabled { get; init; }

    /// <summary>Gets the number of packages configured in the Cash Shop.</summary>
    public int PackageCount { get; init; }

    /// <summary>Gets the distinct currency names configured for Cash Shop packages.</summary>
    public IReadOnlyList<string> CurrencyNames { get; init; } = [];
}

/// <summary>
/// Live merchant NPC location and inventory facts.
/// </summary>
public sealed record MerchantNpcFact
{
    /// <summary>Gets the NPC monster definition number.</summary>
    public short MonsterNumber { get; init; }

    /// <summary>Gets the English NPC name.</summary>
    public string NpcNameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese NPC name.</summary>
    public string NpcNameVi { get; init; } = string.Empty;

    /// <summary>Gets the map number where this NPC spawns.</summary>
    public short MapNumber { get; init; }

    /// <summary>Gets the English map name.</summary>
    public string MapNameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese map name.</summary>
    public string MapNameVi { get; init; } = string.Empty;

    /// <summary>Gets the spawn X coordinate.</summary>
    public byte X { get; init; }

    /// <summary>Gets the spawn Y coordinate.</summary>
    public byte Y { get; init; }

    /// <summary>Gets all active items stocked in this merchant's store.</summary>
    public IReadOnlyList<MerchantItemFact> Items { get; init; } = [];

    /// <summary>Gets the Group 12 Elf Skill Orbs stocked in this merchant's store.</summary>
    public IReadOnlyList<MerchantItemFact> ElfSkillOrbs { get; init; } = [];
}

/// <summary>
/// Live merchant item entry.
/// </summary>
public sealed record MerchantItemFact
{
    /// <summary>Gets the item group (e.g. 12 for Elf Skill Orbs).</summary>
    public byte Group { get; init; }

    /// <summary>Gets the item sub-number within the group.</summary>
    public short Number { get; init; }

    /// <summary>Gets the English item name.</summary>
    public string NameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese item name.</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>Gets the item level.</summary>
    public byte ItemLevel { get; init; }
}
