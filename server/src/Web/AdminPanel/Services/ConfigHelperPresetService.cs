// <copyright file="ConfigHelperPresetService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Pure preset catalog, bounds validation, preview, and safe apply helpers for
/// Skill Mana/AG/Buff Duration and Drop-Rate presets (<c>UX-RAW-01</c>).
/// </summary>
public static class ConfigHelperPresetService
{
    /// <summary>Minimum allowed multiplier for skill resource/duration and drop-rate presets.</summary>
    public const double MinMultiplier = 0.10;

    /// <summary>Maximum allowed multiplier for skill resource/duration and drop-rate presets.</summary>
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
}
