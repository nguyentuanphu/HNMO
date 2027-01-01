// <copyright file="ConfigHelperPresetService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Pure preset catalog, bounds validation, preview, and safe apply helpers for
/// Skill Mana/AG/Buff Duration, Drop-Rate, Chaos Mix, Per-Map Monster Tuning, and Event/Boss Schedule presets
/// (<c>UX-RAW-01</c>, <c>UX-RAW-02</c>, <c>UX-RAW-03</c>).
/// </summary>
public static class ConfigHelperPresetService
{
    /// <summary>Minimum allowed multiplier for skill resource/duration, drop-rate, chaos mix, and monster stat presets.</summary>
    public const double MinMultiplier = 0.10;

    /// <summary>Maximum allowed multiplier for skill resource/duration, drop-rate, chaos mix, and monster stat presets.</summary>
    public const double MaxMultiplier = 5.00;

    /// <summary>Minimum allowed per-skill Mana or Ability (AG) cost.</summary>
    public const int MinManaOrAbility = 0;

    /// <summary>Maximum allowed per-skill Mana or Ability (AG) cost.</summary>
    public const int MaxManaOrAbility = 50000;

    /// <summary>Minimum allowed buff/effect duration in seconds.</summary>
    public const float MinBuffDurationSeconds = 1f;

    /// <summary>Maximum allowed buff/effect duration in seconds.</summary>
    public const float MaxBuffDurationSeconds = 3600f;

    /// <summary>Minimum non-zero drop chance (0.01%).</summary>
    public const double MinDropChance = 0.0001;

    /// <summary>Maximum drop chance (100%).</summary>
    public const double MaxDropChance = 1.0;

    /// <summary>Minimum ground drop duration in seconds.</summary>
    public const int MinDropDurationSeconds = 1;

    /// <summary>Maximum ground drop duration in seconds.</summary>
    public const int MaxDropDurationSeconds = 600;

    /// <summary>Minimum allowed maximum item option level (+4).</summary>
    public const byte MinMaxItemOptionLevel = 1;

    /// <summary>Maximum allowed maximum item option level (+28).</summary>
    public const byte MaxMaxItemOptionLevel = 7;

    /// <summary>Minimum excellent item drop level delta.</summary>
    public const byte MinExcellentDropLevelDelta = 0;

    /// <summary>Maximum excellent item drop level delta.</summary>
    public const byte MaxExcellentDropLevelDelta = 255;

    /// <summary>Minimum allowed Chaos Mix success percentage for non-zero recipes.</summary>
    public const byte MinChaosSuccessPercent = 1;

    /// <summary>Maximum allowed Chaos Mix success percentage.</summary>
    public const byte MaxChaosSuccessPercent = 100;

    /// <summary>Maximum allowed Chaos Mix Zen cost.</summary>
    public const int MaxChaosZenCost = 2_000_000_000;

    /// <summary>Minimum allowed monster combat stat value.</summary>
    public const float MinMonsterStatValue = 1f;

    /// <summary>Maximum allowed monster HP.</summary>
    public const float MaxMonsterHealth = 50_000_000f;

    /// <summary>Maximum allowed monster physical/wizardry base damage.</summary>
    public const float MaxMonsterDamage = 500_000f;

    /// <summary>Maximum allowed monster base defense.</summary>
    public const float MaxMonsterDefense = 500_000f;

    /// <summary>Monster number for Dark Elf (Trainee Soldier) in Balgass Refuge (<c>18.2</c>).</summary>
    public const short DarkElfMonsterNumber = 412;

    /// <summary>Season 9 default respawn interval in minutes for Dark Elf 412 (3 hours = 180 minutes = 10,800 seconds).</summary>
    public const int DarkElfS9DefaultRespawnMinutes = 180;

    /// <summary>Season 9 default respawn delay for Dark Elf 412 (3 hours).</summary>
    public static readonly TimeSpan DarkElfS9DefaultRespawnDelay = TimeSpan.FromHours(3);

    /// <summary>Minimum allowed schedule / respawn interval in minutes (30m).</summary>
    public const int MinScheduleIntervalMinutes = 30;

    /// <summary>Maximum allowed schedule / respawn interval in minutes (12h).</summary>
    public const int MaxScheduleIntervalMinutes = 720;

    /// <summary>
    /// Built-in human-readable interval presets (<c>30m / 1h / 2h / 3h / 6h / 12h</c>) for Event Schedules,
    /// World Bosses, and Dark Elf 412 respawn timers.
    /// </summary>
    public static IReadOnlyList<ScheduleIntervalPresetDefinition> ScheduleIntervalPresets { get; } =
    [
        new("30m", 30, "Every 30m", "Mỗi 30 phút", "High-frequency 30-minute cycle (48x/day).", "Chu kỳ nhanh 30 phút (48 lần/ngày)."),
        new("1h", 60, "Every 1h", "Mỗi 1 giờ", "Hourly schedule (24x/day).", "Mỗi 1 giờ một lần (24 lần/ngày)."),
        new("2h", 120, "Every 2h", "Mỗi 2 giờ", "2-hour cycle (12x/day, Illusion Temple default).", "Chu kỳ 2 giờ (12 lần/ngày, mặc định Đền Ảo Ảnh)."),
        new("3h", 180, "Every 3h (S9 Dark Elf)", "Mỗi 3 giờ (Mặc định Dark Elf S9)", "3-hour cycle (8x/day, Season 9 Dark Elf 412 default).", "Chu kỳ 3 giờ (8 lần/ngày, mặc định Dark Elf 412 Season 9)."),
        new("6h", 360, "Every 6h", "Mỗi 6 giờ", "6-hour cycle (4x/day) for major bosses & events.", "Chu kỳ 6 giờ (4 lần/ngày) cho boss lớn & sự kiện."),
        new("12h", 720, "Every 12h", "Mỗi 12 giờ", "12-hour cycle (2x/day) for endgame world bosses.", "Chu kỳ 12 giờ (2 lần/ngày) cho boss thế giới cuối game."),
    ];

    /// <summary>
    /// Built-in presets for Skill Mana, Ability (AG), and Buff/Cooldown Duration tuning.
    /// </summary>
    public static IReadOnlyList<SkillPresetDefinition> SkillPresets { get; } =
    [
        new(
            Id: "classic-standard",
            NameEn: "Classic Standard",
            NameVi: "Chuẩn Cổ Điển",
            DescriptionEn: "1.00x Mana, 1.00x AG, 1.00x Buff Duration (keeps original values).",
            DescriptionVi: "1.00x Mana, 1.00x Nội lực (AG), 1.00x Thời gian buff (giữ nguyên thông số gốc).",
            Options: new SkillTuningOptions(1.00, 1.00, 1.00)),
        new(
            Id: "pvm-friendly",
            NameEn: "PvM Friendly (Low Mana)",
            NameVi: "Thân Thiện PvM (Ít Hao Mana)",
            DescriptionEn: "0.75x Mana & AG cost, 1.25x Buff Duration for smoother grinding.",
            DescriptionVi: "0.75x tiêu hao Mana & AG, 1.25x thời gian buff giúp train quái mượt hơn.",
            Options: new SkillTuningOptions(0.75, 0.75, 1.25)),
        new(
            Id: "fast-paced",
            NameEn: "Fast-Paced High-Rate",
            NameVi: "Nhịp Độ Nhanh (High-Rate)",
            DescriptionEn: "0.50x Mana & AG cost, 1.50x Buff Duration for high-rate servers.",
            DescriptionVi: "0.50x tiêu hao Mana & AG, 1.50x thời gian buff cho server tốc độ cao.",
            Options: new SkillTuningOptions(0.50, 0.50, 1.50)),
        new(
            Id: "hardcore",
            NameEn: "Hardcore Resource-Tight",
            NameVi: "Khắc Nghiệt (Tốn Tài Nguyên)",
            DescriptionEn: "1.25x Mana & AG cost, 0.85x Buff Duration for tactical resource play.",
            DescriptionVi: "1.25x tiêu hao Mana & AG, 0.85x thời gian buff đòi hỏi quản lý tài nguyên chặt.",
            Options: new SkillTuningOptions(1.25, 1.25, 0.85)),
    ];

    /// <summary>
    /// Built-in presets for Chaos Mix success rates and Zen costs.
    /// </summary>
    public static IReadOnlyList<ChaosMixPresetDefinition> ChaosMixPresets { get; } =
    [
        new(
            Id: "classic-hard",
            NameEn: "Classic / Hard Mix",
            NameVi: "Cổ Điển / Khó Ép",
            DescriptionEn: "0.85x mix chance (cap 75%), 1.25x Zen cost for Chaos Machine.",
            DescriptionVi: "0.85x tỉ lệ ép (trần 75%), 1.25x phí Zen tại Máy Chaos.",
            Options: new ChaosMixTuningOptions(0.85, 1.25, 75, ChaosMixPresetScope.ChaosMachineOnly)),
        new(
            Id: "balanced-standard",
            NameEn: "Balanced Standard",
            NameVi: "Cân Bằng Chuẩn",
            DescriptionEn: "1.00x mix chance (cap 85%), 1.00x Zen cost for Chaos Machine.",
            DescriptionVi: "1.00x tỉ lệ ép (trần 85%), 1.00x phí Zen tại Máy Chaos.",
            Options: new ChaosMixTuningOptions(1.00, 1.00, 85, ChaosMixPresetScope.ChaosMachineOnly)),
        new(
            Id: "friendly-boost",
            NameEn: "Friendly Boost",
            NameVi: "Thân Thiện (Tăng Tỉ Lệ)",
            DescriptionEn: "1.35x mix chance (cap 95%), 0.75x Zen cost for smoother +10..+15 & wings.",
            DescriptionVi: "1.35x tỉ lệ ép (trần 95%), 0.75x phí Zen giúp ép +10..+15 & cánh dễ hơn.",
            Options: new ChaosMixTuningOptions(1.35, 0.75, 95, ChaosMixPresetScope.ChaosMachineOnly)),
        new(
            Id: "high-rate-easy",
            NameEn: "High-Rate Easy Mix",
            NameVi: "High-Rate Dễ Ép",
            DescriptionEn: "2.00x mix chance (cap 100%), 0.50x Zen cost across all crafting NPCs.",
            DescriptionVi: "2.00x tỉ lệ ép (trần 100%), 0.50x phí Zen cho mọi NPC chế tạo.",
            Options: new ChaosMixTuningOptions(2.00, 0.50, 100, ChaosMixPresetScope.All)),
    ];

    /// <summary>
    /// Built-in presets for per-map or map-tier Monster HP, DMG, and DEF tuning.
    /// </summary>
    public static IReadOnlyList<MonsterPresetDefinition> MonsterPresets { get; } =
    [
        new(
            Id: "solo-friendly",
            NameEn: "Solo / Casual Friendly",
            NameVi: "Thân Thiện Solo / Tân Thủ",
            DescriptionEn: "0.75x HP, 0.80x DMG, 0.85x DEF for comfortable solo leveling.",
            DescriptionVi: "0.75x Máu (HP), 0.80x Sát thương, 0.85x Phòng thủ giúp train solo nhẹ nhàng.",
            HealthMultiplier: 0.75,
            DamageMultiplier: 0.80,
            DefenseMultiplier: 0.85),
        new(
            Id: "balanced-vanilla",
            NameEn: "Balanced Vanilla",
            NameVi: "Cân Bằng Chuẩn",
            DescriptionEn: "1.00x HP, 1.00x DMG, 1.00x DEF (keeps current monster balance).",
            DescriptionVi: "1.00x Máu (HP), 1.00x Sát thương, 1.00x Phòng thủ (giữ nguyên cân bằng).",
            HealthMultiplier: 1.00,
            DamageMultiplier: 1.00,
            DefenseMultiplier: 1.00),
        new(
            Id: "party-challenge",
            NameEn: "Party Challenge",
            NameVi: "Thử Thách Tổ Đội",
            DescriptionEn: "1.35x HP, 1.20x DMG, 1.15x DEF to encourage party play.",
            DescriptionVi: "1.35x Máu (HP), 1.20x Sát thương, 1.15x Phòng thủ khuyến khích đi party.",
            HealthMultiplier: 1.35,
            DamageMultiplier: 1.20,
            DefenseMultiplier: 1.15),
        new(
            Id: "hardcore-high-reset",
            NameEn: "Hardcore / High-Reset",
            NameVi: "Khắc Nghiệt / High-Reset",
            DescriptionEn: "2.00x HP, 1.50x DMG, 1.30x DEF for high-stat endgame servers.",
            DescriptionVi: "2.00x Máu (HP), 1.50x Sát thương, 1.30x Phòng thủ cho server chỉ số cao.",
            HealthMultiplier: 2.00,
            DamageMultiplier: 1.50,
            DefenseMultiplier: 1.30),
    ];

    /// <summary>
    /// Built-in presets for Drop-Rate and general ground drop behavior.
    /// </summary>
    public static IReadOnlyList<DropPresetDefinition> DropPresets { get; } =
    [
        new(
            Id: "classic-low",
            NameEn: "Classic Low-Rate",
            NameVi: "Cổ Điển Tỉ Lệ Thấp",
            DescriptionEn: "0.75x drop chance, 45s item / 30s zen ground duration, max +16 Life option.",
            DescriptionVi: "0.75x tỉ lệ rơi, đồ rơi tồn tại 45s / Zen 30s, tối đa dòng Life +16.",
            Options: new DropTuningOptions(0.75, DropPresetScope.All, true, 45, 30, 4, 20)),
        new(
            Id: "balanced-official",
            NameEn: "Balanced Official",
            NameVi: "Cân Bằng Chuẩn",
            DescriptionEn: "1.00x drop chance, 60s item / 45s zen ground duration, max +16 Life option.",
            DescriptionVi: "1.00x tỉ lệ rơi, đồ rơi tồn tại 60s / Zen 45s, tối đa dòng Life +16.",
            Options: new DropTuningOptions(1.00, DropPresetScope.All, true, 60, 45, 4, 25)),
        new(
            Id: "mid-rate-event",
            NameEn: "Mid-Rate Event",
            NameVi: "Mid-Rate Sự Kiện",
            DescriptionEn: "1.50x drop chance, 90s item / 60s zen ground duration, max +28 Life option.",
            DescriptionVi: "1.50x tỉ lệ rơi, đồ rơi tồn tại 90s / Zen 60s, tối đa dòng Life +28.",
            Options: new DropTuningOptions(1.50, DropPresetScope.All, true, 90, 60, 7, 15)),
        new(
            Id: "high-rate-fun",
            NameEn: "High-Rate Fun",
            NameVi: "High-Rate Giải Trí",
            DescriptionEn: "2.50x drop chance, 120s item / 90s zen ground duration, max +28 Life option.",
            DescriptionVi: "2.50x tỉ lệ rơi, đồ rơi tồn tại 120s / Zen 90s, tối đa dòng Life +28.",
            Options: new DropTuningOptions(2.50, DropPresetScope.All, true, 120, 90, 7, 10)),
    ];

    /// <summary>Validates skill tuning multipliers against safe bounds.</summary>
    /// <param name="options">The skill tuning options.</param>
    /// <param name="vi">Whether to format error messages in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateSkillTuning(SkillTuningOptions options, bool vi = false)
    {
        if (!IsValidMultiplier(options.ManaMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Mana phải nằm trong khoảng {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Mana multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.AbilityMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Nội lực (AG) phải nằm trong khoảng {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Ability (AG) multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.BuffDurationMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Thời gian buff phải nằm trong khoảng {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Buff duration multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Validates drop-rate tuning options against safe bounds.</summary>
    /// <param name="options">The drop tuning options.</param>
    /// <param name="vi">Whether to format error messages in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateDropTuning(DropTuningOptions options, bool vi = false)
    {
        if (!IsValidMultiplier(options.DropChanceMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số tỉ lệ rơi phải nằm trong khoảng {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Drop chance multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (options.ApplyGeneralDropSettings)
        {
            if (options.ItemDropDurationSeconds < MinDropDurationSeconds || options.ItemDropDurationSeconds > MaxDropDurationSeconds)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Thời gian tồn tại vật phẩm rơi phải từ {MinDropDurationSeconds} đến {MaxDropDurationSeconds} giây."
                    : $"Item drop duration must be between {MinDropDurationSeconds} and {MaxDropDurationSeconds} seconds.");
            }

            if (options.MoneyDropDurationSeconds < MinDropDurationSeconds || options.MoneyDropDurationSeconds > MaxDropDurationSeconds)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Thời gian tồn tại Zen rơi phải từ {MinDropDurationSeconds} đến {MaxDropDurationSeconds} giây."
                    : $"Money drop duration must be between {MinDropDurationSeconds} and {MaxDropDurationSeconds} seconds.");
            }

            if (options.MaxItemOptionLevel < MinMaxItemOptionLevel || options.MaxItemOptionLevel > MaxMaxItemOptionLevel)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Cấp Option Life tối đa phải từ {MinMaxItemOptionLevel} đến {MaxMaxItemOptionLevel}."
                    : $"Max item option level must be between {MinMaxItemOptionLevel} and {MaxMaxItemOptionLevel}.");
            }
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to <paramref name="skills"/>.</summary>
    /// <param name="skills">The configured skills.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="maxSamples">Maximum sample rows to include.</param>
    /// <returns>The preview summary.</returns>
    public static SkillPresetPreview PreviewSkillTuning(
        IReadOnlyCollection<Skill> skills,
        SkillTuningOptions options,
        int maxSamples = 6)
    {
        var manaCount = 0;
        var abilityCount = 0;
        var durationCount = 0;
        var samples = new List<SkillSampleRow>();

        foreach (var skill in skills.OrderBy(s => s.Number))
        {
            var manaReq = FindConsumeRequirement(skill, Stats.CurrentMana);
            var abilityReq = FindConsumeRequirement(skill, Stats.CurrentAbility);
            var durationVal = skill.SkillType == SkillType.Buff
                ? skill.MagicEffectDef?.Duration?.ConstantValue
                : null;

            if (manaReq is not null)
            {
                manaCount++;
            }

            if (abilityReq is not null)
            {
                abilityCount++;
            }

            if (durationVal is not null)
            {
                durationCount++;
            }

            if (samples.Count < maxSamples && (manaReq is not null || abilityReq is not null || durationVal is not null))
            {
                var beforeMana = manaReq?.MinimumValue;
                var afterMana = beforeMana is > 0 ? ScaleResource(beforeMana.Value, options.ManaMultiplier) : beforeMana;
                var beforeAbility = abilityReq?.MinimumValue;
                var afterAbility = beforeAbility is > 0 ? ScaleResource(beforeAbility.Value, options.AbilityMultiplier) : beforeAbility;
                var beforeDur = durationVal?.Value;
                var afterDur = beforeDur is > 0 ? ScaleDuration(beforeDur.Value, options.BuffDurationMultiplier) : beforeDur;

                samples.Add(new SkillSampleRow(
                    skill.Number,
                    skill.Name.ToString() ?? $"Skill #{skill.Number}",
                    beforeMana,
                    afterMana,
                    beforeAbility,
                    afterAbility,
                    beforeDur,
                    afterDur));
            }
        }

        return new SkillPresetPreview(skills.Count, manaCount, abilityCount, durationCount, samples);
    }

    private static readonly ConditionalWeakTable<object, TrackedInt> BaseIntValues = new();
    private static readonly ConditionalWeakTable<object, TrackedFloat> BaseFloatValues = new();

    private static int GetOrRecordBaseInt(object key, int current)
    {
        var entry = BaseIntValues.GetValue(key, k => new TrackedInt(current));
        if (current != entry.LastWrittenValue)
        {
            entry.BaseValue = current;
        }

        return entry.BaseValue;
    }

    private static void RecordWrittenInt(object key, int written)
    {
        if (BaseIntValues.TryGetValue(key, out var entry))
        {
            entry.LastWrittenValue = written;
        }
    }

    private static float GetOrRecordBaseFloat(object key, float current)
    {
        var entry = BaseFloatValues.GetValue(key, k => new TrackedFloat(current));
        if (MathF.Abs(current - entry.LastWrittenValue) > 0.0001f)
        {
            entry.BaseValue = current;
        }

        return entry.BaseValue;
    }

    private static void RecordWrittenFloat(object key, float written)
    {
        if (BaseFloatValues.TryGetValue(key, out var entry))
        {
            entry.LastWrittenValue = written;
        }
    }

    private sealed class TrackedInt(int value)
    {
        public int BaseValue { get; set; } = value;

        public int LastWrittenValue { get; set; } = value;
    }

    private sealed class TrackedFloat(float value)
    {
        public float BaseValue { get; set; } = value;

        public float LastWrittenValue { get; set; } = value;
    }

    /// <summary>Applies <paramref name="options"/> safely to <paramref name="skills"/>.</summary>
    /// <param name="skills">The configured skills.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static SkillPresetApplyResult ApplySkillTuning(
        IReadOnlyCollection<Skill> skills,
        SkillTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateSkillTuning(options, vi);
        if (!validation.IsValid)
        {
            return new SkillPresetApplyResult(false, validation.ErrorMessage, 0, 0, 0);
        }

        var updatedMana = 0;
        var updatedAbility = 0;
        var updatedDurations = 0;
        var scaledEffects = new HashSet<MagicEffectDefinition>(ReferenceEqualityComparer.Instance);

        foreach (var skill in skills)
        {
            if (FindConsumeRequirement(skill, Stats.CurrentMana) is { MinimumValue: > 0 } manaReq)
            {
                var baseMana = GetOrRecordBaseInt(manaReq, manaReq.MinimumValue);
                manaReq.MinimumValue = ScaleResource(baseMana, options.ManaMultiplier);
                RecordWrittenInt(manaReq, manaReq.MinimumValue);
                updatedMana++;
            }

            if (FindConsumeRequirement(skill, Stats.CurrentAbility) is { MinimumValue: > 0 } abilityReq)
            {
                var baseAbility = GetOrRecordBaseInt(abilityReq, abilityReq.MinimumValue);
                abilityReq.MinimumValue = ScaleResource(baseAbility, options.AbilityMultiplier);
                RecordWrittenInt(abilityReq, abilityReq.MinimumValue);
                updatedAbility++;
            }

            if (skill.SkillType == SkillType.Buff
                && skill.MagicEffectDef is { Duration.ConstantValue: { Value: > 0f } durationVal } effect
                && scaledEffects.Add(effect))
            {
                var baseDuration = GetOrRecordBaseFloat(durationVal, durationVal.Value);
                durationVal.Value = ScaleDuration(baseDuration, options.BuffDurationMultiplier);
                RecordWrittenFloat(durationVal, durationVal.Value);
                updatedDurations++;
            }
        }

        return new SkillPresetApplyResult(true, null, updatedMana, updatedAbility, updatedDurations);
    }

    /// <summary>Validates and updates a single skill's Mana, Ability (AG), and Buff Duration within safe bounds.</summary>
    /// <param name="skill">The skill to update.</param>
    /// <param name="manaCost">Optional new Mana cost.</param>
    /// <param name="abilityCost">Optional new AG cost.</param>
    /// <param name="buffDurationSeconds">Optional new Buff duration in seconds.</param>
    /// <param name="error">Validation error message if update fails.</param>
    /// <param name="vi">Whether to localize error messages to Vietnamese.</param>
    /// <returns><see langword="true"/> if valid and updated; otherwise <see langword="false"/>.</returns>
    public static bool TryUpdateSingleSkill(
        Skill skill,
        int? manaCost,
        int? abilityCost,
        float? buffDurationSeconds,
        out string? error,
        bool vi = false)
    {
        if (manaCost is < MinManaOrAbility or > MaxManaOrAbility)
        {
            error = vi
                ? $"Mana tiêu hao phải từ {MinManaOrAbility} đến {MaxManaOrAbility}."
                : $"Mana cost must be between {MinManaOrAbility} and {MaxManaOrAbility}.";
            return false;
        }

        if (abilityCost is < MinManaOrAbility or > MaxManaOrAbility)
        {
            error = vi
                ? $"Nội lực (AG) tiêu hao phải từ {MinManaOrAbility} đến {MaxManaOrAbility}."
                : $"Ability (AG) cost must be between {MinManaOrAbility} and {MaxManaOrAbility}.";
            return false;
        }

        if (buffDurationSeconds is { } d && (float.IsNaN(d) || float.IsInfinity(d) || d < MinBuffDurationSeconds || d > MaxBuffDurationSeconds))
        {
            error = vi
                ? $"Thời gian buff phải từ {MinBuffDurationSeconds:0} đến {MaxBuffDurationSeconds:0} giây."
                : $"Buff duration must be between {MinBuffDurationSeconds:0} and {MaxBuffDurationSeconds:0} seconds.";
            return false;
        }

        if (manaCost.HasValue && FindConsumeRequirement(skill, Stats.CurrentMana) is { } manaReq)
        {
            manaReq.MinimumValue = manaCost.Value;
        }

        if (abilityCost.HasValue && FindConsumeRequirement(skill, Stats.CurrentAbility) is { } abilityReq)
        {
            abilityReq.MinimumValue = abilityCost.Value;
        }

        if (buffDurationSeconds.HasValue && skill.MagicEffectDef?.Duration?.ConstantValue is { } durationVal)
        {
            durationVal.Value = buffDurationSeconds.Value;
        }

        error = null;
        return true;
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to <paramref name="config"/>.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="options">The drop tuning options.</param>
    /// <param name="maxSamples">Maximum sample rows to include.</param>
    /// <returns>The preview summary.</returns>
    public static DropPresetPreview PreviewDropTuning(
        GameConfiguration config,
        DropTuningOptions options,
        int maxSamples = 6)
    {
        var matching = config.DropItemGroups
            .Where(g => MatchesScope(g, options.Scope))
            .OrderByDescending(g => g.Chance)
            .ToList();

        var clampedCount = 0;
        var samples = new List<DropSampleRow>();

        foreach (var group in matching)
        {
            var rawNext = group.Chance * options.DropChanceMultiplier;
            var next = ClampDropChance(group.Chance, options.DropChanceMultiplier);
            if (group.Chance > 0 && rawNext > MaxDropChance)
            {
                clampedCount++;
            }

            if (samples.Count < maxSamples)
            {
                var desc = group.Description.ToString();
                if (string.IsNullOrWhiteSpace(desc))
                {
                    desc = group.ItemType.ToString();
                }

                samples.Add(new DropSampleRow(desc, group.ItemType, group.Chance, next));
            }
        }

        return new DropPresetPreview(config.DropItemGroups.Count, matching.Count, clampedCount, samples);
    }

    /// <summary>Applies <paramref name="options"/> safely to <paramref name="config"/>.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="options">The drop tuning options.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static DropPresetApplyResult ApplyDropTuning(
        GameConfiguration config,
        DropTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateDropTuning(options, vi);
        if (!validation.IsValid)
        {
            return new DropPresetApplyResult(false, validation.ErrorMessage, 0, false);
        }

        var updatedGroups = 0;
        foreach (var group in config.DropItemGroups)
        {
            if (!MatchesScope(group, options.Scope))
            {
                continue;
            }

            if (group.Chance > 0)
            {
                group.Chance = ClampDropChance(group.Chance, options.DropChanceMultiplier);
                updatedGroups++;
            }
        }

        if (options.ApplyGeneralDropSettings)
        {
            config.ItemDropDuration = TimeSpan.FromSeconds(options.ItemDropDurationSeconds);
            config.MoneyDropDuration = TimeSpan.FromSeconds(options.MoneyDropDurationSeconds);
            config.MaximumItemOptionLevelDrop = options.MaxItemOptionLevel;
            config.ExcellentItemDropLevelDelta = options.ExcellentDropLevelDelta;
        }

        return new DropPresetApplyResult(true, null, updatedGroups, options.ApplyGeneralDropSettings);
    }

    /// <summary>Finds a consume requirement matching <paramref name="targetAttribute"/> by ID or designation.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="targetAttribute">The attribute definition (e.g., <see cref="Stats.CurrentMana"/>).</param>
    /// <returns>The matching requirement, or <see langword="null"/>.</returns>
    public static DataModel.Configuration.Items.AttributeRequirement? FindConsumeRequirement(
        Skill skill,
        AttributeDefinition targetAttribute)
    {
        return skill.ConsumeRequirements?.FirstOrDefault(r =>
            r.Attribute is { } attr
            && (attr.Id == targetAttribute.Id || string.Equals(attr.Designation, targetAttribute.Designation, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsValidMultiplier(double multiplier)
        => !double.IsNaN(multiplier) && !double.IsInfinity(multiplier) && multiplier is >= MinMultiplier and <= MaxMultiplier;

    private static int ScaleResource(int currentValue, double multiplier)
    {
        var scaled = (int)Math.Round(currentValue * multiplier, MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, 1, MaxManaOrAbility);
    }

    private static float ScaleDuration(float currentSeconds, double multiplier)
    {
        var scaled = (float)Math.Round(currentSeconds * multiplier, 1, MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, MinBuffDurationSeconds, MaxBuffDurationSeconds);
    }

    private static double ClampDropChance(double currentChance, double multiplier)
    {
        if (currentChance <= 0)
        {
            return 0;
        }

        return Math.Round(Math.Clamp(currentChance * multiplier, MinDropChance, MaxDropChance), 6);
    }

    private static bool MatchesScope(DropItemGroup group, DropPresetScope scope) => scope switch
    {
        DropPresetScope.All => true,
        DropPresetScope.JewelsOnly => group.ItemType == SpecialItemType.Jewel,
        DropPresetScope.ExcellentAndAncient => group.ItemType is SpecialItemType.Excellent or SpecialItemType.Ancient,
        DropPresetScope.SocketItems => group.ItemType == SpecialItemType.SocketItem,
        DropPresetScope.RegularItems => group.ItemType is SpecialItemType.None or SpecialItemType.RandomItem,
        _ => false,
    };

    /// <summary>Validates Chaos Mix tuning options against safe bounds.</summary>
    /// <param name="options">The Chaos Mix tuning options.</param>
    /// <param name="vi">Whether to format error messages in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateChaosMixTuning(ChaosMixTuningOptions options, bool vi = false)
    {
        if (!IsValidMultiplier(options.SuccessRateMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số tỉ lệ Chaos Mix phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Chaos Mix success multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.ZenCostMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số phí Zen Chaos Mix phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Chaos Mix Zen cost multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (options.MaxSuccessPercentCap < MinChaosSuccessPercent || options.MaxSuccessPercentCap > MaxChaosSuccessPercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Trần tỉ lệ thành công Chaos Mix phải từ {MinChaosSuccessPercent}% đến {MaxChaosSuccessPercent}%."
                : $"Chaos Mix max success cap must be between {MinChaosSuccessPercent}% and {MaxChaosSuccessPercent}%.");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to Chaos Mixes in <paramref name="config"/>.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="options">The Chaos Mix tuning options.</param>
    /// <param name="maxSamples">Maximum sample rows to include.</param>
    /// <returns>The preview summary.</returns>
    public static ChaosMixPresetPreview PreviewChaosMixTuning(
        GameConfiguration config,
        ChaosMixTuningOptions options,
        int maxSamples = 6)
    {
        var allCraftings = EnumerateCraftings(config, ChaosMixPresetScope.All).ToList();
        var matching = EnumerateCraftings(config, options.Scope).ToList();
        var clampedCount = 0;
        var samples = new List<ChaosMixSampleRow>();

        foreach (var (_, crafting, settings) in matching)
        {
            var rawNext = settings.SuccessPercent * options.SuccessRateMultiplier;
            var nextSuccess = ScaleChaosSuccessPercent(settings.SuccessPercent, options.SuccessRateMultiplier, options.MaxSuccessPercentCap);
            var nextMax = settings.MaximumSuccessPercent > 0 ? options.MaxSuccessPercentCap : settings.MaximumSuccessPercent;
            var nextMoney = ScaleChaosZen(settings.Money, options.ZenCostMultiplier);

            if (settings.SuccessPercent > 0 && rawNext >= options.MaxSuccessPercentCap)
            {
                clampedCount++;
            }

            if (samples.Count < maxSamples)
            {
                var name = crafting.Name.ToString();
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = $"Mix #{crafting.Number}";
                }

                samples.Add(new ChaosMixSampleRow(
                    crafting.Number,
                    name,
                    settings.SuccessPercent,
                    nextSuccess,
                    settings.MaximumSuccessPercent,
                    nextMax,
                    settings.Money,
                    nextMoney));
            }
        }

        return new ChaosMixPresetPreview(allCraftings.Count, matching.Count, clampedCount, samples);
    }

    /// <summary>Applies <paramref name="options"/> safely to Chaos Mixes in <paramref name="config"/>.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="options">The Chaos Mix tuning options.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static ChaosMixPresetApplyResult ApplyChaosMixTuning(
        GameConfiguration config,
        ChaosMixTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateChaosMixTuning(options, vi);
        if (!validation.IsValid)
        {
            return new ChaosMixPresetApplyResult(false, validation.ErrorMessage, 0);
        }

        var updated = 0;
        foreach (var (_, _, settings) in EnumerateCraftings(config, options.Scope))
        {
            if (settings.SuccessPercent > 0)
            {
                settings.SuccessPercent = ScaleChaosSuccessPercent(
                    settings.SuccessPercent,
                    options.SuccessRateMultiplier,
                    options.MaxSuccessPercentCap);
            }

            if (settings.MaximumSuccessPercent > 0)
            {
                settings.MaximumSuccessPercent = options.MaxSuccessPercentCap;
            }

            if (settings.Money > 0)
            {
                settings.Money = ScaleChaosZen(settings.Money, options.ZenCostMultiplier);
            }

            updated++;
        }

        return new ChaosMixPresetApplyResult(true, null, updated);
    }

    /// <summary>Validates per-map monster tuning options against safe bounds.</summary>
    /// <param name="config">The game configuration (used to verify <see cref="MonsterTuningOptions.TargetMapNumber"/> when single-map scope is selected).</param>
    /// <param name="options">The monster tuning options.</param>
    /// <param name="vi">Whether to format error messages in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateMonsterTuning(
        GameConfiguration config,
        MonsterTuningOptions options,
        bool vi = false)
    {
        if (!IsValidMultiplier(options.HealthMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Máu (HP) quái phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Monster HP multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.DamageMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Sát thương (DMG) quái phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Monster DMG multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.DefenseMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Phòng thủ (DEF) quái phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Monster DEF multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (options.Scope == MonsterMapScope.SingleMap)
        {
            var hasMap = options.TargetMapNumber.HasValue
                && config.Maps.Any(m => m.Number == options.TargetMapNumber.Value);
            if (!hasMap)
            {
                return PresetValidationResult.Fail(vi
                    ? "Vui lòng chọn một bản đồ hợp lệ."
                    : "Please select a valid target map.");
            }
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to monsters on matching maps.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="options">The monster tuning options.</param>
    /// <param name="maxSamples">Maximum sample rows to include.</param>
    /// <returns>The preview summary.</returns>
    public static MonsterPresetPreview PreviewMonsterTuning(
        GameConfiguration config,
        MonsterTuningOptions options,
        int maxSamples = 6)
    {
        var maps = FindMatchingMaps(config, options);
        var monsters = CollectDistinctMonsters(maps);
        var samples = new List<MonsterSampleRow>();

        foreach (var monster in monsters)
        {
            if (samples.Count >= maxSamples)
            {
                break;
            }

            var hp = FindMonsterAttribute(monster, Stats.MaximumHealth)?.Value;
            var minDmg = FindMonsterAttribute(monster, Stats.MinimumPhysBaseDmg)?.Value;
            var maxDmg = FindMonsterAttribute(monster, Stats.MaximumPhysBaseDmg)?.Value;
            var def = FindMonsterAttribute(monster, Stats.DefenseBase)?.Value;

            if (hp is null && minDmg is null && maxDmg is null && def is null)
            {
                continue;
            }

            samples.Add(new MonsterSampleRow(
                monster.Number,
                monster.Designation.ToString() ?? $"Monster #{monster.Number}",
                hp,
                hp is > 0f ? ScaleMonsterStat(hp.Value, options.HealthMultiplier, MaxMonsterHealth) : hp,
                minDmg,
                minDmg is > 0f ? ScaleMonsterStat(minDmg.Value, options.DamageMultiplier, MaxMonsterDamage) : minDmg,
                maxDmg,
                maxDmg is > 0f ? ScaleMonsterStat(maxDmg.Value, options.DamageMultiplier, MaxMonsterDamage) : maxDmg,
                def,
                def is > 0f ? ScaleMonsterStat(def.Value, options.DefenseMultiplier, MaxMonsterDefense) : def));
        }

        return new MonsterPresetPreview(maps.Count, monsters.Count, samples);
    }

    /// <summary>Applies <paramref name="options"/> safely to distinct monsters on matching maps.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="options">The monster tuning options.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static MonsterPresetApplyResult ApplyMonsterTuning(
        GameConfiguration config,
        MonsterTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateMonsterTuning(config, options, vi);
        if (!validation.IsValid)
        {
            return new MonsterPresetApplyResult(false, validation.ErrorMessage, 0, 0);
        }

        var maps = FindMatchingMaps(config, options);
        var monsters = CollectDistinctMonsters(maps);
        var updatedMonsters = 0;

        foreach (var monster in monsters)
        {
            var touched = false;
            if (FindMonsterAttribute(monster, Stats.MaximumHealth) is { Value: > 0f } hpAttr)
            {
                var baseHp = GetOrRecordBaseFloat(hpAttr, hpAttr.Value);
                hpAttr.Value = ScaleMonsterStat(baseHp, options.HealthMultiplier, MaxMonsterHealth);
                RecordWrittenFloat(hpAttr, hpAttr.Value);
                touched = true;
            }

            if (FindMonsterAttribute(monster, Stats.MinimumPhysBaseDmg) is { Value: > 0f } minDmgAttr)
            {
                var baseMin = GetOrRecordBaseFloat(minDmgAttr, minDmgAttr.Value);
                minDmgAttr.Value = ScaleMonsterStat(baseMin, options.DamageMultiplier, MaxMonsterDamage);
                RecordWrittenFloat(minDmgAttr, minDmgAttr.Value);
                touched = true;
            }

            if (FindMonsterAttribute(monster, Stats.MaximumPhysBaseDmg) is { Value: > 0f } maxDmgAttr)
            {
                var baseMax = GetOrRecordBaseFloat(maxDmgAttr, maxDmgAttr.Value);
                maxDmgAttr.Value = ScaleMonsterStat(baseMax, options.DamageMultiplier, MaxMonsterDamage);
                RecordWrittenFloat(maxDmgAttr, maxDmgAttr.Value);
                touched = true;
            }

            if (FindMonsterAttribute(monster, Stats.DefenseBase) is { Value: > 0f } defAttr)
            {
                var baseDef = GetOrRecordBaseFloat(defAttr, defAttr.Value);
                defAttr.Value = ScaleMonsterStat(baseDef, options.DefenseMultiplier, MaxMonsterDefense);
                RecordWrittenFloat(defAttr, defAttr.Value);
                touched = true;
            }

            if (touched)
            {
                updatedMonsters++;
            }
        }

        return new MonsterPresetApplyResult(true, null, maps.Count, updatedMonsters);
    }

    /// <summary>Classifies a map into a tier based on average spawned monster level or map number.</summary>
    /// <param name="map">The game map definition.</param>
    /// <returns>The classified tier.</returns>
    public static MonsterMapScope ClassifyMapTier(GameMapDefinition map)
    {
        var levels = map.MonsterSpawns
            .Select(s => s.MonsterDefinition)
            .Where(m => m is { ObjectKind: NpcObjectKind.Monster })
            .Distinct()
            .Select(m => FindMonsterAttribute(m!, Stats.Level)?.Value)
            .Where(v => v.HasValue && v.Value > 0)
            .Select(v => v!.Value)
            .ToList();

        if (levels.Count > 0)
        {
            var avg = levels.Average();
            if (avg <= 35f)
            {
                return MonsterMapScope.StarterMaps;
            }

            return avg <= 80f ? MonsterMapScope.MidTierMaps : MonsterMapScope.EndgameMaps;
        }

        return map.Number switch
        {
            0 or 2 or 3 or 51 or 79 => MonsterMapScope.StarterMaps,
            1 or 4 or 7 or 8 => MonsterMapScope.MidTierMaps,
            _ => MonsterMapScope.EndgameMaps,
        };
    }

    private static IEnumerable<(MonsterDefinition Npc, ItemCrafting Crafting, SimpleCraftingSettings Settings)> EnumerateCraftings(
        GameConfiguration config,
        ChaosMixPresetScope scope)
    {
        foreach (var npc in config.Monsters.OrderBy(m => m.Number))
        {
            if (scope == ChaosMixPresetScope.ChaosMachineOnly && npc.NpcWindow != NpcWindow.ChaosMachine)
            {
                continue;
            }

            if (npc.ItemCraftings is null)
            {
                continue;
            }

            foreach (var crafting in npc.ItemCraftings.OrderBy(c => c.Number))
            {
                if (crafting.SimpleCraftingSettings is { } settings)
                {
                    yield return (npc, crafting, settings);
                }
            }
        }
    }

    private static byte ScaleChaosSuccessPercent(byte current, double multiplier, byte cap)
    {
        if (current == 0)
        {
            return 0;
        }

        var scaled = (int)Math.Round(current * multiplier, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(scaled, MinChaosSuccessPercent, cap);
    }

    private static int ScaleChaosZen(int current, double multiplier)
    {
        if (current <= 0)
        {
            return 0;
        }

        var scaled = (long)Math.Round(current * multiplier, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(scaled, 0L, MaxChaosZenCost);
    }

    private static List<GameMapDefinition> FindMatchingMaps(GameConfiguration config, MonsterTuningOptions options)
    {
        return config.Maps
            .Where(m => options.Scope switch
            {
                MonsterMapScope.AllMaps => true,
                MonsterMapScope.SingleMap => options.TargetMapNumber.HasValue && m.Number == options.TargetMapNumber.Value,
                MonsterMapScope.StarterMaps => ClassifyMapTier(m) == MonsterMapScope.StarterMaps,
                MonsterMapScope.MidTierMaps => ClassifyMapTier(m) == MonsterMapScope.MidTierMaps,
                MonsterMapScope.EndgameMaps => ClassifyMapTier(m) == MonsterMapScope.EndgameMaps,
                _ => false,
            })
            .OrderBy(m => m.Number)
            .ToList();
    }

    private static List<MonsterDefinition> CollectDistinctMonsters(IEnumerable<GameMapDefinition> maps)
    {
        return maps
            .SelectMany(m => m.MonsterSpawns ?? [])
            .Select(s => s.MonsterDefinition)
            .Where(m => m is { ObjectKind: NpcObjectKind.Monster })
            .Cast<MonsterDefinition>()
            .Distinct()
            .OrderBy(m => m.Number)
            .ToList();
    }

    private static MonsterAttribute? FindMonsterAttribute(MonsterDefinition monster, AttributeDefinition targetAttribute)
    {
        return monster.Attributes?.FirstOrDefault(a =>
            a.AttributeDefinition is { } def
            && (def.Id == targetAttribute.Id || string.Equals(def.Designation, targetAttribute.Designation, StringComparison.OrdinalIgnoreCase)));
    }

    private static float ScaleMonsterStat(float currentValue, double multiplier, float maxCap)
    {
        var scaled = (float)Math.Round(currentValue * multiplier, MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, MinMonsterStatValue, maxCap);
    }

    /// <summary>Skill tuning multipliers.</summary>
    public sealed record SkillTuningOptions(
        double ManaMultiplier,
        double AbilityMultiplier,
        double BuffDurationMultiplier);

    /// <summary>Named skill tuning preset.</summary>
    public sealed record SkillPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        SkillTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Drop-rate preset scope filter.</summary>
    public enum DropPresetScope
    {
        /// <summary>All drop item groups.</summary>
        All = 0,

        /// <summary>Jewel drop groups only.</summary>
        JewelsOnly = 1,

        /// <summary>Excellent and Ancient drop groups.</summary>
        ExcellentAndAncient = 2,

        /// <summary>Socket item drop groups.</summary>
        SocketItems = 3,

        /// <summary>Regular and random item drop groups.</summary>
        RegularItems = 4,
    }

    /// <summary>Drop-rate tuning options.</summary>
    public sealed record DropTuningOptions(
        double DropChanceMultiplier,
        DropPresetScope Scope,
        bool ApplyGeneralDropSettings,
        int ItemDropDurationSeconds,
        int MoneyDropDurationSeconds,
        byte MaxItemOptionLevel,
        byte ExcellentDropLevelDelta);

    /// <summary>Named drop-rate tuning preset.</summary>
    public sealed record DropPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        DropTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Validation result.</summary>
    public sealed record PresetValidationResult(bool IsValid, string? ErrorMessage)
    {
        /// <summary>Valid result.</summary>
        public static PresetValidationResult Ok() => new(true, null);

        /// <summary>Failed result.</summary>
        public static PresetValidationResult Fail(string error) => new(false, error);
    }

    /// <summary>Sample skill row in a non-mutating preview.</summary>
    public sealed record SkillSampleRow(
        short Number,
        string Name,
        int? BeforeMana,
        int? AfterMana,
        int? BeforeAbility,
        int? AfterAbility,
        float? BeforeDurationSeconds,
        float? AfterDurationSeconds);

    /// <summary>Non-mutating skill preset preview.</summary>
    public sealed record SkillPresetPreview(
        int TotalSkills,
        int SkillsWithMana,
        int SkillsWithAbility,
        int SkillsWithBuffDuration,
        IReadOnlyList<SkillSampleRow> Samples);

    /// <summary>Result of applying a skill preset.</summary>
    public sealed record SkillPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedManaCount,
        int UpdatedAbilityCount,
        int UpdatedDurationCount);

    /// <summary>Sample drop group row in a non-mutating preview.</summary>
    public sealed record DropSampleRow(
        string Description,
        SpecialItemType ItemType,
        double BeforeChance,
        double AfterChance);

    /// <summary>Non-mutating drop preset preview.</summary>
    public sealed record DropPresetPreview(
        int TotalGroups,
        int MatchingGroups,
        int ClampedAtMaxCount,
        IReadOnlyList<DropSampleRow> Samples);

    /// <summary>Result of applying a drop preset.</summary>
    public sealed record DropPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedGroupsCount,
        bool UpdatedGeneralSettings);

    /// <summary>Chaos Mix preset scope filter.</summary>
    public enum ChaosMixPresetScope
    {
        /// <summary>All crafting NPCs.</summary>
        All = 0,

        /// <summary>Chaos Machine NPC recipes only.</summary>
        ChaosMachineOnly = 1,
    }

    /// <summary>Chaos Mix tuning options.</summary>
    public sealed record ChaosMixTuningOptions(
        double SuccessRateMultiplier,
        double ZenCostMultiplier,
        byte MaxSuccessPercentCap,
        ChaosMixPresetScope Scope);

    /// <summary>Named Chaos Mix tuning preset.</summary>
    public sealed record ChaosMixPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        ChaosMixTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Sample Chaos Mix row in a non-mutating preview.</summary>
    public sealed record ChaosMixSampleRow(
        short Number,
        string Name,
        byte BeforeSuccessPercent,
        byte AfterSuccessPercent,
        byte BeforeMaxPercent,
        byte AfterMaxPercent,
        int BeforeMoney,
        int AfterMoney);

    /// <summary>Non-mutating Chaos Mix preset preview.</summary>
    public sealed record ChaosMixPresetPreview(
        int TotalCraftings,
        int MatchingCraftings,
        int ClampedAtCapCount,
        IReadOnlyList<ChaosMixSampleRow> Samples);

    /// <summary>Result of applying a Chaos Mix preset.</summary>
    public sealed record ChaosMixPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedCraftingsCount);

    /// <summary>Map selection scope for monster stat tuning.</summary>
    public enum MonsterMapScope
    {
        /// <summary>Single selected map.</summary>
        SingleMap = 0,

        /// <summary>Starter maps (avg monster level &lt;= 35).</summary>
        StarterMaps = 1,

        /// <summary>Mid-tier maps (avg monster level 36-80).</summary>
        MidTierMaps = 2,

        /// <summary>Endgame and event maps (avg monster level &gt; 80).</summary>
        EndgameMaps = 3,

        /// <summary>All maps.</summary>
        AllMaps = 4,
    }

    /// <summary>Per-map monster stat tuning options.</summary>
    public sealed record MonsterTuningOptions(
        MonsterMapScope Scope,
        short? TargetMapNumber,
        double HealthMultiplier,
        double DamageMultiplier,
        double DefenseMultiplier);

    /// <summary>Named monster stat tuning preset.</summary>
    public sealed record MonsterPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        double HealthMultiplier,
        double DamageMultiplier,
        double DefenseMultiplier)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Sample monster row in a non-mutating preview.</summary>
    public sealed record MonsterSampleRow(
        short Number,
        string Name,
        float? BeforeHealth,
        float? AfterHealth,
        float? BeforeMinDamage,
        float? AfterMinDamage,
        float? BeforeMaxDamage,
        float? AfterMaxDamage,
        float? BeforeDefense,
        float? AfterDefense);

    /// <summary>Non-mutating monster preset preview.</summary>
    public sealed record MonsterPresetPreview(
        int MatchingMapsCount,
        int DistinctMonstersCount,
        IReadOnlyList<MonsterSampleRow> Samples);

    /// <summary>Result of applying a monster preset.</summary>
    public sealed record MonsterPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedMapsCount,
        int UpdatedMonstersCount);

    /// <summary>Validates event schedule / boss respawn tuning options against safe bounds.</summary>
    /// <param name="options">The schedule tuning options.</param>
    /// <param name="vi">Whether to format error messages in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateScheduleTuning(ScheduleTuningOptions options, bool vi = false)
    {
        if (options.IntervalMinutes < MinScheduleIntervalMinutes || options.IntervalMinutes > MaxScheduleIntervalMinutes)
        {
            return PresetValidationResult.Fail(vi
                ? $"Chu kỳ lịch sự kiện / hồi sinh boss phải từ {MinScheduleIntervalMinutes} đến {MaxScheduleIntervalMinutes} phút (30m – 12h)."
                : $"Schedule / respawn interval must be between {MinScheduleIntervalMinutes} and {MaxScheduleIntervalMinutes} minutes (30m – 12h).");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>
    /// Computes the next <paramref name="count"/> trigger times deterministically from <paramref name="now"/>.
    /// </summary>
    /// <param name="target">The target event or boss kind.</param>
    /// <param name="intervalMinutes">The interval in minutes.</param>
    /// <param name="startTime">The daily anchor time for scheduled events and world bosses.</param>
    /// <param name="now">The deterministic reference clock.</param>
    /// <param name="timeZone">Optional schedule time zone (defaults to UTC).</param>
    /// <param name="count">Number of upcoming trigger times to return (default 3).</param>
    /// <returns>The next trigger times in chronological order.</returns>
    public static IReadOnlyList<DateTimeOffset> ComputeNextTriggerTimes(
        ScheduleTargetKind target,
        int intervalMinutes,
        TimeOnly startTime,
        DateTimeOffset now,
        TimeZoneInfo? timeZone = null,
        int count = 3)
    {
        if (intervalMinutes < MinScheduleIntervalMinutes || intervalMinutes > MaxScheduleIntervalMinutes || count <= 0)
        {
            return [];
        }

        var zone = timeZone ?? TimeZoneInfo.Utc;
        if (target == ScheduleTargetKind.DarkElf412)
        {
            var respawns = new List<DateTimeOffset>(count);
            for (var i = 1; i <= count; i++)
            {
                var nextUtc = now.AddMinutes(intervalMinutes * i);
                respawns.Add(TimeZoneInfo.ConvertTime(nextUtc, zone));
            }

            return respawns;
        }

        var dailyTimes = GenerateScheduleTimes(intervalMinutes, startTime);
        if (dailyTimes.Count == 0)
        {
            return [];
        }

        var results = new List<DateTimeOffset>(count);
        var nowInZone = TimeZoneInfo.ConvertTime(now, zone);
        var startDay = DateOnly.FromDateTime(nowInZone.DateTime);

        for (var dayOffset = 0; dayOffset <= 7 && results.Count < count; dayOffset++)
        {
            var day = startDay.AddDays(dayOffset);
            foreach (var time in dailyTimes)
            {
                var utc = WorldBossSchedule.ToUtc(day, time, zone);
                var dto = new DateTimeOffset(utc, TimeSpan.Zero);
                if (dto > now)
                {
                    results.Add(TimeZoneInfo.ConvertTime(dto, zone));
                    if (results.Count >= count)
                    {
                        break;
                    }
                }
            }
        }

        return results;
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to events, world bosses, and Dark Elf 412.</summary>
    /// <param name="state">The current event/boss schedule state.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="now">Deterministic clock for computing next 3 trigger times.</param>
    /// <param name="timeZone">Optional time zone (defaults to UTC).</param>
    /// <param name="vi">Whether to localize labels in Vietnamese.</param>
    /// <returns>The non-mutating preview.</returns>
    public static SchedulePresetPreview PreviewScheduleTuning(
        EventBossScheduleState state,
        ScheduleTuningOptions options,
        DateTimeOffset now,
        TimeZoneInfo? timeZone = null,
        bool vi = false)
    {
        var rows = new List<SchedulePreviewRow>();
        var valid = ValidateScheduleTuning(options, vi).IsValid;

        void AddMiniGame(ScheduleTargetKind kind, string nameEn, string nameVi, PeriodicTaskConfiguration? cfg)
        {
            if (cfg is null || !MatchesScheduleTarget(options.Target, kind))
            {
                return;
            }

            var currentLabel = DescribeTimetable(cfg.Timetable, vi);
            var nextLabel = valid ? FormatIntervalLabel(options.IntervalMinutes, vi) : currentLabel;
            var triggers = valid
                ? ComputeNextTriggerTimes(kind, options.IntervalMinutes, options.StartTime, now, timeZone)
                : ComputeNextTriggerTimesFromTimetable(cfg.Timetable, now, timeZone);
            rows.Add(new SchedulePreviewRow(kind.ToString(), vi ? nameVi : nameEn, currentLabel, nextLabel, triggers));
        }

        AddMiniGame(ScheduleTargetKind.BloodCastle, "Blood Castle", "Huyết Lâu (Blood Castle)", state.BloodCastle);
        AddMiniGame(ScheduleTargetKind.DevilSquare, "Devil Square", "Quảng Trường Quỷ (Devil Square)", state.DevilSquare);
        AddMiniGame(ScheduleTargetKind.ChaosCastle, "Chaos Castle", "Hỗn Nguyên Lâu (Chaos Castle)", state.ChaosCastle);
        AddMiniGame(ScheduleTargetKind.IllusionTemple, "Illusion Temple", "Đền Ảo Ảnh (Illusion Temple)", state.IllusionTemple);

        if (state.WorldBosses is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.WorldBosses))
        {
            foreach (var boss in state.WorldBosses.Bosses.OrderBy(b => b.Id, StringComparer.Ordinal))
            {
                var currentLabel = DescribeWorldBossSchedule(boss, vi);
                var nextLabel = valid ? FormatIntervalLabel(options.IntervalMinutes, vi) : currentLabel;
                var triggers = valid
                    ? ComputeNextTriggerTimes(ScheduleTargetKind.WorldBosses, options.IntervalMinutes, options.StartTime, now, timeZone)
                    : ComputeNextWorldBossTriggerTimes(boss, now, timeZone);
                var bossName = vi && !string.IsNullOrWhiteSpace(boss.NameVi) ? boss.NameVi : boss.NameEn;
                rows.Add(new SchedulePreviewRow($"world-boss:{boss.Id}", bossName, currentLabel, nextLabel, triggers));
            }
        }

        if (state.DarkElf412 is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.DarkElf412))
        {
            var currentMinutes = Math.Max(0, (int)Math.Round(state.DarkElf412.RespawnDelay.TotalMinutes));
            var currentLabel = FormatMinutesLabel(currentMinutes, state.DarkElf412.RespawnDelay, vi);
            var nextLabel = valid ? FormatIntervalLabel(options.IntervalMinutes, vi) : currentLabel;
            var effectiveMinutes = valid ? options.IntervalMinutes : Math.Clamp(currentMinutes, MinScheduleIntervalMinutes, MaxScheduleIntervalMinutes);
            var triggers = ComputeNextTriggerTimes(ScheduleTargetKind.DarkElf412, effectiveMinutes, options.StartTime, now, timeZone);
            rows.Add(new SchedulePreviewRow(
                "dark-elf-412",
                vi ? "Dark Elf 412 (Mặc định S9 3h)" : "Dark Elf 412 (S9 3h Default)",
                currentLabel,
                nextLabel,
                triggers));
        }

        return new SchedulePresetPreview(rows.Count, rows);
    }

    /// <summary>Captures a rollback snapshot of all current event schedules, world boss schedules, and Dark Elf 412 respawn delay.</summary>
    /// <param name="state">The current schedule state.</param>
    /// <returns>The snapshot.</returns>
    public static ScheduleRollbackSnapshot CaptureScheduleSnapshot(EventBossScheduleState state)
    {
        var bosses = state.WorldBosses?.Bosses
            .Select(b => new WorldBossScheduleSnapshot(b.Id, b.ScheduleKind, b.EveryHours, b.StartTime, b.FixedTimes))
            .ToList() ?? [];

        return new ScheduleRollbackSnapshot(
            state.BloodCastle?.Timetable.ToList(),
            state.DevilSquare?.Timetable.ToList(),
            state.ChaosCastle?.Timetable.ToList(),
            state.IllusionTemple?.Timetable.ToList(),
            bosses,
            state.DarkElf412?.RespawnDelay);
    }

    /// <summary>Restores a previously captured <see cref="ScheduleRollbackSnapshot"/>.</summary>
    /// <param name="state">The schedule state to restore.</param>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <returns>The number of entries restored.</returns>
    public static int RollbackScheduleSnapshot(EventBossScheduleState state, ScheduleRollbackSnapshot snapshot)
    {
        var restored = 0;
        if (state.BloodCastle is not null && snapshot.BloodCastleTimetable is not null)
        {
            ReplaceTimetable(state.BloodCastle, snapshot.BloodCastleTimetable);
            restored++;
        }

        if (state.DevilSquare is not null && snapshot.DevilSquareTimetable is not null)
        {
            ReplaceTimetable(state.DevilSquare, snapshot.DevilSquareTimetable);
            restored++;
        }

        if (state.ChaosCastle is not null && snapshot.ChaosCastleTimetable is not null)
        {
            ReplaceTimetable(state.ChaosCastle, snapshot.ChaosCastleTimetable);
            restored++;
        }

        if (state.IllusionTemple is not null && snapshot.IllusionTempleTimetable is not null)
        {
            ReplaceTimetable(state.IllusionTemple, snapshot.IllusionTempleTimetable);
            restored++;
        }

        if (state.WorldBosses is not null)
        {
            var byId = snapshot.WorldBosses.ToDictionary(b => b.Id, StringComparer.Ordinal);
            foreach (var boss in state.WorldBosses.Bosses)
            {
                if (byId.TryGetValue(boss.Id, out var prev))
                {
                    boss.ScheduleKind = prev.ScheduleKind;
                    boss.EveryHours = prev.EveryHours;
                    boss.StartTime = prev.StartTime;
                    boss.FixedTimes = prev.FixedTimes;
                    restored++;
                }
            }
        }

        if (state.DarkElf412 is not null && snapshot.DarkElfRespawnDelay.HasValue)
        {
            state.DarkElf412.RespawnDelay = snapshot.DarkElfRespawnDelay.Value;
            restored++;
        }

        return restored;
    }

    /// <summary>Applies <paramref name="options"/> safely to matching event schedules, world bosses, and/or Dark Elf 412.</summary>
    /// <param name="state">The schedule state to mutate.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="vi">Whether to localize validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static SchedulePresetApplyResult ApplyScheduleTuning(
        EventBossScheduleState state,
        ScheduleTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateScheduleTuning(options, vi);
        if (!validation.IsValid)
        {
            return new SchedulePresetApplyResult(false, validation.ErrorMessage, 0, null);
        }

        var snapshot = CaptureScheduleSnapshot(state);
        var updated = 0;
        var times = GenerateScheduleTimes(options.IntervalMinutes, options.StartTime);

        if (state.BloodCastle is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.BloodCastle))
        {
            ReplaceTimetable(state.BloodCastle, times);
            updated++;
        }

        if (state.DevilSquare is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.DevilSquare))
        {
            ReplaceTimetable(state.DevilSquare, times);
            updated++;
        }

        if (state.ChaosCastle is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.ChaosCastle))
        {
            ReplaceTimetable(state.ChaosCastle, times);
            updated++;
        }

        if (state.IllusionTemple is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.IllusionTemple))
        {
            ReplaceTimetable(state.IllusionTemple, times);
            updated++;
        }

        if (state.WorldBosses is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.WorldBosses))
        {
            var startText = options.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture);
            foreach (var boss in state.WorldBosses.Bosses)
            {
                if (options.IntervalMinutes % 60 == 0)
                {
                    boss.ScheduleKind = WorldBossScheduleKind.EveryHours;
                    boss.EveryHours = Math.Clamp(options.IntervalMinutes / 60, 1, 24);
                    boss.StartTime = startText;
                }
                else
                {
                    boss.ScheduleKind = WorldBossScheduleKind.FixedTimes;
                    boss.FixedTimes = WorldBossSchedule.FormatTimes(times);
                }

                updated++;
            }
        }

        if (state.DarkElf412 is not null && MatchesScheduleTarget(options.Target, ScheduleTargetKind.DarkElf412))
        {
            state.DarkElf412.RespawnDelay = TimeSpan.FromMinutes(options.IntervalMinutes);
            updated++;
        }

        return new SchedulePresetApplyResult(true, null, updated, snapshot);
    }

    /// <summary>
    /// Resets event schedules, world boss schedules, and Dark Elf 412 (<c>3h</c> S9 default) back to Season 9 defaults.
    /// </summary>
    /// <param name="state">The schedule state to reset.</param>
    /// <param name="target">Target scope to reset (defaults to all).</param>
    /// <returns>The apply result containing a rollback snapshot.</returns>
    public static SchedulePresetApplyResult ResetScheduleToDefaults(
        EventBossScheduleState state,
        ScheduleTargetKind target = ScheduleTargetKind.AllEventsAndBosses)
    {
        var snapshot = CaptureScheduleSnapshot(state);
        var updated = 0;

        if (state.BloodCastle is not null && MatchesScheduleTarget(target, ScheduleTargetKind.BloodCastle))
        {
            ReplaceTimetable(state.BloodCastle, BloodCastleStartConfiguration.Default.Timetable);
            updated++;
        }

        if (state.DevilSquare is not null && MatchesScheduleTarget(target, ScheduleTargetKind.DevilSquare))
        {
            ReplaceTimetable(state.DevilSquare, DevilSquareStartConfiguration.Default.Timetable);
            updated++;
        }

        if (state.ChaosCastle is not null && MatchesScheduleTarget(target, ScheduleTargetKind.ChaosCastle))
        {
            ReplaceTimetable(state.ChaosCastle, ChaosCastleStartConfiguration.Default.Timetable);
            updated++;
        }

        if (state.IllusionTemple is not null && MatchesScheduleTarget(target, ScheduleTargetKind.IllusionTemple))
        {
            ReplaceTimetable(state.IllusionTemple, IllusionTempleStartConfiguration.Default.Timetable);
            updated++;
        }

        if (state.WorldBosses is not null && MatchesScheduleTarget(target, ScheduleTargetKind.WorldBosses))
        {
            var defaultBosses = WorldBossesConfiguration.CreateDefaultBosses().ToDictionary(b => b.Id, StringComparer.Ordinal);
            foreach (var boss in state.WorldBosses.Bosses)
            {
                if (defaultBosses.TryGetValue(boss.Id, out var def))
                {
                    boss.ScheduleKind = def.ScheduleKind;
                    boss.EveryHours = def.EveryHours;
                    boss.StartTime = def.StartTime;
                    boss.FixedTimes = def.FixedTimes;
                }
                else
                {
                    boss.ScheduleKind = WorldBossScheduleKind.EveryHours;
                    boss.EveryHours = 4;
                    boss.StartTime = "00:00";
                }

                updated++;
            }
        }

        if (state.DarkElf412 is not null && MatchesScheduleTarget(target, ScheduleTargetKind.DarkElf412))
        {
            state.DarkElf412.RespawnDelay = DarkElfS9DefaultRespawnDelay;
            updated++;
        }

        return new SchedulePresetApplyResult(true, null, updated, snapshot);
    }

    private static bool MatchesScheduleTarget(ScheduleTargetKind selected, ScheduleTargetKind entry)
        => selected == ScheduleTargetKind.AllEventsAndBosses || selected == entry;

    private static List<TimeOnly> GenerateScheduleTimes(int intervalMinutes, TimeOnly startTime)
    {
        var anchorMinutes = (startTime.Hour * 60) + startTime.Minute;
        var offsetMinutes = anchorMinutes % intervalMinutes;
        var times = new List<TimeOnly>();
        for (var minute = offsetMinutes; minute < 24 * 60; minute += intervalMinutes)
        {
            times.Add(new TimeOnly(minute / 60, minute % 60));
        }

        return times;
    }

    private static void ReplaceTimetable(PeriodicTaskConfiguration cfg, IEnumerable<TimeOnly> times)
    {
        cfg.Timetable.Clear();
        foreach (var time in times)
        {
            cfg.Timetable.Add(time);
        }
    }

    private static IReadOnlyList<DateTimeOffset> ComputeNextTriggerTimesFromTimetable(
        IList<TimeOnly> timetable,
        DateTimeOffset now,
        TimeZoneInfo? timeZone,
        int count = 3)
    {
        if (timetable.Count == 0)
        {
            return [];
        }

        var zone = timeZone ?? TimeZoneInfo.Utc;
        var nowInZone = TimeZoneInfo.ConvertTime(now, zone);
        var startDay = DateOnly.FromDateTime(nowInZone.DateTime);
        var ordered = timetable.Distinct().OrderBy(t => t).ToList();
        var results = new List<DateTimeOffset>(count);

        for (var dayOffset = 0; dayOffset <= 7 && results.Count < count; dayOffset++)
        {
            var day = startDay.AddDays(dayOffset);
            foreach (var time in ordered)
            {
                var utc = WorldBossSchedule.ToUtc(day, time, zone);
                var dto = new DateTimeOffset(utc, TimeSpan.Zero);
                if (dto > now)
                {
                    results.Add(TimeZoneInfo.ConvertTime(dto, zone));
                    if (results.Count >= count)
                    {
                        break;
                    }
                }
            }
        }

        return results;
    }

    private static IReadOnlyList<DateTimeOffset> ComputeNextWorldBossTriggerTimes(
        WorldBossDefinition boss,
        DateTimeOffset now,
        TimeZoneInfo? timeZone,
        int count = 3)
    {
        var zone = timeZone ?? TimeZoneInfo.Utc;
        var results = new List<DateTimeOffset>(count);
        var cursorUtc = now.UtcDateTime;
        for (var i = 0; i < count; i++)
        {
            var nextUtc = WorldBossSchedule.Next(boss, zone, cursorUtc);
            if (!nextUtc.HasValue)
            {
                break;
            }

            var dto = new DateTimeOffset(DateTime.SpecifyKind(nextUtc.Value, DateTimeKind.Utc), TimeSpan.Zero);
            results.Add(TimeZoneInfo.ConvertTime(dto, zone));
            cursorUtc = nextUtc.Value;
        }

        return results;
    }

    private static string DescribeTimetable(IList<TimeOnly> timetable, bool vi)
    {
        if (timetable.Count == 0)
        {
            return vi ? "Chưa đặt lịch" : "Unscheduled";
        }

        return vi ? $"{timetable.Count} lần/ngày" : $"{timetable.Count}x/day";
    }

    private static string DescribeWorldBossSchedule(WorldBossDefinition boss, bool vi)
    {
        if (boss.ScheduleKind == WorldBossScheduleKind.EveryHours)
        {
            return vi ? $"Mỗi {boss.EveryHours}h (từ {boss.StartTime})" : $"Every {boss.EveryHours}h (from {boss.StartTime})";
        }

        var count = WorldBossSchedule.TryParseTimes(boss.FixedTimes, out var times) ? times.Count : 0;
        return vi ? $"{count} mốc cố định/ngày" : $"{count} fixed times/day";
    }

    private static string FormatIntervalLabel(int intervalMinutes, bool vi)
    {
        if (intervalMinutes % 60 == 0)
        {
            var hours = intervalMinutes / 60;
            return vi ? $"Mỗi {hours} giờ" : $"Every {hours}h";
        }

        return vi ? $"Mỗi {intervalMinutes} phút" : $"Every {intervalMinutes}m";
    }

    private static string FormatMinutesLabel(int minutes, TimeSpan raw, bool vi)
    {
        if (raw.TotalSeconds < 60)
        {
            var sec = (int)Math.Round(raw.TotalSeconds);
            return vi ? $"{sec} giây" : $"{sec}s";
        }

        return FormatIntervalLabel(minutes, vi);
    }

    /// <summary>Target selector for Event Schedule, World Boss, and Dark Elf 412 tuning.</summary>
    public enum ScheduleTargetKind
    {
        /// <summary>All events, world bosses, and Dark Elf 412.</summary>
        AllEventsAndBosses = 0,

        /// <summary>Blood Castle schedule.</summary>
        BloodCastle = 1,

        /// <summary>Devil Square schedule.</summary>
        DevilSquare = 2,

        /// <summary>Chaos Castle schedule.</summary>
        ChaosCastle = 3,

        /// <summary>Illusion Temple schedule.</summary>
        IllusionTemple = 4,

        /// <summary>World Bosses spawn schedules.</summary>
        WorldBosses = 5,

        /// <summary>Dark Elf 412 respawn timer (Season 9 3h default).</summary>
        DarkElf412 = 6,
    }

    /// <summary>Named human-readable interval preset (<c>30m / 1h / 2h / 3h / 6h / 12h</c>).</summary>
    public sealed record ScheduleIntervalPresetDefinition(
        string Id,
        int IntervalMinutes,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Schedule / boss respawn tuning options.</summary>
    public sealed record ScheduleTuningOptions(
        ScheduleTargetKind Target,
        int IntervalMinutes,
        TimeOnly StartTime);

    /// <summary>Mutable container of event, world boss, and Dark Elf 412 configurations.</summary>
    public sealed class EventBossScheduleState
    {
        /// <summary>Gets or sets the Blood Castle configuration.</summary>
        public BloodCastleStartConfiguration? BloodCastle { get; set; }

        /// <summary>Gets or sets the Devil Square configuration.</summary>
        public DevilSquareStartConfiguration? DevilSquare { get; set; }

        /// <summary>Gets or sets the Chaos Castle configuration.</summary>
        public ChaosCastleStartConfiguration? ChaosCastle { get; set; }

        /// <summary>Gets or sets the Illusion Temple configuration.</summary>
        public IllusionTempleStartConfiguration? IllusionTemple { get; set; }

        /// <summary>Gets or sets the World Bosses configuration.</summary>
        public WorldBossesConfiguration? WorldBosses { get; set; }

        /// <summary>Gets or sets the Dark Elf 412 monster definition.</summary>
        public MonsterDefinition? DarkElf412 { get; set; }
    }

    /// <summary>Captured schedule snapshot for a single world boss.</summary>
    public sealed record WorldBossScheduleSnapshot(
        string Id,
        WorldBossScheduleKind ScheduleKind,
        int EveryHours,
        string StartTime,
        string FixedTimes);

    /// <summary>Rollback snapshot captured before applying a schedule or reset change.</summary>
    public sealed record ScheduleRollbackSnapshot(
        List<TimeOnly>? BloodCastleTimetable,
        List<TimeOnly>? DevilSquareTimetable,
        List<TimeOnly>? ChaosCastleTimetable,
        List<TimeOnly>? IllusionTempleTimetable,
        IReadOnlyList<WorldBossScheduleSnapshot> WorldBosses,
        TimeSpan? DarkElfRespawnDelay);

    /// <summary>Preview row for an event, world boss, or Dark Elf 412.</summary>
    public sealed record SchedulePreviewRow(
        string Id,
        string Name,
        string CurrentSchedule,
        string NextSchedule,
        IReadOnlyList<DateTimeOffset> NextThreeTriggers);

    /// <summary>Non-mutating schedule preset preview.</summary>
    public sealed record SchedulePresetPreview(
        int MatchingEntriesCount,
        IReadOnlyList<SchedulePreviewRow> Rows);

    /// <summary>Result of applying or resetting schedule tuning.</summary>
    public sealed record SchedulePresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedEntriesCount,
        ScheduleRollbackSnapshot? RollbackSnapshot);

    // -------------------------------------------------------------------------
    // UX-RAW-04: PvP, PK Clear, Duel, Gens (hidden on Classic) & Castle Siege
    // -------------------------------------------------------------------------

    /// <summary>Minimum allowed PvP / Castle Siege damage reduction percentage.</summary>
    public const int MinDamageReductionPercent = 0;

    /// <summary>Maximum allowed PvP / Castle Siege damage reduction percentage.</summary>
    public const int MaxDamageReductionPercent = 95;

    /// <summary>Minimum allowed per-class PvP damage percentage.</summary>
    public const int MinPvpClassDamagePercent = 10;

    /// <summary>Maximum allowed per-class PvP damage percentage.</summary>
    public const int MaxPvpClassDamagePercent = 500;

    /// <summary>Minimum allowed max damage per hit (0 = unlimited).</summary>
    public const int MinMaxDamagePerHit = 0;

    /// <summary>Maximum allowed max damage per hit.</summary>
    public const int MaxMaxDamagePerHit = 100_000_000;

    /// <summary>Minimum allowed PK clear Zen cost per kill.</summary>
    public const int MinPkClearZenCost = 0;

    /// <summary>Maximum allowed PK clear Zen cost per kill.</summary>
    public const int MaxPkClearZenCost = 2_000_000_000;

    /// <summary>Minimum allowed Duel winning score.</summary>
    public const int MinDuelMaxScore = 1;

    /// <summary>Maximum allowed Duel winning score.</summary>
    public const int MaxDuelMaxScore = 100;

    /// <summary>Minimum allowed Duel entrance fee in Zen.</summary>
    public const int MinDuelEntranceFee = 0;

    /// <summary>Maximum allowed Duel entrance fee in Zen.</summary>
    public const int MaxDuelEntranceFee = 2_000_000_000;

    /// <summary>Minimum allowed character level for Duel or Gens.</summary>
    public const int MinCharacterRuleLevel = 1;

    /// <summary>Maximum allowed character level for Duel or Gens.</summary>
    public const int MaxCharacterRuleLevel = 400;

    /// <summary>Minimum allowed Duel spectators per room.</summary>
    public const int MinDuelSpectators = 0;

    /// <summary>Maximum allowed Duel spectators per room.</summary>
    public const int MaxDuelSpectators = 50;

    /// <summary>Minimum allowed Gens starting contribution.</summary>
    public const int MinGensStartingContribution = 0;

    /// <summary>Maximum allowed Gens starting contribution.</summary>
    public const int MaxGensStartingContribution = 10_000;

    /// <summary>Minimum allowed Gens rejoin wait time in hours.</summary>
    public const int MinGensRejoinWaitHours = 0;

    /// <summary>Maximum allowed Gens rejoin wait time in hours.</summary>
    public const int MaxGensRejoinWaitHours = 168;

    /// <summary>Minimum allowed Gens monthly reward day.</summary>
    public const int MinGensRewardDay = 1;

    /// <summary>Maximum allowed Gens monthly reward day.</summary>
    public const int MaxGensRewardDay = 31;

    /// <summary>Minimum allowed Gens ranking interval in hours.</summary>
    public const int MinGensRankingIntervalHours = 1;

    /// <summary>Maximum allowed Gens ranking interval in hours.</summary>
    public const int MaxGensRankingIntervalHours = 24;

    /// <summary>Minimum allowed Castle Siege crown hold duration in seconds.</summary>
    public const int MinSiegeCrownHoldSeconds = 5;

    /// <summary>Maximum allowed Castle Siege crown hold duration in seconds.</summary>
    public const int MaxSiegeCrownHoldSeconds = 300;

    /// <summary>Minimum allowed Castle Siege guild member registration count.</summary>
    public const int MinSiegeRegisterMembers = 1;

    /// <summary>Maximum allowed Castle Siege guild member registration count.</summary>
    public const int MaxSiegeRegisterMembers = 80;

    /// <summary>Minimum allowed Castle Siege attacking alliance count.</summary>
    public const int MinSiegeMaxAttackingGuilds = 1;

    /// <summary>Maximum allowed Castle Siege attacking alliance count.</summary>
    public const int MaxSiegeMaxAttackingGuilds = 10;

    /// <summary>Minimum allowed Castle Siege Lord's Mix limit (0 = unlimited).</summary>
    public const int MinSiegeLordsMixLimit = 0;

    /// <summary>Maximum allowed Castle Siege Lord's Mix limit.</summary>
    public const int MaxSiegeLordsMixLimit = 100;

    /// <summary>Enforced Castle Siege Chaos Machine / Store tax cap (%).</summary>
    public static int MaxSiegePercentageTaxCap => CastleSiegeTaxProvider.MaximumPercentageTax;

    /// <summary>Enforced Castle Siege Land of Trials entry fee cap (Zen).</summary>
    public static int MaxSiegeHuntTaxCap => CastleSiegeTaxProvider.MaximumHuntTax;

    /// <summary>
    /// Built-in human-readable presets (<c>Classic Retail</c>, <c>Balanced PvP</c>, <c>Fast Arena</c>)
    /// for PvP damage scaling, PK clear, Duel rules, Gens, and Castle Siege tuning.
    /// </summary>
    public static IReadOnlyList<PvpSiegePresetDefinition> PvpSiegePresets { get; } =
    [
        new(
            Id: "classic-retail",
            NameEn: "Classic Retail",
            NameVi: "Cổ Điển Nguyên Bản (Classic Retail)",
            DescriptionEn: "Unscaled 100% PvP, 1M Zen PK clear, 10-pt Duel (Lv30, 30k Zen), official Gens, Sunday 20:00 Siege (30s crown).",
            DescriptionVi: "PvP 100% nguyên bản, rửa tội 1M Zen, Thách đấu 10 điểm (Lv30, 30k Zen), Gens chuẩn, Công thành Chủ Nhật 20:00 (30s vương miện).",
            Options: new PvpSiegeTuningOptions(
                CombatLimitsEnabled: false,
                PvpDamageReductionPercent: 0,
                CastleSiegeDamageReductionPercent: 0,
                MaxDamagePerHit: 0,
                PvpClassDamagePercent: 100,
                PkClearZenCostPerKill: 1_000_000,
                PkClearAllowRegularPlayers: true,
                DuelMaxScore: 10,
                DuelEntranceFee: 30_000,
                DuelMinLevel: 30,
                DuelMaxSpectators: 10,
                GensMinLevel: 50,
                GensStartingContribution: 10,
                GensRejoinWaitHours: 0,
                GensRewardStartDay: 1,
                GensRewardEndDay: 7,
                GensRankingIntervalHours: 2,
                GensRankContributionMultiplier: 1.00,
                GensRewardCountMultiplier: 1.00,
                GensAllowPartyWithOtherGens: false,
                SiegeEnabled: true,
                SiegeCrownHoldSeconds: 30,
                SiegeRegisterMinLevel: 200,
                SiegeRegisterMinMembers: 20,
                SiegeMaxAttackingGuilds: 3,
                SiegeLordsMixEnabled: true,
                SiegeLordsMixLimit: 0,
                SiegeOpposingDamageReductionPercent: 40,
                SiegeBattleDay: DayOfWeek.Sunday,
                SiegeBattleHour: 20,
                SiegeBattleMinute: 0)),
        new(
            Id: "balanced-pvp",
            NameEn: "Balanced PvP",
            NameVi: "PvP Cân Bằng (Balanced PvP)",
            DescriptionEn: "25% PvP & 30% Siege dmg reduction, 65k hit cap, 2M PK clear, 24h Gens rejoin, 45s crown hold.",
            DescriptionVi: "Giảm 25% sát thương PvP & 30% Công thành, trần 65k/hit, rửa tội 2M Zen, Gens chờ 24h, giữ vương miện 45s.",
            Options: new PvpSiegeTuningOptions(
                CombatLimitsEnabled: true,
                PvpDamageReductionPercent: 25,
                CastleSiegeDamageReductionPercent: 30,
                MaxDamagePerHit: 65_000,
                PvpClassDamagePercent: 100,
                PkClearZenCostPerKill: 2_000_000,
                PkClearAllowRegularPlayers: true,
                DuelMaxScore: 10,
                DuelEntranceFee: 50_000,
                DuelMinLevel: 50,
                DuelMaxSpectators: 15,
                GensMinLevel: 50,
                GensStartingContribution: 25,
                GensRejoinWaitHours: 24,
                GensRewardStartDay: 1,
                GensRewardEndDay: 7,
                GensRankingIntervalHours: 2,
                GensRankContributionMultiplier: 1.00,
                GensRewardCountMultiplier: 1.25,
                GensAllowPartyWithOtherGens: false,
                SiegeEnabled: true,
                SiegeCrownHoldSeconds: 45,
                SiegeRegisterMinLevel: 200,
                SiegeRegisterMinMembers: 15,
                SiegeMaxAttackingGuilds: 3,
                SiegeLordsMixEnabled: true,
                SiegeLordsMixLimit: 2,
                SiegeOpposingDamageReductionPercent: 45,
                SiegeBattleDay: DayOfWeek.Sunday,
                SiegeBattleHour: 20,
                SiegeBattleMinute: 0)),
        new(
            Id: "fast-arena",
            NameEn: "Fast Arena",
            NameVi: "Đấu Trường Nhanh (Fast Arena)",
            DescriptionEn: "120% PvP class dmg, 250k PK clear, 5-pt Duel (Lv15, 10k Zen), 2x Gens rewards, Saturday 20:00 Siege (20s crown).",
            DescriptionVi: "120% sát thương PvP theo class, rửa tội 250k Zen, Thách đấu 5 điểm (Lv15), x2 quà Gens, Công thành Thứ 7 20:00 (20s).",
            Options: new PvpSiegeTuningOptions(
                CombatLimitsEnabled: true,
                PvpDamageReductionPercent: 10,
                CastleSiegeDamageReductionPercent: 15,
                MaxDamagePerHit: 150_000,
                PvpClassDamagePercent: 120,
                PkClearZenCostPerKill: 250_000,
                PkClearAllowRegularPlayers: true,
                DuelMaxScore: 5,
                DuelEntranceFee: 10_000,
                DuelMinLevel: 15,
                DuelMaxSpectators: 20,
                GensMinLevel: 30,
                GensStartingContribution: 50,
                GensRejoinWaitHours: 0,
                GensRewardStartDay: 1,
                GensRewardEndDay: 10,
                GensRankingIntervalHours: 1,
                GensRankContributionMultiplier: 0.75,
                GensRewardCountMultiplier: 2.00,
                GensAllowPartyWithOtherGens: true,
                SiegeEnabled: true,
                SiegeCrownHoldSeconds: 20,
                SiegeRegisterMinLevel: 150,
                SiegeRegisterMinMembers: 10,
                SiegeMaxAttackingGuilds: 5,
                SiegeLordsMixEnabled: true,
                SiegeLordsMixLimit: 5,
                SiegeOpposingDamageReductionPercent: 25,
                SiegeBattleDay: DayOfWeek.Saturday,
                SiegeBattleHour: 20,
                SiegeBattleMinute: 0)),
    ];

    /// <summary>Validates PvP, PK Clear, Duel, Gens, and Castle Siege tuning options against strict bounds.</summary>
    /// <param name="options">The tuning options.</param>
    /// <param name="isClassic">When <see langword="true"/>, Gens validation is skipped because Classic 0.97d has no Gens.</param>
    /// <param name="vi">Whether to format error messages in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidatePvpSiegeTuning(
        PvpSiegeTuningOptions options,
        bool isClassic = false,
        bool vi = false)
    {
        if (options.PvpDamageReductionPercent is < MinDamageReductionPercent or > MaxDamageReductionPercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giảm sát thương PvP phải từ {MinDamageReductionPercent}% đến {MaxDamageReductionPercent}%."
                : $"PvP damage reduction must be between {MinDamageReductionPercent}% and {MaxDamageReductionPercent}%.");
        }

        if (options.CastleSiegeDamageReductionPercent is < MinDamageReductionPercent or > MaxDamageReductionPercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giảm sát thương Công thành phải từ {MinDamageReductionPercent}% đến {MaxDamageReductionPercent}%."
                : $"Castle Siege damage reduction must be between {MinDamageReductionPercent}% and {MaxDamageReductionPercent}%.");
        }

        if (options.MaxDamagePerHit is < MinMaxDamagePerHit or > MaxMaxDamagePerHit)
        {
            return PresetValidationResult.Fail(vi
                ? $"Trần sát thương mỗi đòn phải từ {MinMaxDamagePerHit} đến {MaxMaxDamagePerHit:N0}."
                : $"Max damage per hit must be between {MinMaxDamagePerHit} and {MaxMaxDamagePerHit:N0}.");
        }

        if (options.PvpClassDamagePercent is < MinPvpClassDamagePercent or > MaxPvpClassDamagePercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Tỉ lệ sát thương PvP theo class phải từ {MinPvpClassDamagePercent}% đến {MaxPvpClassDamagePercent}%."
                : $"Per-class PvP damage percent must be between {MinPvpClassDamagePercent}% and {MaxPvpClassDamagePercent}%.");
        }

        if (options.PkClearZenCostPerKill is < MinPkClearZenCost or > MaxPkClearZenCost)
        {
            return PresetValidationResult.Fail(vi
                ? $"Phí Zen rửa tội phải từ {MinPkClearZenCost} đến {MaxPkClearZenCost:N0}."
                : $"PK clear Zen cost per kill must be between {MinPkClearZenCost} and {MaxPkClearZenCost:N0}.");
        }

        if (options.DuelMaxScore is < MinDuelMaxScore or > MaxDuelMaxScore)
        {
            return PresetValidationResult.Fail(vi
                ? $"Điểm thắng Thách đấu phải từ {MinDuelMaxScore} đến {MaxDuelMaxScore}."
                : $"Duel winning score must be between {MinDuelMaxScore} and {MaxDuelMaxScore}.");
        }

        if (options.DuelEntranceFee is < MinDuelEntranceFee or > MaxDuelEntranceFee)
        {
            return PresetValidationResult.Fail(vi
                ? $"Phí vào Thách đấu phải từ {MinDuelEntranceFee} đến {MaxDuelEntranceFee:N0} Zen."
                : $"Duel entrance fee must be between {MinDuelEntranceFee} and {MaxDuelEntranceFee:N0} Zen.");
        }

        if (options.DuelMinLevel is < MinCharacterRuleLevel or > MaxCharacterRuleLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cấp tối thiểu Thách đấu phải từ {MinCharacterRuleLevel} đến {MaxCharacterRuleLevel}."
                : $"Duel minimum character level must be between {MinCharacterRuleLevel} and {MaxCharacterRuleLevel}.");
        }

        if (options.DuelMaxSpectators is < MinDuelSpectators or > MaxDuelSpectators)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số khán giả Thách đấu tối đa phải từ {MinDuelSpectators} đến {MaxDuelSpectators}."
                : $"Duel max spectators must be between {MinDuelSpectators} and {MaxDuelSpectators}.");
        }

        if (!isClassic)
        {
            if (options.GensMinLevel is < MinCharacterRuleLevel or > MaxCharacterRuleLevel)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Cấp tối thiểu gia nhập Gens phải từ {MinCharacterRuleLevel} đến {MaxCharacterRuleLevel}."
                    : $"Gens minimum level must be between {MinCharacterRuleLevel} and {MaxCharacterRuleLevel}.");
            }

            if (options.GensStartingContribution is < MinGensStartingContribution or > MaxGensStartingContribution)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Điểm cống hiến khởi đầu Gens phải từ {MinGensStartingContribution} đến {MaxGensStartingContribution:N0}."
                    : $"Gens starting contribution must be between {MinGensStartingContribution} and {MaxGensStartingContribution:N0}.");
            }

            if (options.GensRejoinWaitHours is < MinGensRejoinWaitHours or > MaxGensRejoinWaitHours)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Thời gian chờ gia nhập lại Gens phải từ {MinGensRejoinWaitHours} đến {MaxGensRejoinWaitHours} giờ."
                    : $"Gens rejoin wait time must be between {MinGensRejoinWaitHours} and {MaxGensRejoinWaitHours} hours.");
            }

            if (options.GensRewardStartDay is < MinGensRewardDay or > MaxGensRewardDay
                || options.GensRewardEndDay is < MinGensRewardDay or > MaxGensRewardDay
                || options.GensRewardStartDay > options.GensRewardEndDay)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Ngày nhận thưởng Gens phải từ {MinGensRewardDay} đến {MaxGensRewardDay} và ngày bắt đầu <= ngày kết thúc."
                    : $"Gens reward window days must be between {MinGensRewardDay} and {MaxGensRewardDay} with start <= end.");
            }

            if (options.GensRankingIntervalHours is < MinGensRankingIntervalHours or > MaxGensRankingIntervalHours)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Chu kỳ xếp hạng Gens phải từ {MinGensRankingIntervalHours} đến {MaxGensRankingIntervalHours} giờ."
                    : $"Gens ranking interval must be between {MinGensRankingIntervalHours} and {MaxGensRankingIntervalHours} hours.");
            }

            if (!IsValidMultiplier(options.GensRankContributionMultiplier))
            {
                return PresetValidationResult.Fail(vi
                    ? $"Hệ số điểm hạng Gens phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                    : $"Gens rank contribution multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
            }

            if (!IsValidMultiplier(options.GensRewardCountMultiplier))
            {
                return PresetValidationResult.Fail(vi
                    ? $"Hệ số số lượng quà Gens phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                    : $"Gens reward count multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
            }
        }

        if (options.SiegeCrownHoldSeconds is < MinSiegeCrownHoldSeconds or > MaxSiegeCrownHoldSeconds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian giữ vương miện Công thành phải từ {MinSiegeCrownHoldSeconds} đến {MaxSiegeCrownHoldSeconds} giây."
                : $"Castle Siege crown hold time must be between {MinSiegeCrownHoldSeconds} and {MaxSiegeCrownHoldSeconds} seconds.");
        }

        if (options.SiegeRegisterMinLevel is < MinCharacterRuleLevel or > MaxCharacterRuleLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cấp chủ hội đăng ký Công thành phải từ {MinCharacterRuleLevel} đến {MaxCharacterRuleLevel}."
                : $"Castle Siege register minimum level must be between {MinCharacterRuleLevel} and {MaxCharacterRuleLevel}.");
        }

        if (options.SiegeRegisterMinMembers is < MinSiegeRegisterMembers or > MaxSiegeRegisterMembers)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số thành viên đăng ký Công thành tối thiểu phải từ {MinSiegeRegisterMembers} đến {MaxSiegeRegisterMembers}."
                : $"Castle Siege register minimum members must be between {MinSiegeRegisterMembers} and {MaxSiegeRegisterMembers}.");
        }

        if (options.SiegeMaxAttackingGuilds is < MinSiegeMaxAttackingGuilds or > MaxSiegeMaxAttackingGuilds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số liên minh công thành tối đa phải từ {MinSiegeMaxAttackingGuilds} đến {MaxSiegeMaxAttackingGuilds}."
                : $"Castle Siege max attacking guilds must be between {MinSiegeMaxAttackingGuilds} and {MaxSiegeMaxAttackingGuilds}.");
        }

        if (options.SiegeLordsMixLimit is < MinSiegeLordsMixLimit or > MaxSiegeLordsMixLimit)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn Lord's Mix phải từ {MinSiegeLordsMixLimit} đến {MaxSiegeLordsMixLimit}."
                : $"Castle Siege Lord's Mix limit must be between {MinSiegeLordsMixLimit} and {MaxSiegeLordsMixLimit}.");
        }

        if (options.SiegeOpposingDamageReductionPercent is < MinDamageReductionPercent or > MaxDamageReductionPercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giảm sát thương giữa 2 phe Công thành phải từ {MinDamageReductionPercent}% đến {MaxDamageReductionPercent}%."
                : $"Castle Siege opposing-side damage reduction must be between {MinDamageReductionPercent}% and {MaxDamageReductionPercent}%.");
        }

        if (options.SiegeBattleHour is < 0 or > 23 || options.SiegeBattleMinute is < 0 or > 59)
        {
            return PresetValidationResult.Fail(vi
                ? "Giờ bắt đầu Công thành phải hợp lệ (00:00 – 23:59)."
                : "Castle Siege battle start time must be valid (00:00 – 23:59).");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> across PvP, PK Clear, Duel, Gens, and Castle Siege.</summary>
    /// <param name="state">The current configuration state.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="isClassic">Whether Classic 0.97d mode is active (hides Gens).</param>
    /// <param name="vi">Whether to localize labels in Vietnamese.</param>
    /// <returns>The non-mutating preview.</returns>
    public static PvpSiegePresetPreview PreviewPvpSiegeTuning(
        PvpSiegeState state,
        PvpSiegeTuningOptions options,
        bool isClassic = false,
        bool vi = false)
    {
        var rows = new List<PvpSiegePreviewRow>();
        var clampedCount = 0;

        if (state.CombatLimits is { } cl)
        {
            var nextReduction = Math.Clamp(options.PvpDamageReductionPercent, MinDamageReductionPercent, MaxDamageReductionPercent);
            var nextSiegeRed = Math.Clamp(options.CastleSiegeDamageReductionPercent, MinDamageReductionPercent, MaxDamageReductionPercent);
            rows.Add(new PvpSiegePreviewRow(
                "pvp-reduction",
                vi ? "PvP: Giảm sát thương toàn server" : "PvP: Global Damage Reduction",
                cl.Enabled ? $"{cl.PvpDamageReductionPercent}%" : (vi ? "Tắt (0%)" : "Off (0%)"),
                options.CombatLimitsEnabled ? $"{nextReduction}%" : (vi ? "Tắt (0%)" : "Off (0%)")));
            rows.Add(new PvpSiegePreviewRow(
                "pvp-siege-reduction",
                vi ? "PvP: Giảm sát thương tại Loren (Siege)" : "PvP: Valley of Loren Reduction",
                cl.Enabled ? $"{cl.CastleSiegeDamageReductionPercent}%" : (vi ? "Tắt (0%)" : "Off (0%)"),
                options.CombatLimitsEnabled ? $"{nextSiegeRed}%" : (vi ? "Tắt (0%)" : "Off (0%)")));
        }

        if (state.RateTuning is { } rt)
        {
            var avgBefore = rt.ClassDamageRates.Count > 0
                ? (int)Math.Round(rt.ClassDamageRates.Average(c => c.PvpDamagePercent))
                : 100;
            var nextPct = Math.Clamp(options.PvpClassDamagePercent, MinPvpClassDamagePercent, MaxPvpClassDamagePercent);
            if (nextPct != options.PvpClassDamagePercent)
            {
                clampedCount++;
            }

            rows.Add(new PvpSiegePreviewRow(
                "pvp-class-dmg",
                vi ? "PvP: Sát thương theo Class (TB)" : "PvP: Class Damage Scaling (Avg)",
                $"{avgBefore}%",
                $"{nextPct}%"));
        }

        if (state.PkClear is { } pk)
        {
            var nextCost = Math.Clamp(options.PkClearZenCostPerKill, MinPkClearZenCost, MaxPkClearZenCost);
            rows.Add(new PvpSiegePreviewRow(
                "pk-clear-cost",
                vi ? "PK Clear: Phí Zen / 1 mạng" : "PK Clear: Zen Cost / Kill",
                $"{pk.ZenCostPerKill:N0} Zen ({(pk.AllowRegularPlayers ? (vi ? "Mọi người" : "Players") : "GM")})",
                $"{nextCost:N0} Zen ({(options.PkClearAllowRegularPlayers ? (vi ? "Mọi người" : "Players") : "GM")})"));
        }

        if (state.Duel is { } duel)
        {
            var nextScore = Math.Clamp(options.DuelMaxScore, MinDuelMaxScore, MaxDuelMaxScore);
            var nextFee = Math.Clamp(options.DuelEntranceFee, MinDuelEntranceFee, MaxDuelEntranceFee);
            var nextLvl = Math.Clamp(options.DuelMinLevel, MinCharacterRuleLevel, MaxCharacterRuleLevel);
            rows.Add(new PvpSiegePreviewRow(
                "duel-rules",
                vi ? "Duel: Điểm thắng / Phí / Cấp" : "Duel: Score / Fee / Min Lv",
                $"{duel.MaximumScore} pts | {duel.EntranceFee:N0} Zen | Lv {duel.MinimumCharacterLevel}",
                $"{nextScore} pts | {nextFee:N0} Zen | Lv {nextLvl}"));
        }

        if (!isClassic && state.Gens is { } gens)
        {
            var nextMinLvl = Math.Clamp(options.GensMinLevel, MinCharacterRuleLevel, MaxCharacterRuleLevel);
            var nextWait = Math.Clamp(options.GensRejoinWaitHours, MinGensRejoinWaitHours, MaxGensRejoinWaitHours);
            rows.Add(new PvpSiegePreviewRow(
                "gens-rules",
                vi ? "Gens: Cấp / Chờ gia nhập lại / Thưởng" : "Gens: Min Lv / Rejoin / Reward Days",
                $"Lv {gens.MinimumLevel} | {gens.RejoinWaitTime.TotalHours:0.#}h | Day {gens.RewardStartDay}-{gens.RewardEndDay}",
                $"Lv {nextMinLvl} | {nextWait}h | Day {options.GensRewardStartDay}-{options.GensRewardEndDay}"));

            var firstReward = gens.Rewards.OrderBy(r => r.Rank).FirstOrDefault();
            if (firstReward is not null)
            {
                var nextCount = Math.Clamp((int)Math.Round(firstReward.Count * options.GensRewardCountMultiplier, MidpointRounding.AwayFromZero), 1, 255);
                if (firstReward.Count * options.GensRewardCountMultiplier > 255)
                {
                    clampedCount++;
                }

                rows.Add(new PvpSiegePreviewRow(
                    "gens-reward-rank1",
                    vi ? "Gens: Quà Hạng 1 (Số lượng)" : "Gens: Rank 1 Reward Count",
                    $"{firstReward.Count}",
                    $"{nextCount}"));
            }
        }

        if (state.CastleSiege is { } siege)
        {
            var nextCrown = Math.Clamp(options.SiegeCrownHoldSeconds, MinSiegeCrownHoldSeconds, MaxSiegeCrownHoldSeconds);
            var startEntry = siege.StateSchedule?.FirstOrDefault(e => e.State == CastleSiegeState.Start);
            var currentBattle = startEntry is not null
                ? $"{startEntry.DayOfWeek} {startEntry.Hour:00}:{startEntry.Minute:00}"
                : (vi ? "Chưa đặt" : "Unset");
            var nextBattle = $"{options.SiegeBattleDay} {options.SiegeBattleHour:00}:{options.SiegeBattleMinute:00}";
            rows.Add(new PvpSiegePreviewRow(
                "siege-schedule",
                vi ? "Công thành: Lịch đánh & Giữ vương miện" : "Castle Siege: Battle & Crown Hold",
                $"{currentBattle} ({siege.CrownHoldTimeSeconds}s)",
                $"{nextBattle} ({nextCrown}s)"));

            rows.Add(new PvpSiegePreviewRow(
                "siege-tax-caps",
                vi ? "Công thành: Trần thuế (Cố định)" : "Castle Siege: Enforced Tax Caps",
                $"Chaos/Store <= {MaxSiegePercentageTaxCap}% | Hunt <= {MaxSiegeHuntTaxCap:N0} Zen",
                $"Chaos/Store <= {MaxSiegePercentageTaxCap}% | Hunt <= {MaxSiegeHuntTaxCap:N0} Zen"));
        }

        return new PvpSiegePresetPreview(rows.Count, clampedCount, rows);
    }

    /// <summary>Captures a rollback snapshot for PvP, PK Clear, Duel, Gens, and Castle Siege settings.</summary>
    /// <param name="state">The current state.</param>
    /// <returns>The captured snapshot.</returns>
    public static PvpSiegeRollbackSnapshot CapturePvpSiegeSnapshot(PvpSiegeState state)
    {
        var classPvp = state.RateTuning?.ClassDamageRates
            .ToDictionary(c => c.ClassLine, c => c.PvpDamagePercent)
            ?? [];
        var gensRankMins = state.Gens?.Ranks
            .ToDictionary(r => r.Rank, r => r.MinimumContribution)
            ?? [];
        var gensRewardCounts = state.Gens?.Rewards
            .ToDictionary(r => r.Rank, r => r.Count)
            ?? [];
        var startEntry = state.CastleSiege?.StateSchedule?.FirstOrDefault(e => e.State == CastleSiegeState.Start);

        return new PvpSiegeRollbackSnapshot(
            CombatLimitsEnabled: state.CombatLimits?.Enabled,
            PvpDamageReductionPercent: state.CombatLimits?.PvpDamageReductionPercent,
            CastleSiegeDamageReductionPercent: state.CombatLimits?.CastleSiegeDamageReductionPercent,
            MaxDamagePerHit: state.CombatLimits?.MaxDamagePerHit,
            RateTuningEnabled: state.RateTuning?.Enabled,
            ClassPvpDamagePercents: classPvp,
            PkClearZenCostPerKill: state.PkClear?.ZenCostPerKill,
            PkClearAllowRegularPlayers: state.PkClear?.AllowRegularPlayers,
            DuelMaxScore: state.Duel?.MaximumScore,
            DuelEntranceFee: state.Duel?.EntranceFee,
            DuelMinLevel: state.Duel?.MinimumCharacterLevel,
            DuelMaxSpectators: state.Duel?.MaximumSpectatorsPerDuelRoom,
            GensMinLevel: state.Gens?.MinimumLevel,
            GensStartingContribution: state.Gens?.StartingContribution,
            GensRejoinWaitTime: state.Gens?.RejoinWaitTime,
            GensRewardStartDay: state.Gens?.RewardStartDay,
            GensRewardEndDay: state.Gens?.RewardEndDay,
            GensRankingInterval: state.Gens?.RankingInterval,
            GensAllowPartyWithOtherGens: state.Gens?.AllowPartyWithOtherGens,
            GensRankMinContributions: gensRankMins,
            GensRewardCounts: gensRewardCounts,
            SiegeEnabled: state.CastleSiege?.Enabled,
            SiegeCrownHoldSeconds: state.CastleSiege?.CrownHoldTimeSeconds,
            SiegeRegisterMinLevel: state.CastleSiege?.RegisterMinLevel,
            SiegeRegisterMinMembers: state.CastleSiege?.RegisterMinMembers,
            SiegeMaxAttackingGuilds: state.CastleSiege?.MaxAttackingGuilds,
            SiegeLordsMixEnabled: state.CastleSiege?.LordsMixEnabled,
            SiegeLordsMixLimit: state.CastleSiege?.LordsMixLimit,
            SiegeOpposingDamageReductionPercent: state.CastleSiegeServer?.OpposingSideDamageReductionPercent,
            SiegeBattleDay: startEntry?.DayOfWeek,
            SiegeBattleHour: startEntry?.Hour,
            SiegeBattleMinute: startEntry?.Minute);
    }

    /// <summary>Restores a previously captured <see cref="PvpSiegeRollbackSnapshot"/>.</summary>
    /// <param name="state">The state to restore.</param>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <param name="isClassic">Whether Classic 0.97d mode is active (skips Gens).</param>
    /// <returns>The number of configuration sections restored.</returns>
    public static int RollbackPvpSiegeSnapshot(
        PvpSiegeState state,
        PvpSiegeRollbackSnapshot snapshot,
        bool isClassic = false)
    {
        var restored = 0;

        if (state.CombatLimits is { } cl && snapshot.CombatLimitsEnabled.HasValue)
        {
            cl.Enabled = snapshot.CombatLimitsEnabled.Value;
            cl.PvpDamageReductionPercent = snapshot.PvpDamageReductionPercent ?? cl.PvpDamageReductionPercent;
            cl.CastleSiegeDamageReductionPercent = snapshot.CastleSiegeDamageReductionPercent ?? cl.CastleSiegeDamageReductionPercent;
            cl.MaxDamagePerHit = snapshot.MaxDamagePerHit ?? cl.MaxDamagePerHit;
            restored++;
        }

        if (state.RateTuning is { } rt && snapshot.RateTuningEnabled.HasValue)
        {
            rt.Enabled = snapshot.RateTuningEnabled.Value;
            foreach (var entry in rt.ClassDamageRates)
            {
                if (snapshot.ClassPvpDamagePercents.TryGetValue(entry.ClassLine, out var pct))
                {
                    entry.PvpDamagePercent = pct;
                }
            }

            restored++;
        }

        if (state.PkClear is { } pk && snapshot.PkClearZenCostPerKill.HasValue)
        {
            pk.ZenCostPerKill = snapshot.PkClearZenCostPerKill.Value;
            pk.AllowRegularPlayers = snapshot.PkClearAllowRegularPlayers ?? pk.AllowRegularPlayers;
            restored++;
        }

        if (state.Duel is { } duel && snapshot.DuelMaxScore.HasValue)
        {
            duel.MaximumScore = snapshot.DuelMaxScore.Value;
            duel.EntranceFee = snapshot.DuelEntranceFee ?? duel.EntranceFee;
            duel.MinimumCharacterLevel = snapshot.DuelMinLevel ?? duel.MinimumCharacterLevel;
            duel.MaximumSpectatorsPerDuelRoom = snapshot.DuelMaxSpectators ?? duel.MaximumSpectatorsPerDuelRoom;
            restored++;
        }

        if (!isClassic && state.Gens is { } gens && snapshot.GensMinLevel.HasValue)
        {
            gens.MinimumLevel = snapshot.GensMinLevel.Value;
            gens.StartingContribution = snapshot.GensStartingContribution ?? gens.StartingContribution;
            gens.RejoinWaitTime = snapshot.GensRejoinWaitTime ?? gens.RejoinWaitTime;
            gens.RewardStartDay = snapshot.GensRewardStartDay ?? gens.RewardStartDay;
            gens.RewardEndDay = snapshot.GensRewardEndDay ?? gens.RewardEndDay;
            gens.RankingInterval = snapshot.GensRankingInterval ?? gens.RankingInterval;
            gens.AllowPartyWithOtherGens = snapshot.GensAllowPartyWithOtherGens ?? gens.AllowPartyWithOtherGens;
            foreach (var rank in gens.Ranks)
            {
                if (snapshot.GensRankMinContributions.TryGetValue(rank.Rank, out var minContrib))
                {
                    rank.MinimumContribution = minContrib;
                }
            }

            foreach (var reward in gens.Rewards)
            {
                if (snapshot.GensRewardCounts.TryGetValue(reward.Rank, out var count))
                {
                    reward.Count = count;
                }
            }

            restored++;
        }

        if (state.CastleSiege is { } siege && snapshot.SiegeEnabled.HasValue)
        {
            siege.Enabled = snapshot.SiegeEnabled.Value;
            siege.CrownHoldTimeSeconds = snapshot.SiegeCrownHoldSeconds ?? siege.CrownHoldTimeSeconds;
            siege.RegisterMinLevel = snapshot.SiegeRegisterMinLevel ?? siege.RegisterMinLevel;
            siege.RegisterMinMembers = snapshot.SiegeRegisterMinMembers ?? siege.RegisterMinMembers;
            siege.MaxAttackingGuilds = snapshot.SiegeMaxAttackingGuilds ?? siege.MaxAttackingGuilds;
            siege.LordsMixEnabled = snapshot.SiegeLordsMixEnabled ?? siege.LordsMixEnabled;
            siege.LordsMixLimit = snapshot.SiegeLordsMixLimit ?? siege.LordsMixLimit;
            if (snapshot.SiegeBattleDay.HasValue
                && siege.StateSchedule?.FirstOrDefault(e => e.State == CastleSiegeState.Start) is { } startEntry)
            {
                startEntry.DayOfWeek = snapshot.SiegeBattleDay.Value;
                startEntry.Hour = snapshot.SiegeBattleHour ?? startEntry.Hour;
                startEntry.Minute = snapshot.SiegeBattleMinute ?? startEntry.Minute;
            }

            restored++;
        }

        if (state.CastleSiegeServer is { } siegeServer && snapshot.SiegeOpposingDamageReductionPercent.HasValue)
        {
            siegeServer.OpposingSideDamageReductionPercent = snapshot.SiegeOpposingDamageReductionPercent.Value;
            restored++;
        }

        return restored;
    }

    /// <summary>Applies <paramref name="options"/> safely across PvP, PK Clear, Duel, Gens (unless Classic), and Castle Siege.</summary>
    /// <param name="state">The state to mutate.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="isClassic">When <see langword="true"/>, Gens is skipped/hidden for Classic 0.97d.</param>
    /// <param name="vi">Whether to localize validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static PvpSiegePresetApplyResult ApplyPvpSiegeTuning(
        PvpSiegeState state,
        PvpSiegeTuningOptions options,
        bool isClassic = false,
        bool vi = false)
    {
        var validation = ValidatePvpSiegeTuning(options, isClassic, vi);
        if (!validation.IsValid)
        {
            return new PvpSiegePresetApplyResult(false, validation.ErrorMessage, 0, null);
        }

        var snapshot = CapturePvpSiegeSnapshot(state);
        var updated = 0;

        if (state.CombatLimits is { } cl)
        {
            cl.Enabled = options.CombatLimitsEnabled;
            cl.PvpDamageReductionPercent = Math.Clamp(options.PvpDamageReductionPercent, MinDamageReductionPercent, MaxDamageReductionPercent);
            cl.CastleSiegeDamageReductionPercent = Math.Clamp(options.CastleSiegeDamageReductionPercent, MinDamageReductionPercent, MaxDamageReductionPercent);
            cl.MaxDamagePerHit = Math.Clamp(options.MaxDamagePerHit, MinMaxDamagePerHit, MaxMaxDamagePerHit);
            updated++;
        }

        if (state.RateTuning is { } rt)
        {
            var clampedPct = Math.Clamp(options.PvpClassDamagePercent, MinPvpClassDamagePercent, MaxPvpClassDamagePercent);
            if (clampedPct != 100)
            {
                rt.Enabled = true;
            }

            foreach (var entry in rt.ClassDamageRates)
            {
                entry.PvpDamagePercent = clampedPct;
            }

            updated++;
        }

        if (state.PkClear is { } pk)
        {
            pk.ZenCostPerKill = Math.Clamp(options.PkClearZenCostPerKill, MinPkClearZenCost, MaxPkClearZenCost);
            pk.AllowRegularPlayers = options.PkClearAllowRegularPlayers;
            updated++;
        }

        if (state.Duel is { } duel)
        {
            duel.MaximumScore = Math.Clamp(options.DuelMaxScore, MinDuelMaxScore, MaxDuelMaxScore);
            duel.EntranceFee = Math.Clamp(options.DuelEntranceFee, MinDuelEntranceFee, MaxDuelEntranceFee);
            duel.MinimumCharacterLevel = Math.Clamp(options.DuelMinLevel, MinCharacterRuleLevel, MaxCharacterRuleLevel);
            duel.MaximumSpectatorsPerDuelRoom = Math.Clamp(options.DuelMaxSpectators, MinDuelSpectators, MaxDuelSpectators);
            updated++;
        }

        if (!isClassic && state.Gens is { } gens)
        {
            gens.MinimumLevel = Math.Clamp(options.GensMinLevel, MinCharacterRuleLevel, MaxCharacterRuleLevel);
            gens.StartingContribution = Math.Clamp(options.GensStartingContribution, MinGensStartingContribution, MaxGensStartingContribution);
            gens.RejoinWaitTime = TimeSpan.FromHours(Math.Clamp(options.GensRejoinWaitHours, MinGensRejoinWaitHours, MaxGensRejoinWaitHours));
            gens.RewardStartDay = Math.Clamp(options.GensRewardStartDay, MinGensRewardDay, MaxGensRewardDay);
            gens.RewardEndDay = Math.Clamp(options.GensRewardEndDay, gens.RewardStartDay, MaxGensRewardDay);
            gens.RankingInterval = TimeSpan.FromHours(Math.Clamp(options.GensRankingIntervalHours, MinGensRankingIntervalHours, MaxGensRankingIntervalHours));
            gens.AllowPartyWithOtherGens = options.GensAllowPartyWithOtherGens;

            foreach (var rank in gens.Ranks)
            {
                if (rank.MinimumContribution > 0)
                {
                    var scaled = (int)Math.Round(rank.MinimumContribution * options.GensRankContributionMultiplier, MidpointRounding.AwayFromZero);
                    rank.MinimumContribution = Math.Clamp(scaled, 1, 1_000_000);
                }
            }

            foreach (var reward in gens.Rewards)
            {
                if (reward.Count > 0)
                {
                    var scaled = (int)Math.Round(reward.Count * options.GensRewardCountMultiplier, MidpointRounding.AwayFromZero);
                    reward.Count = Math.Clamp(scaled, 1, 255);
                }
            }

            updated++;
        }

        if (state.CastleSiege is { } siege)
        {
            siege.Enabled = options.SiegeEnabled;
            siege.CrownHoldTimeSeconds = Math.Clamp(options.SiegeCrownHoldSeconds, MinSiegeCrownHoldSeconds, MaxSiegeCrownHoldSeconds);
            siege.RegisterMinLevel = Math.Clamp(options.SiegeRegisterMinLevel, MinCharacterRuleLevel, MaxCharacterRuleLevel);
            siege.RegisterMinMembers = Math.Clamp(options.SiegeRegisterMinMembers, MinSiegeRegisterMembers, MaxSiegeRegisterMembers);
            siege.MaxAttackingGuilds = Math.Clamp(options.SiegeMaxAttackingGuilds, MinSiegeMaxAttackingGuilds, MaxSiegeMaxAttackingGuilds);
            siege.LordsMixEnabled = options.SiegeLordsMixEnabled;
            siege.LordsMixLimit = Math.Clamp(options.SiegeLordsMixLimit, MinSiegeLordsMixLimit, MaxSiegeLordsMixLimit);

            if (siege.StateSchedule?.FirstOrDefault(e => e.State == CastleSiegeState.Start) is { } startEntry)
            {
                startEntry.DayOfWeek = options.SiegeBattleDay;
                startEntry.Hour = (byte)Math.Clamp(options.SiegeBattleHour, 0, 23);
                startEntry.Minute = (byte)Math.Clamp(options.SiegeBattleMinute, 0, 59);
            }

            updated++;
        }

        if (state.CastleSiegeServer is { } siegeServer)
        {
            siegeServer.OpposingSideDamageReductionPercent = Math.Clamp(options.SiegeOpposingDamageReductionPercent, MinDamageReductionPercent, MaxDamageReductionPercent);
            updated++;
        }

        return new PvpSiegePresetApplyResult(true, null, updated, snapshot);
    }

    /// <summary>Resets PvP, PK Clear, Duel, Gens (unless Classic), and Castle Siege settings to official retail defaults.</summary>
    /// <param name="state">The state to reset.</param>
    /// <param name="isClassic">When <see langword="true"/>, Gens is skipped for Classic 0.97d.</param>
    /// <returns>The apply result containing a rollback snapshot.</returns>
    public static PvpSiegePresetApplyResult ResetPvpSiegeToDefaults(PvpSiegeState state, bool isClassic = false)
    {
        var classicRetail = PvpSiegePresets[0].Options;
        var snapshot = CapturePvpSiegeSnapshot(state);
        var result = ApplyPvpSiegeTuning(state, classicRetail, isClassic);
        if (!result.Success)
        {
            return result;
        }

        // Also restore exact default Gens ranks/rewards if not Classic
        if (!isClassic && state.Gens is { } gens)
        {
            var defaults = new GensConfiguration();
            gens.Ranks.Clear();
            foreach (var r in defaults.Ranks)
            {
                gens.Ranks.Add(r);
            }

            gens.Rewards.Clear();
            foreach (var r in defaults.Rewards)
            {
                gens.Rewards.Add(r);
            }
        }

        return new PvpSiegePresetApplyResult(true, null, result.UpdatedSectionsCount, snapshot);
    }

    /// <summary>Mutable container of PvP, PK Clear, Duel, Gens, and Castle Siege configurations.</summary>
    public sealed class PvpSiegeState
    {
        /// <summary>Gets or sets the combat limits configuration.</summary>
        public CombatLimitsConfiguration? CombatLimits { get; set; }

        /// <summary>Gets or sets the rate tuning configuration (per-class PvP damage).</summary>
        public RateTuningConfiguration? RateTuning { get; set; }

        /// <summary>Gets or sets the PK clear command configuration.</summary>
        public PkClearChatCommandPlugIn.PKClearConfiguration? PkClear { get; set; }

        /// <summary>Gets or sets the Duel configuration.</summary>
        public DuelConfiguration? Duel { get; set; }

        /// <summary>Gets or sets the Gens configuration (unused on Classic 0.97d).</summary>
        public GensConfiguration? Gens { get; set; }

        /// <summary>Gets or sets the Castle Siege configuration.</summary>
        public CastleSiegeConfiguration? CastleSiege { get; set; }

        /// <summary>Gets or sets the Castle Siege server configuration.</summary>
        public CastleSiegeServerConfiguration? CastleSiegeServer { get; set; }
    }

    /// <summary>PvP, PK Clear, Duel, Gens, and Castle Siege tuning options.</summary>
    public sealed record PvpSiegeTuningOptions(
        bool CombatLimitsEnabled,
        int PvpDamageReductionPercent,
        int CastleSiegeDamageReductionPercent,
        int MaxDamagePerHit,
        int PvpClassDamagePercent,
        int PkClearZenCostPerKill,
        bool PkClearAllowRegularPlayers,
        int DuelMaxScore,
        int DuelEntranceFee,
        int DuelMinLevel,
        int DuelMaxSpectators,
        int GensMinLevel,
        int GensStartingContribution,
        int GensRejoinWaitHours,
        int GensRewardStartDay,
        int GensRewardEndDay,
        int GensRankingIntervalHours,
        double GensRankContributionMultiplier,
        double GensRewardCountMultiplier,
        bool GensAllowPartyWithOtherGens,
        bool SiegeEnabled,
        int SiegeCrownHoldSeconds,
        int SiegeRegisterMinLevel,
        int SiegeRegisterMinMembers,
        int SiegeMaxAttackingGuilds,
        bool SiegeLordsMixEnabled,
        int SiegeLordsMixLimit,
        int SiegeOpposingDamageReductionPercent,
        DayOfWeek SiegeBattleDay,
        int SiegeBattleHour,
        int SiegeBattleMinute);

    /// <summary>Named PvP / Duel / Gens / Castle Siege preset definition.</summary>
    public sealed record PvpSiegePresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        PvpSiegeTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for PvP / Duel / Gens / Castle Siege tuning.</summary>
    public sealed record PvpSiegePreviewRow(
        string Id,
        string Label,
        string CurrentValue,
        string NextValue);

    /// <summary>Non-mutating PvP / Duel / Gens / Castle Siege preset preview.</summary>
    public sealed record PvpSiegePresetPreview(
        int RowCount,
        int ClampedCount,
        IReadOnlyList<PvpSiegePreviewRow> Rows);

    /// <summary>Rollback snapshot captured before applying or resetting PvP / Duel / Gens / Castle Siege tuning.</summary>
    public sealed record PvpSiegeRollbackSnapshot(
        bool? CombatLimitsEnabled,
        int? PvpDamageReductionPercent,
        int? CastleSiegeDamageReductionPercent,
        int? MaxDamagePerHit,
        bool? RateTuningEnabled,
        IReadOnlyDictionary<byte, int> ClassPvpDamagePercents,
        int? PkClearZenCostPerKill,
        bool? PkClearAllowRegularPlayers,
        int? DuelMaxScore,
        int? DuelEntranceFee,
        int? DuelMinLevel,
        int? DuelMaxSpectators,
        int? GensMinLevel,
        int? GensStartingContribution,
        TimeSpan? GensRejoinWaitTime,
        int? GensRewardStartDay,
        int? GensRewardEndDay,
        TimeSpan? GensRankingInterval,
        bool? GensAllowPartyWithOtherGens,
        IReadOnlyDictionary<byte, int> GensRankMinContributions,
        IReadOnlyDictionary<byte, int> GensRewardCounts,
        bool? SiegeEnabled,
        int? SiegeCrownHoldSeconds,
        int? SiegeRegisterMinLevel,
        int? SiegeRegisterMinMembers,
        int? SiegeMaxAttackingGuilds,
        bool? SiegeLordsMixEnabled,
        int? SiegeLordsMixLimit,
        int? SiegeOpposingDamageReductionPercent,
        DayOfWeek? SiegeBattleDay,
        byte? SiegeBattleHour,
        byte? SiegeBattleMinute);

    /// <summary>Result of applying or resetting PvP / Duel / Gens / Castle Siege tuning.</summary>
    public sealed record PvpSiegePresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedSectionsCount,
        PvpSiegeRollbackSnapshot? RollbackSnapshot);

    // -------------------------------------------------------------------------
    // UX-RAW-05: Economy, Currency Caps, Trade/Auction Fees & Jewel Rates
    // -------------------------------------------------------------------------

    /// <summary>Minimum allowed inventory or vault Zen cap.</summary>
    public const int MinZenCap = 100_000;

    /// <summary>Maximum allowed inventory or vault Zen cap.</summary>
    public const int MaxZenCap = int.MaxValue;

    /// <summary>Minimum allowed monster Zen drop multiplier percentage (10% = 0.1x).</summary>
    public const int MinZenDropMultiplierPercent = 10;

    /// <summary>Maximum allowed monster Zen drop multiplier percentage (1000% = 10x).</summary>
    public const int MaxZenDropMultiplierPercent = 1000;

    /// <summary>Minimum allowed Personal Shop account coin price cap.</summary>
    public const int MinShopCoinCap = 0;

    /// <summary>Maximum allowed Personal Shop account coin price cap.</summary>
    public const int MaxShopCoinCap = 100_000_000;

    /// <summary>Minimum allowed Personal Shop item/jewel price cap.</summary>
    public const int MinShopItemCap = 1;

    /// <summary>Maximum allowed Personal Shop item/jewel price cap (16-bit protocol limit).</summary>
    public const int MaxShopItemCap = 65_535;

    /// <summary>Minimum allowed Goblin Points awarded per playtime interval.</summary>
    public const int MinGoblinPointsPerInterval = 0;

    /// <summary>Maximum allowed Goblin Points awarded per playtime interval.</summary>
    public const int MaxGoblinPointsPerInterval = 10_000;

    /// <summary>Minimum allowed Auction or Market fee percentage.</summary>
    public const double MinTradeTaxPercent = 0.0;

    /// <summary>Maximum allowed Auction or Market fee percentage.</summary>
    public const double MaxTradeTaxPercent = 50.0;

    /// <summary>Maximum allowed Escrow fee percentage.</summary>
    public const double MaxEscrowTaxPercent = 25.0;

    /// <summary>Maximum allowed Auction or Market listing Zen fee.</summary>
    public const int MaxListingZenFee = 100_000_000;

    /// <summary>Minimum allowed active listings/auctions per account.</summary>
    public const int MinAccountListingLimit = 1;

    /// <summary>Maximum allowed active listings/auctions per account.</summary>
    public const int MaxAccountListingLimit = 50;

    /// <summary>Minimum allowed vault page count.</summary>
    public const int MinDefaultVaultCount = 1;

    /// <summary>Maximum allowed default vault page count.</summary>
    public const int MaxDefaultVaultCount = 20;

    /// <summary>Maximum allowed total vault pages per account.</summary>
    public const int MaxVaultsPerAccountCap = 30;

    /// <summary>Maximum allowed VIP extra vaults.</summary>
    public const int MaxVipExtraVaultsCap = 20;

    /// <summary>Maximum allowed coin cost to purchase an extra vault.</summary>
    public const int MaxVaultPurchaseCost = 1_000_000;

    /// <summary>Maximum allowed offline trade duration in hours (0 = unlimited).</summary>
    public const int MaxOfflineTradeHours = 720;

    /// <summary>Maximum allowed offline trade open Zen fee.</summary>
    public const int MaxOfflineTradeOpenFeeZen = 100_000_000;

    /// <summary>
    /// Built-in presets for Economy, Currency Caps, Trade/Auction Fees &amp; Jewel Drop Multipliers (<c>UX-RAW-05</c>).
    /// </summary>
    public static IReadOnlyList<EconomyPresetDefinition> EconomyPresets { get; } =
    [
        new(
            Id: "classic-retail",
            NameEn: "Classic Retail",
            NameVi: "Chuẩn Retail Cổ Điển",
            DescriptionEn: "2B Zen caps, 100% Zen drop, 5% Auction/Market tax, 1 free vault, 24h offtrade, 1.00x Jewel drops.",
            DescriptionVi: "Trần 2 tỷ Zen, 100% Zen rơi, thuế Đấu giá/Chợ 5%, 1 rương miễn phí, offtrade 24h, tỉ lệ Ngọc 1.00x.",
            Options: new EconomyTuningOptions(
                MaxInventoryMoney: 2_000_000_000,
                MaxVaultMoney: 2_000_000_000,
                ClampMoneyOnPickup: false,
                ZenDropMultiplierPercent: 100,
                ShopMaxCoinAmount: 1_000_000,
                ShopMaxItemAmount: 1_000,
                GoblinPointsPerInterval: 10,
                AuctionFeePercent: 5.0,
                AuctionListingZenFee: 10_000,
                MaxAuctionsPerAccount: 5,
                MarketFeePercent: 5.0,
                MarketListingZenFee: 10_000,
                MaxMarketListingsPerAccount: 10,
                EscrowFeePercent: 2.5,
                DefaultVaultCount: 1,
                MaxVaultsPerAccount: 3,
                VipExtraVaults: 1,
                PurchaseExtraVaultCost: 300,
                OfflineTradeMaxDurationHours: 24,
                OfflineTradeOpenFeeZen: 50_000,
                OfflineTradeMinimumLevel: 50,
                OfflineTradeAllowCoinCurrencies: true,
                BlessDropMultiplier: 1.00,
                SoulDropMultiplier: 1.00,
                ChaosDropMultiplier: 1.00,
                LifeDropMultiplier: 1.00,
                CreationDropMultiplier: 1.00)),
        new(
            Id: "balanced-economy",
            NameEn: "Balanced Economy",
            NameVi: "Kinh Tế Cân Bằng",
            DescriptionEn: "2B Zen caps with pickup clamp, 120% Zen drop, 4% Auction/Market tax, 2 vaults, 48h offtrade, 1.25x Jewels.",
            DescriptionVi: "Trần 2 tỷ Zen (tự cắt gọn khi nhặt), 120% Zen rơi, thuế 4%, 2 rương, offtrade 48h, Ngọc 1.25x.",
            Options: new EconomyTuningOptions(
                MaxInventoryMoney: 2_000_000_000,
                MaxVaultMoney: 2_000_000_000,
                ClampMoneyOnPickup: true,
                ZenDropMultiplierPercent: 120,
                ShopMaxCoinAmount: 2_000_000,
                ShopMaxItemAmount: 5_000,
                GoblinPointsPerInterval: 15,
                AuctionFeePercent: 4.0,
                AuctionListingZenFee: 10_000,
                MaxAuctionsPerAccount: 8,
                MarketFeePercent: 4.0,
                MarketListingZenFee: 10_000,
                MaxMarketListingsPerAccount: 12,
                EscrowFeePercent: 2.0,
                DefaultVaultCount: 2,
                MaxVaultsPerAccount: 5,
                VipExtraVaults: 1,
                PurchaseExtraVaultCost: 200,
                OfflineTradeMaxDurationHours: 48,
                OfflineTradeOpenFeeZen: 0,
                OfflineTradeMinimumLevel: 6,
                OfflineTradeAllowCoinCurrencies: true,
                BlessDropMultiplier: 1.25,
                SoulDropMultiplier: 1.25,
                ChaosDropMultiplier: 1.25,
                LifeDropMultiplier: 1.25,
                CreationDropMultiplier: 1.15)),
        new(
            Id: "high-rate-fun",
            NameEn: "High-Rate Fun",
            NameVi: "High-Rate Giải Trí",
            DescriptionEn: "300% Zen drop, 10M Shop coin cap, 2% Auction/Market tax, 3–10 vaults, 168h offtrade, 2.50x Jewels.",
            DescriptionVi: "300% Zen rơi, trần 10M coin shop, thuế 2%, 3–10 rương, offtrade 168h, tỉ lệ Ngọc 2.50x.",
            Options: new EconomyTuningOptions(
                MaxInventoryMoney: 2_000_000_000,
                MaxVaultMoney: 2_000_000_000,
                ClampMoneyOnPickup: true,
                ZenDropMultiplierPercent: 300,
                ShopMaxCoinAmount: 10_000_000,
                ShopMaxItemAmount: 65_535,
                GoblinPointsPerInterval: 30,
                AuctionFeePercent: 2.0,
                AuctionListingZenFee: 0,
                MaxAuctionsPerAccount: 15,
                MarketFeePercent: 2.0,
                MarketListingZenFee: 0,
                MaxMarketListingsPerAccount: 25,
                EscrowFeePercent: 1.0,
                DefaultVaultCount: 3,
                MaxVaultsPerAccount: 10,
                VipExtraVaults: 3,
                PurchaseExtraVaultCost: 50,
                OfflineTradeMaxDurationHours: 168,
                OfflineTradeOpenFeeZen: 0,
                OfflineTradeMinimumLevel: 1,
                OfflineTradeAllowCoinCurrencies: true,
                BlessDropMultiplier: 2.50,
                SoulDropMultiplier: 2.50,
                ChaosDropMultiplier: 2.50,
                LifeDropMultiplier: 2.50,
                CreationDropMultiplier: 2.00)),
    ];

    /// <summary>Validates economy, currency cap, tax, vault/trade, and jewel drop tuning options.</summary>
    /// <param name="options">The tuning options.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateEconomyTuning(EconomyTuningOptions options, bool vi = false)
    {
        if (options.MaxInventoryMoney < MinZenCap || options.MaxVaultMoney < MinZenCap)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn Zen túi đồ và rương phải tối thiểu {MinZenCap:N0} Zen."
                : $"Inventory and Vault Zen caps must be at least {MinZenCap:N0} Zen.");
        }

        if (options.ZenDropMultiplierPercent is < MinZenDropMultiplierPercent or > MaxZenDropMultiplierPercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số rơi Zen phải từ {MinZenDropMultiplierPercent}% đến {MaxZenDropMultiplierPercent}%."
                : $"Zen drop multiplier must be between {MinZenDropMultiplierPercent}% and {MaxZenDropMultiplierPercent}%.");
        }

        if (options.ShopMaxCoinAmount is < MinShopCoinCap or > MaxShopCoinCap)
        {
            return PresetValidationResult.Fail(vi
                ? $"Trần giá Coin cửa hàng cá nhân phải từ {MinShopCoinCap:N0} đến {MaxShopCoinCap:N0}."
                : $"Personal Shop coin cap must be between {MinShopCoinCap:N0} and {MaxShopCoinCap:N0}.");
        }

        if (options.ShopMaxItemAmount is < MinShopItemCap or > MaxShopItemCap)
        {
            return PresetValidationResult.Fail(vi
                ? $"Trần số lượng Ngọc cửa hàng cá nhân phải từ {MinShopItemCap} đến {MaxShopItemCap:N0}."
                : $"Personal Shop item/jewel cap must be between {MinShopItemCap} and {MaxShopItemCap:N0}.");
        }

        if (options.GoblinPointsPerInterval is < MinGoblinPointsPerInterval or > MaxGoblinPointsPerInterval)
        {
            return PresetValidationResult.Fail(vi
                ? $"Điểm Goblin thưởng theo giờ phải từ {MinGoblinPointsPerInterval} đến {MaxGoblinPointsPerInterval:N0}."
                : $"Goblin Points per interval must be between {MinGoblinPointsPerInterval} and {MaxGoblinPointsPerInterval:N0}.");
        }

        if (!IsValidBoundedDouble(options.AuctionFeePercent, MinTradeTaxPercent, MaxTradeTaxPercent))
        {
            return PresetValidationResult.Fail(vi
                ? $"Thuế Đấu giá (Auction) phải từ {MinTradeTaxPercent:0.#}% đến {MaxTradeTaxPercent:0.#}%."
                : $"Auction fee must be between {MinTradeTaxPercent:0.#}% and {MaxTradeTaxPercent:0.#}%.");
        }

        if (!IsValidBoundedDouble(options.MarketFeePercent, MinTradeTaxPercent, MaxTradeTaxPercent))
        {
            return PresetValidationResult.Fail(vi
                ? $"Thuế Chợ (Market) phải từ {MinTradeTaxPercent:0.#}% đến {MaxTradeTaxPercent:0.#}%."
                : $"Market fee must be between {MinTradeTaxPercent:0.#}% and {MaxTradeTaxPercent:0.#}%.");
        }

        if (!IsValidBoundedDouble(options.EscrowFeePercent, MinTradeTaxPercent, MaxEscrowTaxPercent))
        {
            return PresetValidationResult.Fail(vi
                ? $"Phí Giao dịch Trung gian (Escrow) phải từ {MinTradeTaxPercent:0.#}% đến {MaxEscrowTaxPercent:0.#}%."
                : $"Escrow fee must be between {MinTradeTaxPercent:0.#}% and {MaxEscrowTaxPercent:0.#}%.");
        }

        if (options.AuctionListingZenFee is < 0 or > MaxListingZenFee || options.MarketListingZenFee is < 0 or > MaxListingZenFee)
        {
            return PresetValidationResult.Fail(vi
                ? $"Phí đăng bán Zen phải từ 0 đến {MaxListingZenFee:N0}."
                : $"Listing Zen fee must be between 0 and {MaxListingZenFee:N0}.");
        }

        if (options.MaxAuctionsPerAccount is < MinAccountListingLimit or > MaxAccountListingLimit
            || options.MaxMarketListingsPerAccount is < MinAccountListingLimit or > MaxAccountListingLimit)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số đơn đấu giá / chợ tối đa mỗi tài khoản phải từ {MinAccountListingLimit} đến {MaxAccountListingLimit}."
                : $"Max auctions/listings per account must be between {MinAccountListingLimit} and {MaxAccountListingLimit}.");
        }

        if (options.DefaultVaultCount is < MinDefaultVaultCount or > MaxDefaultVaultCount
            || options.MaxVaultsPerAccount is < MinDefaultVaultCount or > MaxVaultsPerAccountCap
            || options.DefaultVaultCount > options.MaxVaultsPerAccount)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số rương mặc định (1–{MaxDefaultVaultCount}) không được vượt quá trần rương tài khoản (1–{MaxVaultsPerAccountCap})."
                : $"Default vault count (1–{MaxDefaultVaultCount}) cannot exceed max vaults per account (1–{MaxVaultsPerAccountCap}).");
        }

        if (options.VipExtraVaults is < 0 or > MaxVipExtraVaultsCap
            || options.PurchaseExtraVaultCost is < 0 or > MaxVaultPurchaseCost)
        {
            return PresetValidationResult.Fail(vi
                ? $"Rương VIP thêm (0–{MaxVipExtraVaultsCap}) hoặc giá mở rương (0–{MaxVaultPurchaseCost:N0}) không hợp lệ."
                : $"VIP extra vaults (0–{MaxVipExtraVaultsCap}) or vault unlock cost (0–{MaxVaultPurchaseCost:N0}) is out of range.");
        }

        if (options.OfflineTradeMaxDurationHours is < 0 or > MaxOfflineTradeHours
            || options.OfflineTradeOpenFeeZen is < 0 or > MaxOfflineTradeOpenFeeZen
            || options.OfflineTradeMinimumLevel is < MinCharacterRuleLevel or > MaxCharacterRuleLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn Offtrade phải hợp lệ (giờ 0–{MaxOfflineTradeHours}, phí 0–{MaxOfflineTradeOpenFeeZen:N0}, cấp {MinCharacterRuleLevel}–{MaxCharacterRuleLevel})."
                : $"Offline trade limits must be valid (hours 0–{MaxOfflineTradeHours}, fee 0–{MaxOfflineTradeOpenFeeZen:N0}, level {MinCharacterRuleLevel}–{MaxCharacterRuleLevel}).");
        }

        if (!IsValidMultiplier(options.BlessDropMultiplier)
            || !IsValidMultiplier(options.SoulDropMultiplier)
            || !IsValidMultiplier(options.ChaosDropMultiplier)
            || !IsValidMultiplier(options.LifeDropMultiplier)
            || !IsValidMultiplier(options.CreationDropMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số rơi các loại Ngọc (Bless/Soul/Chaos/Life/Creation) phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Jewel drop multipliers (Bless/Soul/Chaos/Life/Creation) must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to <paramref name="state"/>.</summary>
    /// <param name="state">The current economy state.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="vi">Whether to format labels in Vietnamese.</param>
    /// <returns>The preview summary.</returns>
    public static EconomyPresetPreview PreviewEconomyTuning(
        EconomyState state,
        EconomyTuningOptions options,
        bool vi = false)
    {
        var rows = new List<EconomyPreviewRow>();
        var clampedCount = 0;

        if (state.GameConfiguration is { } gc)
        {
            var nextInv = Math.Clamp(options.MaxInventoryMoney, MinZenCap, MaxZenCap);
            var nextVault = Math.Clamp(options.MaxVaultMoney, MinZenCap, MaxZenCap);
            rows.Add(new EconomyPreviewRow(
                "zen-caps",
                vi ? "Zen: Trần túi đồ / Rương" : "Zen: Inventory / Vault Caps",
                $"{gc.MaximumInventoryMoney:N0} / {gc.MaximumVaultMoney:N0}",
                $"{nextInv:N0} / {nextVault:N0}"));
        }

        if (state.RateTuning is { } rt)
        {
            var nextZenPct = Math.Clamp(options.ZenDropMultiplierPercent, MinZenDropMultiplierPercent, MaxZenDropMultiplierPercent);
            if (nextZenPct != options.ZenDropMultiplierPercent)
            {
                clampedCount++;
            }

            rows.Add(new EconomyPreviewRow(
                "zen-drop-mult",
                vi ? "Zen: Hệ số rơi từ quái" : "Zen: Monster Drop Multiplier",
                $"{rt.ZenDropMultiplierPercent}%",
                $"{nextZenPct}%"));
        }

        if (state.PlayerShopCurrencies is { } shop)
        {
            var nextCoin = Math.Clamp(options.ShopMaxCoinAmount, MinShopCoinCap, MaxShopCoinCap);
            var nextItem = Math.Clamp(options.ShopMaxItemAmount, MinShopItemCap, MaxShopItemCap);
            rows.Add(new EconomyPreviewRow(
                "shop-caps",
                vi ? "Cửa hàng cá nhân: Trần Coin / Ngọc" : "Personal Shop: Coin / Item Caps",
                $"{shop.MaximumCoinAmount:N0} / {shop.MaximumItemAmount:N0}",
                $"{nextCoin:N0} / {nextItem:N0}"));
        }

        if (state.GoblinPoints is { } gp)
        {
            var nextGp = Math.Clamp(options.GoblinPointsPerInterval, MinGoblinPointsPerInterval, MaxGoblinPointsPerInterval);
            rows.Add(new EconomyPreviewRow(
                "goblin-points",
                vi ? "Goblin Points: Thưởng mỗi chu kỳ" : "Goblin Points: Reward / Interval",
                $"{gp.Points:N0}",
                $"{nextGp:N0}"));
        }

        if (state.Auction is { } auction)
        {
            var nextFee = ClampDouble(options.AuctionFeePercent, MinTradeTaxPercent, MaxTradeTaxPercent);
            rows.Add(new EconomyPreviewRow(
                "auction-tax",
                vi ? "Đấu giá: Thuế % / Trần tin" : "Auction: Tax % / Max Active",
                $"{auction.FeePercent:0.#}% / {auction.MaxAuctionsPerAccount}",
                $"{nextFee:0.#}% / {Math.Clamp(options.MaxAuctionsPerAccount, MinAccountListingLimit, MaxAccountListingLimit)}"));
        }

        if (state.Market is { } market)
        {
            var nextFee = ClampDouble(options.MarketFeePercent, MinTradeTaxPercent, MaxTradeTaxPercent);
            rows.Add(new EconomyPreviewRow(
                "market-tax",
                vi ? "Chợ (Market): Thuế % / Trần tin" : "Market: Tax % / Max Listings",
                $"{market.FeePercent:0.#}% / {market.MaxListingsPerAccount}",
                $"{nextFee:0.#}% / {Math.Clamp(options.MaxMarketListingsPerAccount, MinAccountListingLimit, MaxAccountListingLimit)}"));
        }

        if (state.Escrow is { } escrow)
        {
            var nextFee = ClampDouble(options.EscrowFeePercent, MinTradeTaxPercent, MaxEscrowTaxPercent);
            rows.Add(new EconomyPreviewRow(
                "escrow-tax",
                vi ? "Trung gian (Escrow): Phí %" : "Escrow: Service Fee %",
                $"{escrow.FeePercent:0.#}%",
                $"{nextFee:0.#}%"));
        }

        if (state.MultiVault is { } vault)
        {
            var nextDef = Math.Clamp(options.DefaultVaultCount, MinDefaultVaultCount, MaxDefaultVaultCount);
            var nextMax = Math.Clamp(options.MaxVaultsPerAccount, nextDef, MaxVaultsPerAccountCap);
            rows.Add(new EconomyPreviewRow(
                "vault-limits",
                vi ? "Rương mở rộng: Mặc định / Trần" : "Multi-Vault: Default / Max Pages",
                $"{vault.DefaultVaultCount} / {vault.MaxVaultsPerAccount}",
                $"{nextDef} / {nextMax}"));
        }

        if (state.OfflineTrade is { } offtrade)
        {
            var nextHours = Math.Clamp(options.OfflineTradeMaxDurationHours, 0, MaxOfflineTradeHours);
            var nextFee = Math.Clamp(options.OfflineTradeOpenFeeZen, 0, MaxOfflineTradeOpenFeeZen);
            rows.Add(new EconomyPreviewRow(
                "offtrade-limits",
                vi ? "Offtrade: Thời hạn / Phí mở" : "Offline Trade: Max Hours / Open Fee",
                $"{offtrade.MaxDurationHours}h / {offtrade.OpenFeeZen:N0} Zen",
                $"{nextHours}h / {nextFee:N0} Zen"));
        }

        if (state.GameConfiguration is { } jewelConfig)
        {
            foreach (var kind in Enum.GetValues<JewelKind>())
            {
                var mult = GetJewelMultiplier(options, kind);
                var matching = jewelConfig.DropItemGroups
                    .Where(g => ClassifyJewelDropGroup(g) == kind && g.Chance > 0)
                    .ToList();

                if (matching.Count == 0)
                {
                    continue;
                }

                var avgBefore = matching.Average(g => g.Chance);
                var avgAfter = matching.Average(g =>
                {
                    if (g.Chance * mult > MaxDropChance)
                    {
                        clampedCount++;
                    }

                    return ClampDropChance(g.Chance, mult);
                });

                rows.Add(new EconomyPreviewRow(
                    $"jewel-{kind.ToString().ToLowerInvariant()}",
                    vi ? $"Ngọc {JewelLabelVi(kind)} ({matching.Count} nhóm)" : $"{JewelLabelEn(kind)} ({matching.Count} groups)",
                    $"{avgBefore * 100:0.####}%",
                    $"{avgAfter * 100:0.####}% ({mult:0.00}x)"));
            }
        }

        return new EconomyPresetPreview(rows.Count, clampedCount, rows);
    }

    /// <summary>Captures a rollback snapshot for Economy, Currency Caps, Trade/Auction Fees &amp; Jewel Drops.</summary>
    /// <param name="state">The current economy state.</param>
    /// <returns>The captured snapshot.</returns>
    public static EconomyRollbackSnapshot CaptureEconomySnapshot(EconomyState state)
    {
        var jewelChances = state.GameConfiguration?.DropItemGroups
            .Where(g => ClassifyJewelDropGroup(g).HasValue)
            .Select(g => (g, g.Chance))
            .ToList()
            ?? [];

        return new EconomyRollbackSnapshot(
            MaxInventoryMoney: state.GameConfiguration?.MaximumInventoryMoney,
            MaxVaultMoney: state.GameConfiguration?.MaximumVaultMoney,
            ClampMoneyOnPickup: state.GameConfiguration?.ClampMoneyOnPickup,
            ZenDropMultiplierPercent: state.RateTuning?.ZenDropMultiplierPercent,
            ShopMaxCoinAmount: state.PlayerShopCurrencies?.MaximumCoinAmount,
            ShopMaxItemAmount: state.PlayerShopCurrencies?.MaximumItemAmount,
            GoblinPointsPerInterval: state.GoblinPoints?.Points,
            AuctionFeePercent: state.Auction?.FeePercent,
            AuctionListingZenFee: state.Auction?.ListingZenFee,
            MaxAuctionsPerAccount: state.Auction?.MaxAuctionsPerAccount,
            MarketFeePercent: state.Market?.FeePercent,
            MarketListingZenFee: state.Market?.ListingZenFee,
            MaxMarketListingsPerAccount: state.Market?.MaxListingsPerAccount,
            EscrowFeePercent: state.Escrow?.FeePercent,
            DefaultVaultCount: state.MultiVault?.DefaultVaultCount,
            MaxVaultsPerAccount: state.MultiVault?.MaxVaultsPerAccount,
            VipExtraVaults: state.MultiVault?.VipExtraVaults,
            PurchaseExtraVaultCost: state.MultiVault?.PurchaseExtraVaultCost,
            OfflineTradeMaxDurationHours: state.OfflineTrade?.MaxDurationHours,
            OfflineTradeOpenFeeZen: state.OfflineTrade?.OpenFeeZen,
            OfflineTradeMinimumLevel: state.OfflineTrade?.MinimumLevel,
            OfflineTradeAllowCoinCurrencies: state.OfflineTrade?.AllowCoinCurrencies,
            JewelGroupChances: jewelChances);
    }

    /// <summary>Restores a previously captured <see cref="EconomyRollbackSnapshot"/>.</summary>
    /// <param name="state">The economy state to restore.</param>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <returns>The number of configuration sections restored.</returns>
    public static int RollbackEconomySnapshot(EconomyState state, EconomyRollbackSnapshot snapshot)
    {
        var restored = 0;

        if (state.GameConfiguration is { } gc && snapshot.MaxInventoryMoney.HasValue)
        {
            gc.MaximumInventoryMoney = snapshot.MaxInventoryMoney.Value;
            gc.MaximumVaultMoney = snapshot.MaxVaultMoney ?? gc.MaximumVaultMoney;
            gc.ClampMoneyOnPickup = snapshot.ClampMoneyOnPickup ?? gc.ClampMoneyOnPickup;
            foreach (var (group, chance) in snapshot.JewelGroupChances)
            {
                group.Chance = chance;
            }

            restored++;
        }

        if (state.RateTuning is { } rt && snapshot.ZenDropMultiplierPercent.HasValue)
        {
            rt.ZenDropMultiplierPercent = snapshot.ZenDropMultiplierPercent.Value;
            restored++;
        }

        if (state.PlayerShopCurrencies is { } shop && snapshot.ShopMaxCoinAmount.HasValue)
        {
            shop.MaximumCoinAmount = snapshot.ShopMaxCoinAmount.Value;
            shop.MaximumItemAmount = snapshot.ShopMaxItemAmount ?? shop.MaximumItemAmount;
            restored++;
        }

        if (state.GoblinPoints is { } gp && snapshot.GoblinPointsPerInterval.HasValue)
        {
            gp.Points = snapshot.GoblinPointsPerInterval.Value;
            restored++;
        }

        if (state.Auction is { } auction && snapshot.AuctionFeePercent.HasValue)
        {
            auction.FeePercent = snapshot.AuctionFeePercent.Value;
            auction.ListingZenFee = snapshot.AuctionListingZenFee ?? auction.ListingZenFee;
            auction.MaxAuctionsPerAccount = snapshot.MaxAuctionsPerAccount ?? auction.MaxAuctionsPerAccount;
            restored++;
        }

        if (state.Market is { } market && snapshot.MarketFeePercent.HasValue)
        {
            market.FeePercent = snapshot.MarketFeePercent.Value;
            market.ListingZenFee = snapshot.MarketListingZenFee ?? market.ListingZenFee;
            market.MaxListingsPerAccount = snapshot.MaxMarketListingsPerAccount ?? market.MaxListingsPerAccount;
            restored++;
        }

        if (state.Escrow is { } escrow && snapshot.EscrowFeePercent.HasValue)
        {
            escrow.FeePercent = snapshot.EscrowFeePercent.Value;
            restored++;
        }

        if (state.MultiVault is { } vault && snapshot.DefaultVaultCount.HasValue)
        {
            vault.DefaultVaultCount = snapshot.DefaultVaultCount.Value;
            vault.MaxVaultsPerAccount = snapshot.MaxVaultsPerAccount ?? vault.MaxVaultsPerAccount;
            vault.VipExtraVaults = snapshot.VipExtraVaults ?? vault.VipExtraVaults;
            vault.PurchaseExtraVaultCost = snapshot.PurchaseExtraVaultCost ?? vault.PurchaseExtraVaultCost;
            restored++;
        }

        if (state.OfflineTrade is { } offtrade && snapshot.OfflineTradeMaxDurationHours.HasValue)
        {
            offtrade.MaxDurationHours = snapshot.OfflineTradeMaxDurationHours.Value;
            offtrade.OpenFeeZen = snapshot.OfflineTradeOpenFeeZen ?? offtrade.OpenFeeZen;
            offtrade.MinimumLevel = snapshot.OfflineTradeMinimumLevel ?? offtrade.MinimumLevel;
            offtrade.AllowCoinCurrencies = snapshot.OfflineTradeAllowCoinCurrencies ?? offtrade.AllowCoinCurrencies;
            restored++;
        }

        return restored;
    }

    /// <summary>Applies <paramref name="options"/> safely across Economy, Currency Caps, Trade/Auction Fees &amp; Jewel Drops.</summary>
    /// <param name="state">The economy state to mutate.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="vi">Whether to localize validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static EconomyPresetApplyResult ApplyEconomyTuning(
        EconomyState state,
        EconomyTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateEconomyTuning(options, vi);
        if (!validation.IsValid)
        {
            return new EconomyPresetApplyResult(false, validation.ErrorMessage, 0, 0, null);
        }

        var snapshot = CaptureEconomySnapshot(state);
        var updatedSections = 0;
        var updatedJewelGroups = 0;

        if (state.GameConfiguration is { } gc)
        {
            gc.MaximumInventoryMoney = Math.Clamp(options.MaxInventoryMoney, MinZenCap, MaxZenCap);
            gc.MaximumVaultMoney = Math.Clamp(options.MaxVaultMoney, MinZenCap, MaxZenCap);
            gc.ClampMoneyOnPickup = options.ClampMoneyOnPickup;

            foreach (var group in gc.DropItemGroups)
            {
                if (ClassifyJewelDropGroup(group) is { } kind && group.Chance > 0)
                {
                    var mult = GetJewelMultiplier(options, kind);
                    group.Chance = ClampDropChance(group.Chance, mult);
                    updatedJewelGroups++;
                }
            }

            updatedSections++;
        }

        if (state.RateTuning is { } rt)
        {
            var nextZenPct = Math.Clamp(options.ZenDropMultiplierPercent, MinZenDropMultiplierPercent, MaxZenDropMultiplierPercent);
            if (nextZenPct != 100)
            {
                rt.Enabled = true;
            }

            rt.ZenDropMultiplierPercent = nextZenPct;
            updatedSections++;
        }

        if (state.PlayerShopCurrencies is { } shop)
        {
            shop.MaximumCoinAmount = Math.Clamp(options.ShopMaxCoinAmount, MinShopCoinCap, MaxShopCoinCap);
            shop.MaximumItemAmount = Math.Clamp(options.ShopMaxItemAmount, MinShopItemCap, MaxShopItemCap);
            updatedSections++;
        }

        if (state.GoblinPoints is { } gp)
        {
            gp.Points = Math.Clamp(options.GoblinPointsPerInterval, MinGoblinPointsPerInterval, MaxGoblinPointsPerInterval);
            updatedSections++;
        }

        if (state.Auction is { } auction)
        {
            auction.FeePercent = ClampDouble(options.AuctionFeePercent, MinTradeTaxPercent, MaxTradeTaxPercent);
            auction.ListingZenFee = Math.Clamp(options.AuctionListingZenFee, 0, MaxListingZenFee);
            auction.MaxAuctionsPerAccount = Math.Clamp(options.MaxAuctionsPerAccount, MinAccountListingLimit, MaxAccountListingLimit);
            updatedSections++;
        }

        if (state.Market is { } market)
        {
            market.FeePercent = ClampDouble(options.MarketFeePercent, MinTradeTaxPercent, MaxTradeTaxPercent);
            market.ListingZenFee = Math.Clamp(options.MarketListingZenFee, 0, MaxListingZenFee);
            market.MaxListingsPerAccount = Math.Clamp(options.MaxMarketListingsPerAccount, MinAccountListingLimit, MaxAccountListingLimit);
            updatedSections++;
        }

        if (state.Escrow is { } escrow)
        {
            escrow.FeePercent = ClampDouble(options.EscrowFeePercent, MinTradeTaxPercent, MaxEscrowTaxPercent);
            updatedSections++;
        }

        if (state.MultiVault is { } vault)
        {
            vault.DefaultVaultCount = Math.Clamp(options.DefaultVaultCount, MinDefaultVaultCount, MaxDefaultVaultCount);
            vault.MaxVaultsPerAccount = Math.Clamp(options.MaxVaultsPerAccount, vault.DefaultVaultCount, MaxVaultsPerAccountCap);
            vault.VipExtraVaults = Math.Clamp(options.VipExtraVaults, 0, MaxVipExtraVaultsCap);
            vault.PurchaseExtraVaultCost = Math.Clamp(options.PurchaseExtraVaultCost, 0, MaxVaultPurchaseCost);
            updatedSections++;
        }

        if (state.OfflineTrade is { } offtrade)
        {
            offtrade.MaxDurationHours = Math.Clamp(options.OfflineTradeMaxDurationHours, 0, MaxOfflineTradeHours);
            offtrade.OpenFeeZen = Math.Clamp(options.OfflineTradeOpenFeeZen, 0, MaxOfflineTradeOpenFeeZen);
            offtrade.MinimumLevel = Math.Clamp(options.OfflineTradeMinimumLevel, MinCharacterRuleLevel, MaxCharacterRuleLevel);
            offtrade.AllowCoinCurrencies = options.OfflineTradeAllowCoinCurrencies;
            updatedSections++;
        }

        return new EconomyPresetApplyResult(true, null, updatedSections, updatedJewelGroups, snapshot);
    }

    /// <summary>Resets Economy, Currency Caps, Trade/Auction Fees &amp; Jewel Drops to Classic Retail defaults.</summary>
    /// <param name="state">The economy state to reset.</param>
    /// <returns>The apply result containing a rollback snapshot.</returns>
    public static EconomyPresetApplyResult ResetEconomyToDefaults(EconomyState state)
        => ApplyEconomyTuning(state, EconomyPresets[0].Options);

    /// <summary>Classifies a <see cref="DropItemGroup"/> into one of the five core jewels if applicable.</summary>
    /// <param name="group">The drop item group.</param>
    /// <returns>The jewel kind, or <see langword="null"/> if not a core jewel group.</returns>
    public static JewelKind? ClassifyJewelDropGroup(DropItemGroup group)
    {
        if (group.ItemType != SpecialItemType.Jewel)
        {
            return null;
        }

        foreach (var item in group.PossibleItems)
        {
            switch ((item.Group, item.Number))
            {
                case (14, 13):
                    return JewelKind.Bless;
                case (14, 14):
                    return JewelKind.Soul;
                case (12, 15):
                    return JewelKind.Chaos;
                case (14, 16):
                    return JewelKind.Life;
                case (14, 22):
                    return JewelKind.Creation;
            }
        }

        var desc = $"{group.Description.ValueInNeutralLanguage} {group.Description}";
        if (desc.Contains("Bless", StringComparison.OrdinalIgnoreCase))
        {
            return JewelKind.Bless;
        }

        if (desc.Contains("Soul", StringComparison.OrdinalIgnoreCase))
        {
            return JewelKind.Soul;
        }

        if (desc.Contains("Chaos", StringComparison.OrdinalIgnoreCase))
        {
            return JewelKind.Chaos;
        }

        if (desc.Contains("Life", StringComparison.OrdinalIgnoreCase))
        {
            return JewelKind.Life;
        }

        if (desc.Contains("Creation", StringComparison.OrdinalIgnoreCase))
        {
            return JewelKind.Creation;
        }

        return null;
    }

    private static bool IsValidBoundedDouble(double value, double min, double max)
        => !double.IsNaN(value) && !double.IsInfinity(value) && value >= min && value <= max;

    private static double ClampDouble(double value, double min, double max)
        => Math.Round(Math.Clamp(value, min, max), 2);

    private static double GetJewelMultiplier(EconomyTuningOptions options, JewelKind kind) => kind switch
    {
        JewelKind.Bless => options.BlessDropMultiplier,
        JewelKind.Soul => options.SoulDropMultiplier,
        JewelKind.Chaos => options.ChaosDropMultiplier,
        JewelKind.Life => options.LifeDropMultiplier,
        JewelKind.Creation => options.CreationDropMultiplier,
        _ => 1.00,
    };

    private static string JewelLabelEn(JewelKind kind) => kind switch
    {
        JewelKind.Bless => "Jewel of Bless",
        JewelKind.Soul => "Jewel of Soul",
        JewelKind.Chaos => "Jewel of Chaos",
        JewelKind.Life => "Jewel of Life",
        JewelKind.Creation => "Jewel of Creation",
        _ => kind.ToString(),
    };

    private static string JewelLabelVi(JewelKind kind) => kind switch
    {
        JewelKind.Bless => "Ước Nguyện (Bless)",
        JewelKind.Soul => "Tâm Linh (Soul)",
        JewelKind.Chaos => "Hỗn Nguyên (Chaos)",
        JewelKind.Life => "Sinh Mệnh (Life)",
        JewelKind.Creation => "Sáng Tạo (Creation)",
        _ => kind.ToString(),
    };

    /// <summary>Core jewel kinds supported by <c>UX-RAW-05</c> drop multipliers.</summary>
    public enum JewelKind
    {
        /// <summary>Jewel of Bless (14, 13).</summary>
        Bless,

        /// <summary>Jewel of Soul (14, 14).</summary>
        Soul,

        /// <summary>Jewel of Chaos (12, 15).</summary>
        Chaos,

        /// <summary>Jewel of Life (14, 16).</summary>
        Life,

        /// <summary>Jewel of Creation (14, 22).</summary>
        Creation,
    }

    /// <summary>Mutable container of Economy, Currency Caps, Trade/Auction Fees &amp; Jewel Drop configurations.</summary>
    public sealed class EconomyState
    {
        /// <summary>Gets or sets the game configuration (Zen caps &amp; jewel drop groups).</summary>
        public GameConfiguration? GameConfiguration { get; set; }

        /// <summary>Gets or sets the rate tuning configuration (Zen drop multiplier).</summary>
        public RateTuningConfiguration? RateTuning { get; set; }

        /// <summary>Gets or sets the personal shop currency caps configuration.</summary>
        public PlayerShopCurrenciesConfiguration? PlayerShopCurrencies { get; set; }

        /// <summary>Gets or sets the Goblin Points playtime reward configuration.</summary>
        public GoblinPointsForPlayTimeConfiguration? GoblinPoints { get; set; }

        /// <summary>Gets or sets the Item Auction configuration.</summary>
        public AuctionConfiguration? Auction { get; set; }

        /// <summary>Gets or sets the Item Market configuration.</summary>
        public MarketConfiguration? Market { get; set; }

        /// <summary>Gets or sets the Escrow Contracts configuration.</summary>
        public EscrowConfiguration? Escrow { get; set; }

        /// <summary>Gets or sets the Multi-Vault configuration.</summary>
        public MultiVaultConfiguration? MultiVault { get; set; }

        /// <summary>Gets or sets the Offline Trade configuration.</summary>
        public OfflineTradeConfiguration? OfflineTrade { get; set; }
    }

    /// <summary>Economy, Currency Caps, Trade/Auction Fees &amp; Jewel Drop tuning options.</summary>
    public sealed record EconomyTuningOptions(
        int MaxInventoryMoney,
        int MaxVaultMoney,
        bool ClampMoneyOnPickup,
        int ZenDropMultiplierPercent,
        int ShopMaxCoinAmount,
        int ShopMaxItemAmount,
        int GoblinPointsPerInterval,
        double AuctionFeePercent,
        int AuctionListingZenFee,
        int MaxAuctionsPerAccount,
        double MarketFeePercent,
        int MarketListingZenFee,
        int MaxMarketListingsPerAccount,
        double EscrowFeePercent,
        int DefaultVaultCount,
        int MaxVaultsPerAccount,
        int VipExtraVaults,
        int PurchaseExtraVaultCost,
        int OfflineTradeMaxDurationHours,
        int OfflineTradeOpenFeeZen,
        int OfflineTradeMinimumLevel,
        bool OfflineTradeAllowCoinCurrencies,
        double BlessDropMultiplier,
        double SoulDropMultiplier,
        double ChaosDropMultiplier,
        double LifeDropMultiplier,
        double CreationDropMultiplier);

    /// <summary>Named Economy preset definition.</summary>
    public sealed record EconomyPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        EconomyTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for Economy &amp; Jewel tuning.</summary>
    public sealed record EconomyPreviewRow(
        string Id,
        string Label,
        string CurrentValue,
        string NextValue);

    /// <summary>Non-mutating Economy preset preview.</summary>
    public sealed record EconomyPresetPreview(
        int RowCount,
        int ClampedCount,
        IReadOnlyList<EconomyPreviewRow> Rows);

    /// <summary>Rollback snapshot captured before applying or resetting Economy tuning.</summary>
    public sealed record EconomyRollbackSnapshot(
        int? MaxInventoryMoney,
        int? MaxVaultMoney,
        bool? ClampMoneyOnPickup,
        int? ZenDropMultiplierPercent,
        int? ShopMaxCoinAmount,
        int? ShopMaxItemAmount,
        int? GoblinPointsPerInterval,
        double? AuctionFeePercent,
        int? AuctionListingZenFee,
        int? MaxAuctionsPerAccount,
        double? MarketFeePercent,
        int? MarketListingZenFee,
        int? MaxMarketListingsPerAccount,
        double? EscrowFeePercent,
        int? DefaultVaultCount,
        int? MaxVaultsPerAccount,
        int? VipExtraVaults,
        int? PurchaseExtraVaultCost,
        int? OfflineTradeMaxDurationHours,
        int? OfflineTradeOpenFeeZen,
        int? OfflineTradeMinimumLevel,
        bool? OfflineTradeAllowCoinCurrencies,
        IReadOnlyList<(DropItemGroup Group, double Chance)> JewelGroupChances);

    /// <summary>Result of applying or resetting Economy tuning.</summary>
    public sealed record EconomyPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedSectionsCount,
        int UpdatedJewelGroupsCount,
        EconomyRollbackSnapshot? RollbackSnapshot);

    // =====================================================================
    // UX-RAW-06: Character Progression, Reset/Relife Curves & Class Multipliers
    // =====================================================================

    /// <summary>Minimum allowed EXP / Master-EXP rate.</summary>
    public const double MinExperienceRate = 0.1;

    /// <summary>Maximum allowed EXP / Master-EXP rate.</summary>
    public const double MaxExperienceRate = 10_000.0;

    /// <summary>Minimum allowed max character level.</summary>
    public const int MinMaxLevel = 100;

    /// <summary>Maximum allowed max character level.</summary>
    public const int MaxMaxLevel = 1_000;

    /// <summary>Minimum allowed max master level.</summary>
    public const int MinMaxMasterLevel = 0;

    /// <summary>Maximum allowed max master level.</summary>
    public const int MaxMaxMasterLevel = 1_000;

    /// <summary>Minimum allowed monster level for Master EXP.</summary>
    public const int MinMasterMonsterLevel = 1;

    /// <summary>Maximum allowed monster level for Master EXP.</summary>
    public const int MaxMasterMonsterLevel = 255;

    /// <summary>Maximum allowed resets cap (0 = unlimited).</summary>
    public const int MaxMaximumResets = 100_000;

    /// <summary>Minimum allowed required level for reset/relife.</summary>
    public const int MinResetRequiredLevel = 1;

    /// <summary>Maximum allowed required level for reset/relife.</summary>
    public const int MaxResetRequiredLevel = 1_000;

    /// <summary>Minimum allowed level after reset/relife.</summary>
    public const int MinLevelAfterReset = 1;

    /// <summary>Maximum allowed level after reset/relife.</summary>
    public const int MaxLevelAfterReset = 400;

    /// <summary>Maximum allowed reset/relife Zen cost.</summary>
    public const int MaxResetZenCost = 2_000_000_000;

    /// <summary>Maximum allowed stat points per reset.</summary>
    public const int MaxPointsPerReset = 100_000;

    /// <summary>Maximum allowed stat points per relife.</summary>
    public const int MaxPointsPerRelife = 1_000_000;

    /// <summary>Maximum allowed daily resets per tier.</summary>
    public const int MaxDailyResets = 1_000;

    /// <summary>Minimum allowed relife resets needed.</summary>
    public const int MinRelifeResetsNeeded = 1;

    /// <summary>Maximum allowed relife resets needed.</summary>
    public const int MaxRelifeResetsNeeded = 100_000;

    /// <summary>Maximum allowed relife cap (0 = unlimited).</summary>
    public const int MaxMaximumRelifes = 10_000;

    /// <summary>Maximum allowed daily relifes (0 = unlimited).</summary>
    public const int MaxDailyRelifes = 100;

    /// <summary>Minimum allowed stat points per level up.</summary>
    public const int MinPointsPerLevelUp = 1;

    /// <summary>Maximum allowed stat points per level up.</summary>
    public const int MaxPointsPerLevelUp = 100;

    /// <summary>Minimum allowed class damage or defense multiplier percentage.</summary>
    public const int MinClassMultiplierPercent = 10;

    /// <summary>Maximum allowed class damage or defense multiplier percentage.</summary>
    public const int MaxClassMultiplierPercent = 500;

    /// <summary>Canonical default <c>DefenseFinal &lt;- DefenseBase</c> operand in <see cref="CharacterClass"/> initialization.</summary>
    public const float DefaultDefenseFinalOperand = 0.5f;

    /// <summary>
    /// Built-in presets for Character Progression, Reset/Relife Curves &amp; Class Multipliers (<c>UX-RAW-06</c>).
    /// </summary>
    public static IReadOnlyList<ProgressionPresetDefinition> ProgressionPresets { get; } =
    [
        new(
            Id: "classic-hard",
            NameEn: "Classic Hard",
            NameVi: "Cổ Điển Khó",
            DescriptionEn: "1.0x EXP, 350/380/400 reset curve, 5/7 pts/lv, 500/600/700 pts/reset, 50-reset Relife, 100% class multipliers.",
            DescriptionVi: "1.0x EXP, mốc reset 350/380/400, 5/7 điểm/cấp, 500/600/700 điểm/reset, Relife 50 reset, hệ số phái 100%.",
            Options: new ProgressionTuningOptions(
                ExperienceRate: 1.0,
                MasterExperienceRate: 1.0,
                MaximumLevel: 400,
                MaximumMasterLevel: 200,
                MinimumMonsterLevelForMasterExperience: 95,
                PreventExperienceOverflow: false,
                MaximumResets: 0,
                Tier1RequiredLevel: 350,
                Tier1LevelAfterReset: 1,
                Tier1Zen: 5_000_000,
                Tier1ZenTimesResetNumber: true,
                Tier1Points: 500,
                Tier1DailyLimit: 20,
                Tier2RequiredLevel: 380,
                Tier2LevelAfterReset: 1,
                Tier2Zen: 10_000_000,
                Tier2ZenTimesResetNumber: true,
                Tier2Points: 600,
                Tier2DailyLimit: 10,
                Tier3RequiredLevel: 400,
                Tier3LevelAfterReset: 1,
                Tier3Zen: 20_000_000,
                Tier3ZenTimesResetNumber: true,
                Tier3Points: 700,
                Tier3DailyLimit: 5,
                RelifeEnabled: true,
                RelifeResetsNeeded: 50,
                RelifeRequiredLevel: 400,
                RelifeLevelAfterRelife: 1,
                RelifeZen: 50_000_000,
                RelifePointsPerRelife: 2_000,
                RelifeMaximumRelifes: 10,
                RelifeDailyLimit: 1,
                ClassRows: CreateDefaultClassProgressionRows(standardPointsPerLevel: 5, specialPointsPerLevel: 7, pvpPercent: 100, pvmPercent: 100, defensePercent: 100))),
        new(
            Id: "balanced-seasonal",
            NameEn: "Balanced Seasonal",
            NameVi: "Cân Bằng Theo Mùa",
            DescriptionEn: "10.0x EXP (8.0x Master), 350/380/400 reset curve, 6/8 pts/lv, 600/700/800 pts/reset, 100% class balance.",
            DescriptionVi: "10.0x EXP (8.0x Master), mốc reset 350/380/400, 6/8 điểm/cấp, 600/700/800 điểm/reset, cân bằng phái 100%.",
            Options: new ProgressionTuningOptions(
                ExperienceRate: 10.0,
                MasterExperienceRate: 8.0,
                MaximumLevel: 400,
                MaximumMasterLevel: 200,
                MinimumMonsterLevelForMasterExperience: 95,
                PreventExperienceOverflow: false,
                MaximumResets: 0,
                Tier1RequiredLevel: 350,
                Tier1LevelAfterReset: 1,
                Tier1Zen: 3_000_000,
                Tier1ZenTimesResetNumber: true,
                Tier1Points: 600,
                Tier1DailyLimit: 30,
                Tier2RequiredLevel: 380,
                Tier2LevelAfterReset: 1,
                Tier2Zen: 7_000_000,
                Tier2ZenTimesResetNumber: true,
                Tier2Points: 700,
                Tier2DailyLimit: 20,
                Tier3RequiredLevel: 400,
                Tier3LevelAfterReset: 1,
                Tier3Zen: 15_000_000,
                Tier3ZenTimesResetNumber: true,
                Tier3Points: 800,
                Tier3DailyLimit: 10,
                RelifeEnabled: true,
                RelifeResetsNeeded: 50,
                RelifeRequiredLevel: 400,
                RelifeLevelAfterRelife: 1,
                RelifeZen: 30_000_000,
                RelifePointsPerRelife: 2_500,
                RelifeMaximumRelifes: 15,
                RelifeDailyLimit: 2,
                ClassRows: CreateDefaultClassProgressionRows(standardPointsPerLevel: 6, specialPointsPerLevel: 8, pvpPercent: 100, pvmPercent: 100, defensePercent: 100))),
        new(
            Id: "fast-reset",
            NameEn: "Fast Reset",
            NameVi: "Reset Nhanh",
            DescriptionEn: "50.0x EXP (35.0x Master), 300/350/380 reset curve, 8/10 pts/lv, 800/1000/1200 pts/reset, 30-reset Relife, 105% PvM & DEF.",
            DescriptionVi: "50.0x EXP (35.0x Master), mốc reset 300/350/380, 8/10 điểm/cấp, 800/1000/1200 điểm/reset, Relife 30 reset, 105% PvM & Thủ.",
            Options: new ProgressionTuningOptions(
                ExperienceRate: 50.0,
                MasterExperienceRate: 35.0,
                MaximumLevel: 400,
                MaximumMasterLevel: 200,
                MinimumMonsterLevelForMasterExperience: 90,
                PreventExperienceOverflow: false,
                MaximumResets: 0,
                Tier1RequiredLevel: 300,
                Tier1LevelAfterReset: 1,
                Tier1Zen: 1_000_000,
                Tier1ZenTimesResetNumber: false,
                Tier1Points: 800,
                Tier1DailyLimit: 0,
                Tier2RequiredLevel: 350,
                Tier2LevelAfterReset: 1,
                Tier2Zen: 2_500_000,
                Tier2ZenTimesResetNumber: true,
                Tier2Points: 1_000,
                Tier2DailyLimit: 0,
                Tier3RequiredLevel: 380,
                Tier3LevelAfterReset: 1,
                Tier3Zen: 5_000_000,
                Tier3ZenTimesResetNumber: true,
                Tier3Points: 1_200,
                Tier3DailyLimit: 50,
                RelifeEnabled: true,
                RelifeResetsNeeded: 30,
                RelifeRequiredLevel: 380,
                RelifeLevelAfterRelife: 1,
                RelifeZen: 15_000_000,
                RelifePointsPerRelife: 4_000,
                RelifeMaximumRelifes: 25,
                RelifeDailyLimit: 5,
                ClassRows: CreateDefaultClassProgressionRows(standardPointsPerLevel: 8, specialPointsPerLevel: 10, pvpPercent: 100, pvmPercent: 105, defensePercent: 105))),
    ];

    /// <summary>
    /// Returns <see langword="true"/> when a class line is introduced after Classic <c>0.97d</c>
    /// (Dark Lord = 16, Summoner = 20, Rage Fighter = 24).
    /// </summary>
    /// <param name="classLine">The base class line number.</param>
    /// <returns><see langword="true"/> if hidden in Classic <c>0.97d</c>; otherwise <see langword="false"/>.</returns>
    public static bool IsClassicHiddenClassLine(byte classLine)
        => classLine is 16 or 20 or 24;

    /// <summary>
    /// Returns <see langword="true"/> when a <see cref="CharacterClass"/> is hidden in Classic <c>0.97d</c>
    /// (master classes or classes belonging to Dark Lord, Summoner, or Rage Fighter lines).
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    /// <returns><see langword="true"/> if hidden in Classic <c>0.97d</c>; otherwise <see langword="false"/>.</returns>
    public static bool IsClassicHiddenCharacterClass(CharacterClass characterClass)
        => characterClass.IsMasterClass || IsClassicHiddenClassLine(RateTuningPlugIn.ResolveClassLine(characterClass.Number));

    /// <summary>Creates the canonical 7-class progression rows for presets and UI initialization.</summary>
    /// <param name="standardPointsPerLevel">Points per level for DW/DK/FE/SUM/RF.</param>
    /// <param name="specialPointsPerLevel">Points per level for MG/DL.</param>
    /// <param name="pvpPercent">PvP damage percentage.</param>
    /// <param name="pvmPercent">PvM damage percentage.</param>
    /// <param name="defensePercent">Defense multiplier percentage.</param>
    /// <returns>The 7 class progression rows.</returns>
    public static List<ClassProgressionRow> CreateDefaultClassProgressionRows(
        int standardPointsPerLevel = 5,
        int specialPointsPerLevel = 7,
        int pvpPercent = 100,
        int pvmPercent = 100,
        int defensePercent = 100) =>
    [
        new(0, "Dark Wizard / Soul Master / Grand Master", "Phù Thủy (DW / SM / GM)", standardPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
        new(4, "Dark Knight / Blade Knight / Blade Master", "Chiến Binh (DK / BK / BM)", standardPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
        new(8, "Fairy Elf / Muse Elf / High Elf", "Tiên Nữ (Elf / ME / HE)", standardPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
        new(12, "Magic Gladiator / Duel Master", "Đấu Sĩ (MG / DM)", specialPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
        new(16, "Dark Lord / Lord Emperor", "Chúa Tể (DL / LE)", specialPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
        new(20, "Summoner / Bloody Summoner / Dimension Master", "Thuật Sĩ (SUM / BS / DimM)", standardPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
        new(24, "Rage Fighter / Fist Master", "Thiết Binh (RF / FM)", standardPointsPerLevel, pvpPercent, pvmPercent, defensePercent),
    ];

    /// <summary>Validates progression, reset/relife curves, stat points, and class multipliers.</summary>
    /// <param name="options">The progression tuning options.</param>
    /// <param name="isClassic">Whether the host is running in Classic <c>0.97d</c> mode.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>Validation result.</returns>
    public static PresetValidationResult ValidateProgressionTuning(
        ProgressionTuningOptions options,
        bool isClassic,
        bool vi = false)
    {
        if (!IsValidBoundedDouble(options.ExperienceRate, MinExperienceRate, MaxExperienceRate))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số EXP phải từ {MinExperienceRate:0.#}x đến {MaxExperienceRate:N0}x."
                : $"EXP rate must be between {MinExperienceRate:0.#}x and {MaxExperienceRate:N0}x.");
        }

        if (options.MaximumLevel is < MinMaxLevel or > MaxMaxLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cấp độ tối đa phải từ {MinMaxLevel} đến {MaxMaxLevel}."
                : $"Max level must be between {MinMaxLevel} and {MaxMaxLevel}.");
        }

        if (!isClassic)
        {
            if (!IsValidBoundedDouble(options.MasterExperienceRate, MinExperienceRate, MaxExperienceRate))
            {
                return PresetValidationResult.Fail(vi
                    ? $"Hệ số Master EXP phải từ {MinExperienceRate:0.#}x đến {MaxExperienceRate:N0}x."
                    : $"Master EXP rate must be between {MinExperienceRate:0.#}x and {MaxExperienceRate:N0}x.");
            }

            if (options.MaximumMasterLevel is < MinMaxMasterLevel or > MaxMaxMasterLevel)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Cấp Master tối đa phải từ {MinMaxMasterLevel} đến {MaxMaxMasterLevel}."
                    : $"Max Master level must be between {MinMaxMasterLevel} and {MaxMaxMasterLevel}.");
            }

            if (options.MinimumMonsterLevelForMasterExperience is < MinMasterMonsterLevel or > MaxMasterMonsterLevel)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Cấp quái tối thiểu để nhận Master EXP phải từ {MinMasterMonsterLevel} đến {MaxMasterMonsterLevel}."
                    : $"Minimum monster level for Master EXP must be between {MinMasterMonsterLevel} and {MaxMasterMonsterLevel}.");
            }
        }

        if (options.MaximumResets is < 0 or > MaxMaximumResets)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn Reset tối đa phải từ 0 đến {MaxMaximumResets:N0}."
                : $"Maximum resets cap must be between 0 and {MaxMaximumResets:N0}.");
        }

        var tierChecks = new (string LabelEn, string LabelVi, int ReqLv, int AfterLv, int Zen, int Points, int Daily)[]
        {
            ("Tier 1 (0–49)", "Bậc 1 (0–49)", options.Tier1RequiredLevel, options.Tier1LevelAfterReset, options.Tier1Zen, options.Tier1Points, options.Tier1DailyLimit),
            ("Tier 2 (50–99)", "Bậc 2 (50–99)", options.Tier2RequiredLevel, options.Tier2LevelAfterReset, options.Tier2Zen, options.Tier2Points, options.Tier2DailyLimit),
            ("Tier 3 (100+)", "Bậc 3 (100+)", options.Tier3RequiredLevel, options.Tier3LevelAfterReset, options.Tier3Zen, options.Tier3Points, options.Tier3DailyLimit),
        };

        foreach (var t in tierChecks)
        {
            if (t.ReqLv is < MinResetRequiredLevel or > MaxResetRequiredLevel
                || t.AfterLv is < MinLevelAfterReset or > MaxLevelAfterReset)
            {
                return PresetValidationResult.Fail(vi
                    ? $"{t.LabelVi}: cấp yêu cầu ({MinResetRequiredLevel}–{MaxResetRequiredLevel}) hoặc cấp sau reset ({MinLevelAfterReset}–{MaxLevelAfterReset}) không hợp lệ."
                    : $"{t.LabelEn}: required level ({MinResetRequiredLevel}–{MaxResetRequiredLevel}) or level after reset ({MinLevelAfterReset}–{MaxLevelAfterReset}) is out of range.");
            }

            if (t.Zen is < 0 or > MaxResetZenCost
                || t.Points is < 0 or > MaxPointsPerReset
                || t.Daily is < 0 or > MaxDailyResets)
            {
                return PresetValidationResult.Fail(vi
                    ? $"{t.LabelVi}: Zen (0–{MaxResetZenCost:N0}), điểm ({0}–{MaxPointsPerReset:N0}) hoặc giới hạn ngày ({0}–{MaxDailyResets}) không hợp lệ."
                    : $"{t.LabelEn}: Zen (0–{MaxResetZenCost:N0}), points (0–{MaxPointsPerReset:N0}), or daily limit (0–{MaxDailyResets}) is out of range.");
            }
        }

        if (options.RelifeResetsNeeded is < MinRelifeResetsNeeded or > MaxRelifeResetsNeeded
            || options.RelifeRequiredLevel is < MinResetRequiredLevel or > MaxResetRequiredLevel
            || options.RelifeLevelAfterRelife is < MinLevelAfterReset or > MaxLevelAfterReset
            || options.RelifeZen is < 0 or > MaxResetZenCost
            || options.RelifePointsPerRelife is < 0 or > MaxPointsPerRelife
            || options.RelifeMaximumRelifes is < 0 or > MaxMaximumRelifes
            || options.RelifeDailyLimit is < 0 or > MaxDailyRelifes)
        {
            return PresetValidationResult.Fail(vi
                ? "Thông số đường cong Relife nằm ngoài giới hạn cho phép."
                : "Relife curve parameters are out of valid bounds.");
        }

        foreach (var row in options.ClassRows)
        {
            if (isClassic && IsClassicHiddenClassLine(row.ClassLine))
            {
                continue;
            }

            if (row.PointsPerLevel is < MinPointsPerLevelUp or > MaxPointsPerLevelUp)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Điểm cộng mỗi cấp của {row.NameVi} phải từ {MinPointsPerLevelUp} đến {MaxPointsPerLevelUp}."
                    : $"Points per level for {row.NameEn} must be between {MinPointsPerLevelUp} and {MaxPointsPerLevelUp}.");
            }

            if (row.PvpDamagePercent is < MinClassMultiplierPercent or > MaxClassMultiplierPercent
                || row.PvmDamagePercent is < MinClassMultiplierPercent or > MaxClassMultiplierPercent
                || row.DefensePercent is < MinClassMultiplierPercent or > MaxClassMultiplierPercent)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Hệ số PvP / PvM / Thủ của {row.NameVi} phải từ {MinClassMultiplierPercent}% đến {MaxClassMultiplierPercent}%."
                    : $"PvP / PvM / Defense multipliers for {row.NameEn} must be between {MinClassMultiplierPercent}% and {MaxClassMultiplierPercent}%.");
            }
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Computes a non-mutating preview of applying <paramref name="options"/> to <paramref name="state"/>.</summary>
    /// <param name="state">The progression state.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="isClassic">Whether the host is running in Classic <c>0.97d</c> mode.</param>
    /// <param name="vi">Whether to format labels in Vietnamese.</param>
    /// <returns>The preview summary.</returns>
    public static ProgressionPresetPreview PreviewProgressionTuning(
        ProgressionState state,
        ProgressionTuningOptions options,
        bool isClassic,
        bool vi = false)
    {
        var rows = new List<ProgressionPreviewRow>();
        var clampedCount = 0;

        var nextExp = Math.Round(Math.Clamp(options.ExperienceRate, MinExperienceRate, MaxExperienceRate), 2);
        if (Math.Abs(nextExp - options.ExperienceRate) > 0.001)
        {
            clampedCount++;
        }

        if (state.GameConfiguration is { } gc)
        {
            var nextMaxLv = Math.Clamp(options.MaximumLevel, MinMaxLevel, MaxMaxLevel);
            rows.Add(new ProgressionPreviewRow(
                "exp-rate",
                vi ? "EXP / Cấp tối đa" : "EXP Rate / Max Level",
                $"{gc.ExperienceRate:0.##}x / Lv {gc.MaximumLevel}",
                $"{nextExp:0.##}x / Lv {nextMaxLv}"));

            if (!isClassic)
            {
                var nextMasterExp = Math.Round(Math.Clamp(options.MasterExperienceRate, MinExperienceRate, MaxExperienceRate), 2);
                var nextMasterLv = Math.Clamp(options.MaximumMasterLevel, MinMaxMasterLevel, MaxMaxMasterLevel);
                rows.Add(new ProgressionPreviewRow(
                    "master-exp-rate",
                    vi ? "Master EXP / Cấp Master tối đa" : "Master EXP Rate / Max Master Lv",
                    $"{gc.MasterExperienceRate:0.##}x / ML {gc.MaximumMasterLevel}",
                    $"{nextMasterExp:0.##}x / ML {nextMasterLv}"));
            }
        }

        if (state.ResetOptions is { } reset)
        {
            var tier1 = reset.Tiers.ElementAtOrDefault(0);
            var tier2 = reset.Tiers.ElementAtOrDefault(1);
            var tier3 = reset.Tiers.ElementAtOrDefault(2);
            rows.Add(new ProgressionPreviewRow(
                "reset-curve-t1",
                vi ? "Reset Bậc 1 (0–49): Cấp / Zen / Điểm" : "Reset Tier 1 (0–49): Lv / Zen / Pts",
                tier1 is null ? "—" : $"Lv {tier1.RequiredLevel} / {tier1.Zen:N0} / {tier1.Points:N0}",
                $"Lv {Math.Clamp(options.Tier1RequiredLevel, MinResetRequiredLevel, MaxResetRequiredLevel)} / {Math.Clamp(options.Tier1Zen, 0, MaxResetZenCost):N0} / {Math.Clamp(options.Tier1Points, 0, MaxPointsPerReset):N0}"));
            rows.Add(new ProgressionPreviewRow(
                "reset-curve-t2",
                vi ? "Reset Bậc 2 (50–99): Cấp / Zen / Điểm" : "Reset Tier 2 (50–99): Lv / Zen / Pts",
                tier2 is null ? "—" : $"Lv {tier2.RequiredLevel} / {tier2.Zen:N0} / {tier2.Points:N0}",
                $"Lv {Math.Clamp(options.Tier2RequiredLevel, MinResetRequiredLevel, MaxResetRequiredLevel)} / {Math.Clamp(options.Tier2Zen, 0, MaxResetZenCost):N0} / {Math.Clamp(options.Tier2Points, 0, MaxPointsPerReset):N0}"));
            rows.Add(new ProgressionPreviewRow(
                "reset-curve-t3",
                vi ? "Reset Bậc 3 (100+): Cấp / Zen / Điểm" : "Reset Tier 3 (100+): Lv / Zen / Pts",
                tier3 is null ? "—" : $"Lv {tier3.RequiredLevel} / {tier3.Zen:N0} / {tier3.Points:N0}",
                $"Lv {Math.Clamp(options.Tier3RequiredLevel, MinResetRequiredLevel, MaxResetRequiredLevel)} / {Math.Clamp(options.Tier3Zen, 0, MaxResetZenCost):N0} / {Math.Clamp(options.Tier3Points, 0, MaxPointsPerReset):N0}"));
            rows.Add(new ProgressionPreviewRow(
                "relife-curve",
                vi ? "Relife: Mốc RS / Zen / Điểm" : "Relife: Resets / Zen / Pts",
                $"{reset.Relife.ResetsNeeded} RS / {reset.Relife.Zen:N0} / {reset.Relife.PointsPerRelife:N0}",
                $"{Math.Clamp(options.RelifeResetsNeeded, MinRelifeResetsNeeded, MaxRelifeResetsNeeded)} RS / {Math.Clamp(options.RelifeZen, 0, MaxResetZenCost):N0} / {Math.Clamp(options.RelifePointsPerRelife, 0, MaxPointsPerRelife):N0}"));
        }

        foreach (var row in options.ClassRows)
        {
            if (isClassic && IsClassicHiddenClassLine(row.ClassLine))
            {
                continue;
            }

            var currentPts = ReadClassPointsPerLevel(state.GameConfiguration, row.ClassLine, isClassic);
            var currentDefPct = ReadClassDefensePercent(state.GameConfiguration, row.ClassLine, isClassic);
            var rateEntry = state.RateTuning?.ClassDamageRates.FirstOrDefault(c => c.ClassLine == row.ClassLine);
            var currentPvp = rateEntry?.PvpDamagePercent ?? 100;
            var currentPvm = rateEntry?.PvmDamagePercent ?? 100;

            rows.Add(new ProgressionPreviewRow(
                $"class-{row.ClassLine}",
                vi ? row.NameVi : row.NameEn,
                $"{currentPts} pt/lv | PvP {currentPvp}% | PvM {currentPvm}% | DEF {currentDefPct}%",
                $"{Math.Clamp(row.PointsPerLevel, MinPointsPerLevelUp, MaxPointsPerLevelUp)} pt/lv | PvP {Math.Clamp(row.PvpDamagePercent, MinClassMultiplierPercent, MaxClassMultiplierPercent)}% | PvM {Math.Clamp(row.PvmDamagePercent, MinClassMultiplierPercent, MaxClassMultiplierPercent)}% | DEF {Math.Clamp(row.DefensePercent, MinClassMultiplierPercent, MaxClassMultiplierPercent)}%"));
        }

        return new ProgressionPresetPreview(rows.Count, clampedCount, rows);
    }

    /// <summary>Captures a rollback snapshot for Progression, Reset/Relife, and Class Multipliers.</summary>
    /// <param name="state">The current progression state.</param>
    /// <returns>The captured snapshot.</returns>
    public static ProgressionRollbackSnapshot CaptureProgressionSnapshot(ProgressionState state)
    {
        var tiers = state.ResetOptions?.Tiers
            .Select(t => new ResetTierSnapshot(t.FromResets, t.ToResets, t.RequiredLevel, t.LevelAfterReset, t.Zen, t.ZenTimesResetNumber, t.Points, t.DailyLimit))
            .ToList()
            ?? [];

        var relife = state.ResetOptions?.Relife is { } r
            ? new RelifeSnapshot(r.Enabled, r.ResetsNeeded, r.RequiredLevel, r.LevelAfterRelife, r.Zen, r.PointsPerRelife, r.MaximumRelifes, r.DailyLimit)
            : null;

        var classPoints = new List<(StatAttributeDefinition StatAttr, float BaseValue)>();
        var classDefense = new List<(AttributeRelationship Rel, float Operand)>();

        if (state.GameConfiguration is { } gc)
        {
            foreach (var cls in gc.CharacterClasses)
            {
                if (FindClassPointsPerLevelAttr(cls) is { } ptsAttr)
                {
                    classPoints.Add((ptsAttr, ptsAttr.BaseValue));
                }

                if (FindClassDefenseRelationship(cls) is { } defRel)
                {
                    classDefense.Add((defRel, defRel.InputOperand));
                }
            }
        }

        var classDamageRates = state.RateTuning?.ClassDamageRates
            .Select(c => (c.ClassLine, c.PvpDamagePercent, c.PvmDamagePercent))
            .ToList()
            ?? [];

        return new ProgressionRollbackSnapshot(
            ExperienceRate: state.GameConfiguration?.ExperienceRate,
            MasterExperienceRate: state.GameConfiguration?.MasterExperienceRate,
            MaximumLevel: state.GameConfiguration?.MaximumLevel,
            MaximumMasterLevel: state.GameConfiguration?.MaximumMasterLevel,
            MinimumMonsterLevelForMasterExperience: state.GameConfiguration?.MinimumMonsterLevelForMasterExperience,
            PreventExperienceOverflow: state.GameConfiguration?.PreventExperienceOverflow,
            MaximumResets: state.ResetOptions?.MaximumResets,
            Tiers: tiers,
            Relife: relife,
            ClassPoints: classPoints,
            ClassDefense: classDefense,
            ClassDamageRates: classDamageRates,
            RateTuningEnabled: state.RateTuning?.Enabled);
    }

    /// <summary>Restores a previously captured <see cref="ProgressionRollbackSnapshot"/>.</summary>
    /// <param name="state">The progression state to restore.</param>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <returns>The number of configuration sections restored.</returns>
    public static int RollbackProgressionSnapshot(ProgressionState state, ProgressionRollbackSnapshot snapshot)
    {
        var restored = 0;

        if (state.GameConfiguration is { } gc && snapshot.ExperienceRate.HasValue)
        {
            gc.ExperienceRate = snapshot.ExperienceRate.Value;
            gc.MasterExperienceRate = snapshot.MasterExperienceRate ?? gc.MasterExperienceRate;
            gc.MaximumLevel = snapshot.MaximumLevel ?? gc.MaximumLevel;
            gc.MaximumMasterLevel = snapshot.MaximumMasterLevel ?? gc.MaximumMasterLevel;
            gc.MinimumMonsterLevelForMasterExperience = snapshot.MinimumMonsterLevelForMasterExperience ?? gc.MinimumMonsterLevelForMasterExperience;
            gc.PreventExperienceOverflow = snapshot.PreventExperienceOverflow ?? gc.PreventExperienceOverflow;

            foreach (var (statAttr, baseVal) in snapshot.ClassPoints)
            {
                statAttr.BaseValue = baseVal;
            }

            foreach (var (rel, operand) in snapshot.ClassDefense)
            {
                rel.InputOperand = operand;
            }

            restored++;
        }

        if (state.ResetOptions is { } reset && snapshot.MaximumResets.HasValue)
        {
            reset.MaximumResets = snapshot.MaximumResets.Value;
            if (snapshot.Tiers.Count > 0)
            {
                reset.Tiers = snapshot.Tiers.Select(t => new ResetTier
                {
                    FromResets = t.FromResets,
                    ToResets = t.ToResets,
                    RequiredLevel = t.RequiredLevel,
                    LevelAfterReset = t.LevelAfterReset,
                    Zen = t.Zen,
                    ZenTimesResetNumber = t.ZenTimesResetNumber,
                    Points = t.Points,
                    DailyLimit = t.DailyLimit,
                }).ToList();
            }

            if (snapshot.Relife is { } r)
            {
                reset.Relife.Enabled = r.Enabled;
                reset.Relife.ResetsNeeded = r.ResetsNeeded;
                reset.Relife.RequiredLevel = r.RequiredLevel;
                reset.Relife.LevelAfterRelife = r.LevelAfterRelife;
                reset.Relife.Zen = r.Zen;
                reset.Relife.PointsPerRelife = r.PointsPerRelife;
                reset.Relife.MaximumRelifes = r.MaximumRelifes;
                reset.Relife.DailyLimit = r.DailyLimit;
            }

            restored++;
        }

        if (state.RateTuning is { } rt && snapshot.ClassDamageRates.Count > 0)
        {
            rt.Enabled = snapshot.RateTuningEnabled ?? rt.Enabled;
            foreach (var (line, pvp, pvm) in snapshot.ClassDamageRates)
            {
                if (rt.ClassDamageRates.FirstOrDefault(c => c.ClassLine == line) is { } entry)
                {
                    entry.PvpDamagePercent = pvp;
                    entry.PvmDamagePercent = pvm;
                }
            }

            restored++;
        }

        return restored;
    }

    /// <summary>Applies <paramref name="options"/> safely across EXP, Reset/Relife, Stat Points, and Class Multipliers.</summary>
    /// <param name="state">The progression state to mutate.</param>
    /// <param name="options">The tuning options.</param>
    /// <param name="isClassic">Whether the host is running in Classic <c>0.97d</c> mode.</param>
    /// <param name="vi">Whether to localize validation errors in Vietnamese.</param>
    /// <returns>The apply result.</returns>
    public static ProgressionPresetApplyResult ApplyProgressionTuning(
        ProgressionState state,
        ProgressionTuningOptions options,
        bool isClassic,
        bool vi = false)
    {
        var validation = ValidateProgressionTuning(options, isClassic, vi);
        if (!validation.IsValid)
        {
            return new ProgressionPresetApplyResult(false, validation.ErrorMessage, 0, 0, null);
        }

        var snapshot = CaptureProgressionSnapshot(state);
        var updatedSections = 0;
        var updatedClasses = 0;

        if (state.GameConfiguration is { } gc)
        {
            gc.ExperienceRate = (float)Math.Round(Math.Clamp(options.ExperienceRate, MinExperienceRate, MaxExperienceRate), 2);
            gc.MaximumLevel = (short)Math.Clamp(options.MaximumLevel, MinMaxLevel, MaxMaxLevel);
            gc.PreventExperienceOverflow = options.PreventExperienceOverflow;

            if (!isClassic)
            {
                gc.MasterExperienceRate = (float)Math.Round(Math.Clamp(options.MasterExperienceRate, MinExperienceRate, MaxExperienceRate), 2);
                gc.MaximumMasterLevel = (short)Math.Clamp(options.MaximumMasterLevel, MinMaxMasterLevel, MaxMaxMasterLevel);
                gc.MinimumMonsterLevelForMasterExperience = (byte)Math.Clamp(options.MinimumMonsterLevelForMasterExperience, MinMasterMonsterLevel, MaxMasterMonsterLevel);
            }

            foreach (var cls in gc.CharacterClasses)
            {
                if (isClassic && IsClassicHiddenCharacterClass(cls))
                {
                    continue;
                }

                var line = RateTuningPlugIn.ResolveClassLine(cls.Number);
                var row = options.ClassRows.FirstOrDefault(r => r.ClassLine == line);
                if (row is null)
                {
                    continue;
                }

                var touched = false;
                if (FindClassPointsPerLevelAttr(cls) is { } ptsAttr)
                {
                    ptsAttr.BaseValue = Math.Clamp(row.PointsPerLevel, MinPointsPerLevelUp, MaxPointsPerLevelUp);
                    touched = true;
                }

                if (FindClassDefenseRelationship(cls) is { } defRel)
                {
                    var defPct = Math.Clamp(row.DefensePercent, MinClassMultiplierPercent, MaxClassMultiplierPercent);
                    defRel.InputOperand = (float)Math.Round(DefaultDefenseFinalOperand * (defPct / 100f), 4);
                    touched = true;
                }

                if (touched)
                {
                    updatedClasses++;
                }
            }

            updatedSections++;
        }

        if (state.ResetOptions is { } reset)
        {
            reset.MaximumResets = Math.Clamp(options.MaximumResets, 0, MaxMaximumResets);
            if (reset.Tiers.Count < 3)
            {
                reset.Tiers = ResetOptionsConfiguration.DefaultTiers();
            }

            ApplyTier(reset.Tiers[0], 0, 49, options.Tier1RequiredLevel, options.Tier1LevelAfterReset, options.Tier1Zen, options.Tier1ZenTimesResetNumber, options.Tier1Points, options.Tier1DailyLimit);
            ApplyTier(reset.Tiers[1], 50, 99, options.Tier2RequiredLevel, options.Tier2LevelAfterReset, options.Tier2Zen, options.Tier2ZenTimesResetNumber, options.Tier2Points, options.Tier2DailyLimit);
            ApplyTier(reset.Tiers[2], 100, -1, options.Tier3RequiredLevel, options.Tier3LevelAfterReset, options.Tier3Zen, options.Tier3ZenTimesResetNumber, options.Tier3Points, options.Tier3DailyLimit);

            reset.Relife.Enabled = options.RelifeEnabled;
            reset.Relife.ResetsNeeded = Math.Clamp(options.RelifeResetsNeeded, MinRelifeResetsNeeded, MaxRelifeResetsNeeded);
            reset.Relife.RequiredLevel = Math.Clamp(options.RelifeRequiredLevel, MinResetRequiredLevel, MaxResetRequiredLevel);
            reset.Relife.LevelAfterRelife = Math.Clamp(options.RelifeLevelAfterRelife, MinLevelAfterReset, MaxLevelAfterReset);
            reset.Relife.Zen = Math.Clamp(options.RelifeZen, 0, MaxResetZenCost);
            reset.Relife.PointsPerRelife = Math.Clamp(options.RelifePointsPerRelife, 0, MaxPointsPerRelife);
            reset.Relife.MaximumRelifes = Math.Clamp(options.RelifeMaximumRelifes, 0, MaxMaximumRelifes);
            reset.Relife.DailyLimit = Math.Clamp(options.RelifeDailyLimit, 0, MaxDailyRelifes);
            updatedSections++;
        }

        if (state.RateTuning is { } rt)
        {
            if (rt.ClassDamageRates.Count == 0)
            {
                rt.ClassDamageRates = RateTuningConfiguration.CreateDefaultClassRates();
            }

            var anyNonDefault = false;
            foreach (var row in options.ClassRows)
            {
                if (isClassic && IsClassicHiddenClassLine(row.ClassLine))
                {
                    continue;
                }

                if (rt.ClassDamageRates.FirstOrDefault(c => c.ClassLine == row.ClassLine) is { } entry)
                {
                    entry.PvpDamagePercent = Math.Clamp(row.PvpDamagePercent, MinClassMultiplierPercent, MaxClassMultiplierPercent);
                    entry.PvmDamagePercent = Math.Clamp(row.PvmDamagePercent, MinClassMultiplierPercent, MaxClassMultiplierPercent);
                    if (entry.PvpDamagePercent != 100 || entry.PvmDamagePercent != 100)
                    {
                        anyNonDefault = true;
                    }
                }
            }

            if (anyNonDefault)
            {
                rt.Enabled = true;
            }

            updatedSections++;
        }

        return new ProgressionPresetApplyResult(true, null, updatedSections, updatedClasses, snapshot);
    }

    /// <summary>Resets Progression, Reset/Relife Curves &amp; Class Multipliers to Classic Hard defaults.</summary>
    /// <param name="state">The progression state to reset.</param>
    /// <param name="isClassic">Whether the host is running in Classic <c>0.97d</c> mode.</param>
    /// <returns>The apply result containing a rollback snapshot.</returns>
    public static ProgressionPresetApplyResult ResetProgressionToDefaults(ProgressionState state, bool isClassic)
        => ApplyProgressionTuning(state, ProgressionPresets[0].Options, isClassic);

    /// <summary>Reads the current <c>PointsPerLevelUp</c> for a base class line.</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="classLine">The base class line.</param>
    /// <param name="isClassic">Whether Classic mode is active.</param>
    /// <returns>The points per level, or default (7 for MG/DL, 5 otherwise).</returns>
    public static int ReadClassPointsPerLevel(GameConfiguration? config, byte classLine, bool isClassic)
    {
        if (config is not null)
        {
            var match = config.CharacterClasses
                .Where(c => (!isClassic || !IsClassicHiddenCharacterClass(c)) && RateTuningPlugIn.ResolveClassLine(c.Number) == classLine)
                .OrderBy(c => c.Number)
                .Select(FindClassPointsPerLevelAttr)
                .FirstOrDefault(a => a is not null);
            if (match is not null)
            {
                return Math.Clamp((int)Math.Round(match.BaseValue), MinPointsPerLevelUp, MaxPointsPerLevelUp);
            }
        }

        return classLine is 12 or 16 ? 7 : 5;
    }

    /// <summary>Reads the current Defense multiplier percentage for a base class line (100% = <c>0.5f</c>).</summary>
    /// <param name="config">The game configuration.</param>
    /// <param name="classLine">The base class line.</param>
    /// <param name="isClassic">Whether Classic mode is active.</param>
    /// <returns>The defense percentage (10..500, default 100).</returns>
    public static int ReadClassDefensePercent(GameConfiguration? config, byte classLine, bool isClassic)
    {
        if (config is not null)
        {
            var match = config.CharacterClasses
                .Where(c => (!isClassic || !IsClassicHiddenCharacterClass(c)) && RateTuningPlugIn.ResolveClassLine(c.Number) == classLine)
                .OrderBy(c => c.Number)
                .Select(FindClassDefenseRelationship)
                .FirstOrDefault(r => r is not null);
            if (match is not null && match.InputOperand > 0f)
            {
                return Math.Clamp((int)Math.Round((match.InputOperand / DefaultDefenseFinalOperand) * 100f), MinClassMultiplierPercent, MaxClassMultiplierPercent);
            }
        }

        return 100;
    }

    private static StatAttributeDefinition? FindClassPointsPerLevelAttr(CharacterClass cls)
        => cls.StatAttributes?.FirstOrDefault(a =>
            a.Attribute is { } attr
            && (attr.Id == Stats.PointsPerLevelUp.Id || string.Equals(attr.Designation, Stats.PointsPerLevelUp.Designation, StringComparison.OrdinalIgnoreCase)));

    private static AttributeRelationship? FindClassDefenseRelationship(CharacterClass cls)
        => cls.AttributeCombinations?.FirstOrDefault(r =>
            r.TargetAttribute is { } target
            && r.InputAttribute is { } input
            && (target.Id == Stats.DefenseFinal.Id || string.Equals(target.Designation, Stats.DefenseFinal.Designation, StringComparison.OrdinalIgnoreCase))
            && (input.Id == Stats.DefenseBase.Id || string.Equals(input.Designation, Stats.DefenseBase.Designation, StringComparison.OrdinalIgnoreCase)));

    private static void ApplyTier(
        ResetTier tier,
        int fromResets,
        int toResets,
        int reqLevel,
        int levelAfter,
        int zen,
        bool zenTimesReset,
        int points,
        int dailyLimit)
    {
        tier.FromResets = fromResets;
        tier.ToResets = toResets;
        tier.RequiredLevel = Math.Clamp(reqLevel, MinResetRequiredLevel, MaxResetRequiredLevel);
        tier.LevelAfterReset = Math.Clamp(levelAfter, MinLevelAfterReset, MaxLevelAfterReset);
        tier.Zen = Math.Clamp(zen, 0, MaxResetZenCost);
        tier.ZenTimesResetNumber = zenTimesReset;
        tier.Points = Math.Clamp(points, 0, MaxPointsPerReset);
        tier.DailyLimit = Math.Clamp(dailyLimit, 0, MaxDailyResets);
    }

    /// <summary>Mutable container of Character Progression, Reset/Relife, and Class Multiplier configurations.</summary>
    public sealed class ProgressionState
    {
        /// <summary>Gets or sets the game configuration (EXP rates, max levels, and character classes).</summary>
        public GameConfiguration? GameConfiguration { get; set; }

        /// <summary>Gets or sets the reset/relife configuration.</summary>
        public ResetOptionsConfiguration? ResetOptions { get; set; }

        /// <summary>Gets or sets the rate tuning configuration (class PvP/PvM damage multipliers).</summary>
        public RateTuningConfiguration? RateTuning { get; set; }
    }

    /// <summary>Per-class row for stat points per level, PvP/PvM damage, and defense multiplier.</summary>
    public sealed class ClassProgressionRow
    {
        /// <summary>Initializes a new instance of the <see cref="ClassProgressionRow"/> class.</summary>
        public ClassProgressionRow()
        {
        }

        /// <summary>Initializes a new instance of the <see cref="ClassProgressionRow"/> class.</summary>
        public ClassProgressionRow(
            byte classLine,
            string nameEn,
            string nameVi,
            int pointsPerLevel,
            int pvpDamagePercent,
            int pvmDamagePercent,
            int defensePercent)
        {
            this.ClassLine = classLine;
            this.NameEn = nameEn;
            this.NameVi = nameVi;
            this.PointsPerLevel = pointsPerLevel;
            this.PvpDamagePercent = pvpDamagePercent;
            this.PvmDamagePercent = pvmDamagePercent;
            this.DefensePercent = defensePercent;
        }

        /// <summary>Gets or sets the base class line (0=DW, 4=DK, 8=FE, 12=MG, 16=DL, 20=SUM, 24=RF).</summary>
        public byte ClassLine { get; set; }

        /// <summary>Gets or sets the English class line label.</summary>
        public string NameEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese class line label.</summary>
        public string NameVi { get; set; } = string.Empty;

        /// <summary>Gets or sets stat points granted per level up (1..100).</summary>
        public int PointsPerLevel { get; set; } = 5;

        /// <summary>Gets or sets PvP damage multiplier percentage (10..500).</summary>
        public int PvpDamagePercent { get; set; } = 100;

        /// <summary>Gets or sets PvM damage multiplier percentage (10..500).</summary>
        public int PvmDamagePercent { get; set; } = 100;

        /// <summary>Gets or sets defense multiplier percentage (10..500).</summary>
        public int DefensePercent { get; set; } = 100;

        /// <summary>Creates a shallow copy of this row.</summary>
        public ClassProgressionRow Clone() => new(
            this.ClassLine,
            this.NameEn,
            this.NameVi,
            this.PointsPerLevel,
            this.PvpDamagePercent,
            this.PvmDamagePercent,
            this.DefensePercent);
    }

    /// <summary>Progression, Reset/Relife Curves &amp; Class Multipliers tuning options.</summary>
    public sealed record ProgressionTuningOptions(
        double ExperienceRate,
        double MasterExperienceRate,
        int MaximumLevel,
        int MaximumMasterLevel,
        int MinimumMonsterLevelForMasterExperience,
        bool PreventExperienceOverflow,
        int MaximumResets,
        int Tier1RequiredLevel,
        int Tier1LevelAfterReset,
        int Tier1Zen,
        bool Tier1ZenTimesResetNumber,
        int Tier1Points,
        int Tier1DailyLimit,
        int Tier2RequiredLevel,
        int Tier2LevelAfterReset,
        int Tier2Zen,
        bool Tier2ZenTimesResetNumber,
        int Tier2Points,
        int Tier2DailyLimit,
        int Tier3RequiredLevel,
        int Tier3LevelAfterReset,
        int Tier3Zen,
        bool Tier3ZenTimesResetNumber,
        int Tier3Points,
        int Tier3DailyLimit,
        bool RelifeEnabled,
        int RelifeResetsNeeded,
        int RelifeRequiredLevel,
        int RelifeLevelAfterRelife,
        int RelifeZen,
        int RelifePointsPerRelife,
        int RelifeMaximumRelifes,
        int RelifeDailyLimit,
        IReadOnlyList<ClassProgressionRow> ClassRows);

    /// <summary>Named Progression preset definition.</summary>
    public sealed record ProgressionPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        ProgressionTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for Progression &amp; Class tuning.</summary>
    public sealed record ProgressionPreviewRow(
        string Id,
        string Label,
        string CurrentValue,
        string NextValue);

    /// <summary>Non-mutating Progression preset preview.</summary>
    public sealed record ProgressionPresetPreview(
        int RowCount,
        int ClampedCount,
        IReadOnlyList<ProgressionPreviewRow> Rows);

    /// <summary>Snapshot of a single reset tier.</summary>
    public sealed record ResetTierSnapshot(
        int FromResets,
        int ToResets,
        int RequiredLevel,
        int LevelAfterReset,
        int Zen,
        bool ZenTimesResetNumber,
        int Points,
        int DailyLimit);

    /// <summary>Snapshot of relife options.</summary>
    public sealed record RelifeSnapshot(
        bool Enabled,
        int ResetsNeeded,
        int RequiredLevel,
        int LevelAfterRelife,
        int Zen,
        int PointsPerRelife,
        int MaximumRelifes,
        int DailyLimit);

    /// <summary>Rollback snapshot captured before applying or resetting Progression tuning.</summary>
    public sealed record ProgressionRollbackSnapshot(
        float? ExperienceRate,
        float? MasterExperienceRate,
        short? MaximumLevel,
        short? MaximumMasterLevel,
        byte? MinimumMonsterLevelForMasterExperience,
        bool? PreventExperienceOverflow,
        int? MaximumResets,
        IReadOnlyList<ResetTierSnapshot> Tiers,
        RelifeSnapshot? Relife,
        IReadOnlyList<(StatAttributeDefinition StatAttr, float BaseValue)> ClassPoints,
        IReadOnlyList<(AttributeRelationship Rel, float Operand)> ClassDefense,
        IReadOnlyList<(byte ClassLine, int PvpPercent, int PvmPercent)> ClassDamageRates,
        bool? RateTuningEnabled);

    /// <summary>Result of applying or resetting Progression tuning.</summary>
    public sealed record ProgressionPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedSectionsCount,
        int UpdatedClassesCount,
        ProgressionRollbackSnapshot? RollbackSnapshot);

    // =====================================================================
    // UX-RAW-07: Cash Shop, VIP & WebShop Pricing Safety
    // =====================================================================

    /// <summary>Minimum allowed shop/VIP price (0 = free/non-negative).</summary>
    public const int MinShopPrice = 0;

    /// <summary>Maximum allowed shop/VIP price.</summary>
    public const int MaxShopPrice = 1_000_000;

    /// <summary>Minimum allowed discount percentage.</summary>
    public const int MinDiscountPercent = 0;

    /// <summary>Maximum allowed discount percentage (capped at 90% for pricing safety).</summary>
    public const int MaxDiscountPercent = 90;

    /// <summary>Maximum allowed item/VIP duration in days.</summary>
    public const int MaxShopDurationDays = 3_650;

    /// <summary>Maximum allowed item duration in seconds (3,650 days).</summary>
    public const int MaxShopDurationSeconds = MaxShopDurationDays * 86_400;

    /// <summary>
    /// Built-in presets for Cash Shop, VIP &amp; WebShop Pricing Safety (<c>UX-RAW-07</c>).
    /// </summary>
    public static IReadOnlyList<ShopVipPresetDefinition> ShopVipPresets { get; } =
    [
        new(
            Id: "standard-retail",
            NameEn: "Standard Retail (0% Off)",
            NameVi: "Giá Bán Lẻ Chuẩn (Giảm 0%)",
            DescriptionEn: "0% discount, default VIP prices (100/200/300 WCoinC per 7d), 1.00x Cash Shop prices.",
            DescriptionVi: "Giảm 0%, giá VIP mặc định (100/200/300 WCoinC / 7 ngày), giá Cash Shop 1.00x.",
            Options: new ShopVipTuningOptions(
                GlobalDiscountPercent: 0,
                VipEnabled: false,
                VipShowChatBadge: true,
                VipBronzeWeeklyPrice: 100,
                VipSilverWeeklyPrice: 200,
                VipGoldWeeklyPrice: 300,
                CashShopPriceMultiplier: 1.00,
                Items: CreateDefaultShopPricingRows())),
        new(
            Id: "launch-promo-15",
            NameEn: "Launch Promo (-15%)",
            NameVi: "Khuyến Mãi Khai Trương (-15%)",
            DescriptionEn: "15% discount across Cash Shop, VIP & WebShop items with VIP enabled.",
            DescriptionVi: "Giảm 15% toàn bộ Cash Shop, VIP & WebShop và bật mua VIP.",
            Options: new ShopVipTuningOptions(
                GlobalDiscountPercent: 15,
                VipEnabled: true,
                VipShowChatBadge: true,
                VipBronzeWeeklyPrice: 100,
                VipSilverWeeklyPrice: 200,
                VipGoldWeeklyPrice: 300,
                CashShopPriceMultiplier: 1.00,
                Items: CreateDefaultShopPricingRows(discountPercent: 15))),
        new(
            Id: "weekend-flash-30",
            NameEn: "Weekend Flash Sale (-30%)",
            NameVi: "Giảm Giá Cuối Tuần (-30%)",
            DescriptionEn: "30% weekend discount previewed safely with non-negative bounds and permanent-item checks.",
            DescriptionVi: "Giảm 30% cuối tuần với kiểm tra giá không âm và chặn vật phẩm vĩnh viễn có thời hạn.",
            Options: new ShopVipTuningOptions(
                GlobalDiscountPercent: 30,
                VipEnabled: true,
                VipShowChatBadge: true,
                VipBronzeWeeklyPrice: 100,
                VipSilverWeeklyPrice: 200,
                VipGoldWeeklyPrice: 300,
                CashShopPriceMultiplier: 1.00,
                Items: CreateDefaultShopPricingRows(discountPercent: 30))),
        new(
            Id: "vip-boost-20",
            NameEn: "VIP Value Pack (-20%)",
            NameVi: "Gói Ưu Đãi VIP (-20%)",
            DescriptionEn: "20% discount with lower VIP weekly base prices (80/160/240 WCoinC).",
            DescriptionVi: "Giảm 20% kèm giá gốc VIP tuần ưu đãi hơn (80/160/240 WCoinC).",
            Options: new ShopVipTuningOptions(
                GlobalDiscountPercent: 20,
                VipEnabled: true,
                VipShowChatBadge: true,
                VipBronzeWeeklyPrice: 80,
                VipSilverWeeklyPrice: 160,
                VipGoldWeeklyPrice: 240,
                CashShopPriceMultiplier: 1.00,
                Items: CreateDefaultShopPricingRows(discountPercent: 20))),
    ];

    /// <summary>Creates the default Cash Shop, VIP &amp; WebShop pricing safety rows.</summary>
    public static List<ShopPricingItemRow> CreateDefaultShopPricingRows(int discountPercent = 0)
    {
        var clampedDiscount = Math.Clamp(discountPercent, MinDiscountPercent, MaxDiscountPercent);
        return
        [
            new(
                Id: "cashshop-seal-7d",
                Channel: ShopPricingChannel.CashShop,
                NameEn: "Seal of Ascension (7d)",
                NameVi: "Bùa Thăng Cấp (7 ngày)",
                OriginalPrice: 200,
                DiscountPercent: clampedDiscount,
                IsPermanent: false,
                DurationDays: 7,
                DurationSeconds: 0,
                CoinType: CashShopCoinType.WCoinC),
            new(
                Id: "cashshop-pet-perm",
                Channel: ShopPricingChannel.CashShop,
                NameEn: "Panda Pet (Permanent)",
                NameVi: "Thú Cưng Gấu Trúc (Vĩnh viễn)",
                OriginalPrice: 500,
                DiscountPercent: clampedDiscount,
                IsPermanent: true,
                DurationDays: 0,
                DurationSeconds: 0,
                CoinType: CashShopCoinType.WCoinC),
            new(
                Id: "vip-bronze-7d",
                Channel: ShopPricingChannel.Vip,
                NameEn: "VIP Bronze (7d)",
                NameVi: "VIP Đồng (7 ngày)",
                OriginalPrice: 100,
                DiscountPercent: clampedDiscount,
                IsPermanent: false,
                DurationDays: 7,
                DurationSeconds: 0,
                CoinType: CashShopCoinType.WCoinC),
            new(
                Id: "webshop-ticket-perm",
                Channel: ShopPricingChannel.WebShop,
                NameEn: "WebShop Name Change Ticket (Permanent)",
                NameVi: "Thẻ Đổi Tên WebShop (Vĩnh viễn)",
                OriginalPrice: 300,
                DiscountPercent: clampedDiscount,
                IsPermanent: true,
                DurationDays: 0,
                DurationSeconds: 0,
                CoinType: CashShopCoinType.WCoinC),
        ];
    }

    /// <summary>
    /// Calculates the non-negative discounted price for <paramref name="originalPrice"/> and <paramref name="discountPercent"/>.
    /// </summary>
    public static int CalculateDiscountedPrice(int originalPrice, int discountPercent)
    {
        if (originalPrice <= 0)
        {
            return 0;
        }

        var clampedDiscount = Math.Clamp(discountPercent, MinDiscountPercent, MaxDiscountPercent);
        var effective = (int)Math.Round(originalPrice * (100 - clampedDiscount) / 100.0, MidpointRounding.AwayFromZero);
        return Math.Clamp(effective, MinShopPrice, MaxShopPrice);
    }

    /// <summary>
    /// Validates Cash Shop, VIP &amp; WebShop pricing safety options, rejecting negative prices and timed permanent items.
    /// </summary>
    public static PresetValidationResult ValidateShopVipTuning(ShopVipTuningOptions options, bool vi = false)
    {
        if (options.GlobalDiscountPercent < MinDiscountPercent || options.GlobalDiscountPercent > MaxDiscountPercent)
        {
            return PresetValidationResult.Fail(vi
                ? $"Phần trăm giảm giá chung phải từ {MinDiscountPercent}% đến {MaxDiscountPercent}%."
                : $"Global discount percentage must be between {MinDiscountPercent}% and {MaxDiscountPercent}%.");
        }

        if (options.CashShopPriceMultiplier < MinMultiplier || options.CashShopPriceMultiplier > MaxMultiplier)
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số giá Cash Shop phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Cash Shop price multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (options.VipBronzeWeeklyPrice < MinShopPrice || options.VipBronzeWeeklyPrice > MaxShopPrice
            || options.VipSilverWeeklyPrice < MinShopPrice || options.VipSilverWeeklyPrice > MaxShopPrice
            || options.VipGoldWeeklyPrice < MinShopPrice || options.VipGoldWeeklyPrice > MaxShopPrice)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giá VIP không được âm (phải từ {MinShopPrice:N0} – {MaxShopPrice:N0})."
                : $"VIP price cannot be negative (must be {MinShopPrice:N0} – {MaxShopPrice:N0}).");
        }

        foreach (var item in options.Items)
        {
            var itemName = vi ? item.NameVi : item.NameEn;
            if (item.OriginalPrice < MinShopPrice || item.OriginalPrice > MaxShopPrice)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Giá cho '{itemName}' không được âm hoặc vượt giới hạn ({MinShopPrice:N0} – {MaxShopPrice:N0}, hiện nhập {item.OriginalPrice})."
                    : $"Price for '{itemName}' cannot be negative or exceed bounds ({MinShopPrice:N0} – {MaxShopPrice:N0}, got {item.OriginalPrice}).");
            }

            if (item.DiscountPercent < MinDiscountPercent || item.DiscountPercent > MaxDiscountPercent)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Giảm giá cho '{itemName}' phải từ {MinDiscountPercent}% đến {MaxDiscountPercent}%."
                    : $"Discount for '{itemName}' must be between {MinDiscountPercent}% and {MaxDiscountPercent}%.");
            }

            if (item.DurationDays < 0 || item.DurationDays > MaxShopDurationDays
                || item.DurationSeconds < 0 || item.DurationSeconds > MaxShopDurationSeconds)
            {
                return PresetValidationResult.Fail(vi
                    ? $"Thời hạn cho '{itemName}' không hợp lệ (không được âm)."
                    : $"Duration for '{itemName}' is invalid (cannot be negative).");
            }

            if (item.IsPermanent && (item.DurationDays > 0 || item.DurationSeconds > 0))
            {
                return PresetValidationResult.Fail(vi
                    ? $"'{itemName}' được đánh dấu Vĩnh viễn nên không thể có thời hạn khác 0 ({item.DurationDays} ngày / {item.DurationSeconds} giây)."
                    : $"'{itemName}' is marked Permanent and cannot have a non-zero duration ({item.DurationDays}d / {item.DurationSeconds}s).");
            }
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>
    /// Validates a <see cref="CashShopConfiguration"/> and <see cref="VipConfiguration"/> state for negative prices or invalid durations.
    /// </summary>
    public static PresetValidationResult ValidateShopVipState(ShopVipState state, bool vi = false)
    {
        if (state.CashShopConfiguration is { } cashShop)
        {
            foreach (var package in cashShop.Packages)
            {
                if (package.IsBundle && package.Price < MinShopPrice)
                {
                    return PresetValidationResult.Fail(vi
                        ? $"Giá gói Cash Shop #{package.PackageSequence} không được âm ({package.Price})."
                        : $"Cash Shop bundle #{package.PackageSequence} price cannot be negative ({package.Price}).");
                }

                foreach (var product in package.Products)
                {
                    if (!package.IsBundle && product.Price < MinShopPrice)
                    {
                        return PresetValidationResult.Fail(vi
                            ? $"Giá sản phẩm Cash Shop #{product.PriceSequence} không được âm ({product.Price})."
                            : $"Cash Shop product #{product.PriceSequence} price cannot be negative ({product.Price}).");
                    }

                    if (product.Duration < TimeSpan.Zero)
                    {
                        return PresetValidationResult.Fail(vi
                            ? $"Thời hạn sản phẩm Cash Shop #{product.PriceSequence} không được âm."
                            : $"Cash Shop product #{product.PriceSequence} duration cannot be negative.");
                    }
                }
            }
        }

        if (state.VipConfiguration is { } vip)
        {
            foreach (var level in vip.Levels)
            {
                foreach (var offer in level.Offers)
                {
                    if (offer.Price < MinShopPrice)
                    {
                        var tierName = vi ? level.NameVi : level.NameEn;
                        return PresetValidationResult.Fail(vi
                            ? $"Giá gói VIP {tierName} ({offer.Days} ngày) không được âm ({offer.Price})."
                            : $"VIP {tierName} ({offer.Days}d) offer price cannot be negative ({offer.Price}).");
                    }

                    if (offer.Days <= 0)
                    {
                        var tierName = vi ? level.NameVi : level.NameEn;
                        return PresetValidationResult.Fail(vi
                            ? $"Số ngày gói VIP {tierName} phải lớn hơn 0."
                            : $"VIP {tierName} offer days must be greater than 0.");
                    }
                }
            }
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>
    /// Builds a non-mutating preview of Cash Shop, VIP &amp; WebShop pricing safety, discount %, and permanent vs timed rules.
    /// </summary>
    public static ShopVipPresetPreview PreviewShopVipTuning(
        ShopVipState state,
        ShopVipTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateShopVipTuning(options, vi);
        var rows = new List<ShopVipPreviewRow>();
        var violationCount = 0;

        string ChannelLabel(ShopPricingChannel ch) => ch switch
        {
            ShopPricingChannel.CashShop => "Cash Shop",
            ShopPricingChannel.Vip => "VIP",
            ShopPricingChannel.WebShop => "WebShop",
            _ => "Shop",
        };

        // 1. Per-item Cash Shop / VIP / WebShop safety rows
        foreach (var item in options.Items)
        {
            var isNegative = item.OriginalPrice < MinShopPrice || item.OriginalPrice > MaxShopPrice;
            var isTimedPermanent = item.IsPermanent && (item.DurationDays > 0 || item.DurationSeconds > 0);
            var hasViolation = isNegative || isTimedPermanent || item.DurationDays < 0 || item.DurationSeconds < 0;
            if (hasViolation)
            {
                violationCount++;
            }

            var safeOriginal = Math.Max(0, item.OriginalPrice);
            var effective = CalculateDiscountedPrice(safeOriginal, item.DiscountPercent);
            var durationSummary = item.IsPermanent
                ? (isTimedPermanent
                    ? (vi ? $"Vĩnh viễn + {item.DurationDays}d/{item.DurationSeconds}s (LỖI)" : $"Permanent + {item.DurationDays}d/{item.DurationSeconds}s (INVALID)")
                    : (vi ? "Vĩnh viễn (0s)" : "Permanent (0s)"))
                : (item.DurationDays > 0
                    ? (vi ? $"{item.DurationDays} ngày" : $"{item.DurationDays}d")
                    : (vi ? $"{item.DurationSeconds} giây" : $"{item.DurationSeconds}s"));

            rows.Add(new ShopVipPreviewRow(
                Id: $"item-{item.Id}",
                ChannelLabel: ChannelLabel(item.Channel),
                Label: vi ? item.NameVi : item.NameEn,
                OriginalPrice: item.OriginalPrice,
                DiscountPercent: item.DiscountPercent,
                EffectivePrice: effective,
                DurationSummary: durationSummary,
                HasViolation: hasViolation));
        }

        // 2. VIP tier weekly/monthly/quarterly preview
        var vipBasePrices = new (int Id, string En, string Vi, int WeeklyPrice)[]
        {
            (1, "VIP Bronze (7d)", "VIP Đồng (7 ngày)", options.VipBronzeWeeklyPrice),
            (2, "VIP Silver (7d)", "VIP Bạc (7 ngày)", options.VipSilverWeeklyPrice),
            (3, "VIP Gold (7d)", "VIP Vàng (7 ngày)", options.VipGoldWeeklyPrice),
        };

        foreach (var tier in vipBasePrices)
        {
            var hasViolation = tier.WeeklyPrice < MinShopPrice || tier.WeeklyPrice > MaxShopPrice;
            if (hasViolation)
            {
                violationCount++;
            }

            var safeOriginal = Math.Max(0, tier.WeeklyPrice);
            var effective = CalculateDiscountedPrice(safeOriginal, options.GlobalDiscountPercent);
            rows.Add(new ShopVipPreviewRow(
                Id: $"vip-tier-{tier.Id}",
                ChannelLabel: "VIP",
                Label: vi ? tier.Vi : tier.En,
                OriginalPrice: tier.WeeklyPrice,
                DiscountPercent: options.GlobalDiscountPercent,
                EffectivePrice: effective,
                DurationSummary: vi ? "7 ngày" : "7d",
                HasViolation: hasViolation));
        }

        // 3. Loaded Cash Shop packages preview (if any)
        if (state.CashShopConfiguration is { } cashShop)
        {
            foreach (var package in cashShop.Packages.OrderBy(p => p.PackageSequence).Take(10))
            {
                var pkgName = package.Name.GetTranslation(vi ? CultureInfo.GetCultureInfo("vi") : CultureInfo.GetCultureInfo("en"));
                if (string.IsNullOrWhiteSpace(pkgName))
                {
                    pkgName = $"Package #{package.PackageSequence}";
                }

                if (package.IsBundle)
                {
                    var scaled = (int)Math.Round(Math.Max(0, package.Price) * options.CashShopPriceMultiplier, MidpointRounding.AwayFromZero);
                    var effective = CalculateDiscountedPrice(scaled, options.GlobalDiscountPercent);
                    var hasViolation = package.Price < MinShopPrice;
                    if (hasViolation)
                    {
                        violationCount++;
                    }

                    rows.Add(new ShopVipPreviewRow(
                        Id: $"cs-pkg-{package.PackageSequence}",
                        ChannelLabel: "Cash Shop",
                        Label: pkgName,
                        OriginalPrice: package.Price,
                        DiscountPercent: options.GlobalDiscountPercent,
                        EffectivePrice: effective,
                        DurationSummary: vi ? "Gói Bundle" : "Bundle",
                        HasViolation: hasViolation));
                }
                else
                {
                    foreach (var product in package.Products.OrderBy(p => p.PriceSequence).Take(3))
                    {
                        var scaled = (int)Math.Round(Math.Max(0, product.Price) * options.CashShopPriceMultiplier, MidpointRounding.AwayFromZero);
                        var effective = CalculateDiscountedPrice(scaled, options.GlobalDiscountPercent);
                        var hasViolation = product.Price < MinShopPrice || product.Duration < TimeSpan.Zero;
                        if (hasViolation)
                        {
                            violationCount++;
                        }

                        var dur = product.Duration == TimeSpan.Zero
                            ? (vi ? "Vĩnh viễn" : "Permanent")
                            : (product.Duration.TotalDays >= 1
                                ? $"{Math.Round(product.Duration.TotalDays, 1):0.#}d"
                                : $"{Math.Round(product.Duration.TotalSeconds, 0):0}s");

                        rows.Add(new ShopVipPreviewRow(
                            Id: $"cs-prod-{package.PackageSequence}-{product.PriceSequence}",
                            ChannelLabel: "Cash Shop",
                            Label: $"{pkgName} (#{product.PriceSequence})",
                            OriginalPrice: product.Price,
                            DiscountPercent: options.GlobalDiscountPercent,
                            EffectivePrice: effective,
                            DurationSummary: dur,
                            HasViolation: hasViolation));
                    }
                }
            }
        }

        return new ShopVipPresetPreview(
            RowCount: rows.Count,
            ViolationCount: violationCount,
            ValidationError: validation.IsValid ? null : validation.ErrorMessage,
            Rows: rows);
    }

    /// <summary>
    /// Captures a rollback snapshot of the current Cash Shop, VIP &amp; WebShop state before mutation.
    /// </summary>
    public static ShopVipRollbackSnapshot CaptureShopVipSnapshot(
        ShopVipState state,
        IReadOnlyList<ShopPricingItemRow>? itemRows = null)
    {
        var pkgPrices = new List<(CashShopPackage, int)>();
        var prodStates = new List<(CashShopProduct, int, TimeSpan)>();

        if (state.CashShopConfiguration is { } cashShop)
        {
            foreach (var pkg in cashShop.Packages)
            {
                pkgPrices.Add((pkg, pkg.Price));
                foreach (var prod in pkg.Products)
                {
                    prodStates.Add((prod, prod.Price, prod.Duration));
                }
            }
        }

        var vipEnabled = state.VipConfiguration?.Enabled ?? false;
        var vipBadge = state.VipConfiguration?.ShowChatBadge ?? true;
        var vipOffers = new List<(VipLevel, IReadOnlyList<VipOffer>)>();
        if (state.VipConfiguration is { } vip)
        {
            foreach (var level in vip.Levels)
            {
                vipOffers.Add((level, level.Offers.ToList()));
            }
        }

        var clonedRows = itemRows?.Select(r => r.Clone()).ToList() ?? [];
        return new ShopVipRollbackSnapshot(pkgPrices, prodStates, vipEnabled, vipBadge, vipOffers, clonedRows);
    }

    /// <summary>
    /// Validates and applies Cash Shop, VIP &amp; WebShop pricing safety rules, capturing a rollback snapshot.
    /// </summary>
    public static ShopVipPresetApplyResult ApplyShopVipTuning(
        ShopVipState state,
        ShopVipTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateShopVipTuning(options, vi);
        if (!validation.IsValid)
        {
            return new ShopVipPresetApplyResult(false, validation.ErrorMessage, 0, 0, 0, null);
        }

        var snapshot = CaptureShopVipSnapshot(state, options.Items);
        var updatedCashShop = 0;
        var updatedVip = 0;
        var updatedWebShop = options.Items.Count(i => i.Channel == ShopPricingChannel.WebShop);

        if (state.VipConfiguration is { } vip)
        {
            vip.Enabled = options.VipEnabled;
            vip.ShowChatBadge = options.VipShowChatBadge;

            var tierWeeklyPrices = new Dictionary<int, int>
            {
                [1] = CalculateDiscountedPrice(options.VipBronzeWeeklyPrice, options.GlobalDiscountPercent),
                [2] = CalculateDiscountedPrice(options.VipSilverWeeklyPrice, options.GlobalDiscountPercent),
                [3] = CalculateDiscountedPrice(options.VipGoldWeeklyPrice, options.GlobalDiscountPercent),
            };

            foreach (var level in vip.Levels)
            {
                if (tierWeeklyPrices.TryGetValue(level.Id, out var weekly))
                {
                    level.Offers =
                    [
                        new VipOffer(7, weekly, CashShopCoinType.WCoinC),
                        new VipOffer(30, Math.Clamp(weekly * 4, MinShopPrice, MaxShopPrice), CashShopCoinType.WCoinC),
                        new VipOffer(90, Math.Clamp(weekly * 11, MinShopPrice, MaxShopPrice), CashShopCoinType.WCoinC),
                    ];
                    updatedVip++;
                }
            }
        }

        if (state.CashShopConfiguration is { } cashShop)
        {
            foreach (var pkg in cashShop.Packages)
            {
                if (pkg.IsBundle)
                {
                    var scaled = (int)Math.Round(Math.Max(0, pkg.Price) * options.CashShopPriceMultiplier, MidpointRounding.AwayFromZero);
                    pkg.Price = CalculateDiscountedPrice(scaled, options.GlobalDiscountPercent);
                    updatedCashShop++;
                }
                else
                {
                    foreach (var prod in pkg.Products)
                    {
                        var scaled = (int)Math.Round(Math.Max(0, prod.Price) * options.CashShopPriceMultiplier, MidpointRounding.AwayFromZero);
                        prod.Price = CalculateDiscountedPrice(scaled, options.GlobalDiscountPercent);
                        updatedCashShop++;
                    }
                }
            }
        }

        return new ShopVipPresetApplyResult(true, null, updatedCashShop, updatedVip, updatedWebShop, snapshot);
    }

    /// <summary>
    /// Safely resets Cash Shop, VIP &amp; WebShop pricing to canonical defaults, capturing a rollback snapshot.
    /// </summary>
    public static ShopVipPresetApplyResult ResetShopVipToDefaults(
        ShopVipState state,
        IList<ShopPricingItemRow>? itemRows = null)
    {
        var snapshot = CaptureShopVipSnapshot(state, itemRows?.ToList());
        var updatedCashShop = 0;
        var updatedVip = 0;

        if (state.VipConfiguration is { } vip)
        {
            var defaults = new VipConfiguration();
            vip.Enabled = defaults.Enabled;
            vip.ShowChatBadge = defaults.ShowChatBadge;
            foreach (var level in vip.Levels)
            {
                var defLevel = defaults.Levels.FirstOrDefault(l => l.Id == level.Id);
                if (defLevel is not null)
                {
                    level.Offers = defLevel.Offers.ToList();
                    updatedVip++;
                }
            }
        }

        if (state.CashShopConfiguration is { } cashShop)
        {
            foreach (var pkg in cashShop.Packages)
            {
                if (pkg.Price < MinShopPrice)
                {
                    pkg.Price = MinShopPrice;
                    updatedCashShop++;
                }

                foreach (var prod in pkg.Products)
                {
                    if (prod.Price < MinShopPrice)
                    {
                        prod.Price = MinShopPrice;
                        updatedCashShop++;
                    }

                    if (prod.Duration < TimeSpan.Zero)
                    {
                        prod.Duration = TimeSpan.Zero;
                        updatedCashShop++;
                    }
                }
            }
        }

        var defaultRows = CreateDefaultShopPricingRows();
        if (itemRows is not null)
        {
            itemRows.Clear();
            foreach (var row in defaultRows)
            {
                itemRows.Add(row);
            }
        }

        return new ShopVipPresetApplyResult(true, null, updatedCashShop, updatedVip, defaultRows.Count(r => r.Channel == ShopPricingChannel.WebShop), snapshot);
    }

    /// <summary>
    /// Restores a previously captured <see cref="ShopVipRollbackSnapshot"/>.
    /// </summary>
    public static int RollbackShopVipSnapshot(
        ShopVipState state,
        ShopVipRollbackSnapshot snapshot,
        IList<ShopPricingItemRow>? itemRows = null)
    {
        var restored = 0;
        foreach (var (pkg, price) in snapshot.PackagePrices)
        {
            pkg.Price = price;
            restored++;
        }

        foreach (var (prod, price, duration) in snapshot.ProductStates)
        {
            prod.Price = price;
            prod.Duration = duration;
            restored++;
        }

        if (state.VipConfiguration is { } vip)
        {
            vip.Enabled = snapshot.VipEnabled;
            vip.ShowChatBadge = snapshot.VipShowChatBadge;
            foreach (var (level, offers) in snapshot.VipOffers)
            {
                level.Offers = offers.ToList();
                restored++;
            }
        }

        if (itemRows is not null && snapshot.ItemRows.Count > 0)
        {
            itemRows.Clear();
            foreach (var row in snapshot.ItemRows)
            {
                itemRows.Add(row.Clone());
            }

            restored += snapshot.ItemRows.Count;
        }

        return restored;
    }

    /// <summary>Pricing channel for <see cref="ShopPricingItemRow"/>.</summary>
    public enum ShopPricingChannel
    {
        /// <summary>In-game Cash Shop (X-Shop).</summary>
        CashShop = 0,

        /// <summary>VIP Subscription tier.</summary>
        Vip = 1,

        /// <summary>WebShop catalog item.</summary>
        WebShop = 2,
    }

    /// <summary>Editable Cash Shop, VIP, or WebShop item row for pricing safety &amp; permanent/duration validation.</summary>
    public sealed class ShopPricingItemRow
    {
        /// <summary>Initializes a new <see cref="ShopPricingItemRow"/>.</summary>
        public ShopPricingItemRow()
        {
        }

        /// <summary>Initializes a new <see cref="ShopPricingItemRow"/> with explicit values.</summary>
        public ShopPricingItemRow(
            string Id,
            ShopPricingChannel Channel,
            string NameEn,
            string NameVi,
            int OriginalPrice,
            int DiscountPercent,
            bool IsPermanent,
            int DurationDays,
            int DurationSeconds,
            CashShopCoinType CoinType)
        {
            this.Id = Id;
            this.Channel = Channel;
            this.NameEn = NameEn;
            this.NameVi = NameVi;
            this.OriginalPrice = OriginalPrice;
            this.DiscountPercent = DiscountPercent;
            this.IsPermanent = IsPermanent;
            this.DurationDays = DurationDays;
            this.DurationSeconds = DurationSeconds;
            this.CoinType = CoinType;
        }

        /// <summary>Gets or sets the stable row identifier.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the pricing channel.</summary>
        public ShopPricingChannel Channel { get; set; }

        /// <summary>Gets or sets the English item name.</summary>
        public string NameEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese item name.</summary>
        public string NameVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the original coin price (&gt;= 0).</summary>
        public int OriginalPrice { get; set; }

        /// <summary>Gets or sets the discount percentage (0..90).</summary>
        public int DiscountPercent { get; set; }

        /// <summary>Gets or sets a value indicating whether the item is permanent (must have 0 duration).</summary>
        public bool IsPermanent { get; set; }

        /// <summary>Gets or sets the duration in days (must be 0 when permanent).</summary>
        public int DurationDays { get; set; }

        /// <summary>Gets or sets the duration in seconds (must be 0 when permanent).</summary>
        public int DurationSeconds { get; set; }

        /// <summary>Gets or sets the coin currency.</summary>
        public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

        /// <summary>Creates a shallow copy of this row.</summary>
        public ShopPricingItemRow Clone() => new(
            this.Id,
            this.Channel,
            this.NameEn,
            this.NameVi,
            this.OriginalPrice,
            this.DiscountPercent,
            this.IsPermanent,
            this.DurationDays,
            this.DurationSeconds,
            this.CoinType);
    }

    /// <summary>State container for Cash Shop, VIP &amp; WebShop pricing safety.</summary>
    public sealed class ShopVipState
    {
        /// <summary>Gets or sets the Cash Shop configuration.</summary>
        public CashShopConfiguration? CashShopConfiguration { get; set; }

        /// <summary>Gets or sets the VIP configuration.</summary>
        public VipConfiguration? VipConfiguration { get; set; }
    }

    /// <summary>Cash Shop, VIP &amp; WebShop pricing safety tuning options.</summary>
    public sealed record ShopVipTuningOptions(
        int GlobalDiscountPercent,
        bool VipEnabled,
        bool VipShowChatBadge,
        int VipBronzeWeeklyPrice,
        int VipSilverWeeklyPrice,
        int VipGoldWeeklyPrice,
        double CashShopPriceMultiplier,
        IReadOnlyList<ShopPricingItemRow> Items);

    /// <summary>Named Cash Shop, VIP &amp; WebShop preset definition.</summary>
    public sealed record ShopVipPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        ShopVipTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for Cash Shop, VIP &amp; WebShop pricing safety.</summary>
    public sealed record ShopVipPreviewRow(
        string Id,
        string ChannelLabel,
        string Label,
        int OriginalPrice,
        int DiscountPercent,
        int EffectivePrice,
        string DurationSummary,
        bool HasViolation);

    /// <summary>Non-mutating Cash Shop, VIP &amp; WebShop pricing safety preview.</summary>
    public sealed record ShopVipPresetPreview(
        int RowCount,
        int ViolationCount,
        string? ValidationError,
        IReadOnlyList<ShopVipPreviewRow> Rows);

    /// <summary>Rollback snapshot captured before applying or resetting Cash Shop, VIP &amp; WebShop pricing.</summary>
    public sealed record ShopVipRollbackSnapshot(
        IReadOnlyList<(CashShopPackage Package, int Price)> PackagePrices,
        IReadOnlyList<(CashShopProduct Product, int Price, TimeSpan Duration)> ProductStates,
        bool VipEnabled,
        bool VipShowChatBadge,
        IReadOnlyList<(VipLevel Level, IReadOnlyList<VipOffer> Offers)> VipOffers,
        IReadOnlyList<ShopPricingItemRow> ItemRows);

    /// <summary>Result of applying or resetting Cash Shop, VIP &amp; WebShop pricing.</summary>
    public sealed record ShopVipPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedCashShopCount,
        int UpdatedVipCount,
        int UpdatedWebShopCount,
        ShopVipRollbackSnapshot? RollbackSnapshot);

    /// <summary>Minimum allowed guild creation level (0 = any level).</summary>
    public const int MinGuildCreateLevel = 0;

    /// <summary>Maximum allowed guild creation level.</summary>
    public const int MaxGuildCreateLevel = 400;

    /// <summary>Minimum allowed guild member cap (0 = unlimited).</summary>
    public const int MinGuildMembersCap = 0;

    /// <summary>Maximum allowed guild member cap.</summary>
    public const int MaxGuildMembersCap = 200;

    /// <summary>Minimum allowed alliance size cap (0 = unlimited).</summary>
    public const int MinMaxAlliances = 0;

    /// <summary>Maximum allowed alliance size cap.</summary>
    public const int MaxMaxAlliances = 10;

    /// <summary>Minimum allowed guild members required to join an alliance (0 = any).</summary>
    public const int MinAllianceGuildMembers = 0;

    /// <summary>Maximum allowed guild members required to join an alliance.</summary>
    public const int MaxAllianceGuildMembers = 80;

    /// <summary>Minimum allowed Party EXP percentage.</summary>
    public const int MinPartyExpPercent = 50;

    /// <summary>Maximum allowed Party EXP percentage.</summary>
    public const int MaxPartyExpPercent = 1000;

    /// <summary>Minimum allowed /post or whisper character level (0 = any level).</summary>
    public const int MinSocialChatLevel = 0;

    /// <summary>Maximum allowed /post or whisper character level.</summary>
    public const int MaxSocialChatLevel = 400;

    /// <summary>Maximum allowed /post Zen cost.</summary>
    public const int MaxPostZenCost = 100_000_000;

    /// <summary>Maximum allowed /post cooldown in seconds.</summary>
    public const int MaxPostCooldownSeconds = 300;

    /// <summary>Canonical default maximum alliance size in Season 6/9.</summary>
    public const int DefaultMaxAlliances = 5;

    /// <summary>
    /// Built-in presets for Guild, Alliance, Party-EXP &amp; Social Limits (<c>UX-RAW-08</c>).
    /// </summary>
    public static IReadOnlyList<GuildPartySocialPresetDefinition> GuildPartySocialPresets { get; } =
    [
        new(
            Id: "classic-retail",
            NameEn: "Classic Retail",
            NameVi: "Chuẩn Retail Cổ Điển",
            DescriptionEn: "Guild Lv150 / 80 members / 5 alliances (10+ members each), S6/S9 party EXP (160–220% / 230–300% set), /post 1,000 Zen (5s), free whisper.",
            DescriptionVi: "Bang Lv150 / 80 thành viên / 5 liên minh (tối thiểu 10 người), EXP tổ đội S6/S9 (160–220% / 230–300% đủ phái), /post 1.000 Zen (5s), thì thầm tự do.",
            Options: new GuildPartySocialTuningOptions(
                GuildMinimumCreateLevel: 150,
                GuildMaximumMembers: 80,
                MaxAlliances: 5,
                MinimumAllianceGuildMembers: 10,
                Party2ExpPercent: 160,
                Party2DiffClassExpPercent: 0,
                Party3ExpPercent: 180,
                Party3DiffClassExpPercent: 230,
                Party4ExpPercent: 200,
                Party4DiffClassExpPercent: 270,
                Party5ExpPercent: 220,
                Party5DiffClassExpPercent: 300,
                PostMinimumLevel: 0,
                PostZenCost: 1_000,
                PostCooldownSeconds: 5,
                WhisperMinimumLevel: 0)),
        new(
            Id: "guild-friendly",
            NameEn: "Guild-Friendly",
            NameVi: "Thân Thiện Bang Hội",
            DescriptionEn: "Guild Lv50 / 100 members / 5 alliances (5+ members each), boosted party EXP (180–270% / 200–360% set), /post Lv20 (500 Zen, 3s), whisper Lv1.",
            DescriptionVi: "Bang Lv50 / 100 thành viên / 5 liên minh (tối thiểu 5 người), EXP tổ đội cao (180–270% / 200–360% đủ phái), /post Lv20 (500 Zen, 3s), thì thầm Lv1.",
            Options: new GuildPartySocialTuningOptions(
                GuildMinimumCreateLevel: 50,
                GuildMaximumMembers: 100,
                MaxAlliances: 5,
                MinimumAllianceGuildMembers: 5,
                Party2ExpPercent: 180,
                Party2DiffClassExpPercent: 200,
                Party3ExpPercent: 210,
                Party3DiffClassExpPercent: 260,
                Party4ExpPercent: 240,
                Party4DiffClassExpPercent: 310,
                Party5ExpPercent: 270,
                Party5DiffClassExpPercent: 360,
                PostMinimumLevel: 20,
                PostZenCost: 500,
                PostCooldownSeconds: 3,
                WhisperMinimumLevel: 1)),
        new(
            Id: "solo-friendly",
            NameEn: "Solo-Friendly",
            NameVi: "Thân Thiện Solo",
            DescriptionEn: "Guild Lv100 / 50 members / 3 alliances (5+ members each), gentle party EXP (150–195% / 160–250% set), free /post (Lv10, 5s), free whisper.",
            DescriptionVi: "Bang Lv100 / 50 thành viên / 3 liên minh (tối thiểu 5 người), EXP tổ đội nhẹ nhàng (150–195% / 160–250% đủ phái), /post miễn phí (Lv10, 5s), thì thầm tự do.",
            Options: new GuildPartySocialTuningOptions(
                GuildMinimumCreateLevel: 100,
                GuildMaximumMembers: 50,
                MaxAlliances: 3,
                MinimumAllianceGuildMembers: 5,
                Party2ExpPercent: 150,
                Party2DiffClassExpPercent: 160,
                Party3ExpPercent: 165,
                Party3DiffClassExpPercent: 190,
                Party4ExpPercent: 180,
                Party4DiffClassExpPercent: 220,
                Party5ExpPercent: 195,
                Party5DiffClassExpPercent: 250,
                PostMinimumLevel: 10,
                PostZenCost: 0,
                PostCooldownSeconds: 5,
                WhisperMinimumLevel: 0)),
    ];

    /// <summary>Reads the configured maximum alliance size from <see cref="GameConfiguration"/>.</summary>
    public static int ReadMaxAlliances(GameConfiguration? config)
    {
        var attr = config?.GlobalBaseAttributeValues.FirstOrDefault(
            a => a.Definition == Stats.MaximumAllianceSize || a.Definition?.Id == Stats.MaximumAllianceSize.Id);
        return attr is not null
            ? Math.Clamp((int)Math.Round(attr.Value, MidpointRounding.AwayFromZero), MinMaxAlliances, MaxMaxAlliances)
            : DefaultMaxAlliances;
    }

    private static void SetMaxAlliances(GameConfiguration config, int maxAlliances, IContext? persistenceContext)
    {
        if (persistenceContext is null)
        {
            return;
        }

        var existingAttr = config.GlobalBaseAttributeValues.FirstOrDefault(
            a => a.Definition == Stats.MaximumAllianceSize || a.Definition?.Id == Stats.MaximumAllianceSize.Id);
        var def = existingAttr?.Definition
            ?? config.Attributes.FirstOrDefault(a => a.Id == Stats.MaximumAllianceSize.Id)
            ?? Stats.MaximumAllianceSize;
        if (existingAttr is not null)
        {
            config.GlobalBaseAttributeValues.Remove(existingAttr);
        }

        var nextAttr = persistenceContext.CreateNew<ConstValueAttribute>((float)maxAlliances, def, AggregateType.AddRaw);
        config.GlobalBaseAttributeValues.Add(nextAttr);
    }

    /// <summary>Clamps all Guild, Alliance, Party-EXP &amp; Social options into safe bounds.</summary>
    public static GuildPartySocialTuningOptions ClampGuildPartySocialOptions(GuildPartySocialTuningOptions options) =>
        new(
            GuildMinimumCreateLevel: Math.Clamp(options.GuildMinimumCreateLevel, MinGuildCreateLevel, MaxGuildCreateLevel),
            GuildMaximumMembers: Math.Clamp(options.GuildMaximumMembers, MinGuildMembersCap, MaxGuildMembersCap),
            MaxAlliances: Math.Clamp(options.MaxAlliances, MinMaxAlliances, MaxMaxAlliances),
            MinimumAllianceGuildMembers: Math.Clamp(options.MinimumAllianceGuildMembers, MinAllianceGuildMembers, MaxAllianceGuildMembers),
            Party2ExpPercent: Math.Clamp(options.Party2ExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party2DiffClassExpPercent: options.Party2DiffClassExpPercent == 0 ? 0 : Math.Clamp(options.Party2DiffClassExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party3ExpPercent: Math.Clamp(options.Party3ExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party3DiffClassExpPercent: options.Party3DiffClassExpPercent == 0 ? 0 : Math.Clamp(options.Party3DiffClassExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party4ExpPercent: Math.Clamp(options.Party4ExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party4DiffClassExpPercent: options.Party4DiffClassExpPercent == 0 ? 0 : Math.Clamp(options.Party4DiffClassExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party5ExpPercent: Math.Clamp(options.Party5ExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            Party5DiffClassExpPercent: options.Party5DiffClassExpPercent == 0 ? 0 : Math.Clamp(options.Party5DiffClassExpPercent, MinPartyExpPercent, MaxPartyExpPercent),
            PostMinimumLevel: Math.Clamp(options.PostMinimumLevel, MinSocialChatLevel, MaxSocialChatLevel),
            PostZenCost: Math.Clamp(options.PostZenCost, 0, MaxPostZenCost),
            PostCooldownSeconds: Math.Clamp(options.PostCooldownSeconds, 0, MaxPostCooldownSeconds),
            WhisperMinimumLevel: Math.Clamp(options.WhisperMinimumLevel, MinSocialChatLevel, MaxSocialChatLevel));

    /// <summary>Validates Guild, Alliance, Party-EXP &amp; Social options against strict bounds.</summary>
    public static PresetValidationResult ValidateGuildPartySocialTuning(GuildPartySocialTuningOptions options, bool vi = false)
    {
        if (options.GuildMinimumCreateLevel is < MinGuildCreateLevel or > MaxGuildCreateLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cấp tối thiểu lập bang phải từ {MinGuildCreateLevel} đến {MaxGuildCreateLevel}."
                : $"Guild creation min-level must be between {MinGuildCreateLevel} and {MaxGuildCreateLevel}.");
        }

        if (options.GuildMaximumMembers is < MinGuildMembersCap or > MaxGuildMembersCap)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số thành viên tối đa của bang phải từ {MinGuildMembersCap} đến {MaxGuildMembersCap} (0 = không giới hạn)."
                : $"Guild max members must be between {MinGuildMembersCap} and {MaxGuildMembersCap} (0 = unlimited).");
        }

        if (options.MaxAlliances is < MinMaxAlliances or > MaxMaxAlliances)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số bang tối đa trong liên minh phải từ {MinMaxAlliances} đến {MaxMaxAlliances} (0 = không giới hạn)."
                : $"Max alliances must be between {MinMaxAlliances} and {MaxMaxAlliances} (0 = unlimited).");
        }

        if (options.MinimumAllianceGuildMembers is < MinAllianceGuildMembers or > MaxAllianceGuildMembers)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số thành viên tối thiểu để lập liên minh phải từ {MinAllianceGuildMembers} đến {MaxAllianceGuildMembers}."
                : $"Minimum members per guild for alliance must be between {MinAllianceGuildMembers} and {MaxAllianceGuildMembers}.");
        }

        var partyRows = new (int Size, int Same, int Diff)[]
        {
            (2, options.Party2ExpPercent, options.Party2DiffClassExpPercent),
            (3, options.Party3ExpPercent, options.Party3DiffClassExpPercent),
            (4, options.Party4ExpPercent, options.Party4DiffClassExpPercent),
            (5, options.Party5ExpPercent, options.Party5DiffClassExpPercent),
        };

        foreach (var (size, same, diff) in partyRows)
        {
            if (same is < MinPartyExpPercent or > MaxPartyExpPercent)
            {
                return PresetValidationResult.Fail(vi
                    ? $"EXP tổ đội {size} người phải từ {MinPartyExpPercent}% đến {MaxPartyExpPercent}%."
                    : $"Party {size}-member EXP % must be between {MinPartyExpPercent}% and {MaxPartyExpPercent}%.");
            }

            if (diff != 0 && diff is < MinPartyExpPercent or > MaxPartyExpPercent)
            {
                return PresetValidationResult.Fail(vi
                    ? $"EXP tổ đội {size} người khác phái phải bằng 0 (theo chung) hoặc từ {MinPartyExpPercent}% đến {MaxPartyExpPercent}%."
                    : $"Party {size}-member different-class EXP % must be 0 (same as base) or between {MinPartyExpPercent}% and {MaxPartyExpPercent}%.");
            }
        }

        if (options.PostMinimumLevel is < MinSocialChatLevel or > MaxSocialChatLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cấp tối thiểu /post phải từ {MinSocialChatLevel} đến {MaxSocialChatLevel}."
                : $"/post minimum level must be between {MinSocialChatLevel} and {MaxSocialChatLevel}.");
        }

        if (options.PostZenCost < 0 || options.PostZenCost > MaxPostZenCost)
        {
            return PresetValidationResult.Fail(vi
                ? $"Phí Zen /post phải từ 0 đến {MaxPostZenCost:N0}."
                : $"/post Zen cost must be between 0 and {MaxPostZenCost:N0}.");
        }

        if (options.PostCooldownSeconds is < 0 or > MaxPostCooldownSeconds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian chờ /post phải từ 0 đến {MaxPostCooldownSeconds} giây."
                : $"/post cooldown must be between 0 and {MaxPostCooldownSeconds} seconds.");
        }

        if (options.WhisperMinimumLevel is < MinSocialChatLevel or > MaxSocialChatLevel)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cấp tối thiểu thì thầm (Whisper) phải từ {MinSocialChatLevel} đến {MaxSocialChatLevel}."
                : $"Whisper minimum level must be between {MinSocialChatLevel} and {MaxSocialChatLevel}.");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Builds a non-mutating preview of Guild, Alliance, Party-EXP &amp; Social Limit changes.</summary>
    public static GuildPartySocialPresetPreview PreviewGuildPartySocialTuning(
        GuildPartySocialState state,
        GuildPartySocialTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateGuildPartySocialTuning(options, vi);
        var clamped = ClampGuildPartySocialOptions(options);
        var rows = new List<GuildPartySocialPreviewRow>();

        var guild = state.GuildLimits ?? new GuildLimitsConfiguration();
        var currentMaxAlliances = ReadMaxAlliances(state.GameConfiguration);
        var post = state.PostCommand ?? new PostChatCommandConfiguration();
        var spam = state.ChatSpamGuard ?? new ChatSpamGuardConfiguration();

        rows.Add(new("guild-min-level", vi ? "Cấp lập bang" : "Guild Create Min-Level", guild.MinimumCreateLevel.ToString(CultureInfo.InvariantCulture), clamped.GuildMinimumCreateLevel.ToString(CultureInfo.InvariantCulture)));
        rows.Add(new("guild-max-members", vi ? "Thành viên bang tối đa" : "Guild Max Members", guild.MaximumMembers.ToString(CultureInfo.InvariantCulture), clamped.GuildMaximumMembers.ToString(CultureInfo.InvariantCulture)));
        rows.Add(new("guild-max-alliances", vi ? "Liên minh tối đa" : "Max Alliances", currentMaxAlliances.ToString(CultureInfo.InvariantCulture), clamped.MaxAlliances.ToString(CultureInfo.InvariantCulture)));
        rows.Add(new("guild-alliance-min-members", vi ? "Thành viên tối thiểu vào liên minh" : "Alliance Min Guild Members", guild.MinimumAllianceGuildMembers.ToString(CultureInfo.InvariantCulture), clamped.MinimumAllianceGuildMembers.ToString(CultureInfo.InvariantCulture)));

        var currentBonuses = state.RateTuning?.PartyExpBonuses is { Count: > 0 } configured
            ? configured
            : RateTuningPlugIn.DefaultPartyExpBonuses;

        void AddPartyRow(int size, int nextSame, int nextDiff)
        {
            var cur = currentBonuses.FirstOrDefault(e => e.PartySize == size)
                      ?? RateTuningPlugIn.DefaultPartyExpBonuses.First(e => e.PartySize == size);
            var curDiffText = cur.DifferentClassesExpPercent > 0 ? $"{cur.DifferentClassesExpPercent}%" : $"{cur.ExpPercent}%";
            var nextDiffText = nextDiff > 0 ? $"{nextDiff}%" : $"{nextSame}%";
            rows.Add(new(
                $"party-exp-{size}",
                vi ? $"EXP Tổ đội {size} người (Thường / Đủ phái)" : $"Party {size} EXP (Same / Diff Class)",
                $"{cur.ExpPercent}% / {curDiffText}",
                $"{nextSame}% / {nextDiffText}"));
        }

        AddPartyRow(2, clamped.Party2ExpPercent, clamped.Party2DiffClassExpPercent);
        AddPartyRow(3, clamped.Party3ExpPercent, clamped.Party3DiffClassExpPercent);
        AddPartyRow(4, clamped.Party4ExpPercent, clamped.Party4DiffClassExpPercent);
        AddPartyRow(5, clamped.Party5ExpPercent, clamped.Party5DiffClassExpPercent);

        rows.Add(new("post-min-level", vi ? "Cấp tối thiểu /post" : "/post Min Level", post.MinimumLevel.ToString(CultureInfo.InvariantCulture), clamped.PostMinimumLevel.ToString(CultureInfo.InvariantCulture)));
        rows.Add(new("post-zen-cost", vi ? "Phí Zen /post" : "/post Zen Cost", $"{post.ZenCost:N0} Zen", $"{clamped.PostZenCost:N0} Zen"));
        rows.Add(new("post-cooldown", vi ? "Chờ /post (giây)" : "/post Cooldown", $"{post.CooldownSeconds}s", $"{clamped.PostCooldownSeconds}s"));
        rows.Add(new("whisper-min-level", vi ? "Cấp tối thiểu Whisper" : "Whisper Min Level", spam.WhisperMinimumLevel.ToString(CultureInfo.InvariantCulture), clamped.WhisperMinimumLevel.ToString(CultureInfo.InvariantCulture)));

        return new GuildPartySocialPresetPreview(
            RowCount: rows.Count,
            ValidationError: validation.IsValid ? null : validation.ErrorMessage,
            Rows: rows);
    }

    /// <summary>Captures a rollback snapshot of Guild, Alliance, Party-EXP &amp; Social state.</summary>
    public static GuildPartySocialRollbackSnapshot CaptureGuildPartySocialSnapshot(GuildPartySocialState state)
    {
        var guild = state.GuildLimits;
        var post = state.PostCommand;
        var spam = state.ChatSpamGuard;
        var rt = state.RateTuning;
        var bonuses = rt?.PartyExpBonuses
            .Select(e => new PartyExpBonusEntry
            {
                PartySize = e.PartySize,
                ExpPercent = e.ExpPercent,
                DifferentClassesExpPercent = e.DifferentClassesExpPercent,
            })
            .ToList() ?? [];

        return new GuildPartySocialRollbackSnapshot(
            GuildMinimumCreateLevel: guild?.MinimumCreateLevel ?? 150,
            GuildMaximumMembers: guild?.MaximumMembers ?? 80,
            MinimumAllianceGuildMembers: guild?.MinimumAllianceGuildMembers ?? 10,
            MaxAlliances: ReadMaxAlliances(state.GameConfiguration),
            RateTuningEnabled: rt?.Enabled ?? false,
            PartyExpBonuses: bonuses,
            PostMinimumLevel: post?.MinimumLevel ?? 0,
            PostZenCost: post?.ZenCost ?? 1_000,
            PostCooldownSeconds: post?.CooldownSeconds ?? 5,
            WhisperMinimumLevel: spam?.WhisperMinimumLevel ?? 0);
    }

    /// <summary>Validates and applies Guild, Alliance, Party-EXP &amp; Social settings, returning a rollback snapshot.</summary>
    public static GuildPartySocialPresetApplyResult ApplyGuildPartySocialTuning(
        GuildPartySocialState state,
        GuildPartySocialTuningOptions options,
        IContext? persistenceContext = null,
        bool vi = false)
    {
        var validation = ValidateGuildPartySocialTuning(options, vi);
        if (!validation.IsValid)
        {
            return new GuildPartySocialPresetApplyResult(false, validation.ErrorMessage, 0, null);
        }

        var snapshot = CaptureGuildPartySocialSnapshot(state);
        var clamped = ClampGuildPartySocialOptions(options);
        var updated = 0;

        if (state.GuildLimits is { } guild)
        {
            guild.MinimumCreateLevel = clamped.GuildMinimumCreateLevel;
            guild.MaximumMembers = clamped.GuildMaximumMembers;
            guild.MinimumAllianceGuildMembers = clamped.MinimumAllianceGuildMembers;
            updated += 3;
        }

        if (state.GameConfiguration is { } config)
        {
            SetMaxAlliances(config, clamped.MaxAlliances, persistenceContext);
            updated++;
        }

        if (state.RateTuning is { } rt)
        {
            rt.Enabled = true;
            rt.PartyExpBonuses =
            [
                new() { PartySize = 2, ExpPercent = clamped.Party2ExpPercent, DifferentClassesExpPercent = clamped.Party2DiffClassExpPercent },
                new() { PartySize = 3, ExpPercent = clamped.Party3ExpPercent, DifferentClassesExpPercent = clamped.Party3DiffClassExpPercent },
                new() { PartySize = 4, ExpPercent = clamped.Party4ExpPercent, DifferentClassesExpPercent = clamped.Party4DiffClassExpPercent },
                new() { PartySize = 5, ExpPercent = clamped.Party5ExpPercent, DifferentClassesExpPercent = clamped.Party5DiffClassExpPercent },
            ];
            updated += 4;
        }

        if (state.PostCommand is { } post)
        {
            post.MinimumLevel = clamped.PostMinimumLevel;
            post.ZenCost = clamped.PostZenCost;
            post.CooldownSeconds = clamped.PostCooldownSeconds;
            updated += 3;
        }

        if (state.ChatSpamGuard is { } spam)
        {
            spam.WhisperMinimumLevel = clamped.WhisperMinimumLevel;
            updated++;
        }

        return new GuildPartySocialPresetApplyResult(true, null, updated, snapshot);
    }

    /// <summary>Safely resets Guild, Alliance, Party-EXP &amp; Social settings to <c>Classic Retail</c> defaults.</summary>
    public static GuildPartySocialPresetApplyResult ResetGuildPartySocialToDefaults(
        GuildPartySocialState state,
        IContext? persistenceContext = null)
    {
        var classic = GuildPartySocialPresets[0].Options;
        return ApplyGuildPartySocialTuning(state, classic, persistenceContext, vi: false);
    }

    /// <summary>Restores a previously captured <see cref="GuildPartySocialRollbackSnapshot"/>.</summary>
    public static int RollbackGuildPartySocialSnapshot(
        GuildPartySocialState state,
        GuildPartySocialRollbackSnapshot snapshot,
        IContext? persistenceContext = null)
    {
        var restored = 0;
        if (state.GuildLimits is { } guild)
        {
            guild.MinimumCreateLevel = snapshot.GuildMinimumCreateLevel;
            guild.MaximumMembers = snapshot.GuildMaximumMembers;
            guild.MinimumAllianceGuildMembers = snapshot.MinimumAllianceGuildMembers;
            restored += 3;
        }

        if (state.GameConfiguration is { } config)
        {
            SetMaxAlliances(config, snapshot.MaxAlliances, persistenceContext);
            restored++;
        }

        if (state.RateTuning is { } rt)
        {
            rt.Enabled = snapshot.RateTuningEnabled;
            rt.PartyExpBonuses = snapshot.PartyExpBonuses
                .Select(e => new PartyExpBonusEntry
                {
                    PartySize = e.PartySize,
                    ExpPercent = e.ExpPercent,
                    DifferentClassesExpPercent = e.DifferentClassesExpPercent,
                })
                .ToList();
            restored++;
        }

        if (state.PostCommand is { } post)
        {
            post.MinimumLevel = snapshot.PostMinimumLevel;
            post.ZenCost = snapshot.PostZenCost;
            post.CooldownSeconds = snapshot.PostCooldownSeconds;
            restored += 3;
        }

        if (state.ChatSpamGuard is { } spam)
        {
            spam.WhisperMinimumLevel = snapshot.WhisperMinimumLevel;
            restored++;
        }

        return restored;
    }

    /// <summary>State container for Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed class GuildPartySocialState
    {
        /// <summary>Gets or sets the game configuration (holds <see cref="Stats.MaximumAllianceSize"/>).</summary>
        public GameConfiguration? GameConfiguration { get; set; }

        /// <summary>Gets or sets the guild limits configuration.</summary>
        public GuildLimitsConfiguration? GuildLimits { get; set; }

        /// <summary>Gets or sets the rate tuning configuration (holds <see cref="RateTuningConfiguration.PartyExpBonuses"/>).</summary>
        public RateTuningConfiguration? RateTuning { get; set; }

        /// <summary>Gets or sets the /post command configuration.</summary>
        public PostChatCommandConfiguration? PostCommand { get; set; }

        /// <summary>Gets or sets the chat spam guard configuration (holds <see cref="ChatSpamGuardConfiguration.WhisperMinimumLevel"/>).</summary>
        public ChatSpamGuardConfiguration? ChatSpamGuard { get; set; }
    }

    /// <summary>Tuning options for Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed record GuildPartySocialTuningOptions(
        int GuildMinimumCreateLevel,
        int GuildMaximumMembers,
        int MaxAlliances,
        int MinimumAllianceGuildMembers,
        int Party2ExpPercent,
        int Party2DiffClassExpPercent,
        int Party3ExpPercent,
        int Party3DiffClassExpPercent,
        int Party4ExpPercent,
        int Party4DiffClassExpPercent,
        int Party5ExpPercent,
        int Party5DiffClassExpPercent,
        int PostMinimumLevel,
        int PostZenCost,
        int PostCooldownSeconds,
        int WhisperMinimumLevel);

    /// <summary>Named preset definition for Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed record GuildPartySocialPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        GuildPartySocialTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed record GuildPartySocialPreviewRow(
        string Id,
        string Label,
        string CurrentValue,
        string NextValue);

    /// <summary>Non-mutating preview for Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed record GuildPartySocialPresetPreview(
        int RowCount,
        string? ValidationError,
        IReadOnlyList<GuildPartySocialPreviewRow> Rows);

    /// <summary>Rollback snapshot for Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed record GuildPartySocialRollbackSnapshot(
        int GuildMinimumCreateLevel,
        int GuildMaximumMembers,
        int MinimumAllianceGuildMembers,
        int MaxAlliances,
        bool RateTuningEnabled,
        IReadOnlyList<PartyExpBonusEntry> PartyExpBonuses,
        int PostMinimumLevel,
        int PostZenCost,
        int PostCooldownSeconds,
        int WhisperMinimumLevel);

    /// <summary>Result of applying or resetting Guild, Alliance, Party-EXP &amp; Social Limits.</summary>
    public sealed record GuildPartySocialPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedCount,
        GuildPartySocialRollbackSnapshot? RollbackSnapshot);

    /// <summary>Minimum allowed pre-auth concurrent connections per IP.</summary>
    public const int MinPreAuthMaxConcurrentPerIp = 1;

    /// <summary>Maximum allowed pre-auth concurrent connections per IP.</summary>
    public const int MaxPreAuthMaxConcurrentPerIp = 500;

    /// <summary>Minimum allowed AntiCheat connections per IP (0 = unlimited).</summary>
    public const int MinAntiCheatMaxConnectionsPerIp = 0;

    /// <summary>Maximum allowed AntiCheat connections per IP.</summary>
    public const int MaxAntiCheatMaxConnectionsPerIp = 100;

    /// <summary>Minimum allowed login windows per IP (0 = unlimited).</summary>
    public const int MinLoginLimitsMaxWindowsPerIp = 0;

    /// <summary>Maximum allowed login windows per IP.</summary>
    public const int MaxLoginLimitsMaxWindowsPerIp = 500;

    /// <summary>Minimum allowed wrong-password attempts before lockout.</summary>
    public const int MinSecurityWrongTries = 1;

    /// <summary>Maximum allowed wrong-password attempts before lockout.</summary>
    public const int MaxSecurityWrongTries = 100;

    /// <summary>Minimum allowed account-safety lockout window in minutes (0 is never allowed).</summary>
    public const int MinSecurityLockoutMinutes = 1;

    /// <summary>Maximum allowed account-safety lockout window in minutes.</summary>
    public const int MaxSecurityLockoutMinutes = 10_080;

    /// <summary>Minimum allowed pre-auth malformed-packet IP strike threshold.</summary>
    public const int MinPreAuthMalformedIpStrikeThreshold = 1;

    /// <summary>Maximum allowed pre-auth malformed-packet IP strike threshold.</summary>
    public const int MaxPreAuthMalformedIpStrikeThreshold = 200;

    /// <summary>Minimum allowed pre-auth IP temporary ban duration in seconds (0 is never allowed).</summary>
    public const int MinPreAuthBanSeconds = 1;

    /// <summary>Maximum allowed pre-auth IP temporary ban duration in seconds.</summary>
    public const int MaxPreAuthBanSeconds = 3600;

    /// <summary>Minimum allowed packet-flood measurement window in seconds.</summary>
    public const int MinPacketFloodWindowSeconds = 1;

    /// <summary>Maximum allowed packet-flood measurement window in seconds.</summary>
    public const int MaxPacketFloodWindowSeconds = 60;

    /// <summary>Minimum allowed packet-flood max packets per window.</summary>
    public const int MinPacketFloodMaxPackets = 10;

    /// <summary>Maximum allowed packet-flood max packets per window.</summary>
    public const int MaxPacketFloodMaxPackets = 2000;

    /// <summary>Minimum allowed consecutive over-limit windows before flagging packet flood.</summary>
    public const int MinPacketFloodSustainedWindows = 1;

    /// <summary>Maximum allowed consecutive over-limit windows before flagging packet flood.</summary>
    public const int MaxPacketFloodSustainedWindows = 20;

    /// <summary>Minimum allowed chat spam count (0 = disabled).</summary>
    public const int MinChatSpamCount = 0;

    /// <summary>Maximum allowed chat spam count.</summary>
    public const int MaxChatSpamCount = 100;

    /// <summary>Minimum allowed chat spam window in seconds.</summary>
    public const int MinChatSpamWindowSeconds = 1;

    /// <summary>Maximum allowed chat spam window in seconds.</summary>
    public const int MaxChatSpamWindowSeconds = 3600;

    /// <summary>Minimum allowed post-escrow trade cooldown in hours (0 = no cooldown).</summary>
    public const int MinPostEscrowTradeCooldownHours = 0;

    /// <summary>Maximum allowed post-escrow trade cooldown in hours.</summary>
    public const int MaxPostEscrowTradeCooldownHours = 168;

    /// <summary>
    /// Built-in presets for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard (<c>UX-RAW-09</c>).
    /// </summary>
    public static IReadOnlyList<SecurityGuardPresetDefinition> SecurityGuardPresets { get; } =
    [
        new(
            Id: "home-lan-friendly",
            NameEn: "Home/LAN Friendly",
            NameVi: "Thân Thiện Nhà / Quán Net (LAN)",
            DescriptionEn: "Generous IP caps (128 pre-auth / 16 game windows), 10 wrong tries (5m lockout), 30s pre-auth ban, 600 pkt/5s flood cap, relaxed chat & 1h trade cooldown; loopback always exempt.",
            DescriptionVi: "Giới hạn IP thoáng (128 kết nối chờ / 16 cửa sổ), 10 lần sai (khóa 5 phút), cấm IP 30s, ngưỡng flood 600 gói/5s, chat thoáng & chờ giao dịch 1h; luôn miễn trừ loopback.",
            Options: new SecurityGuardTuningOptions(
                PreAuthMaxConcurrentPerIp: 128,
                AntiCheatMaxConnectionsPerIp: 16,
                LoginLimitsMaxWindowsPerIp: 16,
                ExemptLoopback: true,
                AccountSafetyMaxWrongTries: 10,
                AccountSafetyLockoutMinutes: 5,
                PreAuthMalformedIpStrikeThreshold: 50,
                PreAuthBanSeconds: 30,
                DetectPacketFlood: true,
                PacketFloodWindowSeconds: 5,
                PacketFloodMaxPacketsPerWindow: 600,
                PacketFloodSustainedWindows: 5,
                ChatMaximumRepeats: 5,
                ChatRepeatSeconds: 10,
                ChatMaximumLines: 15,
                ChatLineSeconds: 5,
                PostEscrowTradeCooldownHours: 1,
                RequirePinForTrade: false)),
        new(
            Id: "public-balanced",
            NameEn: "Public Balanced",
            NameVi: "Công Khai Cân Bằng",
            DescriptionEn: "Recommended public defaults: 64 pre-auth / 3 game windows per IP, 5 wrong tries (30m lockout), 120s pre-auth ban, 300 pkt/5s flood cap, 3 repeats/8 lines chat & 24h trade cooldown.",
            DescriptionVi: "Mặc định khuyến nghị cho server công khai: 64 kết nối chờ / 3 cửa sổ mỗi IP, 5 lần sai (khóa 30 phút), cấm IP 120s, ngưỡng flood 300 gói/5s, chat 3 lặp/8 dòng & chờ giao dịch 24h.",
            Options: new SecurityGuardTuningOptions(
                PreAuthMaxConcurrentPerIp: 64,
                AntiCheatMaxConnectionsPerIp: 3,
                LoginLimitsMaxWindowsPerIp: 3,
                ExemptLoopback: true,
                AccountSafetyMaxWrongTries: 5,
                AccountSafetyLockoutMinutes: 30,
                PreAuthMalformedIpStrikeThreshold: 25,
                PreAuthBanSeconds: 120,
                DetectPacketFlood: true,
                PacketFloodWindowSeconds: 5,
                PacketFloodMaxPacketsPerWindow: 300,
                PacketFloodSustainedWindows: 3,
                ChatMaximumRepeats: 3,
                ChatRepeatSeconds: 10,
                ChatMaximumLines: 8,
                ChatLineSeconds: 5,
                PostEscrowTradeCooldownHours: 24,
                RequirePinForTrade: true)),
        new(
            Id: "strict-anti-flood",
            NameEn: "Strict Anti-Flood",
            NameVi: "Chống Flood Nghiêm Ngặt",
            DescriptionEn: "Hardened public defense: 24 pre-auth / 2 game windows per IP, 3 wrong tries (60m lockout), 300s pre-auth ban, 180 pkt/3s flood cap, tight chat & 48h trade cooldown; loopback exempt.",
            DescriptionVi: "Phòng thủ chặt: 24 kết nối chờ / 2 cửa sổ mỗi IP, 3 lần sai (khóa 60 phút), cấm IP 300s, ngưỡng flood 180 gói/3s, chat chặt & chờ giao dịch 48h; luôn miễn trừ loopback.",
            Options: new SecurityGuardTuningOptions(
                PreAuthMaxConcurrentPerIp: 24,
                AntiCheatMaxConnectionsPerIp: 2,
                LoginLimitsMaxWindowsPerIp: 2,
                ExemptLoopback: true,
                AccountSafetyMaxWrongTries: 3,
                AccountSafetyLockoutMinutes: 60,
                PreAuthMalformedIpStrikeThreshold: 10,
                PreAuthBanSeconds: 300,
                DetectPacketFlood: true,
                PacketFloodWindowSeconds: 3,
                PacketFloodMaxPacketsPerWindow: 180,
                PacketFloodSustainedWindows: 2,
                ChatMaximumRepeats: 2,
                ChatRepeatSeconds: 15,
                ChatMaximumLines: 5,
                ChatLineSeconds: 5,
                PostEscrowTradeCooldownHours: 48,
                RequirePinForTrade: true)),
    ];

    /// <summary>Returns <see langword="true"/> if <paramref name="address"/> is a loopback address (<c>127.0.0.1</c>, <c>::1</c>, <c>localhost</c>, or <c>127.x.x.x</c>).</summary>
    public static bool IsLoopbackAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var host = trimmed;
        if (trimmed.StartsWith('[') && trimmed.Contains(']'))
        {
            host = trimmed[1..trimmed.IndexOf(']')];
        }
        else if (!IPAddress.TryParse(trimmed, out _) && trimmed.Contains(':'))
        {
            host = trimmed.Split(':')[0];
        }

        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }

    /// <summary>Clamps Security Guard options into safe bounds (never allows 0 lockout and always keeps loopback exempt).</summary>
    public static SecurityGuardTuningOptions ClampSecurityGuardOptions(SecurityGuardTuningOptions options) =>
        new(
            PreAuthMaxConcurrentPerIp: Math.Clamp(options.PreAuthMaxConcurrentPerIp, MinPreAuthMaxConcurrentPerIp, MaxPreAuthMaxConcurrentPerIp),
            AntiCheatMaxConnectionsPerIp: Math.Clamp(options.AntiCheatMaxConnectionsPerIp, MinAntiCheatMaxConnectionsPerIp, MaxAntiCheatMaxConnectionsPerIp),
            LoginLimitsMaxWindowsPerIp: Math.Clamp(options.LoginLimitsMaxWindowsPerIp, MinLoginLimitsMaxWindowsPerIp, MaxLoginLimitsMaxWindowsPerIp),
            ExemptLoopback: true,
            AccountSafetyMaxWrongTries: Math.Clamp(options.AccountSafetyMaxWrongTries, MinSecurityWrongTries, MaxSecurityWrongTries),
            AccountSafetyLockoutMinutes: Math.Clamp(options.AccountSafetyLockoutMinutes, MinSecurityLockoutMinutes, MaxSecurityLockoutMinutes),
            PreAuthMalformedIpStrikeThreshold: Math.Clamp(options.PreAuthMalformedIpStrikeThreshold, MinPreAuthMalformedIpStrikeThreshold, MaxPreAuthMalformedIpStrikeThreshold),
            PreAuthBanSeconds: Math.Clamp(options.PreAuthBanSeconds, MinPreAuthBanSeconds, MaxPreAuthBanSeconds),
            DetectPacketFlood: options.DetectPacketFlood,
            PacketFloodWindowSeconds: Math.Clamp(options.PacketFloodWindowSeconds, MinPacketFloodWindowSeconds, MaxPacketFloodWindowSeconds),
            PacketFloodMaxPacketsPerWindow: Math.Clamp(options.PacketFloodMaxPacketsPerWindow, MinPacketFloodMaxPackets, MaxPacketFloodMaxPackets),
            PacketFloodSustainedWindows: Math.Clamp(options.PacketFloodSustainedWindows, MinPacketFloodSustainedWindows, MaxPacketFloodSustainedWindows),
            ChatMaximumRepeats: Math.Clamp(options.ChatMaximumRepeats, MinChatSpamCount, MaxChatSpamCount),
            ChatRepeatSeconds: Math.Clamp(options.ChatRepeatSeconds, MinChatSpamWindowSeconds, MaxChatSpamWindowSeconds),
            ChatMaximumLines: Math.Clamp(options.ChatMaximumLines, MinChatSpamCount, MaxChatSpamCount),
            ChatLineSeconds: Math.Clamp(options.ChatLineSeconds, MinChatSpamWindowSeconds, MaxChatSpamWindowSeconds),
            PostEscrowTradeCooldownHours: Math.Clamp(options.PostEscrowTradeCooldownHours, MinPostEscrowTradeCooldownHours, MaxPostEscrowTradeCooldownHours),
            RequirePinForTrade: options.RequirePinForTrade);

    /// <summary>Validates Security Guard options against strict bounds, refusing 0 lockout and loopback bans.</summary>
    public static PresetValidationResult ValidateSecurityGuardTuning(
        SecurityGuardTuningOptions options,
        bool vi = false,
        string? targetLockoutIp = null)
    {
        if (!options.ExemptLoopback || IsLoopbackAddress(targetLockoutIp))
        {
            return PresetValidationResult.Fail(vi
                ? "Không thể khóa hoặc tắt miễn trừ cho địa chỉ loopback (127.0.0.1 / ::1)."
                : "Loopback addresses (127.0.0.1 / ::1) cannot be locked out; loopback exemption must remain enabled.");
        }

        if (options.PreAuthMaxConcurrentPerIp is < MinPreAuthMaxConcurrentPerIp or > MaxPreAuthMaxConcurrentPerIp)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn kết nối pre-auth mỗi IP phải từ {MinPreAuthMaxConcurrentPerIp} đến {MaxPreAuthMaxConcurrentPerIp}."
                : $"Pre-auth max connections per IP must be between {MinPreAuthMaxConcurrentPerIp} and {MaxPreAuthMaxConcurrentPerIp}.");
        }

        if (options.AntiCheatMaxConnectionsPerIp is < MinAntiCheatMaxConnectionsPerIp or > MaxAntiCheatMaxConnectionsPerIp)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn AntiCheat mỗi IP phải từ {MinAntiCheatMaxConnectionsPerIp} đến {MaxAntiCheatMaxConnectionsPerIp} (0 = không giới hạn)."
                : $"AntiCheat max connections per IP must be between {MinAntiCheatMaxConnectionsPerIp} and {MaxAntiCheatMaxConnectionsPerIp} (0 = unlimited).");
        }

        if (options.LoginLimitsMaxWindowsPerIp is < MinLoginLimitsMaxWindowsPerIp or > MaxLoginLimitsMaxWindowsPerIp)
        {
            return PresetValidationResult.Fail(vi
                ? $"Giới hạn cửa sổ đăng nhập mỗi IP phải từ {MinLoginLimitsMaxWindowsPerIp} đến {MaxLoginLimitsMaxWindowsPerIp} (0 = không giới hạn)."
                : $"Login windows per IP must be between {MinLoginLimitsMaxWindowsPerIp} and {MaxLoginLimitsMaxWindowsPerIp} (0 = unlimited).");
        }

        if (options.AccountSafetyMaxWrongTries is < MinSecurityWrongTries or > MaxSecurityWrongTries)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số lần nhập sai trước khi khóa phải từ {MinSecurityWrongTries} đến {MaxSecurityWrongTries}."
                : $"Max wrong attempts before lockout must be between {MinSecurityWrongTries} and {MaxSecurityWrongTries}.");
        }

        if (options.AccountSafetyLockoutMinutes is < MinSecurityLockoutMinutes or > MaxSecurityLockoutMinutes)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian khóa đăng nhập / PIN không được bằng 0 (phải từ {MinSecurityLockoutMinutes} đến {MaxSecurityLockoutMinutes} phút)."
                : $"Login / PIN lockout duration cannot be 0 (must be between {MinSecurityLockoutMinutes} and {MaxSecurityLockoutMinutes} minutes).");
        }

        if (options.PreAuthMalformedIpStrikeThreshold is < MinPreAuthMalformedIpStrikeThreshold or > MaxPreAuthMalformedIpStrikeThreshold)
        {
            return PresetValidationResult.Fail(vi
                ? $"Ngưỡng gói lỗi mỗi IP phải từ {MinPreAuthMalformedIpStrikeThreshold} đến {MaxPreAuthMalformedIpStrikeThreshold}."
                : $"Pre-auth malformed-packet IP strike threshold must be between {MinPreAuthMalformedIpStrikeThreshold} and {MaxPreAuthMalformedIpStrikeThreshold}.");
        }

        if (options.PreAuthBanSeconds is < MinPreAuthBanSeconds or > MaxPreAuthBanSeconds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian tạm cấm IP pre-auth không được bằng 0 (phải từ {MinPreAuthBanSeconds} đến {MaxPreAuthBanSeconds} giây)."
                : $"Pre-auth IP ban duration cannot be 0 (must be between {MinPreAuthBanSeconds} and {MaxPreAuthBanSeconds} seconds).");
        }

        if (options.PacketFloodWindowSeconds is < MinPacketFloodWindowSeconds or > MaxPacketFloodWindowSeconds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Cửa sổ đo packet-flood phải từ {MinPacketFloodWindowSeconds} đến {MaxPacketFloodWindowSeconds} giây."
                : $"Packet-flood window must be between {MinPacketFloodWindowSeconds} and {MaxPacketFloodWindowSeconds} seconds.");
        }

        if (options.PacketFloodMaxPacketsPerWindow is < MinPacketFloodMaxPackets or > MaxPacketFloodMaxPackets)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số gói tin tối đa mỗi cửa sổ phải từ {MinPacketFloodMaxPackets} đến {MaxPacketFloodMaxPackets}."
                : $"Packet-flood max packets per window must be between {MinPacketFloodMaxPackets} and {MaxPacketFloodMaxPackets}.");
        }

        if (options.PacketFloodSustainedWindows is < MinPacketFloodSustainedWindows or > MaxPacketFloodSustainedWindows)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số cửa sổ liên tiếp vượt ngưỡng phải từ {MinPacketFloodSustainedWindows} đến {MaxPacketFloodSustainedWindows}."
                : $"Packet-flood sustained windows must be between {MinPacketFloodSustainedWindows} and {MaxPacketFloodSustainedWindows}.");
        }

        if (options.ChatMaximumRepeats is < MinChatSpamCount or > MaxChatSpamCount)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số lần lặp tin nhắn tối đa phải từ {MinChatSpamCount} đến {MaxChatSpamCount}."
                : $"Chat max repeats must be between {MinChatSpamCount} and {MaxChatSpamCount}.");
        }

        if (options.ChatRepeatSeconds is < MinChatSpamWindowSeconds or > MaxChatSpamWindowSeconds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian đếm lặp chat phải từ {MinChatSpamWindowSeconds} đến {MaxChatSpamWindowSeconds} giây."
                : $"Chat repeat window must be between {MinChatSpamWindowSeconds} and {MaxChatSpamWindowSeconds} seconds.");
        }

        if (options.ChatMaximumLines is < MinChatSpamCount or > MaxChatSpamCount)
        {
            return PresetValidationResult.Fail(vi
                ? $"Số dòng chat tối đa mỗi cửa sổ phải từ {MinChatSpamCount} đến {MaxChatSpamCount}."
                : $"Chat max lines must be between {MinChatSpamCount} and {MaxChatSpamCount}.");
        }

        if (options.ChatLineSeconds is < MinChatSpamWindowSeconds or > MaxChatSpamWindowSeconds)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian đếm dòng chat phải từ {MinChatSpamWindowSeconds} đến {MaxChatSpamWindowSeconds} giây."
                : $"Chat line window must be between {MinChatSpamWindowSeconds} and {MaxChatSpamWindowSeconds} seconds.");
        }

        if (options.PostEscrowTradeCooldownHours is < MinPostEscrowTradeCooldownHours or > MaxPostEscrowTradeCooldownHours)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thời gian chờ giao dịch sau Escrow phải từ {MinPostEscrowTradeCooldownHours} đến {MaxPostEscrowTradeCooldownHours} giờ."
                : $"Post-escrow trade cooldown must be between {MinPostEscrowTradeCooldownHours} and {MaxPostEscrowTradeCooldownHours} hours.");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Builds a non-mutating preview of Anti-Flood, Login-Rate &amp; IP-Cap Security Guard changes.</summary>
    public static SecurityGuardPresetPreview PreviewSecurityGuardTuning(
        SecurityGuardState state,
        SecurityGuardTuningOptions options,
        bool vi = false)
    {
        var validation = ValidateSecurityGuardTuning(options, vi);
        var clamped = ClampSecurityGuardOptions(options);
        var host = state.HostSettings ?? new HostSettings();
        var ac = state.AntiCheat ?? new AntiCheatConfiguration();
        var limits = state.LoginLimits ?? new LoginLimitsSettings();
        var safety = state.AccountSafety ?? new AccountSafetyConfiguration();
        var spam = state.ChatSpamGuard ?? new ChatSpamGuardConfiguration();
        var escrow = state.Escrow ?? new EscrowConfiguration();

        var yes = vi ? "Bật" : "On";
        var no = vi ? "Tắt" : "Off";

        var rows = new List<SecurityGuardPreviewRow>
        {
            new("sec-preauth-ip", vi ? "Pre-Auth tối đa / IP" : "Pre-Auth Max / IP", host.PreAuthMaxConcurrentPerIp.ToString(CultureInfo.InvariantCulture), clamped.PreAuthMaxConcurrentPerIp.ToString(CultureInfo.InvariantCulture)),
            new("sec-ac-ip", vi ? "AntiCheat tối đa / IP" : "AntiCheat Max / IP", ac.MaxConnectionsPerIp.ToString(CultureInfo.InvariantCulture), clamped.AntiCheatMaxConnectionsPerIp.ToString(CultureInfo.InvariantCulture)),
            new("sec-login-ip", vi ? "Cửa sổ game tối đa / IP" : "Login Windows / IP", limits.MaxWindowsPerIp.ToString(CultureInfo.InvariantCulture), clamped.LoginLimitsMaxWindowsPerIp.ToString(CultureInfo.InvariantCulture)),
            new("sec-loopback", vi ? "Miễn trừ 127.0.0.1 (Loopback)" : "Loopback (127.0.0.1) Exempt", host.PreAuthExemptLoopback ? yes : no, yes),
            new("sec-wrong-tries", vi ? "Số lần sai trước khi khóa" : "Max Wrong Tries", safety.MaxWrongTries.ToString(CultureInfo.InvariantCulture), clamped.AccountSafetyMaxWrongTries.ToString(CultureInfo.InvariantCulture)),
            new("sec-lockout-min", vi ? "Thời gian khóa (phút)" : "Lockout Window (min)", $"{safety.LockoutMinutes}m", $"{clamped.AccountSafetyLockoutMinutes}m"),
            new("sec-ban-sec", vi ? "Tạm cấm IP Pre-Auth (giây)" : "Pre-Auth IP Ban (sec)", $"{host.PreAuthBanSeconds:0}s", $"{clamped.PreAuthBanSeconds}s"),
            new("sec-flood", vi ? "Ngưỡng Packet-Flood" : "Packet-Flood Threshold", ac.DetectPacketFlood ? $"{ac.PacketFloodMaxPacketsPerWindow} / {ac.PacketFloodWindowSeconds}s (x{ac.PacketFloodSustainedWindows})" : no, clamped.DetectPacketFlood ? $"{clamped.PacketFloodMaxPacketsPerWindow} / {clamped.PacketFloodWindowSeconds}s (x{clamped.PacketFloodSustainedWindows})" : no),
            new("sec-chat-spam", vi ? "Chống spam chat (Lặp / Dòng)" : "Chat Anti-Spam (Repeats / Lines)", $"{spam.MaximumRepeats}/{spam.RepeatSeconds}s | {spam.MaximumLines}/{spam.LineSeconds}s", $"{clamped.ChatMaximumRepeats}/{clamped.ChatRepeatSeconds}s | {clamped.ChatMaximumLines}/{clamped.ChatLineSeconds}s"),
            new("sec-trade-guard", vi ? "Giao dịch (Chờ Escrow / PIN)" : "Trade Guard (Cooldown / PIN)", $"{escrow.PostEscrowTradeCooldownHours}h / {(safety.RequireForTrade ? yes : no)}", $"{clamped.PostEscrowTradeCooldownHours}h / {(clamped.RequirePinForTrade ? yes : no)}"),
        };

        return new SecurityGuardPresetPreview(
            RowCount: rows.Count,
            ValidationError: validation.IsValid ? null : validation.ErrorMessage,
            Rows: rows);
    }

    /// <summary>Captures a rollback snapshot of Security Guard state.</summary>
    public static SecurityGuardRollbackSnapshot CaptureSecurityGuardSnapshot(SecurityGuardState state)
    {
        var host = state.HostSettings ?? new HostSettings();
        var ac = state.AntiCheat ?? new AntiCheatConfiguration();
        var limits = state.LoginLimits ?? new LoginLimitsSettings();
        var safety = state.AccountSafety ?? new AccountSafetyConfiguration();
        var spam = state.ChatSpamGuard ?? new ChatSpamGuardConfiguration();
        var escrow = state.Escrow ?? new EscrowConfiguration();

        return new SecurityGuardRollbackSnapshot(
            PreAuthMaxConcurrentPerIp: host.PreAuthMaxConcurrentPerIp,
            PreAuthExemptLoopback: host.PreAuthExemptLoopback,
            PreAuthMalformedIpStrikeThreshold: host.PreAuthMalformedIpStrikeThreshold,
            PreAuthBanSeconds: host.PreAuthBanSeconds,
            AntiCheatMaxConnectionsPerIp: ac.MaxConnectionsPerIp,
            AntiCheatExemptLoopback: ac.ExemptLoopbackFromIpLimit,
            DetectPacketFlood: ac.DetectPacketFlood,
            PacketFloodWindowSeconds: ac.PacketFloodWindowSeconds,
            PacketFloodMaxPacketsPerWindow: ac.PacketFloodMaxPacketsPerWindow,
            PacketFloodSustainedWindows: ac.PacketFloodSustainedWindows,
            LoginLimitsMaxWindowsPerIp: limits.MaxWindowsPerIp,
            LoginLimitsExemptHostPc: limits.ExemptHostPc,
            AccountSafetyMaxWrongTries: safety.MaxWrongTries,
            AccountSafetyLockoutMinutes: safety.LockoutMinutes,
            RequirePinForTrade: safety.RequireForTrade,
            ChatMaximumRepeats: spam.MaximumRepeats,
            ChatRepeatSeconds: spam.RepeatSeconds,
            ChatMaximumLines: spam.MaximumLines,
            ChatLineSeconds: spam.LineSeconds,
            PostEscrowTradeCooldownHours: escrow.PostEscrowTradeCooldownHours);
    }

    /// <summary>Validates and applies Security Guard settings, returning a rollback snapshot.</summary>
    public static SecurityGuardPresetApplyResult ApplySecurityGuardTuning(
        SecurityGuardState state,
        SecurityGuardTuningOptions options,
        bool vi = false,
        string? targetLockoutIp = null)
    {
        var validation = ValidateSecurityGuardTuning(options, vi, targetLockoutIp);
        if (!validation.IsValid)
        {
            return new SecurityGuardPresetApplyResult(false, validation.ErrorMessage, 0, null);
        }

        var snapshot = CaptureSecurityGuardSnapshot(state);
        var clamped = ClampSecurityGuardOptions(options);
        var updated = 0;

        if (state.HostSettings is { } host)
        {
            host.PreAuthMaxConcurrentPerIp = clamped.PreAuthMaxConcurrentPerIp;
            host.PreAuthExemptLoopback = true;
            host.PreAuthMalformedIpStrikeThreshold = clamped.PreAuthMalformedIpStrikeThreshold;
            host.PreAuthBanSeconds = clamped.PreAuthBanSeconds;
            updated += 4;
        }

        if (state.AntiCheat is { } ac)
        {
            ac.MaxConnectionsPerIp = clamped.AntiCheatMaxConnectionsPerIp;
            ac.ExemptLoopbackFromIpLimit = true;
            ac.DetectPacketFlood = clamped.DetectPacketFlood;
            ac.PacketFloodWindowSeconds = clamped.PacketFloodWindowSeconds;
            ac.PacketFloodMaxPacketsPerWindow = clamped.PacketFloodMaxPacketsPerWindow;
            ac.PacketFloodSustainedWindows = clamped.PacketFloodSustainedWindows;
            updated += 6;
        }

        if (state.LoginLimits is { } limits)
        {
            limits.MaxWindowsPerIp = clamped.LoginLimitsMaxWindowsPerIp;
            limits.ExemptHostPc = true;
            updated += 2;
        }

        if (state.AccountSafety is { } safety)
        {
            safety.MaxWrongTries = clamped.AccountSafetyMaxWrongTries;
            safety.LockoutMinutes = clamped.AccountSafetyLockoutMinutes;
            safety.RequireForTrade = clamped.RequirePinForTrade;
            updated += 3;
        }

        if (state.ChatSpamGuard is { } spam)
        {
            spam.MaximumRepeats = clamped.ChatMaximumRepeats;
            spam.RepeatSeconds = clamped.ChatRepeatSeconds;
            spam.MaximumLines = clamped.ChatMaximumLines;
            spam.LineSeconds = clamped.ChatLineSeconds;
            updated += 4;
        }

        if (state.Escrow is { } escrow)
        {
            escrow.PostEscrowTradeCooldownHours = clamped.PostEscrowTradeCooldownHours;
            updated++;
        }

        return new SecurityGuardPresetApplyResult(true, null, updated, snapshot);
    }

    /// <summary>Safely resets Security Guard settings to <c>Public Balanced</c> defaults.</summary>
    public static SecurityGuardPresetApplyResult ResetSecurityGuardToDefaults(SecurityGuardState state) =>
        ApplySecurityGuardTuning(state, SecurityGuardPresets[1].Options, vi: false);

    /// <summary>Restores a previously captured <see cref="SecurityGuardRollbackSnapshot"/>.</summary>
    public static int RollbackSecurityGuardSnapshot(
        SecurityGuardState state,
        SecurityGuardRollbackSnapshot snapshot)
    {
        var restored = 0;

        if (state.HostSettings is { } host)
        {
            host.PreAuthMaxConcurrentPerIp = snapshot.PreAuthMaxConcurrentPerIp;
            host.PreAuthExemptLoopback = snapshot.PreAuthExemptLoopback;
            host.PreAuthMalformedIpStrikeThreshold = snapshot.PreAuthMalformedIpStrikeThreshold;
            host.PreAuthBanSeconds = snapshot.PreAuthBanSeconds;
            restored += 4;
        }

        if (state.AntiCheat is { } ac)
        {
            ac.MaxConnectionsPerIp = snapshot.AntiCheatMaxConnectionsPerIp;
            ac.ExemptLoopbackFromIpLimit = snapshot.AntiCheatExemptLoopback;
            ac.DetectPacketFlood = snapshot.DetectPacketFlood;
            ac.PacketFloodWindowSeconds = snapshot.PacketFloodWindowSeconds;
            ac.PacketFloodMaxPacketsPerWindow = snapshot.PacketFloodMaxPacketsPerWindow;
            ac.PacketFloodSustainedWindows = snapshot.PacketFloodSustainedWindows;
            restored += 6;
        }

        if (state.LoginLimits is { } limits)
        {
            limits.MaxWindowsPerIp = snapshot.LoginLimitsMaxWindowsPerIp;
            limits.ExemptHostPc = snapshot.LoginLimitsExemptHostPc;
            restored += 2;
        }

        if (state.AccountSafety is { } safety)
        {
            safety.MaxWrongTries = snapshot.AccountSafetyMaxWrongTries;
            safety.LockoutMinutes = snapshot.AccountSafetyLockoutMinutes;
            safety.RequireForTrade = snapshot.RequirePinForTrade;
            restored += 3;
        }

        if (state.ChatSpamGuard is { } spam)
        {
            spam.MaximumRepeats = snapshot.ChatMaximumRepeats;
            spam.RepeatSeconds = snapshot.ChatRepeatSeconds;
            spam.MaximumLines = snapshot.ChatMaximumLines;
            spam.LineSeconds = snapshot.ChatLineSeconds;
            restored += 4;
        }

        if (state.Escrow is { } escrow)
        {
            escrow.PostEscrowTradeCooldownHours = snapshot.PostEscrowTradeCooldownHours;
            restored++;
        }

        return restored;
    }

    /// <summary>State container for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard.</summary>
    public sealed class SecurityGuardState
    {
        /// <summary>Gets or sets the host settings (pre-auth IP cap, loopback exemption, strike threshold, ban seconds).</summary>
        public HostSettings? HostSettings { get; set; }

        /// <summary>Gets or sets the anti-cheat configuration (per-IP cap &amp; packet-flood threshold).</summary>
        public AntiCheatConfiguration? AntiCheat { get; set; }

        /// <summary>Gets or sets the unified login limits settings (per-IP game window cap &amp; host PC exemption).</summary>
        public LoginLimitsSettings? LoginLimits { get; set; }

        /// <summary>Gets or sets the account safety configuration (wrong-try lockout window &amp; trade PIN guard).</summary>
        public AccountSafetyConfiguration? AccountSafety { get; set; }

        /// <summary>Gets or sets the chat spam guard configuration.</summary>
        public ChatSpamGuardConfiguration? ChatSpamGuard { get; set; }

        /// <summary>Gets or sets the escrow configuration (post-escrow trade cooldown hours).</summary>
        public EscrowConfiguration? Escrow { get; set; }
    }

    /// <summary>Tuning options for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard.</summary>
    public sealed record SecurityGuardTuningOptions(
        int PreAuthMaxConcurrentPerIp,
        int AntiCheatMaxConnectionsPerIp,
        int LoginLimitsMaxWindowsPerIp,
        bool ExemptLoopback,
        int AccountSafetyMaxWrongTries,
        int AccountSafetyLockoutMinutes,
        int PreAuthMalformedIpStrikeThreshold,
        int PreAuthBanSeconds,
        bool DetectPacketFlood,
        int PacketFloodWindowSeconds,
        int PacketFloodMaxPacketsPerWindow,
        int PacketFloodSustainedWindows,
        int ChatMaximumRepeats,
        int ChatRepeatSeconds,
        int ChatMaximumLines,
        int ChatLineSeconds,
        int PostEscrowTradeCooldownHours,
        bool RequirePinForTrade);

    /// <summary>Named preset definition for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard.</summary>
    public sealed record SecurityGuardPresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        SecurityGuardTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard.</summary>
    public sealed record SecurityGuardPreviewRow(
        string Id,
        string Label,
        string CurrentValue,
        string NextValue);

    /// <summary>Non-mutating preview for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard.</summary>
    public sealed record SecurityGuardPresetPreview(
        int RowCount,
        string? ValidationError,
        IReadOnlyList<SecurityGuardPreviewRow> Rows);

    /// <summary>Rollback snapshot for Anti-Flood, Login-Rate &amp; IP-Cap Security Guard.</summary>
    public sealed record SecurityGuardRollbackSnapshot(
        int PreAuthMaxConcurrentPerIp,
        bool PreAuthExemptLoopback,
        int PreAuthMalformedIpStrikeThreshold,
        double PreAuthBanSeconds,
        int AntiCheatMaxConnectionsPerIp,
        bool AntiCheatExemptLoopback,
        bool DetectPacketFlood,
        int PacketFloodWindowSeconds,
        int PacketFloodMaxPacketsPerWindow,
        int PacketFloodSustainedWindows,
        int LoginLimitsMaxWindowsPerIp,
        bool LoginLimitsExemptHostPc,
        int AccountSafetyMaxWrongTries,
        int AccountSafetyLockoutMinutes,
        bool RequirePinForTrade,
        int ChatMaximumRepeats,
        int ChatRepeatSeconds,
        int ChatMaximumLines,
        int ChatLineSeconds,
        int PostEscrowTradeCooldownHours);

    /// <summary>Result of applying or resetting Security Guard settings.</summary>
    public sealed record SecurityGuardPresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedCount,
        SecurityGuardRollbackSnapshot? RollbackSnapshot);

    /// <summary>Minimum allowed Season 9 Master Level cap.</summary>
    public const short MinS9MasterLevelMaxCap = 200;

    /// <summary>Maximum allowed Season 9 Master Level cap.</summary>
    public const short MaxS9MasterLevelMaxCap = 400;

    /// <summary>Minimum allowed Muun evolution point multiplier.</summary>
    public const double MinMuunEvoPointMultiplier = 0.1;

    /// <summary>Maximum allowed Muun evolution point multiplier.</summary>
    public const double MaxMuunEvoPointMultiplier = 10.0;

    /// <summary>Minimum allowed Pentagram elemental critical bonus percentage.</summary>
    public const int MinPentagramCriticalBonusPct = 0;

    /// <summary>Maximum allowed Pentagram elemental critical bonus percentage.</summary>
    public const int MaxPentagramCriticalBonusPct = 200;

    /// <summary>
    /// Built-in presets for Season 9 Master Skill, Muun &amp; Pentagram Tuning (<c>UX-RAW-10</c>).
    /// </summary>
    public static IReadOnlyList<SeasonNinePresetDefinition> SeasonNinePresets { get; } =
    [
        new(
            Id: "s9-retail",
            NameEn: "S9 Retail",
            NameVi: "S9 Nguyên Bản (Retail)",
            DescriptionEn: "Official Season 9 defaults: 330 Master Level cap, 1.0x Muun evo points, Pentagram materials & monster elements enabled, +20% elemental critical bonus.",
            DescriptionVi: "Mặc định Season 9 chuẩn: trần Master 330, điểm tiến hóa Muun 1.0x, bật nguyên liệu Pentagram & quái ngũ hành, +20% sát thương chí mạng ngũ hành.",
            Options: new SeasonNineTuningOptions(
                MasterLevelMaxCap: 330,
                MuunEvoPointMultiplier: 1.0,
                PentagramMaterialsEnabled: true,
                PentagramMonstersHaveElements: true,
                PentagramCriticalBonusPct: 20)),
        new(
            Id: "s9-fast-progression",
            NameEn: "S9 Fast Progression",
            NameVi: "S9 Tăng Tốc (Fast Progression)",
            DescriptionEn: "Accelerated Season 9 progression: 400 Master Level cap, 2.5x Muun evo points, material-free Errtel upgrades, monster elements enabled, +35% elemental critical bonus.",
            DescriptionVi: "Tăng tốc Season 9: trần Master 400, điểm tiến hóa Muun 2.5x, nâng cấp Errtel không cần nguyên liệu, bật quái ngũ hành, +35% sát thương chí mạng ngũ hành.",
            Options: new SeasonNineTuningOptions(
                MasterLevelMaxCap: 400,
                MuunEvoPointMultiplier: 2.5,
                PentagramMaterialsEnabled: false,
                PentagramMonstersHaveElements: true,
                PentagramCriticalBonusPct: 35)),
    ];

    /// <summary>Clamps Season 9 Master Skill, Muun &amp; Pentagram tuning options into safe bounds.</summary>
    public static SeasonNineTuningOptions ClampSeasonNineOptions(SeasonNineTuningOptions options)
    {
        var evoMult = double.IsNaN(options.MuunEvoPointMultiplier) || double.IsInfinity(options.MuunEvoPointMultiplier)
            ? 1.0
            : Math.Round(Math.Clamp(options.MuunEvoPointMultiplier, MinMuunEvoPointMultiplier, MaxMuunEvoPointMultiplier), 2);

        return new SeasonNineTuningOptions(
            MasterLevelMaxCap: Math.Clamp(options.MasterLevelMaxCap, MinS9MasterLevelMaxCap, MaxS9MasterLevelMaxCap),
            MuunEvoPointMultiplier: evoMult,
            PentagramMaterialsEnabled: options.PentagramMaterialsEnabled,
            PentagramMonstersHaveElements: options.PentagramMonstersHaveElements,
            PentagramCriticalBonusPct: Math.Clamp(options.PentagramCriticalBonusPct, MinPentagramCriticalBonusPct, MaxPentagramCriticalBonusPct));
    }

    /// <summary>Validates Season 9 Master Skill, Muun &amp; Pentagram tuning options against strict numeric bounds.</summary>
    public static PresetValidationResult ValidateSeasonNineTuning(SeasonNineTuningOptions options, bool vi = false)
    {
        if (options.MasterLevelMaxCap is < MinS9MasterLevelMaxCap or > MaxS9MasterLevelMaxCap)
        {
            return PresetValidationResult.Fail(vi
                ? $"Trần cấp Master Season 9 phải từ {MinS9MasterLevelMaxCap} đến {MaxS9MasterLevelMaxCap}."
                : $"Season 9 Master Level cap must be between {MinS9MasterLevelMaxCap} and {MaxS9MasterLevelMaxCap}.");
        }

        if (double.IsNaN(options.MuunEvoPointMultiplier)
            || double.IsInfinity(options.MuunEvoPointMultiplier)
            || options.MuunEvoPointMultiplier is < MinMuunEvoPointMultiplier or > MaxMuunEvoPointMultiplier)
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số điểm tiến hóa Muun phải từ {MinMuunEvoPointMultiplier:0.0} đến {MaxMuunEvoPointMultiplier:0.0}."
                : $"Muun evolution point multiplier must be between {MinMuunEvoPointMultiplier:0.0} and {MaxMuunEvoPointMultiplier:0.0}.");
        }

        if (options.PentagramCriticalBonusPct is < MinPentagramCriticalBonusPct or > MaxPentagramCriticalBonusPct)
        {
            return PresetValidationResult.Fail(vi
                ? $"Thưởng chí mạng ngũ hành Pentagram phải từ {MinPentagramCriticalBonusPct}% đến {MaxPentagramCriticalBonusPct}%."
                : $"Pentagram elemental critical bonus must be between {MinPentagramCriticalBonusPct}% and {MaxPentagramCriticalBonusPct}%.");
        }

        return PresetValidationResult.Ok();
    }

    /// <summary>Builds a non-mutating preview of Season 9 Master Skill, Muun &amp; Pentagram changes.</summary>
    public static SeasonNinePresetPreview PreviewSeasonNineTuning(
        SeasonNineState state,
        SeasonNineTuningOptions options,
        bool isSeasonNine,
        bool vi = false)
    {
        if (!isSeasonNine)
        {
            return new SeasonNinePresetPreview(0, null, []);
        }

        var validation = ValidateSeasonNineTuning(options, vi);
        var clamped = ClampSeasonNineOptions(options);
        var cfg = state.SeasonNineSystems ?? new SeasonNineSystemsConfiguration();

        var yes = vi ? "Bật" : "On";
        var no = vi ? "Tắt" : "Off";

        var rows = new List<SeasonNinePreviewRow>
        {
            new("s9-master-cap", vi ? "Trần cấp Master Season 9" : "Master Level Max Cap", cfg.MasterLevelMaxCap.ToString(CultureInfo.InvariantCulture), clamped.MasterLevelMaxCap.ToString(CultureInfo.InvariantCulture)),
            new("s9-muun-evo", vi ? "Hệ số điểm tiến hóa Muun" : "Muun Evo Point Multiplier", $"{cfg.MuunEvoPointMultiplier:0.0#}x", $"{clamped.MuunEvoPointMultiplier:0.0#}x"),
            new("s9-pentagram-materials", vi ? "Nguyên liệu Pentagram & Errtel" : "Pentagram Materials Enabled", cfg.PentagramMaterialsEnabled ? yes : no, clamped.PentagramMaterialsEnabled ? yes : no),
            new("s9-pentagram-monsters", vi ? "Quái có ngũ hành (Pentagram)" : "Monsters Have Elements", cfg.PentagramMonstersHaveElements ? yes : no, clamped.PentagramMonstersHaveElements ? yes : no),
            new("s9-pentagram-crit", vi ? "Thưởng chí mạng ngũ hành (%)" : "Pentagram Critical Bonus (%)", $"{cfg.PentagramCriticalBonusPct}%", $"{clamped.PentagramCriticalBonusPct}%"),
        };

        return new SeasonNinePresetPreview(
            RowCount: rows.Count,
            ValidationError: validation.IsValid ? null : validation.ErrorMessage,
            Rows: rows);
    }

    /// <summary>Captures a rollback snapshot of Season 9 Master Skill, Muun &amp; Pentagram state.</summary>
    public static SeasonNineRollbackSnapshot CaptureSeasonNineSnapshot(SeasonNineState state)
    {
        var cfg = state.SeasonNineSystems ?? new SeasonNineSystemsConfiguration();
        return new SeasonNineRollbackSnapshot(
            MasterLevelMaxCap: cfg.MasterLevelMaxCap,
            MuunEvoPointMultiplier: cfg.MuunEvoPointMultiplier,
            PentagramMaterialsEnabled: cfg.PentagramMaterialsEnabled,
            PentagramMonstersHaveElements: cfg.PentagramMonstersHaveElements,
            PentagramCriticalBonusPct: cfg.PentagramCriticalBonusPct);
    }

    /// <summary>Validates and applies Season 9 Master Skill, Muun &amp; Pentagram settings, returning a rollback snapshot.</summary>
    public static SeasonNinePresetApplyResult ApplySeasonNineTuning(
        SeasonNineState state,
        SeasonNineTuningOptions options,
        bool isSeasonNine,
        bool vi = false)
    {
        if (!isSeasonNine)
        {
            return new SeasonNinePresetApplyResult(
                false,
                vi
                    ? "Cấu hình Master Skill, Muun & Pentagram chỉ khả dụng trên server Season 9."
                    : "Master Skill, Muun & Pentagram tuning is only available on Season 9.",
                0,
                null);
        }

        var validation = ValidateSeasonNineTuning(options, vi);
        if (!validation.IsValid)
        {
            return new SeasonNinePresetApplyResult(false, validation.ErrorMessage, 0, null);
        }

        var snapshot = CaptureSeasonNineSnapshot(state);
        var clamped = ClampSeasonNineOptions(options);
        var updated = 0;

        if (state.SeasonNineSystems is { } cfg)
        {
            cfg.MasterLevelMaxCap = clamped.MasterLevelMaxCap;
            cfg.MuunEvoPointMultiplier = clamped.MuunEvoPointMultiplier;
            cfg.PentagramMaterialsEnabled = clamped.PentagramMaterialsEnabled;
            cfg.PentagramMonstersHaveElements = clamped.PentagramMonstersHaveElements;
            cfg.PentagramCriticalBonusPct = clamped.PentagramCriticalBonusPct;
            updated = 5;
        }

        return new SeasonNinePresetApplyResult(true, null, updated, snapshot);
    }

    /// <summary>Safely resets Season 9 Master Skill, Muun &amp; Pentagram settings to <c>S9 Retail</c> defaults.</summary>
    public static SeasonNinePresetApplyResult ResetSeasonNineToDefaults(
        SeasonNineState state,
        bool isSeasonNine,
        bool vi = false) =>
        ApplySeasonNineTuning(state, SeasonNinePresets[0].Options, isSeasonNine, vi);

    /// <summary>Restores a previously captured <see cref="SeasonNineRollbackSnapshot"/>.</summary>
    public static int RollbackSeasonNineSnapshot(
        SeasonNineState state,
        SeasonNineRollbackSnapshot snapshot,
        bool isSeasonNine)
    {
        if (!isSeasonNine || state.SeasonNineSystems is not { } cfg)
        {
            return 0;
        }

        cfg.MasterLevelMaxCap = snapshot.MasterLevelMaxCap;
        cfg.MuunEvoPointMultiplier = snapshot.MuunEvoPointMultiplier;
        cfg.PentagramMaterialsEnabled = snapshot.PentagramMaterialsEnabled;
        cfg.PentagramMonstersHaveElements = snapshot.PentagramMonstersHaveElements;
        cfg.PentagramCriticalBonusPct = snapshot.PentagramCriticalBonusPct;
        return 5;
    }

    /// <summary>State container for Season 9 Master Skill, Muun &amp; Pentagram tuning.</summary>
    public sealed class SeasonNineState
    {
        /// <summary>Gets or sets the Season 9 systems configuration.</summary>
        public SeasonNineSystemsConfiguration? SeasonNineSystems { get; set; }
    }

    /// <summary>Tuning options for Season 9 Master Skill, Muun &amp; Pentagram tuning.</summary>
    public sealed record SeasonNineTuningOptions(
        short MasterLevelMaxCap,
        double MuunEvoPointMultiplier,
        bool PentagramMaterialsEnabled,
        bool PentagramMonstersHaveElements,
        int PentagramCriticalBonusPct);

    /// <summary>Named preset definition for Season 9 Master Skill, Muun &amp; Pentagram tuning.</summary>
    public sealed record SeasonNinePresetDefinition(
        string Id,
        string NameEn,
        string NameVi,
        string DescriptionEn,
        string DescriptionVi,
        SeasonNineTuningOptions Options)
    {
        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedName(bool vi) => vi ? this.NameVi : this.NameEn;

        /// <summary>Gets the localized preset description.</summary>
        public string LocalizedDescription(bool vi) => vi ? this.DescriptionVi : this.DescriptionEn;
    }

    /// <summary>Preview row for Season 9 Master Skill, Muun &amp; Pentagram tuning.</summary>
    public sealed record SeasonNinePreviewRow(
        string Id,
        string Label,
        string CurrentValue,
        string NextValue);

    /// <summary>Non-mutating preview for Season 9 Master Skill, Muun &amp; Pentagram tuning.</summary>
    public sealed record SeasonNinePresetPreview(
        int RowCount,
        string? ValidationError,
        IReadOnlyList<SeasonNinePreviewRow> Rows);

    /// <summary>Rollback snapshot for Season 9 Master Skill, Muun &amp; Pentagram tuning.</summary>
    public sealed record SeasonNineRollbackSnapshot(
        short MasterLevelMaxCap,
        double MuunEvoPointMultiplier,
        bool PentagramMaterialsEnabled,
        bool PentagramMonstersHaveElements,
        int PentagramCriticalBonusPct);

    /// <summary>Result of applying or resetting Season 9 Master Skill, Muun &amp; Pentagram settings.</summary>
    public sealed record SeasonNinePresetApplyResult(
        bool Success,
        string? ErrorMessage,
        int UpdatedCount,
        SeasonNineRollbackSnapshot? RollbackSnapshot);

    // =========================================================================
    // UX-RAW-11: Unified /config-helper Master Hub & Searchable Preset Catalog
    // =========================================================================

    /// <summary>Season filter value showing all catalog entries regardless of season.</summary>
    public const string CatalogSeasonAll = "all";

    /// <summary>Season filter value resolving to the currently active server season.</summary>
    public const string CatalogSeasonCurrent = "current";

    /// <summary>
    /// All 12 helper sections across <c>UX-RAW-01</c>..`<c>UX-RAW-10</c>` for Master Hub quick-jump links.
    /// </summary>
    public static IReadOnlyList<CatalogSectionInfo> MasterHubSections { get; } =
    [
        new(1, "#section-1", "UX-RAW-01", "Skill Mana / AG & Buffs", "Mana / AG & Buff Kỹ năng", false, false),
        new(2, "#section-2", "UX-RAW-01", "Drop-Rate & Ground Drops", "Tỉ lệ rơi đồ & Rơi đất", false, false),
        new(3, "#section-3", "UX-RAW-02", "Chaos Mix & Zen Cost", "Tỉ lệ Chaos Mix & Phí Zen", false, false),
        new(4, "#section-4", "UX-RAW-02", "Per-Map Monster Tuning", "Chỉ số Quái theo bản đồ", false, false),
        new(5, "#section-5", "UX-RAW-03", "Events, Bosses & Dark Elf 412", "Sự kiện, Boss & Dark Elf 412", false, false),
        new(6, "#section-6", "UX-RAW-04", "PvP, PK, Duel, Gens & Siege", "PvP, Rửa tội, Đấu tay đôi, Gens & Công thành", false, false),
        new(7, "#section-7", "UX-RAW-05", "Economy, Zen & Jewel Rates", "Kinh tế, Zen & Tỉ lệ Ngọc", false, false),
        new(8, "#section-8", "UX-RAW-06", "Progression, Resets & Classes", "Tiến trình, Reset & Chủng tộc", false, false),
        new(9, "#section-9", "UX-RAW-07", "Cash Shop, VIP & WebShop", "Cash Shop, VIP & WebShop", false, false),
        new(10, "#section-10", "UX-RAW-08", "Guild, Party-EXP & Social", "Bang hội, Party-EXP & Xã hội", false, false),
        new(11, "#section-11", "UX-RAW-09", "Anti-Flood & Security Guard", "Chống Flood & Bảo vệ", false, false),
        new(12, "#section-12", "UX-RAW-10", "S9 Master, Muun & Pentagram", "Master S9, Muun & Pentagram", true, false),
    ];

    /// <summary>
    /// Unified catalog indexing every preset category and preset across <c>UX-RAW-01</c>..<c>UX-RAW-10</c>.
    /// </summary>
    public static IReadOnlyList<PresetCatalogEntry> CatalogEntries { get; } = BuildCatalogEntries();

    /// <summary>
    /// Filters <see cref="MasterHubSections"/> by <paramref name="seasonFilter"/>, hiding S9-only sections on
    /// Classic/S2/S6.3/Arena and resolving <see cref="CatalogSeasonCurrent"/> via <paramref name="currentSeason"/>.
    /// </summary>
    public static IReadOnlyList<CatalogSectionInfo> GetVisibleMasterHubSections(
        string? seasonFilter,
        string? currentSeason = null)
    {
        var effectiveSeason = ResolveEffectiveCatalogSeason(seasonFilter, currentSeason);
        if (string.Equals(effectiveSeason, CatalogSeasonAll, StringComparison.Ordinal))
        {
            return MasterHubSections;
        }

        var isS9 = string.Equals(effectiveSeason, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase);
        var isClassic = string.Equals(effectiveSeason, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase);
        var isS2 = string.Equals(effectiveSeason, ConfigHelperSeasonApplicabilityMatrix.SeasonTwo, StringComparison.OrdinalIgnoreCase);

        return MasterHubSections
            .Where(s => (!s.IsSeasonNineOnly || isS9) && (!s.IsGensOnly || (!isClassic && !isS2)))
            .ToArray();
    }

    /// <summary>
    /// Searches <see cref="CatalogEntries"/> by EN/VI keywords, category/preset names, or section tags,
    /// and applies season gating (hides S9-only entries on Classic/S2/S6.3/Arena and hides Gens on Classic/S2).
    /// </summary>
    public static IReadOnlyList<PresetCatalogEntry> SearchPresetCatalog(
        string? query,
        string? seasonFilter = CatalogSeasonAll,
        string? currentSeason = null)
    {
        var effectiveSeason = ResolveEffectiveCatalogSeason(seasonFilter, currentSeason);
        var restrictSeason = !string.Equals(effectiveSeason, CatalogSeasonAll, StringComparison.Ordinal);
        var isS9 = string.Equals(effectiveSeason, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase);
        var isClassic = string.Equals(effectiveSeason, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase);
        var isS2 = string.Equals(effectiveSeason, ConfigHelperSeasonApplicabilityMatrix.SeasonTwo, StringComparison.OrdinalIgnoreCase);

        IEnumerable<PresetCatalogEntry> filtered = CatalogEntries;
        if (restrictSeason)
        {
            filtered = filtered.Where(e =>
                (!e.IsSeasonNineOnly || isS9)
                && (!e.IsGensOnly || (!isClassic && !isS2)));
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return filtered.ToArray();
        }

        var tokens = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return filtered
            .Where(entry => tokens.All(token => MatchesCatalogToken(entry, token)))
            .ToArray();
    }

    /// <summary>
    /// Builds a pure, non-mutating Quick Preset Preview for a catalog entry by <paramref name="entryId"/>.
    /// </summary>
    public static CatalogPresetPreview? PreviewCatalogPreset(string? entryId)
    {
        if (string.IsNullOrWhiteSpace(entryId))
        {
            return null;
        }

        var entry = CatalogEntries.FirstOrDefault(e => string.Equals(e.EntryId, entryId, StringComparison.OrdinalIgnoreCase));
        return entry is null ? null : PreviewCatalogPreset(entry);
    }

    /// <summary>
    /// Builds a pure, non-mutating Quick Preset Preview for <paramref name="entry"/>.
    /// </summary>
    public static CatalogPresetPreview PreviewCatalogPreset(PresetCatalogEntry entry) =>
        new(
            EntryId: entry.EntryId,
            TicketId: entry.TicketId,
            SectionNumber: entry.SectionNumber,
            SectionAnchor: entry.SectionAnchor,
            CategoryNameEn: entry.CategoryNameEn,
            CategoryNameVi: entry.CategoryNameVi,
            PresetNameEn: entry.PresetNameEn,
            PresetNameVi: entry.PresetNameVi,
            SummaryEn: entry.SummaryEn,
            SummaryVi: entry.SummaryVi,
            AffectedSettingsEn: entry.AffectedSettingsEn,
            AffectedSettingsVi: entry.AffectedSettingsVi,
            IsSeasonNineOnly: entry.IsSeasonNineOnly,
            IsGensOnly: entry.IsGensOnly);

    /// <summary>
    /// Normalizes a season filter string (<c>all</c>, <c>current</c>, <c>s2</c>, <c>s6</c>/<c>s6.3</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
    /// </summary>
    public static string ResolveEffectiveCatalogSeason(string? seasonFilter, string? currentSeason = null)
    {
        if (string.IsNullOrWhiteSpace(seasonFilter) ||
            string.Equals(seasonFilter.Trim(), CatalogSeasonAll, StringComparison.OrdinalIgnoreCase))
        {
            return CatalogSeasonAll;
        }

        var trimmed = seasonFilter.Trim();
        if (string.Equals(trimmed, CatalogSeasonCurrent, StringComparison.OrdinalIgnoreCase))
        {
            var active = string.IsNullOrWhiteSpace(currentSeason) ? HnmoSeasonInstance.Current : currentSeason.Trim();
            return NormalizeSeasonKey(active);
        }

        return NormalizeSeasonKey(trimmed);
    }

    private static string NormalizeSeasonKey(string value)
    {
        if (value.Equals("s2", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("season2", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("season 2", StringComparison.OrdinalIgnoreCase))
        {
            return ConfigHelperSeasonApplicabilityMatrix.SeasonTwo;
        }

        if (value.Equals("s6.3", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("season6", StringComparison.OrdinalIgnoreCase) ||
            value.Equals(HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return HnmoSeasonInstance.SeasonSix;
        }

        if (value.Equals("season9", StringComparison.OrdinalIgnoreCase) ||
            value.Equals(HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase))
        {
            return HnmoSeasonInstance.SeasonNine;
        }

        if (value.Equals(HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
        {
            return HnmoSeasonInstance.Arena;
        }

        if (value.Equals("0.97d", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("classic097d", StringComparison.OrdinalIgnoreCase) ||
            value.Equals(HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase))
        {
            return HnmoSeasonInstance.Classic;
        }

        return HnmoSeasonInstance.Parse(value);
    }

    private static bool MatchesCatalogToken(PresetCatalogEntry entry, string token) =>
        entry.TicketId.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.CategoryNameEn.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.CategoryNameVi.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.PresetId.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.PresetNameEn.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.PresetNameVi.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.SummaryEn.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.SummaryVi.Contains(token, StringComparison.OrdinalIgnoreCase)
        || entry.SearchTags.Any(t => t.Contains(token, StringComparison.OrdinalIgnoreCase))
        || entry.AffectedSettingsEn.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase))
        || entry.AffectedSettingsVi.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<PresetCatalogEntry> BuildCatalogEntries()
    {
        var entries = new List<PresetCatalogEntry>(64);

        foreach (var p in SkillPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-01:skill:{p.Id}",
                TicketId: "UX-RAW-01",
                SectionNumber: 1,
                SectionAnchor: "#section-1",
                CategoryId: "skill",
                CategoryNameEn: "Skill Mana / AG & Buff Duration",
                CategoryNameVi: "Mana / Nội lực (AG) & Thời gian buff",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Mana cost multiplier: {p.Options.ManaMultiplier:0.00}x",
                    $"Ability (AG) multiplier: {p.Options.AbilityMultiplier:0.00}x",
                    $"Buff duration multiplier: {p.Options.BuffDurationMultiplier:0.00}x",
                ],
                AffectedSettingsVi:
                [
                    $"Hệ số tiêu hao Mana: {p.Options.ManaMultiplier:0.00}x",
                    $"Hệ số Nội lực (AG): {p.Options.AbilityMultiplier:0.00}x",
                    $"Hệ số thời gian buff: {p.Options.BuffDurationMultiplier:0.00}x",
                ],
                SearchTags: ["skill", "mana", "ag", "ability", "buff", "duration", "kỹ năng", "nội lực", "thời gian buff"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in DropPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-01:drop:{p.Id}",
                TicketId: "UX-RAW-01",
                SectionNumber: 2,
                SectionAnchor: "#section-2",
                CategoryId: "drop",
                CategoryNameEn: "Drop-Rate & Ground Drop",
                CategoryNameVi: "Tỉ lệ rơi đồ & Rơi trên đất",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Drop chance multiplier: {p.Options.DropChanceMultiplier:0.00}x",
                    $"Item ground duration: {p.Options.ItemDropDurationSeconds}s | Money: {p.Options.MoneyDropDurationSeconds}s",
                    $"Max option level: +{p.Options.MaxItemOptionLevel * 4} | Excellent delta: {p.Options.ExcellentDropLevelDelta}",
                ],
                AffectedSettingsVi:
                [
                    $"Hệ số tỉ lệ rơi: {p.Options.DropChanceMultiplier:0.00}x",
                    $"Thời gian đồ trên đất: {p.Options.ItemDropDurationSeconds}s | Zen: {p.Options.MoneyDropDurationSeconds}s",
                    $"Cấp option tối đa: +{p.Options.MaxItemOptionLevel * 4} | Độ lệch Excellent: {p.Options.ExcellentDropLevelDelta}",
                ],
                SearchTags: ["drop", "rate", "item", "ground", "excellent", "rơi đồ", "tỉ lệ rơi", "vật phẩm"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in ChaosMixPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-02:chaos:{p.Id}",
                TicketId: "UX-RAW-02",
                SectionNumber: 3,
                SectionAnchor: "#section-3",
                CategoryId: "chaos-mix",
                CategoryNameEn: "Chaos Mix Rate & Zen Cost",
                CategoryNameVi: "Tỉ lệ Chaos Mix & Phí Zen",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Success multiplier: {p.Options.SuccessRateMultiplier:0.00}x (max cap {p.Options.MaxSuccessPercentCap}%)",
                    $"Zen cost multiplier: {p.Options.ZenCostMultiplier:0.00}x",
                ],
                AffectedSettingsVi:
                [
                    $"Hệ số tỉ lệ thành công: {p.Options.SuccessRateMultiplier:0.00}x (trần {p.Options.MaxSuccessPercentCap}%)",
                    $"Hệ số phí Zen: {p.Options.ZenCostMultiplier:0.00}x",
                ],
                SearchTags: ["chaos", "mix", "goblin", "zen", "wings", "máy chaos", "ép đồ", "cánh"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in MonsterPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-02:monster:{p.Id}",
                TicketId: "UX-RAW-02",
                SectionNumber: 4,
                SectionAnchor: "#section-4",
                CategoryId: "monster",
                CategoryNameEn: "Per-Map Monster HP / DMG / DEF",
                CategoryNameVi: "Máu / Sát thương / Phòng thủ Quái theo bản đồ",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Monster HP: {p.HealthMultiplier:0.00}x | DMG: {p.DamageMultiplier:0.00}x | DEF: {p.DefenseMultiplier:0.00}x",
                ],
                AffectedSettingsVi:
                [
                    $"Máu quái: {p.HealthMultiplier:0.00}x | Sát thương: {p.DamageMultiplier:0.00}x | Phòng thủ: {p.DefenseMultiplier:0.00}x",
                ],
                SearchTags: ["monster", "map", "hp", "dmg", "def", "quái", "bản đồ", "máu", "sát thương", "phòng thủ"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in ScheduleIntervalPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-03:schedule:{p.Id}",
                TicketId: "UX-RAW-03",
                SectionNumber: 5,
                SectionAnchor: "#section-5",
                CategoryId: "event-boss",
                CategoryNameEn: "Event Schedules, World Bosses & Dark Elf 412",
                CategoryNameVi: "Lịch Sự kiện, Boss Thế Giới & Dark Elf 412",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Schedule / respawn interval: {p.IntervalMinutes} minutes",
                    "Applies to Blood Castle, Devil Square, Chaos Castle, Illusion Temple, World Bosses & Dark Elf 412",
                ],
                AffectedSettingsVi:
                [
                    $"Chu kỳ lịch / hồi sinh: {p.IntervalMinutes} phút",
                    "Áp dụng cho Blood Castle, Devil Square, Chaos Castle, Illusion Temple, Boss Thế Giới & Dark Elf 412",
                ],
                SearchTags: ["event", "boss", "world boss", "dark elf", "412", "3h", "180m", "blood castle", "devil square", "chaos castle", "illusion temple", "sự kiện", "hồi sinh"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in PvpSiegePresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-04:pvp:{p.Id}",
                TicketId: "UX-RAW-04",
                SectionNumber: 6,
                SectionAnchor: "#section-6",
                CategoryId: "pvp-siege",
                CategoryNameEn: "PvP, PK Clear, Duel, Gens & Castle Siege",
                CategoryNameVi: "PvP, Rửa tội, Đấu tay đôi, Gens & Công thành chiến",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"PvP damage reduction: {p.Options.PvpDamageReductionPercent}% | Class damage: {p.Options.PvpClassDamagePercent}%",
                    $"PK clear cost/kill: {p.Options.PkClearZenCostPerKill:N0} Zen | Duel max score: {p.Options.DuelMaxScore}",
                    $"Castle Siege crown hold: {p.Options.SiegeCrownHoldSeconds}s | Min members: {p.Options.SiegeRegisterMinMembers}",
                ],
                AffectedSettingsVi:
                [
                    $"Giảm sát thương PvP: {p.Options.PvpDamageReductionPercent}% | Sát thương tộc: {p.Options.PvpClassDamagePercent}%",
                    $"Phí rửa tội/mạng: {p.Options.PkClearZenCostPerKill:N0} Zen | Điểm tối đa Duel: {p.Options.DuelMaxScore}",
                    $"Giữ vương miện Công thành: {p.Options.SiegeCrownHoldSeconds}s | Thành viên tối thiểu: {p.Options.SiegeRegisterMinMembers}",
                ],
                SearchTags: ["pvp", "pk", "duel", "siege", "castle siege", "arena", "rửa tội", "đấu tay đôi", "công thành"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        entries.Add(new PresetCatalogEntry(
            EntryId: "ux-raw-04:gens:gens-rules",
            TicketId: "UX-RAW-04",
            SectionNumber: 6,
            SectionAnchor: "#section-6",
            CategoryId: "gens",
            CategoryNameEn: "Gens System & Family Ranking",
            CategoryNameVi: "Hệ thống Gens & Xếp hạng Gia tộc",
            PresetId: "gens-rules",
            PresetNameEn: "Gens Duprian vs Vanert Rules",
            PresetNameVi: "Quy tắc Gia tộc Gens Duprian / Vanert",
            SummaryEn: "Configure Gens min level, rejoin cooldown, contribution multipliers, and monthly reward days (hidden on Classic 0.97d).",
            SummaryVi: "Cấu hình cấp tối thiểu Gens, thời gian chờ gia nhập lại, hệ số cống hiến và ngày nhận thưởng tháng (ẩn trên Classic 0.97d).",
            AffectedSettingsEn:
            [
                "Gens minimum level, starting contribution & rejoin wait hours",
                "Ranking interval, contribution multiplier & reward count multiplier",
            ],
            AffectedSettingsVi:
            [
                "Cấp tối thiểu Gens, điểm cống hiến đầu & giờ chờ gia nhập lại",
                "Chu kỳ xếp hạng, hệ số cống hiến & hệ số phần thưởng",
            ],
            SearchTags: ["gens", "duprian", "vanert", "gia tộc", "cống hiến"],
            IsSeasonNineOnly: false,
            IsGensOnly: true));

        foreach (var p in EconomyPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-05:economy:{p.Id}",
                TicketId: "UX-RAW-05",
                SectionNumber: 7,
                SectionAnchor: "#section-7",
                CategoryId: "economy",
                CategoryNameEn: "Economy, Currency Caps & Jewel Rates",
                CategoryNameVi: "Kinh tế, Giới hạn Tiền tệ & Tỉ lệ Ngọc",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Max Zen Inventory: {p.Options.MaxInventoryMoney:N0} | Vault: {p.Options.MaxVaultMoney:N0}",
                    $"Auction fee: {p.Options.AuctionFeePercent:0.##}% | Market fee: {p.Options.MarketFeePercent:0.##}%",
                    $"Bless drop: {p.Options.BlessDropMultiplier:0.00}x | Soul: {p.Options.SoulDropMultiplier:0.00}x | Life: {p.Options.LifeDropMultiplier:0.00}x",
                ],
                AffectedSettingsVi:
                [
                    $"Trần Zen Túi đồ: {p.Options.MaxInventoryMoney:N0} | Rương: {p.Options.MaxVaultMoney:N0}",
                    $"Phí Đấu giá: {p.Options.AuctionFeePercent:0.##}% | Phí Chợ: {p.Options.MarketFeePercent:0.##}%",
                    $"Tỉ lệ rơi Bless: {p.Options.BlessDropMultiplier:0.00}x | Soul: {p.Options.SoulDropMultiplier:0.00}x | Life: {p.Options.LifeDropMultiplier:0.00}x",
                ],
                SearchTags: ["economy", "zen", "jewel", "soul", "life", "harmony", "auction", "market", "trade", "kinh tế", "ngọc", "đấu giá", "giao dịch"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in ProgressionPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-06:progression:{p.Id}",
                TicketId: "UX-RAW-06",
                SectionNumber: 8,
                SectionAnchor: "#section-8",
                CategoryId: "progression",
                CategoryNameEn: "Character Progression & Reset Curves",
                CategoryNameVi: "Tiến trình Nhân vật & Đường cong Reset",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"EXP rate: {p.Options.ExperienceRate:0.##}x | Master EXP: {p.Options.MasterExperienceRate:0.##}x",
                    $"Max Level: {p.Options.MaximumLevel} | Tier 1 reset points: {p.Options.Tier1Points}",
                ],
                AffectedSettingsVi:
                [
                    $"Tỉ lệ EXP: {p.Options.ExperienceRate:0.##}x | Master EXP: {p.Options.MasterExperienceRate:0.##}x",
                    $"Cấp tối đa: {p.Options.MaximumLevel} | Điểm Reset bậc 1: {p.Options.Tier1Points}",
                ],
                SearchTags: ["progression", "reset", "relife", "exp", "level", "class", "tiến trình", "kinh nghiệm", "chủng tộc"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in ShopVipPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-07:shop-vip:{p.Id}",
                TicketId: "UX-RAW-07",
                SectionNumber: 9,
                SectionAnchor: "#section-9",
                CategoryId: "shop-vip",
                CategoryNameEn: "Cash Shop, VIP & WebShop Pricing Safety",
                CategoryNameVi: "An toàn giá Cash Shop, VIP & WebShop",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"CashShop price multiplier: {p.Options.CashShopPriceMultiplier:0.00}x | Global discount: {p.Options.GlobalDiscountPercent}%",
                    $"VIP Bronze weekly: {p.Options.VipBronzeWeeklyPrice} | Gold weekly: {p.Options.VipGoldWeeklyPrice}",
                ],
                AffectedSettingsVi:
                [
                    $"Hệ số giá CashShop: {p.Options.CashShopPriceMultiplier:0.00}x | Giảm giá chung: {p.Options.GlobalDiscountPercent}%",
                    $"VIP Đồng tuần: {p.Options.VipBronzeWeeklyPrice} | Vàng tuần: {p.Options.VipGoldWeeklyPrice}",
                ],
                SearchTags: ["cashshop", "cash shop", "vip", "webshop", "wcoin", "price", "discount", "giảm giá", "xu"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in GuildPartySocialPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-08:guild-party:{p.Id}",
                TicketId: "UX-RAW-08",
                SectionNumber: 10,
                SectionAnchor: "#section-10",
                CategoryId: "guild-party",
                CategoryNameEn: "Guild, Alliance, Party-EXP & Social",
                CategoryNameVi: "Bang hội, Liên minh, Party-EXP & Xã hội",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Max guild size: {p.Options.GuildMaximumMembers} | Min create level: {p.Options.GuildMinimumCreateLevel}",
                    $"Party 5 EXP: {p.Options.Party5ExpPercent}% | Diff-class 5: {p.Options.Party5DiffClassExpPercent}%",
                ],
                AffectedSettingsVi:
                [
                    $"Sĩ số bang tối đa: {p.Options.GuildMaximumMembers} | Cấp lập bang: {p.Options.GuildMinimumCreateLevel}",
                    $"EXP Tổ đội 5: {p.Options.Party5ExpPercent}% | Khác tộc 5: {p.Options.Party5DiffClassExpPercent}%",
                ],
                SearchTags: ["guild", "alliance", "party", "exp", "social", "post", "bang hội", "liên minh", "tổ đội"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in SecurityGuardPresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-09:security:{p.Id}",
                TicketId: "UX-RAW-09",
                SectionNumber: 11,
                SectionAnchor: "#section-11",
                CategoryId: "security",
                CategoryNameEn: "Anti-Flood, Login-Rate & IP-Cap Guard",
                CategoryNameVi: "Chống Flood, Tốc độ Đăng nhập & Giới hạn IP",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Max connections/IP: {p.Options.AntiCheatMaxConnectionsPerIp} | Max wrong tries: {p.Options.AccountSafetyMaxWrongTries}",
                    $"Lockout: {p.Options.AccountSafetyLockoutMinutes}m | Flood window: {p.Options.PacketFloodMaxPacketsPerWindow} pkts/{p.Options.PacketFloodWindowSeconds}s",
                ],
                AffectedSettingsVi:
                [
                    $"Kết nối tối đa/IP: {p.Options.AntiCheatMaxConnectionsPerIp} | Sai mật khẩu tối đa: {p.Options.AccountSafetyMaxWrongTries}",
                    $"Khóa tạm: {p.Options.AccountSafetyLockoutMinutes} phút | Chống flood: {p.Options.PacketFloodMaxPacketsPerWindow} gói/{p.Options.PacketFloodWindowSeconds}s",
                ],
                SearchTags: ["security", "anti-flood", "antiflood", "flood", "login", "ip", "lockout", "spam", "bảo vệ", "chống flood", "đăng nhập"],
                IsSeasonNineOnly: false,
                IsGensOnly: false));
        }

        foreach (var p in SeasonNinePresets)
        {
            entries.Add(new PresetCatalogEntry(
                EntryId: $"ux-raw-10:season-nine:{p.Id}",
                TicketId: "UX-RAW-10",
                SectionNumber: 12,
                SectionAnchor: "#section-12",
                CategoryId: "season-nine",
                CategoryNameEn: "Season 9 Master Skill, Muun & Pentagram",
                CategoryNameVi: "Master Skill, Muun & Pentagram Season 9",
                PresetId: p.Id,
                PresetNameEn: p.NameEn,
                PresetNameVi: p.NameVi,
                SummaryEn: p.DescriptionEn,
                SummaryVi: p.DescriptionVi,
                AffectedSettingsEn:
                [
                    $"Master level cap: {p.Options.MasterLevelMaxCap} | Muun evo multiplier: {p.Options.MuunEvoPointMultiplier:0.0}x",
                    $"Pentagram materials: {(p.Options.PentagramMaterialsEnabled ? "On" : "Off")} | Crit bonus: +{p.Options.PentagramCriticalBonusPct}%",
                ],
                AffectedSettingsVi:
                [
                    $"Trần cấp Master: {p.Options.MasterLevelMaxCap} | Hệ số tiến hóa Muun: {p.Options.MuunEvoPointMultiplier:0.0}x",
                    $"Nguyên liệu Pentagram: {(p.Options.PentagramMaterialsEnabled ? "Bật" : "Tắt")} | Chí mạng ngũ hành: +{p.Options.PentagramCriticalBonusPct}%",
                ],
                SearchTags: ["s9", "season 9", "master", "master skill", "muun", "pentagram", "elemental", "ngũ hành"],
                IsSeasonNineOnly: true,
                IsGensOnly: false));
        }

        return entries;
    }

    /// <summary>Metadata for each of the 12 sections on <c>/config-helper</c>.</summary>
    public sealed record CatalogSectionInfo(
        int SectionNumber,
        string SectionAnchor,
        string TicketId,
        string TitleEn,
        string TitleVi,
        bool IsSeasonNineOnly,
        bool IsGensOnly)
    {
        /// <summary>Gets the localized section title.</summary>
        public string LocalizedTitle(bool vi) => vi ? this.TitleVi : this.TitleEn;
    }

    /// <summary>Unified catalog entry for a preset in the <c>/config-helper</c> Master Hub.</summary>
    public sealed record PresetCatalogEntry(
        string EntryId,
        string TicketId,
        int SectionNumber,
        string SectionAnchor,
        string CategoryId,
        string CategoryNameEn,
        string CategoryNameVi,
        string PresetId,
        string PresetNameEn,
        string PresetNameVi,
        string SummaryEn,
        string SummaryVi,
        IReadOnlyList<string> AffectedSettingsEn,
        IReadOnlyList<string> AffectedSettingsVi,
        IReadOnlyList<string> SearchTags,
        bool IsSeasonNineOnly,
        bool IsGensOnly)
    {
        /// <summary>Gets the localized category name.</summary>
        public string LocalizedCategoryName(bool vi) => vi ? this.CategoryNameVi : this.CategoryNameEn;

        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedPresetName(bool vi) => vi ? this.PresetNameVi : this.PresetNameEn;

        /// <summary>Gets the localized preset summary.</summary>
        public string LocalizedSummary(bool vi) => vi ? this.SummaryVi : this.SummaryEn;

        /// <summary>Gets the localized affected settings list.</summary>
        public IReadOnlyList<string> LocalizedAffectedSettings(bool vi) => vi ? this.AffectedSettingsVi : this.AffectedSettingsEn;
    }

    /// <summary>Non-mutating Quick Preset Preview shown inside the Master Hub.</summary>
    public sealed record CatalogPresetPreview(
        string EntryId,
        string TicketId,
        int SectionNumber,
        string SectionAnchor,
        string CategoryNameEn,
        string CategoryNameVi,
        string PresetNameEn,
        string PresetNameVi,
        string SummaryEn,
        string SummaryVi,
        IReadOnlyList<string> AffectedSettingsEn,
        IReadOnlyList<string> AffectedSettingsVi,
        bool IsSeasonNineOnly,
        bool IsGensOnly)
    {
        /// <summary>Gets the localized category name.</summary>
        public string LocalizedCategoryName(bool vi) => vi ? this.CategoryNameVi : this.CategoryNameEn;

        /// <summary>Gets the localized preset name.</summary>
        public string LocalizedPresetName(bool vi) => vi ? this.PresetNameVi : this.PresetNameEn;

        /// <summary>Gets the localized summary.</summary>
        public string LocalizedSummary(bool vi) => vi ? this.SummaryVi : this.SummaryEn;

        /// <summary>Gets the localized affected settings list.</summary>
        public IReadOnlyList<string> LocalizedAffectedSettings(bool vi) => vi ? this.AffectedSettingsVi : this.AffectedSettingsEn;
    }

    // =========================================================================
    // UX-RAW-12: Safe JSON Preset Export / Import & Human-Readable Diff Preview
    // =========================================================================

    /// <summary>Current schema version for exported <c>/config-helper</c> JSON preset documents.</summary>
    public const int PresetJsonSchemaVersion = 1;

    private static readonly JsonSerializerOptions PresetJsonSerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: true) },
    };

    private static readonly JsonDocumentOptions PresetJsonDocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    private static readonly HashSet<string> ForbiddenSecretTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "apikey",
        "connectionstring",
        "privatekey",
        "credential",
        "credentials",
        "jwt",
        "bearer",
        "dsn",
        "passphrase",
        "authorization",
        "oauth",
    };

    private static readonly HashSet<string> ForbiddenExactNormalizedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "auth",
        "pin",
        "pass",
    };

    private static readonly (string First, string Second)[] ForbiddenTokenPairs =
    [
        ("api", "key"),
        ("connection", "string"),
        ("conn", "string"),
        ("private", "key"),
        ("access", "key"),
        ("secret", "key"),
        ("client", "secret"),
        ("signing", "key"),
        ("encryption", "key"),
        ("webhook", "secret"),
        ("auth", "token"),
        ("auth", "key"),
        ("auth", "secret"),
        ("auth", "header"),
        ("db", "pass"),
        ("smtp", "pass"),
        ("bot", "token"),
        ("discord", "token"),
    ];

    /// <summary>
    /// Exports a secret-free, versioned JSON preset document for <c>/config-helper</c>.
    /// </summary>
    /// <param name="document">The preset document containing non-secret tuning options.</param>
    /// <returns>Formatted JSON string guaranteed free of secret or connection-string keys.</returns>
    public static string ExportPresetJson(ConfigHelperPresetDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var normalizedSeason = HnmoSeasonInstance.TryParse(document.Season, out var canonical)
            ? canonical
            : HnmoSeasonInstance.SeasonSix;

        var normalized = document with
        {
            SchemaVersion = PresetJsonSchemaVersion,
            Season = normalizedSeason,
        };

        var json = JsonSerializer.Serialize(normalized, PresetJsonSerializerOptions);
        using var parsed = JsonDocument.Parse(json, PresetJsonDocumentOptions);
        var violation = FindSecretKeyViolation(parsed.RootElement, "$");
        if (violation is not null)
        {
            throw new InvalidOperationException($"Exported JSON unexpectedly contained forbidden key '{violation.KeyName}' at '{violation.Path}'.");
        }

        return json;
    }

    /// <summary>
    /// Scans a JSON payload for secret, password, token, API key, or connection-string keys.
    /// </summary>
    /// <param name="json">The raw JSON string.</param>
    /// <returns>The first secret key violation found, or <see langword="null"/> if clean.</returns>
    public static SecretKeyViolation? FindSecretKeyViolation(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json, PresetJsonDocumentOptions);
            return FindSecretKeyViolation(doc.RootElement, "$");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Safely parses and strictly validates an imported <c>/config-helper</c> JSON preset.
    /// Rejects malformed JSON, secret/connection-string keys, non-finite numbers, invalid enums, and out-of-bounds values.
    /// </summary>
    /// <param name="json">The raw JSON text to import.</param>
    /// <param name="gameConfiguration">Optional game configuration for single-map validation.</param>
    /// <param name="isClassic">Whether the target server is Classic 0.97d.</param>
    /// <param name="vi">Whether to format validation errors in Vietnamese.</param>
    /// <returns>Import result with the validated <see cref="ConfigHelperPresetDocument"/> or an EN/VI error message.</returns>
    public static PresetImportResult ImportPresetJson(
        string? json,
        GameConfiguration? gameConfiguration = null,
        bool isClassic = false,
        bool vi = false)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return PresetImportResult.Fail(vi
                ? "Vui lòng dán hoặc tải lên nội dung JSON gói cấu hình trước khi kiểm tra."
                : "Please paste or upload a JSON preset before importing.");
        }

        JsonDocument rawDoc;
        try
        {
            rawDoc = JsonDocument.Parse(json, PresetJsonDocumentOptions);
        }
        catch (JsonException ex)
        {
            return PresetImportResult.Fail(vi
                ? $"JSON không hợp lệ: {ex.Message}"
                : $"Malformed JSON: {ex.Message}");
        }

        using (rawDoc)
        {
            if (rawDoc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return PresetImportResult.Fail(vi
                    ? "Gốc JSON phải là một đối tượng (object)."
                    : "JSON root must be an object.");
            }

            var secretViolation = FindSecretKeyViolation(rawDoc.RootElement, "$");
            if (secretViolation is not null)
            {
                return PresetImportResult.Fail(vi
                    ? $"Từ chối nhập JSON vì chứa khóa nhạy cảm bị cấm '{secretViolation.KeyName}' tại '{secretViolation.Path}'. Không được phép nhập mật khẩu, token, API key hoặc chuỗi kết nối."
                    : $"Import rejected: forbidden secret or connection-string key '{secretViolation.KeyName}' detected at '{secretViolation.Path}'. Passwords, tokens, API keys, and connection strings are never allowed.");
            }
        }

        ConfigHelperPresetDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ConfigHelperPresetDocument>(json, PresetJsonSerializerOptions);
        }
        catch (JsonException ex)
        {
            return PresetImportResult.Fail(vi
                ? $"Không thể đọc cấu trúc JSON gói cấu hình: {ex.Message}"
                : $"Invalid preset JSON structure or number format: {ex.Message}");
        }

        if (document is null)
        {
            return PresetImportResult.Fail(vi
                ? "Không thể đọc gói cấu hình JSON."
                : "Unable to deserialize preset JSON.");
        }

        if (document.SchemaVersion != PresetJsonSchemaVersion)
        {
            return PresetImportResult.Fail(vi
                ? $"Phiên bản schema '{document.SchemaVersion}' không được hỗ trợ (yêu cầu {PresetJsonSchemaVersion})."
                : $"Unsupported schemaVersion '{document.SchemaVersion}' (expected {PresetJsonSchemaVersion}).");
        }

        if (!HnmoSeasonInstance.TryParse(document.Season, out var canonicalSeason))
        {
            return PresetImportResult.Fail(vi
                ? $"Mùa '{document.Season}' không hợp lệ. Các giá trị hợp lệ: s6, s9, arena, classic."
                : $"Invalid season '{document.Season}'. Allowed values: s6, s9, arena, classic.");
        }

        if (document.Skill is null || document.Drop is null || document.ChaosMix is null ||
            document.Monster is null || document.Schedule is null || document.PvpSiege is null ||
            document.Economy is null || document.Progression is null || document.ShopVip is null ||
            document.GuildPartySocial is null || document.SecurityGuard is null)
        {
            return PresetImportResult.Fail(vi
                ? "Thiếu một hoặc nhiều mục cấu hình bắt buộc (skill, drop, chaosMix, monster, schedule, pvpSiege, economy, progression, shopVip, guildPartySocial, securityGuard)."
                : "Missing one or more required tuning sections (skill, drop, chaosMix, monster, schedule, pvpSiege, economy, progression, shopVip, guildPartySocial, securityGuard).");
        }

        if (!Enum.IsDefined(document.Drop.Scope))
        {
            return PresetImportResult.Fail(vi
                ? $"Phạm vi Drop '{document.Drop.Scope}' không hợp lệ."
                : $"Invalid Drop scope '{document.Drop.Scope}'.");
        }

        if (!Enum.IsDefined(document.ChaosMix.Scope))
        {
            return PresetImportResult.Fail(vi
                ? $"Phạm vi Chaos Mix '{document.ChaosMix.Scope}' không hợp lệ."
                : $"Invalid Chaos Mix scope '{document.ChaosMix.Scope}'.");
        }

        if (!Enum.IsDefined(document.Monster.Scope))
        {
            return PresetImportResult.Fail(vi
                ? $"Phạm vi Bản đồ quái '{document.Monster.Scope}' không hợp lệ."
                : $"Invalid Monster map scope '{document.Monster.Scope}'.");
        }

        if (!Enum.IsDefined(document.Schedule.Target))
        {
            return PresetImportResult.Fail(vi
                ? $"Mục tiêu Lịch sự kiện '{document.Schedule.Target}' không hợp lệ."
                : $"Invalid Schedule target '{document.Schedule.Target}'.");
        }

        if (!Enum.IsDefined(document.PvpSiege.SiegeBattleDay))
        {
            return PresetImportResult.Fail(vi
                ? $"Ngày Công thành '{document.PvpSiege.SiegeBattleDay}' không hợp lệ."
                : $"Invalid SiegeBattleDay '{document.PvpSiege.SiegeBattleDay}'.");
        }

        if (document.ShopVip.Items is not null)
        {
            foreach (var item in document.ShopVip.Items)
            {
                if (!Enum.IsDefined(item.CoinType))
                {
                    return PresetImportResult.Fail(vi
                        ? $"Loại tiền tệ Shop '{item.CoinType}' không hợp lệ."
                        : $"Invalid ShopVip item CoinType '{item.CoinType}'.");
                }
            }
        }

        var validations = new List<PresetValidationResult>
        {
            ValidateSkillTuning(document.Skill, vi),
            ValidateDropTuning(document.Drop, vi),
            ValidateChaosMixTuning(document.ChaosMix, vi),
            ValidateMonsterTuningForImport(gameConfiguration, document.Monster, vi),
            ValidateScheduleTuning(document.Schedule, vi),
            ValidatePvpSiegeTuning(document.PvpSiege, isClassic, vi),
            ValidateEconomyTuning(document.Economy, vi),
            ValidateProgressionTuning(document.Progression, isClassic, vi),
            ValidateShopVipTuning(document.ShopVip, vi),
            ValidateGuildPartySocialTuning(document.GuildPartySocial, vi),
            ValidateSecurityGuardTuning(document.SecurityGuard, vi),
        };

        if (document.SeasonNine is not null)
        {
            validations.Add(ValidateSeasonNineTuning(document.SeasonNine, vi));
        }

        var firstFailure = validations.FirstOrDefault(v => !v.IsValid);
        if (firstFailure is not null)
        {
            return PresetImportResult.Fail(firstFailure.ErrorMessage ?? (vi ? "Thông số nhập không hợp lệ." : "Imported settings failed bounds validation."));
        }

        return PresetImportResult.Ok(document with { Season = canonicalSeason });
    }

    /// <summary>
    /// Computes a human-readable EN/VI diff list containing only changed fields between
    /// <paramref name="current"/> and <paramref name="imported"/>.
    /// </summary>
    /// <param name="current">Current preset document.</param>
    /// <param name="imported">Imported preset document.</param>
    /// <returns>List of changed fields with EN/VI labels and deltas.</returns>
    public static IReadOnlyList<PresetDiffRow> ComputePresetDiff(
        ConfigHelperPresetDocument current,
        ConfigHelperPresetDocument imported)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(imported);

        var rows = new List<PresetDiffRow>();

        AddStringDiff(rows, "season", "General", "Chung", "Season", "Mùa", current.Season, imported.Season);

        // 1. Skill
        const string sec1En = "1. Skill Mana / AG & Buffs";
        const string sec1Vi = "1. Mana / AG & Buff Kỹ năng";
        AddDoubleDiff(rows, "skill-mana", sec1En, sec1Vi, "Mana Multiplier", "Hệ số Mana", current.Skill.ManaMultiplier, imported.Skill.ManaMultiplier, "x");
        AddDoubleDiff(rows, "skill-ag", sec1En, sec1Vi, "Ability (AG) Multiplier", "Hệ số Nội lực (AG)", current.Skill.AbilityMultiplier, imported.Skill.AbilityMultiplier, "x");
        AddDoubleDiff(rows, "skill-dur", sec1En, sec1Vi, "Buff Duration Multiplier", "Hệ số Thời gian buff", current.Skill.BuffDurationMultiplier, imported.Skill.BuffDurationMultiplier, "x");

        // 2. Drop
        const string sec2En = "2. Drop-Rate & Ground Drops";
        const string sec2Vi = "2. Tỉ lệ rơi đồ & Rơi đất";
        AddDoubleDiff(rows, "drop-mult", sec2En, sec2Vi, "Drop Chance Multiplier", "Hệ số Tỉ lệ rơi", current.Drop.DropChanceMultiplier, imported.Drop.DropChanceMultiplier, "x");
        AddEnumDiff(rows, "drop-scope", sec2En, sec2Vi, "Drop Scope", "Phạm vi Rơi", current.Drop.Scope, imported.Drop.Scope);
        AddBoolDiff(rows, "drop-gen", sec2En, sec2Vi, "Apply General Drop Settings", "Áp dụng cài đặt rơi chung", current.Drop.ApplyGeneralDropSettings, imported.Drop.ApplyGeneralDropSettings);
        AddIntDiff(rows, "drop-item-sec", sec2En, sec2Vi, "Item Drop Duration", "Thời gian tồn tại đồ rơi", current.Drop.ItemDropDurationSeconds, imported.Drop.ItemDropDurationSeconds, "s");
        AddIntDiff(rows, "drop-zen-sec", sec2En, sec2Vi, "Zen Drop Duration", "Thời gian tồn tại Zen rơi", current.Drop.MoneyDropDurationSeconds, imported.Drop.MoneyDropDurationSeconds, "s");
        AddIntDiff(rows, "drop-opt", sec2En, sec2Vi, "Max Item Option Level", "Cấp Option tối đa", current.Drop.MaxItemOptionLevel, imported.Drop.MaxItemOptionLevel);
        AddIntDiff(rows, "drop-exc", sec2En, sec2Vi, "Excellent Drop Level Delta", "Chênh lệch cấp rơi đồ Hoàn Hảo", current.Drop.ExcellentDropLevelDelta, imported.Drop.ExcellentDropLevelDelta);

        // 3. Chaos Mix
        const string sec3En = "3. Chaos Mix & Zen Cost";
        const string sec3Vi = "3. Tỉ lệ Chaos Mix & Phí Zen";
        AddDoubleDiff(rows, "chaos-rate", sec3En, sec3Vi, "Success Rate Multiplier", "Hệ số Tỉ lệ thành công", current.ChaosMix.SuccessRateMultiplier, imported.ChaosMix.SuccessRateMultiplier, "x");
        AddDoubleDiff(rows, "chaos-zen", sec3En, sec3Vi, "Zen Cost Multiplier", "Hệ số Phí Zen", current.ChaosMix.ZenCostMultiplier, imported.ChaosMix.ZenCostMultiplier, "x");
        AddIntDiff(rows, "chaos-cap", sec3En, sec3Vi, "Max Success Cap", "Trần tỉ lệ thành công", current.ChaosMix.MaxSuccessPercentCap, imported.ChaosMix.MaxSuccessPercentCap, "%");
        AddEnumDiff(rows, "chaos-scope", sec3En, sec3Vi, "Chaos Mix Scope", "Phạm vi Chaos Mix", current.ChaosMix.Scope, imported.ChaosMix.Scope);

        // 4. Monster
        const string sec4En = "4. Per-Map Monster Tuning";
        const string sec4Vi = "4. Chỉ số Quái theo bản đồ";
        AddEnumDiff(rows, "mon-scope", sec4En, sec4Vi, "Monster Map Scope", "Phạm vi Bản đồ", current.Monster.Scope, imported.Monster.Scope);
        AddStringDiff(
            rows,
            "mon-map",
            sec4En,
            sec4Vi,
            "Target Map Number",
            "Mã bản đồ mục tiêu",
            current.Monster.TargetMapNumber?.ToString(CultureInfo.InvariantCulture) ?? "—",
            imported.Monster.TargetMapNumber?.ToString(CultureInfo.InvariantCulture) ?? "—");
        AddDoubleDiff(rows, "mon-hp", sec4En, sec4Vi, "Monster HP Multiplier", "Hệ số Máu (HP) quái", current.Monster.HealthMultiplier, imported.Monster.HealthMultiplier, "x");
        AddDoubleDiff(rows, "mon-dmg", sec4En, sec4Vi, "Monster DMG Multiplier", "Hệ số Sát thương quái", current.Monster.DamageMultiplier, imported.Monster.DamageMultiplier, "x");
        AddDoubleDiff(rows, "mon-def", sec4En, sec4Vi, "Monster DEF Multiplier", "Hệ số Phòng thủ quái", current.Monster.DefenseMultiplier, imported.Monster.DefenseMultiplier, "x");

        // 5. Schedule
        const string sec5En = "5. Events, Bosses & Dark Elf 412";
        const string sec5Vi = "5. Sự kiện, Boss & Dark Elf 412";
        AddEnumDiff(rows, "sched-target", sec5En, sec5Vi, "Schedule Target", "Mục tiêu Lịch", current.Schedule.Target, imported.Schedule.Target);
        AddIntDiff(rows, "sched-interval", sec5En, sec5Vi, "Interval Minutes", "Chu kỳ (phút)", current.Schedule.IntervalMinutes, imported.Schedule.IntervalMinutes, "m");
        AddStringDiff(
            rows,
            "sched-start",
            sec5En,
            sec5Vi,
            "Start Time (HH:mm)",
            "Giờ bắt đầu (HH:mm)",
            current.Schedule.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            imported.Schedule.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture));

        // 6. PvP & Siege
        const string sec6En = "6. PvP, PK, Duel, Gens & Siege";
        const string sec6Vi = "6. PvP, Rửa tội, Đấu tay đôi, Gens & Công thành";
        AddBoolDiff(rows, "pvp-limits", sec6En, sec6Vi, "Combat Limits Enabled", "Bật giới hạn PvP", current.PvpSiege.CombatLimitsEnabled, imported.PvpSiege.CombatLimitsEnabled);
        AddIntDiff(rows, "pvp-dr", sec6En, sec6Vi, "PvP Damage Reduction", "Giảm sát thương PvP", current.PvpSiege.PvpDamageReductionPercent, imported.PvpSiege.PvpDamageReductionPercent, "%");
        AddIntDiff(rows, "pvp-siege-dr", sec6En, sec6Vi, "Siege Damage Reduction", "Giảm sát thương Công thành", current.PvpSiege.CastleSiegeDamageReductionPercent, imported.PvpSiege.CastleSiegeDamageReductionPercent, "%");
        AddIntDiff(rows, "pvp-max-hit", sec6En, sec6Vi, "Max Damage Per Hit", "Trần sát thương mỗi đòn", current.PvpSiege.MaxDamagePerHit, imported.PvpSiege.MaxDamagePerHit);
        AddIntDiff(rows, "pvp-class-dmg", sec6En, sec6Vi, "PvP Class Damage %", "Sát thương PvP chủng tộc %", current.PvpSiege.PvpClassDamagePercent, imported.PvpSiege.PvpClassDamagePercent, "%");
        AddIntDiff(rows, "pk-zen", sec6En, sec6Vi, "PK Clear Zen / Kill", "Phí Zen rửa tội / mạng", current.PvpSiege.PkClearZenCostPerKill, imported.PvpSiege.PkClearZenCostPerKill);
        AddBoolDiff(rows, "pk-reg", sec6En, sec6Vi, "Allow Regular Players PK Clear", "Cho phép người thường rửa tội", current.PvpSiege.PkClearAllowRegularPlayers, imported.PvpSiege.PkClearAllowRegularPlayers);
        AddIntDiff(rows, "duel-score", sec6En, sec6Vi, "Duel Max Score", "Điểm thắng Đấu tay đôi", current.PvpSiege.DuelMaxScore, imported.PvpSiege.DuelMaxScore);
        AddIntDiff(rows, "duel-fee", sec6En, sec6Vi, "Duel Entrance Fee", "Phí vào Đấu tay đôi", current.PvpSiege.DuelEntranceFee, imported.PvpSiege.DuelEntranceFee);
        AddIntDiff(rows, "duel-lvl", sec6En, sec6Vi, "Duel Min Level", "Cấp tối thiểu Đấu tay đôi", current.PvpSiege.DuelMinLevel, imported.PvpSiege.DuelMinLevel);
        AddIntDiff(rows, "duel-spec", sec6En, sec6Vi, "Duel Max Spectators", "Khán giả tối đa", current.PvpSiege.DuelMaxSpectators, imported.PvpSiege.DuelMaxSpectators);
        AddIntDiff(rows, "gens-lvl", sec6En, sec6Vi, "Gens Min Level", "Cấp vào Gens", current.PvpSiege.GensMinLevel, imported.PvpSiege.GensMinLevel);
        AddIntDiff(rows, "gens-contrib", sec6En, sec6Vi, "Gens Starting Contribution", "Điểm cống hiến Gens đầu", current.PvpSiege.GensStartingContribution, imported.PvpSiege.GensStartingContribution);
        AddIntDiff(rows, "gens-rejoin", sec6En, sec6Vi, "Gens Rejoin Wait Hours", "Giờ chờ vào lại Gens", current.PvpSiege.GensRejoinWaitHours, imported.PvpSiege.GensRejoinWaitHours, "h");
        AddIntDiff(rows, "gens-rstart", sec6En, sec6Vi, "Gens Reward Start Day", "Ngày bắt đầu thưởng Gens", current.PvpSiege.GensRewardStartDay, imported.PvpSiege.GensRewardStartDay);
        AddIntDiff(rows, "gens-rend", sec6En, sec6Vi, "Gens Reward End Day", "Ngày kết thúc thưởng Gens", current.PvpSiege.GensRewardEndDay, imported.PvpSiege.GensRewardEndDay);
        AddIntDiff(rows, "gens-rank-int", sec6En, sec6Vi, "Gens Ranking Interval", "Chu kỳ xếp hạng Gens", current.PvpSiege.GensRankingIntervalHours, imported.PvpSiege.GensRankingIntervalHours, "h");
        AddDoubleDiff(rows, "gens-rank-mult", sec6En, sec6Vi, "Gens Rank Contribution Mult", "Hệ số điểm xếp hạng Gens", current.PvpSiege.GensRankContributionMultiplier, imported.PvpSiege.GensRankContributionMultiplier, "x");
        AddDoubleDiff(rows, "gens-rew-mult", sec6En, sec6Vi, "Gens Reward Count Mult", "Hệ số phần thưởng Gens", current.PvpSiege.GensRewardCountMultiplier, imported.PvpSiege.GensRewardCountMultiplier, "x");
        AddBoolDiff(rows, "gens-party", sec6En, sec6Vi, "Allow Cross-Gens Party", "Cho phép Party khác Gens", current.PvpSiege.GensAllowPartyWithOtherGens, imported.PvpSiege.GensAllowPartyWithOtherGens);
        AddBoolDiff(rows, "siege-en", sec6En, sec6Vi, "Castle Siege Enabled", "Bật Công thành chiến", current.PvpSiege.SiegeEnabled, imported.PvpSiege.SiegeEnabled);
        AddIntDiff(rows, "siege-crown", sec6En, sec6Vi, "Crown Hold Seconds", "Thời gian giữ ấn (giây)", current.PvpSiege.SiegeCrownHoldSeconds, imported.PvpSiege.SiegeCrownHoldSeconds, "s");
        AddIntDiff(rows, "siege-lvl", sec6En, sec6Vi, "Siege Register Min Level", "Cấp đăng ký Công thành", current.PvpSiege.SiegeRegisterMinLevel, imported.PvpSiege.SiegeRegisterMinLevel);
        AddIntDiff(rows, "siege-mem", sec6En, sec6Vi, "Siege Register Min Members", "Thành viên tối thiểu đăng ký", current.PvpSiege.SiegeRegisterMinMembers, imported.PvpSiege.SiegeRegisterMinMembers);
        AddIntDiff(rows, "siege-guilds", sec6En, sec6Vi, "Max Attacking Guilds", "Số Bang công thành tối đa", current.PvpSiege.SiegeMaxAttackingGuilds, imported.PvpSiege.SiegeMaxAttackingGuilds);
        AddBoolDiff(rows, "siege-lords", sec6En, sec6Vi, "Lord's Mix Enabled", "Bật Lord's Mix", current.PvpSiege.SiegeLordsMixEnabled, imported.PvpSiege.SiegeLordsMixEnabled);
        AddIntDiff(rows, "siege-lords-lim", sec6En, sec6Vi, "Lord's Mix Limit", "Giới hạn Lord's Mix", current.PvpSiege.SiegeLordsMixLimit, imported.PvpSiege.SiegeLordsMixLimit);
        AddIntDiff(rows, "siege-opp-dr", sec6En, sec6Vi, "Siege Opposing Damage Reduction", "Giảm sát thương phe đối địch", current.PvpSiege.SiegeOpposingDamageReductionPercent, imported.PvpSiege.SiegeOpposingDamageReductionPercent, "%");
        AddEnumDiff(rows, "siege-day", sec6En, sec6Vi, "Siege Battle Day", "Ngày diễn ra Công thành", current.PvpSiege.SiegeBattleDay, imported.PvpSiege.SiegeBattleDay);
        AddStringDiff(
            rows,
            "siege-time",
            sec6En,
            sec6Vi,
            "Siege Battle Time",
            "Giờ Công thành",
            $"{current.PvpSiege.SiegeBattleHour:00}:{current.PvpSiege.SiegeBattleMinute:00}",
            $"{imported.PvpSiege.SiegeBattleHour:00}:{imported.PvpSiege.SiegeBattleMinute:00}");

        // 7. Economy
        const string sec7En = "7. Economy, Zen & Jewel Rates";
        const string sec7Vi = "7. Kinh tế, Zen & Tỉ lệ Ngọc";
        AddIntDiff(rows, "eco-inv-zen", sec7En, sec7Vi, "Max Inventory Zen", "Giới hạn Zen túi đồ", current.Economy.MaxInventoryMoney, imported.Economy.MaxInventoryMoney);
        AddIntDiff(rows, "eco-vault-zen", sec7En, sec7Vi, "Max Vault Zen", "Giới hạn Zen hòm đồ", current.Economy.MaxVaultMoney, imported.Economy.MaxVaultMoney);
        AddBoolDiff(rows, "eco-clamp", sec7En, sec7Vi, "Clamp Zen On Pickup", "Giới hạn Zen khi nhặt", current.Economy.ClampMoneyOnPickup, imported.Economy.ClampMoneyOnPickup);
        AddIntDiff(rows, "eco-zen-mult", sec7En, sec7Vi, "Zen Drop Multiplier %", "Hệ số Zen rơi %", current.Economy.ZenDropMultiplierPercent, imported.Economy.ZenDropMultiplierPercent, "%");
        AddIntDiff(rows, "eco-shop-coin", sec7En, sec7Vi, "Shop Max Coin Amount", "Coin tối đa cửa hàng", current.Economy.ShopMaxCoinAmount, imported.Economy.ShopMaxCoinAmount);
        AddIntDiff(rows, "eco-shop-item", sec7En, sec7Vi, "Shop Max Item Amount", "Vật phẩm tối đa cửa hàng", current.Economy.ShopMaxItemAmount, imported.Economy.ShopMaxItemAmount);
        AddIntDiff(rows, "eco-goblin", sec7En, sec7Vi, "Goblin Points / Interval", "Điểm Goblin mỗi chu kỳ", current.Economy.GoblinPointsPerInterval, imported.Economy.GoblinPointsPerInterval);
        AddDoubleDiff(rows, "eco-auc-fee", sec7En, sec7Vi, "Auction Fee %", "Phí Đấu giá %", current.Economy.AuctionFeePercent, imported.Economy.AuctionFeePercent, "%");
        AddIntDiff(rows, "eco-auc-zen", sec7En, sec7Vi, "Auction Listing Zen Fee", "Phí đăng Đấu giá (Zen)", current.Economy.AuctionListingZenFee, imported.Economy.AuctionListingZenFee);
        AddIntDiff(rows, "eco-auc-max", sec7En, sec7Vi, "Max Auctions / Account", "Đấu giá tối đa / tài khoản", current.Economy.MaxAuctionsPerAccount, imported.Economy.MaxAuctionsPerAccount);
        AddDoubleDiff(rows, "eco-mkt-fee", sec7En, sec7Vi, "Market Fee %", "Phí Chợ %", current.Economy.MarketFeePercent, imported.Economy.MarketFeePercent, "%");
        AddIntDiff(rows, "eco-mkt-zen", sec7En, sec7Vi, "Market Listing Zen Fee", "Phí đăng Chợ (Zen)", current.Economy.MarketListingZenFee, imported.Economy.MarketListingZenFee);
        AddIntDiff(rows, "eco-mkt-max", sec7En, sec7Vi, "Max Market Listings / Account", "Tin đăng Chợ tối đa / TK", current.Economy.MaxMarketListingsPerAccount, imported.Economy.MaxMarketListingsPerAccount);
        AddDoubleDiff(rows, "eco-escrow-fee", sec7En, sec7Vi, "Escrow Fee %", "Phí Trung gian %", current.Economy.EscrowFeePercent, imported.Economy.EscrowFeePercent, "%");
        AddIntDiff(rows, "eco-vault-def", sec7En, sec7Vi, "Default Vault Count", "Số hòm đồ mặc định", current.Economy.DefaultVaultCount, imported.Economy.DefaultVaultCount);
        AddIntDiff(rows, "eco-vault-max", sec7En, sec7Vi, "Max Vaults / Account", "Hòm đồ tối đa / tài khoản", current.Economy.MaxVaultsPerAccount, imported.Economy.MaxVaultsPerAccount);
        AddIntDiff(rows, "eco-vault-vip", sec7En, sec7Vi, "VIP Extra Vaults", "Hòm đồ thêm cho VIP", current.Economy.VipExtraVaults, imported.Economy.VipExtraVaults);
        AddIntDiff(rows, "eco-vault-cost", sec7En, sec7Vi, "Extra Vault Cost", "Giá mua thêm hòm đồ", current.Economy.PurchaseExtraVaultCost, imported.Economy.PurchaseExtraVaultCost);
        AddIntDiff(rows, "eco-off-hrs", sec7En, sec7Vi, "Offline Trade Max Hours", "Giờ Treo máy bán tối đa", current.Economy.OfflineTradeMaxDurationHours, imported.Economy.OfflineTradeMaxDurationHours, "h");
        AddIntDiff(rows, "eco-off-zen", sec7En, sec7Vi, "Offline Trade Open Fee Zen", "Phí mở Treo máy (Zen)", current.Economy.OfflineTradeOpenFeeZen, imported.Economy.OfflineTradeOpenFeeZen);
        AddIntDiff(rows, "eco-off-lvl", sec7En, sec7Vi, "Offline Trade Min Level", "Cấp tối thiểu Treo máy", current.Economy.OfflineTradeMinimumLevel, imported.Economy.OfflineTradeMinimumLevel);
        AddBoolDiff(rows, "eco-off-coin", sec7En, sec7Vi, "Offline Trade Allow Coins", "Cho phép Coin khi Treo máy", current.Economy.OfflineTradeAllowCoinCurrencies, imported.Economy.OfflineTradeAllowCoinCurrencies);
        AddDoubleDiff(rows, "eco-bless", sec7En, sec7Vi, "Bless Drop Multiplier", "Hệ số rơi Ngọc Ước Nguyện", current.Economy.BlessDropMultiplier, imported.Economy.BlessDropMultiplier, "x");
        AddDoubleDiff(rows, "eco-soul", sec7En, sec7Vi, "Soul Drop Multiplier", "Hệ số rơi Ngọc Tâm Linh", current.Economy.SoulDropMultiplier, imported.Economy.SoulDropMultiplier, "x");
        AddDoubleDiff(rows, "eco-chaos", sec7En, sec7Vi, "Chaos Drop Multiplier", "Hệ số rơi Ngọc Hỗn Nguyên", current.Economy.ChaosDropMultiplier, imported.Economy.ChaosDropMultiplier, "x");
        AddDoubleDiff(rows, "eco-life", sec7En, sec7Vi, "Life Drop Multiplier", "Hệ số rơi Ngọc Sinh Mệnh", current.Economy.LifeDropMultiplier, imported.Economy.LifeDropMultiplier, "x");
        AddDoubleDiff(rows, "eco-creation", sec7En, sec7Vi, "Creation Drop Multiplier", "Hệ số rơi Ngọc Sáng Tạo", current.Economy.CreationDropMultiplier, imported.Economy.CreationDropMultiplier, "x");

        // 8. Progression
        const string sec8En = "8. Progression, Resets & Classes";
        const string sec8Vi = "8. Tiến trình, Reset & Chủng tộc";
        AddDoubleDiff(rows, "prog-exp", sec8En, sec8Vi, "EXP Rate", "Hệ số EXP", current.Progression.ExperienceRate, imported.Progression.ExperienceRate, "x");
        AddDoubleDiff(rows, "prog-mexp", sec8En, sec8Vi, "Master EXP Rate", "Hệ số Master EXP", current.Progression.MasterExperienceRate, imported.Progression.MasterExperienceRate, "x");
        AddIntDiff(rows, "prog-maxlvl", sec8En, sec8Vi, "Max Level", "Cấp độ tối đa", current.Progression.MaximumLevel, imported.Progression.MaximumLevel);
        AddIntDiff(rows, "prog-maxmlvl", sec8En, sec8Vi, "Max Master Level", "Cấp Master tối đa", current.Progression.MaximumMasterLevel, imported.Progression.MaximumMasterLevel);
        AddIntDiff(rows, "prog-mmonlvl", sec8En, sec8Vi, "Min Monster Level for Master EXP", "Cấp quái tối thiểu Master EXP", current.Progression.MinimumMonsterLevelForMasterExperience, imported.Progression.MinimumMonsterLevelForMasterExperience);
        AddBoolDiff(rows, "prog-overflow", sec8En, sec8Vi, "Prevent EXP Overflow", "Chặn tràn EXP", current.Progression.PreventExperienceOverflow, imported.Progression.PreventExperienceOverflow);
        AddIntDiff(rows, "prog-maxresets", sec8En, sec8Vi, "Maximum Resets", "Số Reset tối đa", current.Progression.MaximumResets, imported.Progression.MaximumResets);
        AddIntDiff(rows, "prog-t1-lvl", sec8En, sec8Vi, "Reset Tier 1 Required Level", "Reset Bậc 1 Cấp yêu cầu", current.Progression.Tier1RequiredLevel, imported.Progression.Tier1RequiredLevel);
        AddIntDiff(rows, "prog-t1-zen", sec8En, sec8Vi, "Reset Tier 1 Zen", "Reset Bậc 1 Phí Zen", current.Progression.Tier1Zen, imported.Progression.Tier1Zen);
        AddIntDiff(rows, "prog-t1-pts", sec8En, sec8Vi, "Reset Tier 1 Points", "Reset Bậc 1 Điểm thưởng", current.Progression.Tier1Points, imported.Progression.Tier1Points);
        AddIntDiff(rows, "prog-t2-lvl", sec8En, sec8Vi, "Reset Tier 2 Required Level", "Reset Bậc 2 Cấp yêu cầu", current.Progression.Tier2RequiredLevel, imported.Progression.Tier2RequiredLevel);
        AddIntDiff(rows, "prog-t2-zen", sec8En, sec8Vi, "Reset Tier 2 Zen", "Reset Bậc 2 Phí Zen", current.Progression.Tier2Zen, imported.Progression.Tier2Zen);
        AddIntDiff(rows, "prog-t2-pts", sec8En, sec8Vi, "Reset Tier 2 Points", "Reset Bậc 2 Điểm thưởng", current.Progression.Tier2Points, imported.Progression.Tier2Points);
        AddIntDiff(rows, "prog-t3-lvl", sec8En, sec8Vi, "Reset Tier 3 Required Level", "Reset Bậc 3 Cấp yêu cầu", current.Progression.Tier3RequiredLevel, imported.Progression.Tier3RequiredLevel);
        AddIntDiff(rows, "prog-t3-zen", sec8En, sec8Vi, "Reset Tier 3 Zen", "Reset Bậc 3 Phí Zen", current.Progression.Tier3Zen, imported.Progression.Tier3Zen);
        AddIntDiff(rows, "prog-t3-pts", sec8En, sec8Vi, "Reset Tier 3 Points", "Reset Bậc 3 Điểm thưởng", current.Progression.Tier3Points, imported.Progression.Tier3Points);
        AddBoolDiff(rows, "prog-relife-en", sec8En, sec8Vi, "Relife Enabled", "Bật Relife", current.Progression.RelifeEnabled, imported.Progression.RelifeEnabled);
        AddIntDiff(rows, "prog-relife-res", sec8En, sec8Vi, "Relife Resets Needed", "Số Reset để Relife", current.Progression.RelifeResetsNeeded, imported.Progression.RelifeResetsNeeded);
        AddIntDiff(rows, "prog-relife-pts", sec8En, sec8Vi, "Relife Points / Relife", "Điểm thưởng mỗi Relife", current.Progression.RelifePointsPerRelife, imported.Progression.RelifePointsPerRelife);
        DiffClassRows(rows, sec8En, sec8Vi, current.Progression.ClassRows, imported.Progression.ClassRows);

        // 9. Shop & VIP
        const string sec9En = "9. Cash Shop, VIP & WebShop";
        const string sec9Vi = "9. Cash Shop, VIP & WebShop";
        AddIntDiff(rows, "shop-disc", sec9En, sec9Vi, "Global Discount %", "Giảm giá toàn Shop %", current.ShopVip.GlobalDiscountPercent, imported.ShopVip.GlobalDiscountPercent, "%");
        AddBoolDiff(rows, "shop-vip-en", sec9En, sec9Vi, "VIP Enabled", "Bật VIP", current.ShopVip.VipEnabled, imported.ShopVip.VipEnabled);
        AddBoolDiff(rows, "shop-vip-badge", sec9En, sec9Vi, "VIP Chat Badge", "Huy hiệu VIP khi Chat", current.ShopVip.VipShowChatBadge, imported.ShopVip.VipShowChatBadge);
        AddIntDiff(rows, "shop-vip-bronze", sec9En, sec9Vi, "VIP Bronze Weekly Price", "Giá VIP Đồng (tuần)", current.ShopVip.VipBronzeWeeklyPrice, imported.ShopVip.VipBronzeWeeklyPrice);
        AddIntDiff(rows, "shop-vip-silver", sec9En, sec9Vi, "VIP Silver Weekly Price", "Giá VIP Bạc (tuần)", current.ShopVip.VipSilverWeeklyPrice, imported.ShopVip.VipSilverWeeklyPrice);
        AddIntDiff(rows, "shop-vip-gold", sec9En, sec9Vi, "VIP Gold Weekly Price", "Giá VIP Vàng (tuần)", current.ShopVip.VipGoldWeeklyPrice, imported.ShopVip.VipGoldWeeklyPrice);
        AddDoubleDiff(rows, "shop-mult", sec9En, sec9Vi, "Cash Shop Price Multiplier", "Hệ số giá Cash Shop", current.ShopVip.CashShopPriceMultiplier, imported.ShopVip.CashShopPriceMultiplier, "x");
        DiffShopItems(rows, sec9En, sec9Vi, current.ShopVip.Items, imported.ShopVip.Items);

        // 10. Guild, Party-EXP & Social
        const string sec10En = "10. Guild, Party-EXP & Social";
        const string sec10Vi = "10. Bang hội, Party-EXP & Xã hội";
        AddIntDiff(rows, "gps-g-lvl", sec10En, sec10Vi, "Guild Min Create Level", "Cấp lập Bang tối thiểu", current.GuildPartySocial.GuildMinimumCreateLevel, imported.GuildPartySocial.GuildMinimumCreateLevel);
        AddIntDiff(rows, "gps-g-max", sec10En, sec10Vi, "Guild Max Members", "Thành viên Bang tối đa", current.GuildPartySocial.GuildMaximumMembers, imported.GuildPartySocial.GuildMaximumMembers);
        AddIntDiff(rows, "gps-ally-max", sec10En, sec10Vi, "Max Alliances", "Số Liên minh tối đa", current.GuildPartySocial.MaxAlliances, imported.GuildPartySocial.MaxAlliances);
        AddIntDiff(rows, "gps-ally-mem", sec10En, sec10Vi, "Min Alliance Guild Members", "Thành viên Bang tối thiểu để LM", current.GuildPartySocial.MinimumAllianceGuildMembers, imported.GuildPartySocial.MinimumAllianceGuildMembers);
        AddIntDiff(rows, "gps-p2", sec10En, sec10Vi, "Party 2 EXP %", "EXP Party 2 người %", current.GuildPartySocial.Party2ExpPercent, imported.GuildPartySocial.Party2ExpPercent, "%");
        AddIntDiff(rows, "gps-p2d", sec10En, sec10Vi, "Party 2 Diff-Class EXP %", "EXP Party 2 khác tộc %", current.GuildPartySocial.Party2DiffClassExpPercent, imported.GuildPartySocial.Party2DiffClassExpPercent, "%");
        AddIntDiff(rows, "gps-p3", sec10En, sec10Vi, "Party 3 EXP %", "EXP Party 3 người %", current.GuildPartySocial.Party3ExpPercent, imported.GuildPartySocial.Party3ExpPercent, "%");
        AddIntDiff(rows, "gps-p3d", sec10En, sec10Vi, "Party 3 Diff-Class EXP %", "EXP Party 3 khác tộc %", current.GuildPartySocial.Party3DiffClassExpPercent, imported.GuildPartySocial.Party3DiffClassExpPercent, "%");
        AddIntDiff(rows, "gps-p4", sec10En, sec10Vi, "Party 4 EXP %", "EXP Party 4 người %", current.GuildPartySocial.Party4ExpPercent, imported.GuildPartySocial.Party4ExpPercent, "%");
        AddIntDiff(rows, "gps-p4d", sec10En, sec10Vi, "Party 4 Diff-Class EXP %", "EXP Party 4 khác tộc %", current.GuildPartySocial.Party4DiffClassExpPercent, imported.GuildPartySocial.Party4DiffClassExpPercent, "%");
        AddIntDiff(rows, "gps-p5", sec10En, sec10Vi, "Party 5 EXP %", "EXP Party 5 người %", current.GuildPartySocial.Party5ExpPercent, imported.GuildPartySocial.Party5ExpPercent, "%");
        AddIntDiff(rows, "gps-p5d", sec10En, sec10Vi, "Party 5 Diff-Class EXP %", "EXP Party 5 khác tộc %", current.GuildPartySocial.Party5DiffClassExpPercent, imported.GuildPartySocial.Party5DiffClassExpPercent, "%");
        AddIntDiff(rows, "gps-post-lvl", sec10En, sec10Vi, "/post Min Level", "Cấp tối thiểu /post", current.GuildPartySocial.PostMinimumLevel, imported.GuildPartySocial.PostMinimumLevel);
        AddIntDiff(rows, "gps-post-zen", sec10En, sec10Vi, "/post Zen Cost", "Phí Zen /post", current.GuildPartySocial.PostZenCost, imported.GuildPartySocial.PostZenCost);
        AddIntDiff(rows, "gps-post-cd", sec10En, sec10Vi, "/post Cooldown Seconds", "Chờ /post (giây)", current.GuildPartySocial.PostCooldownSeconds, imported.GuildPartySocial.PostCooldownSeconds, "s");
        AddIntDiff(rows, "gps-whisp-lvl", sec10En, sec10Vi, "Whisper Min Level", "Cấp tối thiểu Nhắn riêng", current.GuildPartySocial.WhisperMinimumLevel, imported.GuildPartySocial.WhisperMinimumLevel);

        // 11. Security Guard
        const string sec11En = "11. Anti-Flood & Security Guard";
        const string sec11Vi = "11. Chống Flood & Bảo vệ";
        AddIntDiff(rows, "sec-preauth-ip", sec11En, sec11Vi, "Pre-Auth Max Concurrent / IP", "Kết nối Pre-Auth tối đa / IP", current.SecurityGuard.PreAuthMaxConcurrentPerIp, imported.SecurityGuard.PreAuthMaxConcurrentPerIp);
        AddIntDiff(rows, "sec-ac-ip", sec11En, sec11Vi, "AntiCheat Max Connections / IP", "Kết nối AntiCheat tối đa / IP", current.SecurityGuard.AntiCheatMaxConnectionsPerIp, imported.SecurityGuard.AntiCheatMaxConnectionsPerIp);
        AddIntDiff(rows, "sec-login-ip", sec11En, sec11Vi, "Login Max Windows / IP", "Cửa sổ Login tối đa / IP", current.SecurityGuard.LoginLimitsMaxWindowsPerIp, imported.SecurityGuard.LoginLimitsMaxWindowsPerIp);
        AddBoolDiff(rows, "sec-loopback", sec11En, sec11Vi, "Exempt Loopback (127.0.0.1)", "Miễn trừ Loopback (127.0.0.1)", current.SecurityGuard.ExemptLoopback, imported.SecurityGuard.ExemptLoopback);
        AddIntDiff(rows, "sec-tries", sec11En, sec11Vi, "Account Safety Max Wrong Tries", "Số lần sai tối đa", current.SecurityGuard.AccountSafetyMaxWrongTries, imported.SecurityGuard.AccountSafetyMaxWrongTries);
        AddIntDiff(rows, "sec-lockout", sec11En, sec11Vi, "Account Safety Lockout Minutes", "Thời gian khóa tài khoản (phút)", current.SecurityGuard.AccountSafetyLockoutMinutes, imported.SecurityGuard.AccountSafetyLockoutMinutes, "m");
        AddIntDiff(rows, "sec-strike", sec11En, sec11Vi, "Malformed IP Strike Threshold", "Ngưỡng cảnh báo gói lỗi / IP", current.SecurityGuard.PreAuthMalformedIpStrikeThreshold, imported.SecurityGuard.PreAuthMalformedIpStrikeThreshold);
        AddIntDiff(rows, "sec-ban", sec11En, sec11Vi, "Pre-Auth Ban Seconds", "Thời gian cấm IP Pre-Auth (giây)", current.SecurityGuard.PreAuthBanSeconds, imported.SecurityGuard.PreAuthBanSeconds, "s");
        AddBoolDiff(rows, "sec-flood", sec11En, sec11Vi, "Detect Packet Flood", "Phát hiện Flood gói tin", current.SecurityGuard.DetectPacketFlood, imported.SecurityGuard.DetectPacketFlood);
        AddIntDiff(rows, "sec-flood-win", sec11En, sec11Vi, "Packet Flood Window Seconds", "Cửa sổ Flood (giây)", current.SecurityGuard.PacketFloodWindowSeconds, imported.SecurityGuard.PacketFloodWindowSeconds, "s");
        AddIntDiff(rows, "sec-flood-max", sec11En, sec11Vi, "Packet Flood Max Packets", "Gói tin tối đa / cửa sổ", current.SecurityGuard.PacketFloodMaxPacketsPerWindow, imported.SecurityGuard.PacketFloodMaxPacketsPerWindow);
        AddIntDiff(rows, "sec-flood-sus", sec11En, sec11Vi, "Packet Flood Sustained Windows", "Số cửa sổ vi phạm liên tiếp", current.SecurityGuard.PacketFloodSustainedWindows, imported.SecurityGuard.PacketFloodSustainedWindows);
        AddIntDiff(rows, "sec-chat-rep", sec11En, sec11Vi, "Chat Max Repeats", "Lặp Chat tối đa", current.SecurityGuard.ChatMaximumRepeats, imported.SecurityGuard.ChatMaximumRepeats);
        AddIntDiff(rows, "sec-chat-rsec", sec11En, sec11Vi, "Chat Repeat Window Seconds", "Cửa sổ lặp Chat (giây)", current.SecurityGuard.ChatRepeatSeconds, imported.SecurityGuard.ChatRepeatSeconds, "s");
        AddIntDiff(rows, "sec-chat-lines", sec11En, sec11Vi, "Chat Max Lines", "Dòng Chat tối đa", current.SecurityGuard.ChatMaximumLines, imported.SecurityGuard.ChatMaximumLines);
        AddIntDiff(rows, "sec-chat-lsec", sec11En, sec11Vi, "Chat Line Window Seconds", "Cửa sổ dòng Chat (giây)", current.SecurityGuard.ChatLineSeconds, imported.SecurityGuard.ChatLineSeconds, "s");
        AddIntDiff(rows, "sec-escrow-cd", sec11En, sec11Vi, "Post-Escrow Trade Cooldown Hours", "Chờ giao dịch sau Trung gian (giờ)", current.SecurityGuard.PostEscrowTradeCooldownHours, imported.SecurityGuard.PostEscrowTradeCooldownHours, "h");
        AddBoolDiff(rows, "sec-pin-trade", sec11En, sec11Vi, "Require PIN for Trade", "Yêu cầu PIN khi Giao dịch", current.SecurityGuard.RequirePinForTrade, imported.SecurityGuard.RequirePinForTrade);

        // 12. Season 9
        if (current.SeasonNine is not null && imported.SeasonNine is not null)
        {
            const string sec12En = "12. S9 Master, Muun & Pentagram";
            const string sec12Vi = "12. Master S9, Muun & Pentagram";
            AddIntDiff(rows, "s9-mcap", sec12En, sec12Vi, "Master Level Max Cap", "Trần cấp Master", current.SeasonNine.MasterLevelMaxCap, imported.SeasonNine.MasterLevelMaxCap);
            AddDoubleDiff(rows, "s9-muun", sec12En, sec12Vi, "Muun Evo Point Multiplier", "Hệ số điểm tiến hóa Muun", current.SeasonNine.MuunEvoPointMultiplier, imported.SeasonNine.MuunEvoPointMultiplier, "x");
            AddBoolDiff(rows, "s9-pmat", sec12En, sec12Vi, "Pentagram Materials Enabled", "Bật nguyên liệu Pentagram", current.SeasonNine.PentagramMaterialsEnabled, imported.SeasonNine.PentagramMaterialsEnabled);
            AddBoolDiff(rows, "s9-pmon", sec12En, sec12Vi, "Monsters Have Elements", "Quái có ngũ hành", current.SeasonNine.PentagramMonstersHaveElements, imported.SeasonNine.PentagramMonstersHaveElements);
            AddIntDiff(rows, "s9-pcrit", sec12En, sec12Vi, "Pentagram Crit Bonus %", "Chí mạng ngũ hành %", current.SeasonNine.PentagramCriticalBonusPct, imported.SeasonNine.PentagramCriticalBonusPct, "%");
        }

        return rows;
    }

    private static PresetValidationResult ValidateMonsterTuningForImport(
        GameConfiguration? gameConfiguration,
        MonsterTuningOptions options,
        bool vi)
    {
        if (gameConfiguration is not null)
        {
            return ValidateMonsterTuning(gameConfiguration, options, vi);
        }

        if (!IsValidMultiplier(options.HealthMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Máu (HP) quái phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Monster HP multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.DamageMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Sát thương (DMG) quái phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Monster DMG multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (!IsValidMultiplier(options.DefenseMultiplier))
        {
            return PresetValidationResult.Fail(vi
                ? $"Hệ số Phòng thủ (DEF) quái phải từ {MinMultiplier:0.00}x đến {MaxMultiplier:0.00}x."
                : $"Monster DEF multiplier must be between {MinMultiplier:0.00}x and {MaxMultiplier:0.00}x.");
        }

        if (options.Scope == MonsterMapScope.SingleMap && !options.TargetMapNumber.HasValue)
        {
            return PresetValidationResult.Fail(vi
                ? "Vui lòng chọn mã bản đồ mục tiêu khi phạm vi là Một bản đồ."
                : "TargetMapNumber is required when Monster scope is SingleMap.");
        }

        return PresetValidationResult.Ok();
    }

    private static SecretKeyViolation? FindSecretKeyViolation(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var childPath = $"{path}.{prop.Name}";
                    if (IsForbiddenSecretKey(prop.Name))
                    {
                        return new SecretKeyViolation(prop.Name, childPath);
                    }

                    var nested = FindSecretKeyViolation(prop.Value, childPath);
                    if (nested is not null)
                    {
                        return nested;
                    }
                }

                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    var nested = FindSecretKeyViolation(item, $"{path}[{index}]");
                    if (nested is not null)
                    {
                        return nested;
                    }

                    index++;
                }

                break;
        }

        return null;
    }

    private static bool IsForbiddenSecretKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var tokens = SplitKeyTokens(key);
        if (tokens.Count == 0)
        {
            return false;
        }

        var compact = string.Concat(tokens);
        if (ForbiddenExactNormalizedKeys.Contains(compact))
        {
            return true;
        }

        foreach (var token in tokens)
        {
            if (ForbiddenSecretTokens.Contains(token))
            {
                return true;
            }
        }

        for (var i = 0; i < tokens.Count - 1; i++)
        {
            var pair = (tokens[i], tokens[i + 1]);
            if (ForbiddenTokenPairs.Contains(pair))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> SplitKeyTokens(string key)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();

        for (var i = 0; i < key.Length; i++)
        {
            var ch = key[i];
            if (!char.IsLetterOrDigit(ch))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString().ToLowerInvariant());
                    current.Clear();
                }

                continue;
            }

            if (current.Length > 0 && char.IsUpper(ch) && char.IsLower(key[i - 1]))
            {
                tokens.Add(current.ToString().ToLowerInvariant());
                current.Clear();
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString().ToLowerInvariant());
        }

        return tokens;
    }

    private static void AddDoubleDiff(
        List<PresetDiffRow> rows,
        string id,
        string secEn,
        string secVi,
        string setEn,
        string setVi,
        double oldVal,
        double newVal,
        string suffix = "")
    {
        if (Math.Abs(oldVal - newVal) < 1e-9)
        {
            return;
        }

        var delta = newVal - oldVal;
        var sign = delta > 0 ? "+" : string.Empty;
        var deltaText = $"{sign}{delta:0.##}{suffix}";
        rows.Add(new PresetDiffRow(
            id,
            secEn,
            secVi,
            setEn,
            setVi,
            $"{oldVal:0.##}{suffix}",
            $"{newVal:0.##}{suffix}",
            deltaText,
            deltaText));
    }

    private static void AddIntDiff(
        List<PresetDiffRow> rows,
        string id,
        string secEn,
        string secVi,
        string setEn,
        string setVi,
        int oldVal,
        int newVal,
        string suffix = "")
    {
        if (oldVal == newVal)
        {
            return;
        }

        var delta = (long)newVal - oldVal;
        var sign = delta > 0 ? "+" : string.Empty;
        var deltaText = $"{sign}{delta:N0}{suffix}";
        rows.Add(new PresetDiffRow(
            id,
            secEn,
            secVi,
            setEn,
            setVi,
            $"{oldVal:N0}{suffix}",
            $"{newVal:N0}{suffix}",
            deltaText,
            deltaText));
    }

    private static void AddBoolDiff(
        List<PresetDiffRow> rows,
        string id,
        string secEn,
        string secVi,
        string setEn,
        string setVi,
        bool oldVal,
        bool newVal)
    {
        if (oldVal == newVal)
        {
            return;
        }

        rows.Add(new PresetDiffRow(
            id,
            secEn,
            secVi,
            setEn,
            setVi,
            oldVal ? "Enabled" : "Disabled",
            newVal ? "Enabled" : "Disabled",
            newVal ? "Enabled" : "Disabled",
            newVal ? "Đã bật" : "Đã tắt"));
    }

    private static void AddEnumDiff<TEnum>(
        List<PresetDiffRow> rows,
        string id,
        string secEn,
        string secVi,
        string setEn,
        string setVi,
        TEnum oldVal,
        TEnum newVal)
        where TEnum : struct, Enum
    {
        if (EqualityComparer<TEnum>.Default.Equals(oldVal, newVal))
        {
            return;
        }

        rows.Add(new PresetDiffRow(
            id,
            secEn,
            secVi,
            setEn,
            setVi,
            oldVal.ToString(),
            newVal.ToString(),
            "Changed",
            "Thay đổi"));
    }

    private static void AddStringDiff(
        List<PresetDiffRow> rows,
        string id,
        string secEn,
        string secVi,
        string setEn,
        string setVi,
        string oldVal,
        string newVal)
    {
        if (string.Equals(oldVal, newVal, StringComparison.Ordinal))
        {
            return;
        }

        rows.Add(new PresetDiffRow(
            id,
            secEn,
            secVi,
            setEn,
            setVi,
            oldVal,
            newVal,
            "Changed",
            "Thay đổi"));
    }

    private static void DiffClassRows(
        List<PresetDiffRow> rows,
        string secEn,
        string secVi,
        IReadOnlyList<ClassProgressionRow> currentRows,
        IReadOnlyList<ClassProgressionRow> importedRows)
    {
        var currentByLine = currentRows.ToDictionary(r => r.ClassLine);
        foreach (var imp in importedRows)
        {
            if (!currentByLine.TryGetValue(imp.ClassLine, out var cur))
            {
                continue;
            }

            if (cur.PointsPerLevel != imp.PointsPerLevel ||
                cur.PvpDamagePercent != imp.PvpDamagePercent ||
                cur.PvmDamagePercent != imp.PvmDamagePercent ||
                cur.DefensePercent != imp.DefensePercent)
            {
                rows.Add(new PresetDiffRow(
                    $"prog-cls-{imp.ClassLine}",
                    secEn,
                    secVi,
                    $"Class {imp.NameEn}",
                    $"Chủng tộc {imp.NameVi}",
                    $"{cur.PointsPerLevel} pts | PvP {cur.PvpDamagePercent}% | PvM {cur.PvmDamagePercent}% | DEF {cur.DefensePercent}%",
                    $"{imp.PointsPerLevel} pts | PvP {imp.PvpDamagePercent}% | PvM {imp.PvmDamagePercent}% | DEF {imp.DefensePercent}%",
                    "Updated",
                    "Đã cập nhật"));
            }
        }
    }

    private static void DiffShopItems(
        List<PresetDiffRow> rows,
        string secEn,
        string secVi,
        IReadOnlyList<ShopPricingItemRow> currentItems,
        IReadOnlyList<ShopPricingItemRow> importedItems)
    {
        var currentById = currentItems.ToDictionary(i => i.Id, StringComparer.Ordinal);
        foreach (var imp in importedItems)
        {
            if (!currentById.TryGetValue(imp.Id, out var cur))
            {
                continue;
            }

            if (cur.OriginalPrice != imp.OriginalPrice ||
                cur.DiscountPercent != imp.DiscountPercent ||
                cur.CoinType != imp.CoinType)
            {
                rows.Add(new PresetDiffRow(
                    $"shop-item-{imp.Id}",
                    secEn,
                    secVi,
                    $"Shop Item {imp.NameEn}",
                    $"Vật phẩm Shop {imp.NameVi}",
                    $"{cur.OriginalPrice:N0} {cur.CoinType} (-{cur.DiscountPercent}%)",
                    $"{imp.OriginalPrice:N0} {imp.CoinType} (-{imp.DiscountPercent}%)",
                    "Updated",
                    "Đã cập nhật"));
            }
        }
    }

    /// <summary>Versioned, secret-free JSON preset document for <c>/config-helper</c>.</summary>
    public sealed record ConfigHelperPresetDocument(
        int SchemaVersion,
        string Season,
        SkillTuningOptions Skill,
        DropTuningOptions Drop,
        ChaosMixTuningOptions ChaosMix,
        MonsterTuningOptions Monster,
        ScheduleTuningOptions Schedule,
        PvpSiegeTuningOptions PvpSiege,
        EconomyTuningOptions Economy,
        ProgressionTuningOptions Progression,
        ShopVipTuningOptions ShopVip,
        GuildPartySocialTuningOptions GuildPartySocial,
        SecurityGuardTuningOptions SecurityGuard,
        SeasonNineTuningOptions? SeasonNine = null);

    /// <summary>Represents a forbidden secret or connection-string key detected in JSON.</summary>
    public sealed record SecretKeyViolation(string KeyName, string Path);

    /// <summary>Result of parsing and validating an imported JSON preset.</summary>
    public sealed record PresetImportResult(
        bool IsValid,
        string? ErrorMessage,
        ConfigHelperPresetDocument? Document)
    {
        /// <summary>Successful import result.</summary>
        public static PresetImportResult Ok(ConfigHelperPresetDocument document) => new(true, null, document);

        /// <summary>Failed import result.</summary>
        public static PresetImportResult Fail(string error) => new(false, error, null);
    }

    /// <summary>Single changed-field row in the human-readable EN/VI import diff preview.</summary>
    public sealed record PresetDiffRow(
        string Id,
        string SectionEn,
        string SectionVi,
        string SettingEn,
        string SettingVi,
        string OldValue,
        string NewValue,
        string DeltaEn,
        string DeltaVi)
    {
        /// <summary>Gets the localized section name.</summary>
        public string LocalizedSection(bool vi) => vi ? this.SectionVi : this.SectionEn;

        /// <summary>Gets the localized setting label.</summary>
        public string LocalizedSetting(bool vi) => vi ? this.SettingVi : this.SettingEn;

        /// <summary>Gets the localized delta summary.</summary>
        public string LocalizedDelta(bool vi) => vi ? this.DeltaVi : this.DeltaEn;
    }
}
