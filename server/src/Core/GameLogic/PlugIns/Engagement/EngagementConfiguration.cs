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

    /// <summary>Gets or sets the configured daily quests (up to 64; empty by default).</summary>
    public List<DailyQuestDefinition> DailyQuests { get; set; } = [];

    /// <summary>Gets or sets the configured free pass milestones (up to 100; empty by default).</summary>
    public List<PassMilestoneDefinition> PassMilestones { get; set; } = [];

    /// <summary>Gets or sets per-category weekly ranking switches.</summary>
    public Dictionary<EngagementRankingCategory, bool> EnabledRankingCategories { get; set; } = new()
    {
        [EngagementRankingCategory.Resets] = false,
        [EngagementRankingCategory.PlayerKills] = false,
        [EngagementRankingCategory.BossKills] = false,
        [EngagementRankingCategory.Guilds] = false,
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

    /// <summary>Gets whether the given weekly ranking category is enabled.</summary>
    /// <param name="category">The ranking category.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public bool IsCategoryEnabled(EngagementRankingCategory category)
        => this.EnabledRankingCategories.TryGetValue(category, out var enabled) && enabled;
}
