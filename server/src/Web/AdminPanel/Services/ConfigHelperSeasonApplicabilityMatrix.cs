// <copyright file="ConfigHelperSeasonApplicabilityMatrix.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Interfaces;

/// <summary>
/// Pure season-applicability matrix for <c>/config-helper</c> across all 5 modeled realms:
/// <c>Classic</c> (<c>0.97d</c>), <c>S2</c>, <c>S6.3</c>, <c>S9</c>, and <c>Arena</c> (<c>UX-RAW-14</c>).
/// Declares per-section and per-control applicability, EN/VI explanation tooltips, and realm-specific notes.
/// </summary>
public static class ConfigHelperSeasonApplicabilityMatrix
{
    /// <summary>Canonical key for Season 2 (prep hook).</summary>
    public const string SeasonTwo = "s2";

    /// <summary>Canonical key for Classic 0.97d.</summary>
    public const string SeasonClassic = HnmoSeasonInstance.Classic;

    /// <summary>Canonical key for Season 6.3.</summary>
    public const string SeasonSix = HnmoSeasonInstance.SeasonSix;

    /// <summary>Canonical key for Season 9.</summary>
    public const string SeasonNine = HnmoSeasonInstance.SeasonNine;

    /// <summary>Canonical key for Arena.</summary>
    public const string SeasonArena = HnmoSeasonInstance.Arena;

    /// <summary>Rule ID for Section 6 Gens Ranks &amp; Rewards sub-control.</summary>
    public const string ControlGens = "control-gens";

    /// <summary>Rule ID for Section 8 Master Skill &amp; Master EXP sub-control.</summary>
    public const string ControlMasterSkill = "control-master-skill";

    /// <summary>Rule ID for Section 12 Pentagram, Muun &amp; S9 Extended Master Cap.</summary>
    public const string ControlPentagramMuun = "control-pentagram-muun";

    private static readonly IReadOnlyList<string> AllFiveSeasons =
    [
        SeasonClassic,
        SeasonTwo,
        SeasonSix,
        SeasonNine,
        SeasonArena,
    ];

    private static readonly IReadOnlyList<string> S63S9ArenaSeasons =
    [
        SeasonSix,
        SeasonNine,
        SeasonArena,
    ];

    private static readonly IReadOnlyList<string> S63AndS9Seasons =
    [
        SeasonSix,
        SeasonNine,
    ];

    private static readonly IReadOnlyList<string> S9OnlySeasons =
    [
        SeasonNine,
    ];

    /// <summary>Ordered metadata for all 5 modeled seasons (<c>Classic</c>, <c>S2</c>, <c>S6.3</c>, <c>S9</c>, <c>Arena</c>).</summary>
    public static IReadOnlyList<SeasonDefinition> AllSeasons { get; } =
    [
        new(SeasonClassic, "Classic (0.97d)", "Classic (0.97d)", "Classic", false),
        new(SeasonTwo, "Season 2 (S2 Prep)", "Season 2 (Chuẩn bị S2)", "S2", true),
        new(SeasonSix, "Season 6.3", "Season 6.3", "S6.3", false),
        new(SeasonNine, "Season 9", "Season 9", "S9", false),
        new(SeasonArena, "Arena", "Đấu trường (Arena)", "Arena", false),
    ];

