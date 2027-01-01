// <copyright file="EngagementConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Objective types supported by daily quests.</summary>
public enum EngagementQuestObjective
{
    /// <summary>Kill regular monsters (excluding summons and guards).</summary>
    MonsterKill = 0,

    /// <summary>Kill eligible bosses.</summary>
    BossKill = 1,

    /// <summary>Defeat another real player (subject to anti-farming rules).</summary>
    PlayerDefeat = 2,

    /// <summary>Finish a mini-game event.</summary>
    MiniGameFinish = 3,

    /// <summary>Complete a successful crafting mix.</summary>
    CraftingMixSuccess = 4,

    /// <summary>Complete a character reset.</summary>
    CharacterReset = 5,

    /// <summary>Post-Classic: gain master levels.</summary>
    MasterLevelGain = 6,

    /// <summary>Post-Classic: perform socket seed mixing.</summary>
    SocketSeedMix = 7,

    /// <summary>Post-Classic: upgrade a pentagram or errtel.</summary>
    PentagramUpgrade = 8,

    /// <summary>Post-Classic: clear a special-currency event.</summary>
    SpecialCurrencyEventClear = 9,

    /// <summary>Post-Classic: kill an opposing faction member.</summary>
    FactionKill = 10,
}

/// <summary>Automated weekly ranking categories.</summary>
public enum EngagementRankingCategory
{
    /// <summary>Character resets completed in the week.</summary>
    Resets = 0,

    /// <summary>Eligible player defeats in the week.</summary>
    PlayerKills = 1,

    /// <summary>Eligible boss kills in the week.</summary>
    BossKills = 2,

    /// <summary>Guild score accumulated in the week.</summary>
    Guilds = 3,
}

/// <summary>How weekly guild rewards are distributed.</summary>
public enum EngagementGuildPayoutMode
{
    /// <summary>Send the entire reward to the guild leader's gift box.</summary>
    LeaderGiftBox = 0,

    /// <summary>Split coins and Zen evenly across active members (remainders to earliest active) and send items to the first active member.</summary>
    SplitActiveMembers = 1,
}

/// <summary>Privacy opt-out handling for opted-out accounts.</summary>
public enum EngagementPrivacyOptOutMode
{
    /// <summary>Hide account from public boards while preserving ranking and reward eligibility.</summary>
    HidePublicNameKeepRewards = 0,

    /// <summary>Exclude account from both public boards and ranking snapshots/payouts.</summary>
    ExcludeFromBoardAndRanking = 1,
}

/// <summary>Host settings for the engagement suite (daily quests, free-only pass, and weekly rankings).</summary>
public sealed class EngagementConfiguration
{
    /// <summary>Gets or sets a value indicating whether daily quests and the free-only pass are locally enabled (OFF by default).</summary>
    public bool DailyQuestsEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether automated weekly rankings are locally enabled (OFF by default).</summary>
    public bool WeeklyRankingsEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether a paid pass track is enabled (strictly forbidden; must stay <c>false</c>).</summary>
    public bool PaidTrackEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether a commercial feature gate is enabled (strictly forbidden; must stay <c>false</c>).</summary>
    public bool CommercialGateEnabled { get; set; }

    /// <summary>Gets or sets the IANA or Windows time zone ID (empty uses <see cref="TimeZoneInfo.Local"/>).</summary>
    public string TimeZone { get; set; } = string.Empty;

    /// <summary>Gets or sets the season key (letters, digits, underscore, or hyphen; max 32 chars).</summary>
    public string SeasonKey { get; set; } = "s1";

    /// <summary>Gets or sets the season length in days (7–180, default 30).</summary>
    public int SeasonLengthDays { get; set; } = 30;

    /// <summary>Gets or sets the configured daily quests (up to 64; defaults to 50 kills, 1 event clear, 1 crafting mix, and 1 reset, each worth 25 points).</summary>
    public List<DailyQuestDefinition> DailyQuests { get; set; } = CreateDefaultDailyQuests(isClassic: false);

    /// <summary>Gets or sets the configured free pass milestones (up to 100; defaults to tiers 1/2/3 at 25/50/100 points with host-editable Zen rewards).</summary>
    public List<PassMilestoneDefinition> PassMilestones { get; set; } = CreateDefaultPassMilestones();

    /// <summary>Gets or sets per-category weekly ranking switches (all default on; boss ranking is off on Classic unless eligible bosses exist).</summary>
    public Dictionary<EngagementRankingCategory, bool> EnabledRankingCategories { get; set; } = new()
    {
        [EngagementRankingCategory.Resets] = true,
        [EngagementRankingCategory.PlayerKills] = true,
        [EngagementRankingCategory.BossKills] = true,
        [EngagementRankingCategory.Guilds] = true,
    };

    /// <summary>Gets or sets the minimum weekly score required to qualify (at least 1, default 1).</summary>
    public int MinimumActivityThreshold { get; set; } = 1;

