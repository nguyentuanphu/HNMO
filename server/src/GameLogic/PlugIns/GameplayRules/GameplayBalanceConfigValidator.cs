// <copyright file="GameplayBalanceConfigValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Severity level for a gameplay balance configuration validation diagnostic.
/// </summary>
public enum BalanceValidationSeverity
{
    /// <summary>Non-blocking advisory warning about aggressive or clamped values.</summary>
    Warning = 0,

    /// <summary>Blocking configuration error that must be corrected before applying.</summary>
    Error = 1,
}

/// <summary>
/// Structured diagnostic produced by <see cref="GameplayBalanceConfigValidator"/>.
/// </summary>
/// <param name="Code">Stable machine-readable diagnostic code.</param>
/// <param name="Severity">Whether the diagnostic is an error or a warning.</param>
/// <param name="Field">Configuration field or section name associated with the diagnostic.</param>
/// <param name="MessageEn">English user-facing diagnostic message.</param>
/// <param name="MessageVi">Vietnamese user-facing diagnostic message.</param>
public sealed record BalanceValidationIssue(
    string Code,
    BalanceValidationSeverity Severity,
    string Field,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Aggregated result of validating one or more gameplay balance configuration sections.
/// </summary>
public sealed record BalanceValidationResult
{
    /// <summary>Gets an empty valid result with no issues.</summary>
    public static BalanceValidationResult Valid { get; } = new();

    /// <summary>Gets all validation errors and warnings.</summary>
    public IReadOnlyList<BalanceValidationIssue> Issues { get; init; } = [];

    /// <summary>Gets a value indicating whether validation succeeded with zero errors.</summary>
    public bool IsValid => !this.Issues.Any(i => i.Severity == BalanceValidationSeverity.Error);

    /// <summary>Gets a value indicating whether any warnings were emitted.</summary>
    public bool HasWarnings => this.Issues.Any(i => i.Severity == BalanceValidationSeverity.Warning);

    /// <summary>Gets the recommended safe bot cap when hardware-bounded bot validation was evaluated.</summary>
    public int? RecommendedBotCap { get; init; }
}

/// <summary>
/// Host hardware capacity profile used to compute safe bot population ceilings.
/// </summary>
/// <param name="CpuCores">Number of logical CPU cores available to the host.</param>
/// <param name="AvailableRamGb">Total available system RAM in gigabytes (GB).</param>
public sealed record HostHardwareProfile(int CpuCores, double AvailableRamGb);

/// <summary>
/// Snapshot of jewel drop and jewel upgrade rate settings to validate.
/// </summary>
public sealed record JewelBalanceConfig
{
    /// <summary>Gets the base item drop chance (0.0 to 1.0).</summary>
    public double BaseItemDropChance { get; init; } = 0.20;

    /// <summary>Gets the jewel drop chance (0.0 to 1.0).</summary>
    public double JewelDropChance { get; init; } = 0.02;

    /// <summary>Gets the Jewel of Soul base success percentage (0 to 100).</summary>
    public int SoulSuccessRatePercent { get; init; } = 50;

    /// <summary>Gets the extra percentage added by Luck when upgrading with Jewel of Soul (0 to 100).</summary>
    public int SoulLuckBonusPercent { get; init; } = 25;

    /// <summary>Gets the Jewel of Life success percentage (0 to 100).</summary>
    public int LifeSuccessRatePercent { get; init; } = 50;

    /// <summary>Gets the maximum Jewel of Life option level (1 to 7, where 7 = +28).</summary>
    public int MaxLifeOptionLevel { get; init; } = 7;

    /// <summary>Gets the optional Jewel of Bless success percentage (0 to 100).</summary>
    public int? BlessSuccessRatePercent { get; init; }

    /// <summary>Gets the optional Jewel of Harmony success percentage (0 to 100).</summary>
    public int? HarmonySuccessRatePercent { get; init; }
}

/// <summary>
/// Deterministic validators for gameplay balance configuration:
/// Chaos Machine rates, Jewel drop/upgrade bounds, and hardware-bounded Bot caps.
/// </summary>
public static class GameplayBalanceConfigValidator
{
    /// <summary>Minimum allowed Chaos Machine multiplier.</summary>
    public const double MinChaosMultiplier = 0.1;

    /// <summary>Maximum allowed Chaos Machine multiplier.</summary>
    public const double MaxChaosMultiplier = 10.0;

    /// <summary>Chaos Machine multiplier threshold above which a progression warning is emitted.</summary>
    public const double HighChaosMultiplierWarningThreshold = 3.0;

    /// <summary>Jewel drop chance threshold (25%) above which an economy inflation warning is emitted.</summary>
    public const double HighJewelDropWarningThreshold = 0.25;

    /// <summary>Minimum allowed Jewel of Life option level.</summary>
    public const int MinLifeOptionLevel = 1;

    /// <summary>Maximum allowed Jewel of Life option level (+28).</summary>
    public const int MaxLifeOptionLevel = 7;

    /// <summary>Absolute hard ceiling for active bots in a single world regardless of hardware.</summary>
    public const int AbsoluteHardMaxBotCap = 2000;

    /// <summary>Recommended maximum bots per logical CPU core.</summary>
    public const int BotsPerCpuCore = 25;

    /// <summary>RAM in gigabytes reserved for the OS, database, and core world processes.</summary>
    public const double ReservedRamGb = 1.5;

    /// <summary>Recommended maximum bots per gigabyte of RAM above <see cref="ReservedRamGb"/>.</summary>
    public const int BotsPerAvailableRamGb = 30;

    /// <summary>
    /// Validates a standalone Chaos Machine success rate percentage (0..100).
    /// </summary>
    /// <param name="ratePercent">The success rate percentage to validate.</param>
    /// <param name="recipeName">Optional recipe label for diagnostic clarity.</param>
    /// <returns>A <see cref="BalanceValidationResult"/> containing any errors or warnings.</returns>
    public static BalanceValidationResult ValidateChaosMixRate(double ratePercent, string? recipeName = null)
    {
        var issues = new List<BalanceValidationIssue>();
        var label = string.IsNullOrWhiteSpace(recipeName) ? "Chaos Mix" : recipeName.Trim();

        if (!IsFiniteInRange(ratePercent, 0.0, 100.0))
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_MIX_RATE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: "ChaosMixRatePercent",
                MessageEn: $"{label} success rate ({ratePercent}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ thành công {label} ({ratePercent}%) phải nằm trong khoảng 0% đến 100%."));
        }
        else if (ratePercent == 0.0)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_MIX_RATE_ZERO",
                Severity: BalanceValidationSeverity.Warning,
                Field: "ChaosMixRatePercent",
                MessageEn: $"{label} success rate is 0%; all mixes for this recipe will fail.",
                MessageVi: $"Tỉ lệ thành công {label} đang là 0%; mọi lần ép công thức này đều sẽ thất bại."));
        }

        return new BalanceValidationResult { Issues = issues };
    }

    /// <summary>
    /// Validates <see cref="ChaosRatesConfiguration"/> bounds, multipliers, and per-recipe overrides.
    /// </summary>
    /// <param name="config">The Chaos Machine configuration to validate.</param>
    /// <returns>A <see cref="BalanceValidationResult"/> containing any errors or warnings.</returns>
    public static BalanceValidationResult ValidateChaosRates(ChaosRatesConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var issues = new List<BalanceValidationIssue>();

        if (!IsFiniteInRange(config.ServerWideMultiplier, MinChaosMultiplier, MaxChaosMultiplier))
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_MULTIPLIER_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.ServerWideMultiplier),
                MessageEn: $"World-wide Chaos multiplier ({config.ServerWideMultiplier:0.##}x) must be between {MinChaosMultiplier:0.0}x and {MaxChaosMultiplier:0.0}x.",
                MessageVi: $"Hệ số tỉ lệ Chaos toàn thế giới ({config.ServerWideMultiplier:0.##}x) phải từ {MinChaosMultiplier:0.0}x đến {MaxChaosMultiplier:0.0}x."));
        }
        else if (config.ServerWideMultiplier > HighChaosMultiplierWarningThreshold)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_MULTIPLIER_HIGH",
                Severity: BalanceValidationSeverity.Warning,
                Field: nameof(config.ServerWideMultiplier),
                MessageEn: $"World-wide Chaos multiplier ({config.ServerWideMultiplier:0.##}x) exceeds {HighChaosMultiplierWarningThreshold:0.0}x and may accelerate endgame progression.",
                MessageVi: $"Hệ số tỉ lệ Chaos toàn thế giới ({config.ServerWideMultiplier:0.##}x) vượt quá {HighChaosMultiplierWarningThreshold:0.0}x, có thể làm nhanh tiến trình trang bị cuối."));
        }

        var seenRecipes = new HashSet<short>();
        foreach (var entry in config.RecipeOverrides)
        {
            ValidateChaosRecipeOverride(entry, config.ServerWideMultiplier, seenRecipes, issues);
        }

        return new BalanceValidationResult { Issues = issues };
    }

    /// <summary>
    /// Validates jewel drop chances and jewel upgrade success rate bounds.
    /// </summary>
    /// <param name="config">The jewel balance configuration to validate.</param>
    /// <returns>A <see cref="BalanceValidationResult"/> containing any errors or warnings.</returns>
    public static BalanceValidationResult ValidateJewelBounds(JewelBalanceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var issues = new List<BalanceValidationIssue>();

        ValidateDropChances(config, issues);
        ValidateJewelUpgradeRates(config, issues);

        return new BalanceValidationResult { Issues = issues };
    }

    /// <summary>
    /// Validates a <see cref="RateTuningConfiguration"/> instance for jewel upgrade bounds.
    /// </summary>
    /// <param name="config">The rate tuning configuration to validate.</param>
    /// <param name="baseItemDropChance">Optional base item drop chance (0.0..1.0) to check alongside jewel drop chance.</param>
    /// <param name="jewelDropChance">Optional jewel drop chance (0.0..1.0) to check alongside base item drop chance.</param>
    /// <returns>A <see cref="BalanceValidationResult"/> containing any errors or warnings.</returns>
    public static BalanceValidationResult ValidateRateTuningJewelBounds(
        RateTuningConfiguration config,
        double? baseItemDropChance = null,
        double? jewelDropChance = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var snapshot = new JewelBalanceConfig
        {
            BaseItemDropChance = baseItemDropChance ?? 0.20,
            JewelDropChance = jewelDropChance ?? 0.02,
            SoulSuccessRatePercent = config.SoulSuccessRatePercent,
            SoulLuckBonusPercent = config.SoulLuckBonusPercent,
            LifeSuccessRatePercent = config.LifeSuccessRatePercent,
            MaxLifeOptionLevel = config.MaxLifeOptionLevel,
        };

        return ValidateJewelBounds(snapshot);
    }

    /// <summary>
    /// Computes the recommended safe bot cap for a given <see cref="HostHardwareProfile"/>.
    /// </summary>
    /// <param name="hardware">Host CPU and RAM profile.</param>
    /// <param name="licenseHardCap">Optional license or host-rule bot cap.</param>
    /// <returns>Recommended maximum bot count, or <c>0</c> if hardware is below minimum operating thresholds.</returns>
    public static int CalculateSafeBotCeiling(HostHardwareProfile hardware, int? licenseHardCap = null)
    {
        ArgumentNullException.ThrowIfNull(hardware);

        if (hardware.CpuCores <= 0 || !double.IsFinite(hardware.AvailableRamGb) || hardware.AvailableRamGb <= ReservedRamGb)
        {
            return 0;
        }

        var cpuCeiling = (long)hardware.CpuCores * BotsPerCpuCore;
        var ramCeiling = (long)Math.Floor((hardware.AvailableRamGb - ReservedRamGb) * BotsPerAvailableRamGb);
        var hardwareCeiling = (int)Math.Clamp(Math.Min(cpuCeiling, ramCeiling), 0L, AbsoluteHardMaxBotCap);

        if (licenseHardCap is { } cap && cap >= 0)
        {
            return Math.Min(hardwareCeiling, cap);
        }

        return hardwareCeiling;
    }

    /// <summary>
    /// Validates a requested bot/fake-player cap against hardware CPU/RAM ceilings and optional license limits.
    /// </summary>
    /// <param name="requestedBotCap">Requested maximum active bots.</param>
    /// <param name="hardware">Host CPU and RAM profile.</param>
    /// <param name="licenseHardCap">Optional license or host-rule bot cap.</param>
    /// <returns>A <see cref="BalanceValidationResult"/> with diagnostics and <see cref="BalanceValidationResult.RecommendedBotCap"/>.</returns>
    public static BalanceValidationResult ValidateBotCap(
        int requestedBotCap,
        HostHardwareProfile hardware,
        int? licenseHardCap = null)
    {
        ArgumentNullException.ThrowIfNull(hardware);

        var issues = new List<BalanceValidationIssue>();
        var hardwareValid = true;

        if (hardware.CpuCores <= 0)
        {
            hardwareValid = false;
            issues.Add(new BalanceValidationIssue(
                Code: "HARDWARE_CPU_CORES_INVALID",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(hardware.CpuCores),
                MessageEn: $"Host CPU core count ({hardware.CpuCores}) must be at least 1.",
                MessageVi: $"Số nhân CPU của máy chạy HNMO ({hardware.CpuCores}) phải từ 1 trở lên."));
        }

        if (!double.IsFinite(hardware.AvailableRamGb) || hardware.AvailableRamGb <= 0)
        {
            hardwareValid = false;
            issues.Add(new BalanceValidationIssue(
                Code: "HARDWARE_RAM_INVALID",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(hardware.AvailableRamGb),
                MessageEn: $"Host available RAM ({hardware.AvailableRamGb:0.##} GB) must be greater than 0 GB.",
                MessageVi: $"Dung lượng RAM khả dụng ({hardware.AvailableRamGb:0.##} GB) phải lớn hơn 0 GB."));
        }

        if (licenseHardCap is < 0)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BOT_LICENSE_CAP_NEGATIVE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(licenseHardCap),
                MessageEn: $"License bot cap ({licenseHardCap}) cannot be negative.",
                MessageVi: $"Giới hạn bot theo giấy phép ({licenseHardCap}) không thể âm."));
        }

        if (requestedBotCap < 0)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BOT_CAP_NEGATIVE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(requestedBotCap),
                MessageEn: $"Bot cap ({requestedBotCap}) cannot be negative.",
                MessageVi: $"Giới hạn bot ({requestedBotCap}) không thể âm."));
        }
        else if (requestedBotCap > AbsoluteHardMaxBotCap)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BOT_CAP_EXCEEDS_HARD_MAX",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(requestedBotCap),
                MessageEn: $"Bot cap ({requestedBotCap}) exceeds the hard world maximum of {AbsoluteHardMaxBotCap}.",
                MessageVi: $"Giới hạn bot ({requestedBotCap}) vượt quá mức tối đa cứng của thế giới là {AbsoluteHardMaxBotCap}."));
        }

        if (licenseHardCap is >= 0 && requestedBotCap > licenseHardCap.Value)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BOT_CAP_EXCEEDS_LICENSE_LIMIT",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(requestedBotCap),
                MessageEn: $"Bot cap ({requestedBotCap}) exceeds the active license limit ({licenseHardCap.Value}).",
                MessageVi: $"Giới hạn bot ({requestedBotCap}) vượt quá giới hạn giấy phép hiện tại ({licenseHardCap.Value})."));
        }

        var safeCeiling = hardwareValid ? CalculateSafeBotCeiling(hardware, licenseHardCap) : 0;

        if (hardwareValid && requestedBotCap > safeCeiling && requestedBotCap <= AbsoluteHardMaxBotCap)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BOT_CAP_EXCEEDS_HARDWARE_CEILING",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(requestedBotCap),
                MessageEn: $"Bot cap ({requestedBotCap}) exceeds the safe ceiling ({safeCeiling}) for {hardware.CpuCores} CPU cores and {hardware.AvailableRamGb:0.##} GB RAM.",
                MessageVi: $"Giới hạn bot ({requestedBotCap}) vượt quá ngưỡng an toàn ({safeCeiling}) cho {hardware.CpuCores} nhân CPU và {hardware.AvailableRamGb:0.##} GB RAM."));
        }
        else if (hardwareValid && safeCeiling > 0 && requestedBotCap > 0 && requestedBotCap >= (int)Math.Ceiling(safeCeiling * 0.85) && requestedBotCap <= safeCeiling)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BOT_CAP_NEAR_HARDWARE_CEILING",
                Severity: BalanceValidationSeverity.Warning,
                Field: nameof(requestedBotCap),
                MessageEn: $"Bot cap ({requestedBotCap}) is near the safe hardware ceiling ({safeCeiling}); monitor CPU and memory headroom.",
                MessageVi: $"Giới hạn bot ({requestedBotCap}) tiệm cận ngưỡng phần cứng an toàn ({safeCeiling}); cần theo dõi tải CPU và RAM."));
        }

        return new BalanceValidationResult
        {
            Issues = issues,
            RecommendedBotCap = safeCeiling,
        };
    }

    /// <summary>
    /// Validates all provided gameplay balance configuration sections in a single pass.
    /// </summary>
    /// <param name="chaosRates">Optional Chaos Machine rates configuration.</param>
    /// <param name="jewelBalance">Optional jewel drop and upgrade configuration.</param>
    /// <param name="requestedBotCap">Optional requested bot cap (requires <paramref name="hardware"/>).</param>
    /// <param name="hardware">Optional host hardware profile for bot cap validation.</param>
    /// <param name="licenseHardCap">Optional license bot cap.</param>
    /// <returns>Combined <see cref="BalanceValidationResult"/>.</returns>
    public static BalanceValidationResult ValidateAll(
        ChaosRatesConfiguration? chaosRates = null,
        JewelBalanceConfig? jewelBalance = null,
        int? requestedBotCap = null,
        HostHardwareProfile? hardware = null,
        int? licenseHardCap = null)
    {
        var issues = new List<BalanceValidationIssue>();
        int? recommendedBotCap = null;

        if (chaosRates is not null)
        {
            issues.AddRange(ValidateChaosRates(chaosRates).Issues);
        }

        if (jewelBalance is not null)
        {
            issues.AddRange(ValidateJewelBounds(jewelBalance).Issues);
        }

        if (requestedBotCap is { } cap && hardware is not null)
        {
            var botResult = ValidateBotCap(cap, hardware, licenseHardCap);
            issues.AddRange(botResult.Issues);
            recommendedBotCap = botResult.RecommendedBotCap;
        }

        return new BalanceValidationResult
        {
            Issues = issues,
            RecommendedBotCap = recommendedBotCap,
        };
    }

    private static void ValidateChaosRecipeOverride(
        ChaosRecipeOverride entry,
        double worldMultiplier,
        HashSet<short> seenRecipes,
        List<BalanceValidationIssue> issues)
    {
        if (entry.RecipeNumber < 0)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_RECIPE_NUMBER_NEGATIVE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(entry.RecipeNumber),
                MessageEn: $"Chaos recipe number ({entry.RecipeNumber}) cannot be negative.",
                MessageVi: $"Mã công thức Chaos ({entry.RecipeNumber}) không thể âm."));
        }
        else if (!seenRecipes.Add(entry.RecipeNumber))
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_DUPLICATE_RECIPE_OVERRIDE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(entry.RecipeNumber),
                MessageEn: $"Duplicate Chaos recipe override for recipe #{entry.RecipeNumber}.",
                MessageVi: $"Trùng lặp cấu hình ghi đè cho công thức Chaos #{entry.RecipeNumber}."));
        }

        if (entry.SuccessRateOverridePercent is { } rate && rate > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_RECIPE_RATE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(entry.SuccessRateOverridePercent),
                MessageEn: $"Recipe #{entry.RecipeNumber} override rate ({rate}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ ghi đè công thức #{entry.RecipeNumber} ({rate}%) phải từ 0% đến 100%."));
        }

        if (!IsFiniteInRange(entry.RateMultiplier, MinChaosMultiplier, MaxChaosMultiplier))
        {
            issues.Add(new BalanceValidationIssue(
                Code: "CHAOS_RECIPE_MULTIPLIER_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(entry.RateMultiplier),
                MessageEn: $"Recipe #{entry.RecipeNumber} multiplier ({entry.RateMultiplier:0.##}x) must be between {MinChaosMultiplier:0.0}x and {MaxChaosMultiplier:0.0}x.",
                MessageVi: $"Hệ số công thức #{entry.RecipeNumber} ({entry.RateMultiplier:0.##}x) phải từ {MinChaosMultiplier:0.0}x đến {MaxChaosMultiplier:0.0}x."));
        }

        if (entry.SuccessRateOverridePercent is > 0 and <= 100
            && IsFiniteInRange(entry.RateMultiplier, MinChaosMultiplier, MaxChaosMultiplier)
            && IsFiniteInRange(worldMultiplier, MinChaosMultiplier, MaxChaosMultiplier))
        {
            var effective = entry.SuccessRateOverridePercent.Value * entry.RateMultiplier * worldMultiplier;
            if (effective > 100.0)
            {
                issues.Add(new BalanceValidationIssue(
                    Code: "CHAOS_EFFECTIVE_RATE_CLAMPED_TO_100",
                    Severity: BalanceValidationSeverity.Warning,
                    Field: nameof(entry.SuccessRateOverridePercent),
                    MessageEn: $"Recipe #{entry.RecipeNumber} effective rate ({effective:0.#}%) exceeds 100% and will be clamped to 100%.",
                    MessageVi: $"Tỉ lệ hiệu lực công thức #{entry.RecipeNumber} ({effective:0.#}%) vượt quá 100% và sẽ được giới hạn ở 100%."));
            }
        }
    }

    private static void ValidateDropChances(JewelBalanceConfig config, List<BalanceValidationIssue> issues)
    {
        var baseValid = IsFiniteInRange(config.BaseItemDropChance, 0.0, 1.0);
        if (!baseValid)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BASE_ITEM_DROP_CHANCE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.BaseItemDropChance),
                MessageEn: $"Base item drop chance ({config.BaseItemDropChance}) must be between 0.0 and 1.0.",
                MessageVi: $"Tỉ lệ rơi vật phẩm cơ bản ({config.BaseItemDropChance}) phải từ 0.0 đến 1.0."));
        }

        var jewelValid = IsFiniteInRange(config.JewelDropChance, 0.0, 1.0);
        if (!jewelValid)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "JEWEL_DROP_CHANCE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.JewelDropChance),
                MessageEn: $"Jewel drop chance ({config.JewelDropChance}) must be between 0.0 and 1.0.",
                MessageVi: $"Tỉ lệ rơi ngọc ({config.JewelDropChance}) phải từ 0.0 đến 1.0."));
        }

        if (baseValid && jewelValid && config.BaseItemDropChance > 0.0 && config.JewelDropChance > config.BaseItemDropChance)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "JEWEL_DROP_EXCEEDS_BASE_DROP",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.JewelDropChance),
                MessageEn: $"Jewel drop chance ({config.JewelDropChance:P1}) cannot exceed base item drop chance ({config.BaseItemDropChance:P1}).",
                MessageVi: $"Tỉ lệ rơi ngọc ({config.JewelDropChance:P1}) không thể lớn hơn tỉ lệ rơi vật phẩm cơ bản ({config.BaseItemDropChance:P1})."));
        }

        if (jewelValid && config.JewelDropChance > HighJewelDropWarningThreshold)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "JEWEL_DROP_CHANCE_HIGH_INFLATION",
                Severity: BalanceValidationSeverity.Warning,
                Field: nameof(config.JewelDropChance),
                MessageEn: $"Jewel drop chance ({config.JewelDropChance:P1}) exceeds {HighJewelDropWarningThreshold:P0} and may inflate the world economy.",
                MessageVi: $"Tỉ lệ rơi ngọc ({config.JewelDropChance:P1}) vượt quá {HighJewelDropWarningThreshold:P0}, có thể gây lạm phát kinh tế thế giới."));
        }
    }

    private static void ValidateJewelUpgradeRates(JewelBalanceConfig config, List<BalanceValidationIssue> issues)
    {
        if (config.SoulSuccessRatePercent is < 0 or > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "SOUL_SUCCESS_RATE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.SoulSuccessRatePercent),
                MessageEn: $"Jewel of Soul success rate ({config.SoulSuccessRatePercent}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ thành công Ngọc Tâm Linh ({config.SoulSuccessRatePercent}%) phải từ 0% đến 100%."));
        }

        if (config.SoulLuckBonusPercent is < 0 or > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "SOUL_LUCK_BONUS_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.SoulLuckBonusPercent),
                MessageEn: $"Jewel of Soul Luck bonus ({config.SoulLuckBonusPercent}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ cộng thêm May Mắn cho Ngọc Tâm Linh ({config.SoulLuckBonusPercent}%) phải từ 0% đến 100%."));
        }

        if (config.SoulSuccessRatePercent is >= 0 and <= 100
            && config.SoulLuckBonusPercent is >= 0 and <= 100
            && config.SoulSuccessRatePercent + config.SoulLuckBonusPercent > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "SOUL_EFFECTIVE_RATE_EXCEEDS_CAP",
                Severity: BalanceValidationSeverity.Warning,
                Field: nameof(config.SoulLuckBonusPercent),
                MessageEn: $"Jewel of Soul base ({config.SoulSuccessRatePercent}%) + Luck ({config.SoulLuckBonusPercent}%) exceeds 100% and will be clamped.",
                MessageVi: $"Tỉ lệ Ngọc Tâm Linh cơ bản ({config.SoulSuccessRatePercent}%) + May Mắn ({config.SoulLuckBonusPercent}%) vượt quá 100% và sẽ được giới hạn."));
        }

        if (config.LifeSuccessRatePercent is < 0 or > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "LIFE_SUCCESS_RATE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.LifeSuccessRatePercent),
                MessageEn: $"Jewel of Life success rate ({config.LifeSuccessRatePercent}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ thành công Ngọc Sinh Mệnh ({config.LifeSuccessRatePercent}%) phải từ 0% đến 100%."));
        }

        if (config.MaxLifeOptionLevel is < MinLifeOptionLevel or > MaxLifeOptionLevel)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "MAX_LIFE_OPTION_LEVEL_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.MaxLifeOptionLevel),
                MessageEn: $"Max Jewel of Life option level ({config.MaxLifeOptionLevel}) must be between {MinLifeOptionLevel} and {MaxLifeOptionLevel}.",
                MessageVi: $"Cấp độ tối đa của Ngọc Sinh Mệnh ({config.MaxLifeOptionLevel}) phải từ {MinLifeOptionLevel} đến {MaxLifeOptionLevel}."));
        }

        if (config.BlessSuccessRatePercent is < 0 or > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "BLESS_SUCCESS_RATE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.BlessSuccessRatePercent),
                MessageEn: $"Jewel of Bless success rate ({config.BlessSuccessRatePercent}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ thành công Ngọc Ước Nguyện ({config.BlessSuccessRatePercent}%) phải từ 0% đến 100%."));
        }

        if (config.HarmonySuccessRatePercent is < 0 or > 100)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "HARMONY_SUCCESS_RATE_OUT_OF_RANGE",
                Severity: BalanceValidationSeverity.Error,
                Field: nameof(config.HarmonySuccessRatePercent),
                MessageEn: $"Jewel of Harmony success rate ({config.HarmonySuccessRatePercent}%) must be between 0% and 100%.",
                MessageVi: $"Tỉ lệ thành công Đá Tạo Hóa ({config.HarmonySuccessRatePercent}%) phải từ 0% đến 100%."));
        }

        if (config.BlessSuccessRatePercent is >= 0 and <= 100
            && config.SoulSuccessRatePercent is >= 0 and <= 100
            && config.SoulSuccessRatePercent > config.BlessSuccessRatePercent)
        {
            issues.Add(new BalanceValidationIssue(
                Code: "SOUL_RATE_EXCEEDS_BLESS_RATE",
                Severity: BalanceValidationSeverity.Warning,
                Field: nameof(config.SoulSuccessRatePercent),
                MessageEn: $"Jewel of Soul success rate ({config.SoulSuccessRatePercent}%) is higher than Jewel of Bless ({config.BlessSuccessRatePercent}%).",
                MessageVi: $"Tỉ lệ Ngọc Tâm Linh ({config.SoulSuccessRatePercent}%) đang cao hơn Ngọc Ước Nguyện ({config.BlessSuccessRatePercent}%)."));
        }
    }

    private static bool IsFiniteInRange(double value, double min, double max)
        => double.IsFinite(value) && value >= min && value <= max;
}
