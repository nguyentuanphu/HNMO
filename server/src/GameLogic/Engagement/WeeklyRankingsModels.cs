// <copyright file="WeeklyRankingsModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Engagement;

using System;
using System.Collections.Generic;
using HNMO.GameLogic.PlugIns.GiftCodes;

/// <summary>Supported Weekly Ranking categories.</summary>
public enum WeeklyRankingCategory
{
    /// <summary>Top Reset (<c>top_reset</c>).</summary>
    TopReset,

    /// <summary>Top PK (<c>top_pk</c>).</summary>
    TopPk,

    /// <summary>Top Boss (<c>top_boss</c>).</summary>
    TopBoss,

    /// <summary>Top Guild (<c>top_guild</c>).</summary>
    TopGuild,
}

/// <summary>Lifecycle state of a weekly ranking snapshot.</summary>
public enum WeeklySnapshotState
{
    /// <summary>Snapshot has been committed and is ready for payout.</summary>
    Snapshotted,

    /// <summary>Payout distribution is in progress.</summary>
    Distributing,

    /// <summary>All eligible winners have been paid into Gift Box.</summary>
    Distributed,

    /// <summary>Skipped because Hub switch was OFF.</summary>
    SkippedHubOff,

    /// <summary>Skipped because host or category switch was OFF.</summary>
    SkippedHostOff,
}

/// <summary>Guild payout recipient policy.</summary>
public enum GuildRewardRecipientPolicy
{
    /// <summary>Deliver guild reward to Guild Master Gift Box (<c>Alt+G</c>).</summary>
    GuildMasterGiftBox,

    /// <summary>Split coin/zen rewards across active guild members' Gift Boxes (<c>Alt+G</c>).</summary>
    SplitActiveMembersGiftBox,
}

/// <summary>Privacy opt-out mode for public leaderboard display.</summary>
public enum WeeklyRankingOptOutMode
{
    /// <summary>Hide player name/row from public leaderboard while keeping reward eligibility.</summary>
    HidePublicNameKeepEligibility,

    /// <summary>Exclude opted-out account from both public leaderboard and reward ranking.</summary>
    ExcludeFromPublicAndRanking,
}

/// <summary>Candidate entry for weekly ranking evaluation.</summary>
public sealed record WeeklyRankingCandidate(
    Guid AccountId,
    string AccountHash,
    string DisplayName,
    long Score,
    DateTimeOffset AchievedAtUtc,
    int Level,
    bool IsBanned = false,
    bool IsGm = false,
    bool IsBot = false,
    bool IsSoftDeleted = false,
    Guid? GuildMasterAccountId = null,
    IReadOnlyList<Guid>? GuildActiveMemberAccountIds = null);

/// <summary>Configuration for Automated Weekly Rankings (<c>engagement:weekly-rankings</c>).</summary>
public sealed class WeeklyRankingsConfig
{
    /// <summary>Gets or sets whether the host enabled Weekly Rankings (default <c>false</c>).</summary>
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the target realm.</summary>
    public EngagementRealmId Realm { get; set; } = EngagementRealmId.S6;

    /// <summary>Gets or sets whether Top Reset is enabled.</summary>
    public bool TopResetEnabled { get; set; } = true;

    /// <summary>Gets or sets whether Top PK is enabled.</summary>
    public bool TopPkEnabled { get; set; } = true;

    /// <summary>Gets or sets whether Top Boss is enabled.</summary>
    public bool TopBossEnabled { get; set; } = true;

    /// <summary>Gets or sets whether Top Guild is enabled.</summary>
    public bool TopGuildEnabled { get; set; } = true;

    /// <summary>Gets or sets the minimum activity score threshold (<c>&gt;= 1</c>).</summary>
    public long MinActivityThreshold { get; set; } = 1;

    /// <summary>Gets or sets the maximum number of ranked winners (<c>1..100</c>).</summary>
    public int TopN { get; set; } = 10;

    /// <summary>Gets or sets the guild reward recipient policy.</summary>
    public GuildRewardRecipientPolicy GuildRewardRecipientPolicy { get; set; } = GuildRewardRecipientPolicy.GuildMasterGiftBox;