    /// <summary>Gets or sets the maximum winners captured per snapshot (1–100, default 10).</summary>
    public int WinnerLimit { get; set; } = 10;

    /// <summary>Gets or sets the guild reward payout mode.</summary>
    public EngagementGuildPayoutMode GuildPayoutMode { get; set; } = EngagementGuildPayoutMode.LeaderGiftBox;

    /// <summary>Gets or sets the privacy opt-out mode.</summary>
    public EngagementPrivacyOptOutMode PrivacyOptOutMode { get; set; } = EngagementPrivacyOptOutMode.HidePublicNameKeepRewards;

    /// <summary>Gets or sets the opted-out hashed account identifiers.</summary>
    public List<string> OptedOutAccountHashes { get; set; } = [];

    /// <summary>Gets or sets boss monster numbers eligible for Classic boss kills and boss rankings.</summary>
    public HashSet<short> EligibleBossMonsterNumbers { get; set; } = [];

    /// <summary>Gets or sets optional per-rank rewards for weekly snapshots (index 0 = rank 1).</summary>
    public List<EngagementRewardConfig> WeeklyRankRewards { get; set; } = [];

    /// <summary>Gets or sets the persistent state file path passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/engagement.json";

    /// <summary>Gets or sets the daily PK pair cache file path passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? PairCacheFileName { get; set; } = "../save/engagement-pairs.json";

    /// <summary>Gets or sets the batch size used when flushing buffered ranking score updates.</summary>
    public int RankingFlushBatchSize { get; set; } = 128;

    /// <summary>Creates the default daily quests (50 monster kills, 1 event clear, 1 crafting mix, and 1 reset on non-Classic realms), each worth 25 points.</summary>
    /// <param name="isClassic">When <c>true</c>, omits the reset quest for Classic mode.</param>
    /// <returns>The default daily quest list.</returns>
    public static List<DailyQuestDefinition> CreateDefaultDailyQuests(bool isClassic)
    {
        var list = new List<DailyQuestDefinition>
        {
            new()
            {
                Id = "daily-kills-50",
                TitleEn = "Defeat 50 Monsters",
                TitleVi = "Hạ gục 50 quái vật",
                Objective = EngagementQuestObjective.MonsterKill,
                TargetCount = 50,
                PointsReward = 25,
            },
            new()
            {
                Id = "daily-event-1",
                TitleEn = "Clear 1 Event",
                TitleVi = "Hoàn thành 1 sự kiện",
                Objective = EngagementQuestObjective.MiniGameFinish,
                TargetCount = 1,
                PointsReward = 25,
            },
            new()
            {
                Id = "daily-mix-1",
                TitleEn = "Complete 1 Crafting Mix",
                TitleVi = "Thực hiện 1 lần ép đồ",
                Objective = EngagementQuestObjective.CraftingMixSuccess,
                TargetCount = 1,
                PointsReward = 25,
            },
        };

        if (!isClassic)
        {
            list.Add(new DailyQuestDefinition
            {
                Id = "daily-reset-1",
                TitleEn = "Complete 1 Reset",
                TitleVi = "Thực hiện 1 lần Reset",
                Objective = EngagementQuestObjective.CharacterReset,
                TargetCount = 1,
                PointsReward = 25,
            });
        }

        return list;
    }

    /// <summary>Creates the default free-only pass milestones (tiers 1/2/3 at 25/50/100 points) with sensible host-editable Zen rewards.</summary>
    /// <returns>The default free pass milestone list.</returns>
    public static List<PassMilestoneDefinition> CreateDefaultPassMilestones() =>
    [
        new()
        {
            Tier = 1,
            TitleEn = "Free Pass Tier 1",
            TitleVi = "Vé Miễn Phí Mốc 1",
            RequiredPoints = 25,
            Reward = new EngagementRewardConfig { Zen = 100_000 },
        },
        new()
        {
            Tier = 2,
            TitleEn = "Free Pass Tier 2",
            TitleVi = "Vé Miễn Phí Mốc 2",
            RequiredPoints = 50,
            Reward = new EngagementRewardConfig { Zen = 250_000 },
        },
        new()
        {
            Tier = 3,
            TitleEn = "Free Pass Tier 3",
            TitleVi = "Vé Miễn Phí Mốc 3",
            RequiredPoints = 100,
            Reward = new EngagementRewardConfig { Zen = 500_000 },
        },
    ];

    /// <summary>Applies realm-specific default daily quests (omitting the reset task on Classic).</summary>
    /// <param name="realm">The realm kind.</param>
    public void ApplyRealmDefaults(RealmKind realm)
    {
        this.DailyQuests = CreateDefaultDailyQuests(isClassic: realm == RealmKind.Classic);
        this.PassMilestones = CreateDefaultPassMilestones();
    }

    /// <summary>Gets whether the given weekly ranking category is enabled.</summary>
    /// <param name="category">The ranking category.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public bool IsCategoryEnabled(EngagementRankingCategory category)
        => this.EnabledRankingCategories.TryGetValue(category, out var enabled) && enabled;
}
