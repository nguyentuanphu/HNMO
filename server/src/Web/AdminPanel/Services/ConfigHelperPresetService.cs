// <copyright file="ConfigHelperPresetService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.WorldBosses;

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
            var durationVal = skill.MagicEffectDef?.Duration?.ConstantValue;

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

        foreach (var skill in skills)
        {
            if (FindConsumeRequirement(skill, Stats.CurrentMana) is { MinimumValue: > 0 } manaReq)
            {
                manaReq.MinimumValue = ScaleResource(manaReq.MinimumValue, options.ManaMultiplier);
                updatedMana++;
            }

            if (FindConsumeRequirement(skill, Stats.CurrentAbility) is { MinimumValue: > 0 } abilityReq)
            {
                abilityReq.MinimumValue = ScaleResource(abilityReq.MinimumValue, options.AbilityMultiplier);
                updatedAbility++;
            }

            if (skill.MagicEffectDef?.Duration?.ConstantValue is { Value: > 0f } durationVal)
            {
                durationVal.Value = ScaleDuration(durationVal.Value, options.BuffDurationMultiplier);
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
                hpAttr.Value = ScaleMonsterStat(hpAttr.Value, options.HealthMultiplier, MaxMonsterHealth);
                touched = true;
            }

            if (FindMonsterAttribute(monster, Stats.MinimumPhysBaseDmg) is { Value: > 0f } minDmgAttr)
            {
                minDmgAttr.Value = ScaleMonsterStat(minDmgAttr.Value, options.DamageMultiplier, MaxMonsterDamage);
                touched = true;
            }

            if (FindMonsterAttribute(monster, Stats.MaximumPhysBaseDmg) is { Value: > 0f } maxDmgAttr)
            {
                maxDmgAttr.Value = ScaleMonsterStat(maxDmgAttr.Value, options.DamageMultiplier, MaxMonsterDamage);
                touched = true;
            }

            if (FindMonsterAttribute(monster, Stats.DefenseBase) is { Value: > 0f } defAttr)
            {
                defAttr.Value = ScaleMonsterStat(defAttr.Value, options.DefenseMultiplier, MaxMonsterDefense);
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
}