    /// <summary>All 12 helper sections plus season-gated sub-controls.</summary>
    public static IReadOnlyList<ApplicabilityRule> AllRules { get; } =
    [
        new(
            RuleId: "section-1",
            SectionNumber: 1,
            SectionAnchor: "#section-1",
            IsSubControl: false,
            TitleEn: "1. Skill Mana / AG & Buffs",
            TitleVi: "1. Mana / AG & Buff Kỹ năng",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons",
            BadgeVi: "Mọi mùa",
            GuidanceEn: "Applies to all 5 seasons (Classic, S2, S6.3, S9, Arena). Arena favors lower Mana/AG costs for fast PvP; Classic uses pre-Master skill tables.",
            GuidanceVi: "Áp dụng cho cả 5 season (Classic, S2, S6.3, S9, Arena). Arena thường giảm tiêu hao Mana/AG cho PvP nhanh; Classic dùng bảng kỹ năng tiền-Master.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-2",
            SectionNumber: 2,
            SectionAnchor: "#section-2",
            IsSubControl: false,
            TitleEn: "2. Drop-Rate & Ground Drops",
            TitleVi: "2. Tỉ lệ rơi đồ & Rơi đất",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons · S2 Prep",
            BadgeVi: "Mọi mùa · Chuẩn bị S2",
            GuidanceEn: "Applies to all 5 seasons with S2 prep hooks for Season 2 jewel/excellent drop tables and Classic 0.97d ground timers.",
            GuidanceVi: "Áp dụng cho cả 5 season với điểm móc chuẩn bị S2 cho bảng rơi ngọc/đồ Hoàn Hảo Season 2 và thời gian rơi đất Classic 0.97d.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-3",
            SectionNumber: 3,
            SectionAnchor: "#section-3",
            IsSubControl: false,
            TitleEn: "3. Chaos Mix & Zen Cost",
            TitleVi: "3. Chaos Mix & Phí Zen",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons · S2 Prep",
            BadgeVi: "Mọi mùa · Chuẩn bị S2",
            GuidanceEn: "Applies to all 5 seasons. Classic & S2 use +10..+13/Wings mix curves; S6.3 & S9 include +14/+15 and Seed/Socket recipes.",
            GuidanceVi: "Áp dụng cho cả 5 season. Classic & S2 dùng công thức ép +10..+13/Cánh; S6.3 & S9 bổ sung công thức +14/+15 & Ngọc Khảm.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-4",
            SectionNumber: 4,
            SectionAnchor: "#section-4",
            IsSubControl: false,
            TitleEn: "4. Per-Map Monster Tuning",
            TitleVi: "4. Chỉ số Quái theo bản đồ",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons",
            BadgeVi: "Mọi mùa",
            GuidanceEn: "Applies to all 5 seasons. Starter/mid/endgame map scopes automatically adapt to maps present in Classic, S2, S6.3, S9, and Arena.",
            GuidanceVi: "Áp dụng cho cả 5 season. Nhóm bản đồ tân thủ/trung/cuối tự động khớp với danh sách bản đồ có trên Classic, S2, S6.3, S9 và Arena.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-5",
            SectionNumber: 5,
            SectionAnchor: "#section-5",
            IsSubControl: false,
            TitleEn: "5. Events, Bosses & Dark Elf 412",
            TitleVi: "5. Sự kiện, Boss & Dark Elf 412",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons · S2/Arena Notes",
            BadgeVi: "Mọi mùa · Lưu ý S2/Arena",
            GuidanceEn: "Applies to all 5 seasons. Blood Castle/Devil Square/Chaos Castle/World Bosses run across seasons; Dark Elf 412 & Illusion Temple target S2/S6.3/S9+.",
            GuidanceVi: "Áp dụng cho cả 5 season. Blood Castle/Devil Square/Chaos Castle/Boss chạy toàn bộ; Dark Elf 412 & Đền Ảo Ảnh dành cho S2/S6.3/S9+.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-6",
            SectionNumber: 6,
            SectionAnchor: "#section-6",
            IsSubControl: false,
            TitleEn: "6. PvP, PK, Duel, Gens & Siege",
            TitleVi: "6. PvP, Rửa tội, Đấu tay đôi, Gens & Công thành",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons (Gens: S6.3/S9/Arena)",
            BadgeVi: "Mọi mùa (Gens: S6.3/S9/Arena)",
            GuidanceEn: "PvP, PK Clear, Duel & Castle Siege apply to all 5 seasons (Arena emphasizes PvP/Duel); Gens Ranks & Rewards apply only to S6.3, S9 & Arena.",
            GuidanceVi: "PvP, Rửa tội, Đấu tay đôi & Công thành áp dụng cho cả 5 season (Arena tập trung PvP/Duel); Gens chỉ áp dụng cho S6.3, S9 & Arena.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: ControlGens,
            SectionNumber: 6,
            SectionAnchor: "#ch-gens-section",
            IsSubControl: true,
            TitleEn: "Gens Ranks & Monthly Rewards",
            TitleVi: "Hạng & Quà Tháng Gia Tộc (Gens)",
            ApplicableSeasons: S63S9ArenaSeasons,
            BadgeEn: "S6.3 / S9 / Arena",
            BadgeVi: "S6.3 / S9 / Arena",
            GuidanceEn: "Gens faction ranks, cross-Gens party rules, and monthly rewards are active on S6.3, S9, and Arena.",
            GuidanceVi: "Hệ thống phe phái Gens, party khác Gens và quà tháng hoạt động trên S6.3, S9 và Arena.",
            DisabledReasonEn: "Gens system is not available on Classic (0.97d) or Season 2 (S2). Controls are disabled and excluded from save.",
            DisabledReasonVi: "Hệ thống Gens không tồn tại trên Classic (0.97d) hoặc Season 2 (S2). Các tùy chọn đã bị vô hiệu hóa."),
        new(
            RuleId: "section-7",
            SectionNumber: 7,
            SectionAnchor: "#section-7",
            IsSubControl: false,
            TitleEn: "7. Economy, Zen & Jewel Rates",
            TitleVi: "7. Kinh tế, Zen & Tỉ lệ Ngọc",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons · S2 Prep",
            BadgeVi: "Mọi mùa · Chuẩn bị S2",
            GuidanceEn: "Applies to all 5 seasons with S2 prep hooks for Zen inventory/vault caps, Goblin Points, and Jewel drop rates.",
            GuidanceVi: "Áp dụng cho cả 5 season với điểm móc chuẩn bị S2 cho trần Zen túi/kho, Goblin Points và tỉ lệ rơi Ngọc.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-8",
            SectionNumber: 8,
            SectionAnchor: "#section-8",
            IsSubControl: false,
            TitleEn: "8. Progression, Resets & Classes",
            TitleVi: "8. Tiến trình, Reset & Chủng tộc",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons (Master: S6.3/S9)",
            BadgeVi: "Mọi mùa (Master: S6.3/S9)",
            GuidanceEn: "EXP, Reset/Relife curves & Class balance apply to all 5 seasons; Master Skill / Master EXP applies to S6.3 & S9 (with S9 extended cap).",
            GuidanceVi: "EXP, Reset/Relife & Cân bằng Class áp dụng cho cả 5 season; Master Skill / Master EXP chỉ áp dụng cho S6.3 & S9 (kèm trần mở rộng S9).",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: ControlMasterSkill,
            SectionNumber: 8,
            SectionAnchor: "#ch-prog-master-exp-wrap",
            IsSubControl: true,
            TitleEn: "Master Skill & Master EXP",
            TitleVi: "Kỹ năng Master & Master EXP",
            ApplicableSeasons: S63AndS9Seasons,
            BadgeEn: "S6.3 / S9 (S9 Extended Cap)",
            BadgeVi: "S6.3 / S9 (Trần mở rộng S9)",
            GuidanceEn: "Master EXP rate, Max Master Level, and Min Monster Level apply to S6.3 (cap 200) and S9 (extended cap 330–400).",
            GuidanceVi: "Hệ số Master EXP, Cấp Master tối đa và Cấp quái tối thiểu áp dụng cho S6.3 (trần 200) và S9 (trần mở rộng 330–400).",
            DisabledReasonEn: "Master Skill & Master EXP progression applies only to S6.3 and S9 (with S9 extended cap). Disabled on Classic, S2, and Arena.",
            DisabledReasonVi: "Tiến trình Master Skill & Master EXP chỉ áp dụng cho S6.3 và S9 (kèm trần mở rộng S9). Vô hiệu hóa trên Classic, S2 và Arena."),
        new(
            RuleId: "section-9",
            SectionNumber: 9,
            SectionAnchor: "#section-9",
            IsSubControl: false,
            TitleEn: "9. Cash Shop, VIP & WebShop",
            TitleVi: "9. Cash Shop, VIP & WebShop",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons",
            BadgeVi: "Mọi mùa",
            GuidanceEn: "Applies to all 5 seasons. WebShop & VIP tiers work across Classic/S2/S6.3/S9/Arena; in-game X-Shop applies to S6.3 & S9.",
            GuidanceVi: "Áp dụng cho cả 5 season. WebShop & bậc VIP hoạt động trên Classic/S2/S6.3/S9/Arena; X-Shop trong game áp dụng cho S6.3 & S9.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-10",
            SectionNumber: 10,
            SectionAnchor: "#section-10",
            IsSubControl: false,
            TitleEn: "10. Guild, Party-EXP & Social",
            TitleVi: "10. Bang hội, Party-EXP & Xã hội",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons · S2/Classic Notes",
            BadgeVi: "Mọi mùa · Lưu ý S2/Classic",
            GuidanceEn: "Applies to all 5 seasons. Party-EXP bonuses, guild size limits, and /post rules support Classic, S2 prep, S6.3, S9, and Arena.",
            GuidanceVi: "Áp dụng cho cả 5 season. Thưởng Party-EXP, giới hạn thành viên bang hội và luật /post hỗ trợ Classic, chuẩn bị S2, S6.3, S9 và Arena.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-11",
            SectionNumber: 11,
            SectionAnchor: "#section-11",
            IsSubControl: false,
            TitleEn: "11. Anti-Flood & Security Guard",
            TitleVi: "11. Chống Flood & Bảo vệ",
            ApplicableSeasons: AllFiveSeasons,
            BadgeEn: "All Seasons · S2 Prep",
            BadgeVi: "Mọi mùa · Chuẩn bị S2",
            GuidanceEn: "Applies to all 5 seasons with S2 prep hooks and Arena high-concurrency anti-flood protection.",
            GuidanceVi: "Áp dụng cho cả 5 season với điểm móc chuẩn bị S2 và bảo vệ chống flood lưu lượng cao cho Arena.",
            DisabledReasonEn: string.Empty,
            DisabledReasonVi: string.Empty),
        new(
            RuleId: "section-12",
            SectionNumber: 12,
            SectionAnchor: "#section-12",
            IsSubControl: false,
            TitleEn: "12. S9 Master, Muun & Pentagram",
            TitleVi: "12. Master S9, Muun & Pentagram",
            ApplicableSeasons: S9OnlySeasons,
            BadgeEn: "S9 Only",
            BadgeVi: "Chỉ S9",
            GuidanceEn: "Pentagram elemental system, Muun pet evolution, and S9 extended Master Level cap (200–400) apply exclusively to Season 9.",
            GuidanceVi: "Hệ thống ngũ hành Pentagram, tiến hóa thú cưng Muun và trần cấp Master mở rộng (200–400) chỉ áp dụng riêng cho Season 9.",
            DisabledReasonEn: "Pentagram, Muun & S9 extended Master cap (200–400) are Season 9-only features. Disabled for the selected season.",
            DisabledReasonVi: "Pentagram, Muun & trần Master mở rộng S9 (200–400) là tính năng riêng của Season 9. Đã vô hiệu hóa cho season đang chọn."),
        new(
            RuleId: ControlPentagramMuun,
            SectionNumber: 12,
            SectionAnchor: "#section-12",
            IsSubControl: true,
            TitleEn: "Pentagram & Muun Systems",
            TitleVi: "Hệ thống Pentagram & Muun",
            ApplicableSeasons: S9OnlySeasons,
            BadgeEn: "S9 Only",
            BadgeVi: "Chỉ S9",
            GuidanceEn: "Muun evolution point multiplier and Pentagram material/elemental combat rules apply exclusively to Season 9.",
            GuidanceVi: "Hệ số điểm tiến hóa Muun và quy tắc nguyên liệu/ngũ hành Pentagram chỉ áp dụng riêng cho Season 9.",
            DisabledReasonEn: "Pentagram & Muun are exclusive to Season 9 (S9). Disabled on Classic, S2, S6.3, and Arena.",
            DisabledReasonVi: "Pentagram & Muun chỉ có trên Season 9 (S9). Vô hiệu hóa trên Classic, S2, S6.3 và Arena."),
    ];

