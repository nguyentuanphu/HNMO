// <copyright file="EngagementConfigValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using System.Text.Json;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;

/// <summary>Validates <see cref="EngagementConfiguration"/> and safely parses host JSON settings.</summary>
public static partial class EngagementConfigValidator
{
    /// <summary>Maximum allowed length of <see cref="EngagementConfiguration.SeasonKey"/>.</summary>
    public const int MaxSeasonKeyLength = 32;

    /// <summary>Minimum allowed season length in days.</summary>
    public const int MinSeasonLengthDays = 7;

    /// <summary>Maximum allowed season length in days.</summary>
    public const int MaxSeasonLengthDays = 180;

    /// <summary>Maximum allowed daily quests.</summary>
    public const int MaxDailyQuests = 64;

    /// <summary>Maximum allowed free pass milestones.</summary>
    public const int MaxPassMilestones = 100;

    /// <summary>Maximum allowed ranked winners per snapshot.</summary>
    public const int MaxWinnerLimit = 100;

    private static readonly string[] ForbiddenTitleTokens =
    [
        "openmu",
        "munique",
        "hnmspare",
        "src/gamelogic",
        "old-code",
        "github.com",
        "muonline-server",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Validates whether <paramref name="objective"/> is allowed on Classic realms.</summary>
    /// <param name="objective">The objective type.</param>
    /// <returns><c>true</c> if post-Classic and rejected on Classic.</returns>
    public static bool IsPostClassicObjective(EngagementQuestObjective objective)
        => objective is EngagementQuestObjective.MasterLevelGain
            or EngagementQuestObjective.SocketSeedMix
            or EngagementQuestObjective.PentagramUpgrade
            or EngagementQuestObjective.SpecialCurrencyEventClear
            or EngagementQuestObjective.FactionKill;

    /// <summary>Checks whether <paramref name="text"/> contains any forbidden source-repository token.</summary>
    /// <param name="text">The title text to check.</param>
    /// <returns><c>true</c> if a forbidden token is found.</returns>
    public static bool ContainsForbiddenSourceToken(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var token in ForbiddenTitleTokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="item"/> is a known post-Classic item.</summary>
    /// <param name="item">The reward item entry.</param>
    /// <returns><c>true</c> if post-Classic.</returns>
    public static bool IsPostClassicItem(EngagementRewardItemConfig item)
    {
        if (item.PostClassic)
        {
            return true;
        }

        // Socket seeds (12:60..129) and Season 9 pentagrams (12:200..214) are post-Classic.
        return item.Group == 12 && item.Number is (>= 60 and <= 129) or (>= 200 and <= 214);
    }

    /// <summary>Validates <paramref name="config"/> against limits, free-only rules, bilingual/title hygiene, and Classic exclusions.</summary>
    /// <param name="config">The host configuration.</param>
    /// <param name="realm">The realm kind being validated.</param>
    /// <returns>The <see cref="EngagementValidationResult"/>.</returns>
    public static EngagementValidationResult Validate(EngagementConfiguration? config, RealmKind realm)
    {
        var errorsEn = new List<string>();
        var errorsVi = new List<string>();

        if (config is null)
        {
            errorsEn.Add("Engagement configuration is missing.");
            errorsVi.Add("Thiếu cấu hình nhiệm vụ và xếp hạng.");
            return new(false, errorsEn, errorsVi);
        }

        if (config.PaidTrackEnabled)
        {
            errorsEn.Add("Paid pass track is forbidden; engagement is strictly free-only.");
            errorsVi.Add("Không cho phép vé trả phí; tính năng chỉ hỗ trợ miễn phí.");
        }

        if (config.CommercialGateEnabled)
        {
            errorsEn.Add("Commercial feature gate must remain disabled.");
            errorsVi.Add("Khóa thương mại phải luôn tắt.");
        }

        if (string.IsNullOrWhiteSpace(config.SeasonKey) || !SeasonKeyRegex().IsMatch(config.SeasonKey))
        {
            errorsEn.Add($"SeasonKey must be 1–{MaxSeasonKeyLength} characters using letters, digits, '_' or '-'.");
            errorsVi.Add($"Mã mùa phải dài 1–{MaxSeasonKeyLength} ký tự, chỉ gồm chữ, số, '_' hoặc '-'.");
        }

        if (config.SeasonLengthDays is < MinSeasonLengthDays or > MaxSeasonLengthDays)
        {
            errorsEn.Add($"SeasonLengthDays must be between {MinSeasonLengthDays} and {MaxSeasonLengthDays}.");
            errorsVi.Add($"Độ dài mùa phải nằm trong khoảng {MinSeasonLengthDays}–{MaxSeasonLengthDays} ngày.");
        }

        if (config.MinimumActivityThreshold < 1)
        {
            errorsEn.Add("MinimumActivityThreshold must be at least 1.");
            errorsVi.Add("Ngưỡng hoạt động tối thiểu phải ít nhất là 1.");
        }

        if (config.WinnerLimit is < 1 or > MaxWinnerLimit)
        {
            errorsEn.Add($"WinnerLimit must be between 1 and {MaxWinnerLimit}.");
            errorsVi.Add($"Số người nhận thưởng phải nằm trong khoảng 1–{MaxWinnerLimit}.");
        }

        if (config.DailyQuests.Count > MaxDailyQuests)
        {
            errorsEn.Add($"At most {MaxDailyQuests} daily quests are allowed.");
            errorsVi.Add($"Chỉ cho phép tối đa {MaxDailyQuests} nhiệm vụ ngày.");
        }

        if (config.PassMilestones.Count > MaxPassMilestones)
        {
            errorsEn.Add($"At most {MaxPassMilestones} free pass milestones are allowed.");
            errorsVi.Add($"Chỉ cho phép tối đa {MaxPassMilestones} mốc vé miễn phí.");
        }

        var isClassic = realm == RealmKind.Classic;
        if (isClassic && config.IsCategoryEnabled(EngagementRankingCategory.BossKills) && config.EligibleBossMonsterNumbers.Count == 0)
        {
            errorsEn.Add("Classic boss rankings require at least one eligible boss monster number.");
            errorsVi.Add("Bảng xếp hạng boss ở Classic cần ít nhất một mã boss hợp lệ.");
        }

        var questIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in config.DailyQuests)
        {
            if (quest is null)
            {
                errorsEn.Add("Daily quest entry cannot be null.");
                errorsVi.Add("Mục nhiệm vụ ngày không được rỗng.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(quest.Id) || !questIds.Add(quest.Id.Trim()))
            {
                errorsEn.Add($"Daily quest ID '{quest.Id}' is empty or duplicated.");
                errorsVi.Add($"Mã nhiệm vụ ngày '{quest.Id}' trống hoặc bị trùng.");
            }

            ValidateTitles(quest.TitleEn, quest.TitleVi, $"Quest '{quest.Id}'", errorsEn, errorsVi);

            if (quest.TargetCount < 1)
            {
                errorsEn.Add($"Quest '{quest.Id}' target count must be at least 1.");
                errorsVi.Add($"Mục tiêu nhiệm vụ '{quest.Id}' phải ít nhất là 1.");
            }

            if (quest.PointsReward < 0)
            {
                errorsEn.Add($"Quest '{quest.Id}' points reward cannot be negative.");
                errorsVi.Add($"Điểm thưởng nhiệm vụ '{quest.Id}' không được âm.");
            }

            if (isClassic && (quest.PostClassic || IsPostClassicObjective(quest.Objective)))
            {
                errorsEn.Add($"Quest '{quest.Id}' uses a post-Classic objective or flag rejected in Classic mode.");
                errorsVi.Add($"Nhiệm vụ '{quest.Id}' dùng mục tiêu sau Classic nên không hợp lệ ở chế độ Classic.");
            }
        }

        var tiers = new HashSet<int>();
        foreach (var milestone in config.PassMilestones)
        {
            if (milestone is null)
            {
                errorsEn.Add("Pass milestone entry cannot be null.");
                errorsVi.Add("Mốc vé miễn phí không được rỗng.");
                continue;
            }

            if (milestone.Tier < 1 || !tiers.Add(milestone.Tier))
            {
                errorsEn.Add($"Pass milestone tier {milestone.Tier} is invalid or duplicated.");
                errorsVi.Add($"Mốc vé miễn phí {milestone.Tier} không hợp lệ hoặc bị trùng.");
            }

            if (milestone.RequiredPoints < 0)
            {
                errorsEn.Add($"Pass milestone tier {milestone.Tier} required points cannot be negative.");
                errorsVi.Add($"Điểm yêu cầu của mốc {milestone.Tier} không được âm.");
            }

            ValidateTitles(milestone.TitleEn, milestone.TitleVi, $"Milestone {milestone.Tier}", errorsEn, errorsVi);

            if (milestone.Reward is null || !milestone.Reward.HasReward || milestone.Reward.Zen < 0 || milestone.Reward.Coins < 0)
            {
                errorsEn.Add($"Pass milestone tier {milestone.Tier} must define a valid non-empty reward.");
                errorsVi.Add($"Mốc {milestone.Tier} phải có phần thưởng hợp lệ và không rỗng.");
            }
            else if (isClassic)
            {
                ValidateClassicReward(milestone.Reward, $"Milestone {milestone.Tier}", errorsEn, errorsVi);
            }

            if (isClassic && milestone.PostClassic)
            {
                errorsEn.Add($"Pass milestone tier {milestone.Tier} is marked post-Classic and rejected in Classic mode.");
                errorsVi.Add($"Mốc {milestone.Tier} thuộc nội dung sau Classic nên không hợp lệ ở chế độ Classic.");
            }
        }

        if (isClassic)
        {
            for (var i = 0; i < config.WeeklyRankRewards.Count; i++)
            {
                var reward = config.WeeklyRankRewards[i];
                if (reward is not null)
                {
                    ValidateClassicReward(reward, $"Weekly rank #{i + 1} reward", errorsEn, errorsVi);
                }
            }
        }

        return new(errorsEn.Count == 0, errorsEn, errorsVi);
    }

    /// <summary>Parses JSON host settings safely, falling back to a disabled default configuration on malformed input.</summary>
    /// <param name="json">Raw JSON settings string.</param>
    /// <param name="config">Parsed configuration, or safe disabled defaults on failure.</param>
    /// <param name="error">Optional parse error description.</param>
    /// <returns><c>true</c> if parsed cleanly; <c>false</c> if fallback defaults were returned.</returns>
    public static bool TryLoadFromJson(string? json, out EngagementConfiguration config, out string? error)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            config = new EngagementConfiguration();
            error = "Settings JSON is empty.";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<EngagementConfiguration>(json, JsonOptions);
            if (parsed is null)
            {
                config = new EngagementConfiguration();
                error = "Settings JSON deserialized to null.";
                return false;
            }

            config = parsed;
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            config = new EngagementConfiguration();
            error = ex.Message;
            return false;
        }
    }

    private static void ValidateTitles(string? titleEn, string? titleVi, string label, List<string> errorsEn, List<string> errorsVi)
    {
        if (string.IsNullOrWhiteSpace(titleEn) || string.IsNullOrWhiteSpace(titleVi))
        {
            errorsEn.Add($"{label} must provide non-empty English and Vietnamese titles.");
            errorsVi.Add($"{label} phải có tiêu đề tiếng Anh và tiếng Việt không được trống.");
        }

        if (ContainsForbiddenSourceToken(titleEn) || ContainsForbiddenSourceToken(titleVi))
        {
            errorsEn.Add($"{label} title contains a forbidden source-repository word.");
            errorsVi.Add($"Tiêu đề {label} chứa từ khóa kho mã nguồn không được phép.");
        }
    }

    private static void ValidateClassicReward(EngagementRewardConfig reward, string label, List<string> errorsEn, List<string> errorsVi)
    {
        if (reward.PostClassic || reward.RequiredSkillIsPostClassic)
        {
            errorsEn.Add($"{label} requires a post-Classic reward or skill rejected in Classic mode.");
            errorsVi.Add($"{label} yêu cầu phần thưởng hoặc kỹ năng sau Classic không hợp lệ ở chế độ Classic.");
        }

        foreach (var item in reward.Items)
        {
            if (item is not null && IsPostClassicItem(item))
            {
                errorsEn.Add($"{label} contains post-Classic item {item.Group}:{item.Number} rejected in Classic mode.");
                errorsVi.Add($"{label} chứa vật phẩm sau Classic {item.Group}:{item.Number} không hợp lệ ở chế độ Classic.");
            }
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex SeasonKeyRegex();
}
