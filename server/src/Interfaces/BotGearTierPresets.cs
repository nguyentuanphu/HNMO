// <copyright file="BotGearTierPresets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;

/// <summary>Bot gear tier preset identifier (<c>HVR-110-BOT-GEAR-TIER-PRESETS</c>).</summary>
public enum BotGearTierPresetId
{
    /// <summary>Default: bots loot &amp; upgrade organically (<c>natural</c>).</summary>
    Natural = 0,

    /// <summary>Starter gear capped at +6, no wings 2-3 (<c>starter_0_to_6</c>).</summary>
    Starter0To6 = 1,

    /// <summary>Mid-tier gear capped at +11, wings 1-2 (<c>mid_9_to_11</c>).</summary>
    Mid9To11 = 2,

    /// <summary>Endgame gear capped at +15, wings 3 &amp; Excellent allowed (<c>endgame_13_to_15</c>).</summary>
    Endgame13To15 = 3,
}

/// <summary>Resolved bot gear tier preset profile.</summary>
public sealed record BotGearTierProfile(
    BotGearTierPresetId Id,
    string Key,
    string NameEn,
    string NameVi,
    bool OrganicLootOnly,
    int PresetItemLevelFloor,
    int PresetItemLevelCap,
    int MaxWingTierAllowed,
    bool ExcellentAllowed);

/// <summary>Effective bot gear ceiling combining preset + host <c>maxBotItemLevel</c> slider.</summary>
public sealed record BotGearCeilingResult(
    BotGearTierProfile Preset,
    int ClampedMaxBotItemLevel,
    int EffectiveMinItemLevel,
    int EffectiveMaxItemLevel,
    int EffectiveMaxWingTier,
    bool EffectiveExcellentAllowed);

/// <summary>
/// Deterministic bot gear tier presets &amp; <c>maxBotItemLevel</c> ceiling model (<c>HVR-110-BOT-GEAR-TIER-PRESETS</c>):
/// ensures <c>natural</c> default is preserved and hosts can cap bot item level (<c>0..15</c>) so bots never out-gear real players.
/// </summary>
public static class BotGearTierPresets
{
    /// <summary>Minimum item enhancement level.</summary>
    public const int MinItemLevel = 0;

    /// <summary>Maximum item enhancement level.</summary>
    public const int MaxItemLevel = 15;

    /// <summary>Returns the canonical bot gear tier preset profile (defaults to <see cref="BotGearTierPresetId.Natural"/>).</summary>
    /// <param name="presetId">Preset identifier.</param>
    /// <returns>Deterministic <see cref="BotGearTierProfile"/>.</returns>
    public static BotGearTierProfile GetPreset(BotGearTierPresetId presetId = BotGearTierPresetId.Natural) => presetId switch
    {
        BotGearTierPresetId.Natural => new BotGearTierProfile(
            BotGearTierPresetId.Natural,
            "natural",
            "Natural (Loot & Upgrade Organically)",
            "Tự nhiên (Nhặt đồ & Nâng cấp dần)",
            OrganicLootOnly: true,
            PresetItemLevelFloor: MinItemLevel,
            PresetItemLevelCap: MaxItemLevel,
            MaxWingTierAllowed: 3,
            ExcellentAllowed: true),

        BotGearTierPresetId.Starter0To6 => new BotGearTierProfile(
            BotGearTierPresetId.Starter0To6,
            "starter_0_to_6",
            "Starter (+0 to +6)",
            "Tân thủ (+0 đến +6)",
            OrganicLootOnly: false,
            PresetItemLevelFloor: MinItemLevel,
            PresetItemLevelCap: 6,
            MaxWingTierAllowed: 1,
            ExcellentAllowed: false),

        BotGearTierPresetId.Mid9To11 => new BotGearTierProfile(
            BotGearTierPresetId.Mid9To11,
            "mid_9_to_11",
            "Mid Tier (+9 to +11)",
            "Trung cấp (+9 đến +11)",
            OrganicLootOnly: false,
            PresetItemLevelFloor: 9,
            PresetItemLevelCap: 11,
            MaxWingTierAllowed: 2,
            ExcellentAllowed: false),

        BotGearTierPresetId.Endgame13To15 => new BotGearTierProfile(
            BotGearTierPresetId.Endgame13To15,
            "endgame_13_to_15",
            "Endgame (+13 to +15)",
            "Cuối mùa (+13 đến +15)",
            OrganicLootOnly: false,
            PresetItemLevelFloor: 13,
            PresetItemLevelCap: 15,
            MaxWingTierAllowed: 3,
            ExcellentAllowed: true),

        _ => GetPreset(BotGearTierPresetId.Natural),
    };

    /// <summary>Evaluates the effective bot gear ceiling given a preset and host <c>maxBotItemLevel</c> slider (<c>0..15</c>).</summary>
    /// <param name="presetId">Selected preset.</param>
    /// <param name="maxBotItemLevel">Host ceiling slider (<c>0..15</c>).</param>
    /// <returns>Clamped <see cref="BotGearCeilingResult"/>.</returns>
    public static BotGearCeilingResult Evaluate(BotGearTierPresetId presetId, int maxBotItemLevel = MaxItemLevel)
    {
        var preset = GetPreset(presetId);
        int clampedSlider = Math.Clamp(maxBotItemLevel, MinItemLevel, MaxItemLevel);
        int effectiveLevel = Math.Min(preset.PresetItemLevelCap, clampedSlider);
        return new BotGearCeilingResult(
            preset,
            clampedSlider,
            Math.Min(preset.PresetItemLevelFloor, effectiveLevel),
            effectiveLevel,
            preset.MaxWingTierAllowed,
            preset.ExcellentAllowed);
    }
}