    /// <summary>Gets or sets the privacy opt-out mode.</summary>
    public WeeklyRankingOptOutMode OptOutMode { get; set; } = WeeklyRankingOptOutMode.HidePublicNameKeepEligibility;

    /// <summary>Gets or sets opted-out lowercase hex account hashes.</summary>
    public HashSet<string> ExcludedOptOutAccounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets rewards keyed by 1-based rank.</summary>
    public Dictionary<int, GiftCodeReward> RewardTiers { get; set; } = new();

    /// <summary>Gets or sets whether Classic realm lacks eligible bosses for <c>top_boss</c>.</summary>
    public bool ClassicHasEligibleBosses { get; set; }

    /// <summary>Returns <c>true</c> when <paramref name="category"/> is enabled by host and realm rules.</summary>
    /// <param name="category">The ranking category.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public bool IsCategoryEnabled(WeeklyRankingCategory category) => category switch
    {
        WeeklyRankingCategory.TopReset => this.TopResetEnabled,
        WeeklyRankingCategory.TopPk => this.TopPkEnabled,
        WeeklyRankingCategory.TopBoss => this.TopBossEnabled && (this.Realm != EngagementRealmId.Classic || this.ClassicHasEligibleBosses),
        WeeklyRankingCategory.TopGuild => this.TopGuildEnabled,
        _ => false,
    };

    /// <summary>Converts <see cref="WeeklyRankingCategory"/> to its canonical contract slug.</summary>
    /// <param name="category">Category enum.</param>
    /// <returns>Canonical slug.</returns>
    public static string CategorySlug(WeeklyRankingCategory category) => category switch
    {
        WeeklyRankingCategory.TopReset => "top_reset",
        WeeklyRankingCategory.TopPk => "top_pk",
        WeeklyRankingCategory.TopBoss => "top_boss",
        WeeklyRankingCategory.TopGuild => "top_guild",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unsupported ranking category."),
    };
}

/// <summary>Committed winner entry inside an immutable weekly snapshot.</summary>
public sealed class WeeklySnapshotWinner
{
    /// <summary>Gets or sets the 1-based rank.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("rank")]
    public int Rank { get; set; }

    /// <summary>Gets or sets the winner account identifier.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("accountId")]
    public Guid AccountId { get; set; }

    /// <summary>Gets or sets the lowercase hex account hash.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("accountHash")]
    public string AccountHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the winner display name.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the recorded score.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("score")]
    public long Score { get; set; }

    /// <summary>Gets or sets the active guild member account identifiers for guild payouts.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("guildActiveMemberAccountIds")]
    public IReadOnlyList<Guid> GuildActiveMemberAccountIds { get; set; } = [];
}

/// <summary>Immutable weekly ranking snapshot record.</summary>
public sealed class WeeklyRankingSnapshot
{
    /// <summary>Gets or sets the snapshot scope key (<c>realm:category:weekKey</c>).</summary>
    [System.Text.Json.Serialization.JsonPropertyName("snapshotKey")]
    public string SnapshotKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the realm slug.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("realmSlug")]
    public string RealmSlug { get; set; } = string.Empty;

    /// <summary>Gets or sets the category slug.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("categorySlug")]
    public string CategorySlug { get; set; } = string.Empty;

    /// <summary>Gets or sets the ISO week key (<c>YYYY-Www</c>).</summary>
    [System.Text.Json.Serialization.JsonPropertyName("weekKey")]
    public string WeekKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical lowercase 64-hex SHA-256 hash of sorted winners.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("snapshotHashSha256")]
    public string SnapshotHashSha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the current snapshot lifecycle state.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("state")]
    public WeeklySnapshotState State { get; set; }

    /// <summary>Gets or sets the committed winners.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("winners")]
    public List<WeeklySnapshotWinner> Winners { get; set; } = [];
}

/// <summary>Privacy-safe public leaderboard row (zero raw IP, login, or email).</summary>
public sealed record PublicWeeklyRankingRow(
    int Rank,
    string AccountHash,
    string DisplayName,
    long Score);
