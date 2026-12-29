// <copyright file="ConfigHelperPresetService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.Attributes;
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
}