    private static readonly Dictionary<string, ApplicabilityRule> RulesById =
        AllRules.ToDictionary(r => r.RuleId, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<int, ApplicabilityRule> SectionRulesByNumber =
        AllRules.Where(r => !r.IsSubControl).ToDictionary(r => r.SectionNumber);

    /// <summary>
    /// Normalizes a season identifier (<c>classic</c>, <c>0.97d</c>, <c>s2</c>, <c>s6</c>, <c>s6.3</c>, <c>s9</c>, <c>arena</c>)
    /// into one of the 5 canonical season keys.
    /// </summary>
    /// <param name="season">Input season key or alias.</param>
    /// <returns>Canonical season key (<c>classic</c>, <c>s2</c>, <c>s6</c>, <c>s9</c>, or <c>arena</c>).</returns>
    public static string NormalizeSeason(string? season)
    {
        if (string.IsNullOrWhiteSpace(season))
        {
            return SeasonSix;
        }

        var trimmed = season.Trim();
        if (trimmed.Equals("s2", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("season2", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("season 2", StringComparison.OrdinalIgnoreCase))
        {
            return SeasonTwo;
        }

        if (trimmed.Equals("s6.3", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("season6", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return SeasonSix;
        }

        if (trimmed.Equals("season9", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(SeasonNine, StringComparison.OrdinalIgnoreCase))
        {
            return SeasonNine;
        }

        if (trimmed.Equals(SeasonArena, StringComparison.OrdinalIgnoreCase))
        {
            return SeasonArena;
        }

        if (trimmed.Equals("0.97d", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("classic097d", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(SeasonClassic, StringComparison.OrdinalIgnoreCase))
        {
            return SeasonClassic;
        }

        return HnmoSeasonInstance.Parse(trimmed);
    }

    /// <summary>Gets the <see cref="SeasonDefinition"/> for a season key.</summary>
    public static SeasonDefinition DescribeSeason(string? season)
    {
        var canonical = NormalizeSeason(season);
        return AllSeasons.FirstOrDefault(s => string.Equals(s.Key, canonical, StringComparison.OrdinalIgnoreCase))
            ?? AllSeasons.First(s => s.Key == SeasonSix);
    }

    /// <summary>Gets the applicability rule for a section number (1..12).</summary>
    public static ApplicabilityRule GetSectionRule(int sectionNumber) =>
        SectionRulesByNumber.TryGetValue(sectionNumber, out var rule)
            ? rule
            : throw new ArgumentOutOfRangeException(nameof(sectionNumber), sectionNumber, "Section number must be between 1 and 12.");

    /// <summary>Gets an applicability rule by <paramref name="ruleId"/>.</summary>
    public static ApplicabilityRule GetRule(string ruleId) =>
        RulesById.TryGetValue(ruleId, out var rule)
            ? rule
            : throw new KeyNotFoundException($"Unknown applicability rule '{ruleId}'.");

    /// <summary>Returns whether <paramref name="ruleId"/> applies to <paramref name="season"/>.</summary>
    public static bool IsApplicable(string ruleId, string? season)
    {
        var canonical = NormalizeSeason(season);
        return GetRule(ruleId).AppliesTo(canonical);
    }

    /// <summary>Returns whether section <paramref name="sectionNumber"/> applies to <paramref name="season"/>.</summary>
    public static bool IsSectionApplicable(int sectionNumber, string? season)
    {
        var canonical = NormalizeSeason(season);
        return GetSectionRule(sectionNumber).AppliesTo(canonical);
    }

    /// <summary>Gets the localized applicability badge text for a rule.</summary>
    public static string GetBadgeText(string ruleId, bool vi) =>
        GetRule(ruleId).LocalizedBadge(vi);

    /// <summary>Gets the localized Bootstrap badge CSS class for a rule under <paramref name="season"/>.</summary>
    public static string GetBadgeCssClass(string ruleId, string? season)
    {
        var rule = GetRule(ruleId);
        var canonical = NormalizeSeason(season);
        if (!rule.AppliesTo(canonical))
        {
            return "bg-secondary";
        }

        if (rule.ApplicableSeasons.Count == 1 && rule.ApplicableSeasons[0] == SeasonNine)
        {
            return "bg-primary";
        }

        if (rule.ApplicableSeasons.Count < AllFiveSeasons.Count)
        {
            return "bg-info text-dark";
        }

        return "bg-success";
    }

    /// <summary>Gets the localized guidance tooltip/note for a rule under <paramref name="season"/>.</summary>
    public static string GetTooltipOrExplanation(string ruleId, string? season, bool vi)
    {
        var rule = GetRule(ruleId);
        var canonical = NormalizeSeason(season);
        return rule.AppliesTo(canonical)
            ? rule.LocalizedGuidance(vi)
            : rule.LocalizedDisabledReason(vi);
    }

    /// <summary>Metadata for one of the 5 supported/modeled seasons.</summary>
    public sealed record SeasonDefinition(
        string Key,
        string DisplayNameEn,
        string DisplayNameVi,
        string ShortLabel,
        bool IsPrepHook)
    {
        /// <summary>Gets the localized display name.</summary>
        public string LocalizedDisplayName(bool vi) => vi ? this.DisplayNameVi : this.DisplayNameEn;
    }

    /// <summary>Season applicability rule for a <c>/config-helper</c> section or sub-control.</summary>
    public sealed record ApplicabilityRule(
        string RuleId,
        int SectionNumber,
        string SectionAnchor,
        bool IsSubControl,
        string TitleEn,
        string TitleVi,
        IReadOnlyList<string> ApplicableSeasons,
        string BadgeEn,
        string BadgeVi,
        string GuidanceEn,
        string GuidanceVi,
        string DisabledReasonEn,
        string DisabledReasonVi)
    {
        /// <summary>Returns whether this rule applies to the canonical <paramref name="canonicalSeason"/>.</summary>
        public bool AppliesTo(string canonicalSeason) =>
            this.ApplicableSeasons.Any(s => string.Equals(s, canonicalSeason, StringComparison.OrdinalIgnoreCase));

        /// <summary>Gets the localized title.</summary>
        public string LocalizedTitle(bool vi) => vi ? this.TitleVi : this.TitleEn;

        /// <summary>Gets the localized applicability badge text.</summary>
        public string LocalizedBadge(bool vi) => vi ? this.BadgeVi : this.BadgeEn;

        /// <summary>Gets the localized guidance note.</summary>
        public string LocalizedGuidance(bool vi) => vi ? this.GuidanceVi : this.GuidanceEn;

        /// <summary>Gets the localized disabled/non-applicable explanation.</summary>
        public string LocalizedDisabledReason(bool vi) => vi ? this.DisabledReasonVi : this.DisabledReasonEn;
    }
}
