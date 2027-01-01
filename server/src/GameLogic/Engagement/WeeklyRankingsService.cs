// <copyright file="WeeklyRankingsService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Engagement;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Persistence;
using HNMO.Security.Core;

/// <summary>
/// Server-side coordinator for <c>engagement:weekly-rankings</c>: <c>Sunday 23:59</c> <c>Australia/Sydney</c>
/// DST-safe scheduling, mandatory exclusions, immutable SHA-256 snapshots, restart-safe Gift Box (<c>Alt+G</c>)
/// payout distribution, and opt-out privacy filtering.
/// </summary>
public sealed class WeeklyRankingsService
{
    /// <summary>Player-state feature key for committed weekly ranking snapshots.</summary>
    public const string SnapshotFeature = "engagement.weeklySnapshot";

    /// <summary>Player-state feature key for idempotent per-recipient weekly payouts.</summary>
    public const string PayoutFeature = "engagement.weeklyPayout";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IHnmoPlayerStateRowBackend _backend;
    private readonly GiftBoxDispatch _giftBoxDispatch;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="WeeklyRankingsService"/> class.</summary>
    /// <param name="backend">The player-state row backend.</param>
    public WeeklyRankingsService(IHnmoPlayerStateRowBackend backend)
    {
        this._backend = backend ?? throw new ArgumentNullException(nameof(backend));
        this._giftBoxDispatch = new GiftBoxDispatch(backend);
    }

    /// <summary>
    /// Checks whether the <c>Sunday 23:59</c> cutover for the current local week in the host's timezone has been reached.
    /// </summary>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <param name="weekKey">Outputs the <c>YYYY-Www</c> key.</param>
    /// <param name="timeZone">Optional host timezone; defaults to <see cref="EngagementPolicyHelper.ResolveHostTimeZone"/>.</param>
    /// <returns><c>true</c> on Sunday at or after 23:59 local time.</returns>
    public static bool IsSundayCutoverWindow(DateTimeOffset nowUtc, out string weekKey, TimeZoneInfo? timeZone = null)
    {
        var info = EngagementPolicyHelper.GetWeekInfo(nowUtc, timeZone);
        weekKey = info.WeekKey;
        return info.LocalTime.DayOfWeek == DayOfWeek.Sunday
            && (info.LocalTime.Hour > 23 || (info.LocalTime.Hour == 23 && info.LocalTime.Minute >= 59));
    }

    /// <summary>
    /// Creates an immutable snapshot for <paramref name="category"/> and <paramref name="weekKey"/>,
    /// refusing duplicate snapshots for the same <c>(realm, category, weekKey)</c>.
    /// </summary>
    /// <param name="category">Ranking category.</param>
    /// <param name="weekKey">Canonical <c>YYYY-Www</c> week key.</param>
    /// <param name="candidates">Candidate entries.</param>
    /// <param name="policy">Hub B1 policy state.</param>
    /// <param name="config">Host configuration.</param>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <returns>The created or existing snapshot, plus whether a new snapshot was committed.</returns>
    public (WeeklyRankingSnapshot Snapshot, bool CreatedNew) CreateSnapshot(
        WeeklyRankingCategory category,
        string weekKey,
        IEnumerable<WeeklyRankingCandidate> candidates,
        EngagementHubPolicyState? policy,
        WeeklyRankingsConfig config,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(weekKey);

        var realmSlug = config.Realm.ToSlug();
        var catSlug = WeeklyRankingsConfig.CategorySlug(category);
        var snapshotKey = $"{realmSlug}:{catSlug}:{weekKey}";

        lock (this._gate)
        {
            var existing = this.LoadSnapshot(snapshotKey);
            if (existing is not null)
            {
                return (existing, false);
            }

            if (!EngagementPolicyHelper.IsHubFeatureEnabled(policy, EngagementPolicyHelper.WeeklyRankingsFeatureId, nowUtc, out _))
            {
                var skipped = new WeeklyRankingSnapshot
                {
                    SnapshotKey = snapshotKey,
                    RealmSlug = realmSlug,
                    CategorySlug = catSlug,
                    WeekKey = weekKey,
                    State = WeeklySnapshotState.SkippedHubOff,
                };
                this.SaveSnapshot(skipped, nowUtc.UtcDateTime);
                return (skipped, true);
            }

            if (!config.HostEnabled || !config.IsCategoryEnabled(category))
            {
                var skipped = new WeeklyRankingSnapshot
                {
                    SnapshotKey = snapshotKey,
                    RealmSlug = realmSlug,
                    CategorySlug = catSlug,
                    WeekKey = weekKey,
                    State = WeeklySnapshotState.SkippedHostOff,
                };
                this.SaveSnapshot(skipped, nowUtc.UtcDateTime);
                return (skipped, true);
            }

            var topN = Math.Clamp(config.TopN, 1, 100);
            var minThreshold = Math.Max(1L, config.MinActivityThreshold);

            var sorted = candidates
                .Where(c => c.AccountId != Guid.Empty
                    && !c.IsBanned
                    && !c.IsGm
                    && !c.IsBot
                    && !c.IsSoftDeleted
                    && c.Score >= minThreshold
                    && (config.OptOutMode != WeeklyRankingOptOutMode.ExcludeFromPublicAndRanking
                        || !config.ExcludedOptOutAccounts.Contains(c.AccountHash)))
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.AchievedAtUtc)
                .ThenByDescending(c => c.Level)
                .ThenBy(c => c.DisplayName, StringComparer.Ordinal)
                .Take(topN)
                .Select((c, idx) => new WeeklySnapshotWinner
                {
                    Rank = idx + 1,
                    AccountId = c.GuildMasterAccountId is { } gm && gm != Guid.Empty && category == WeeklyRankingCategory.TopGuild ? gm : c.AccountId,
                    AccountHash = c.AccountHash.ToLowerInvariant(),
                    DisplayName = c.DisplayName,
                    Score = c.Score,
                    GuildActiveMemberAccountIds = c.GuildActiveMemberAccountIds ?? [],
                })
                .ToList();

            var canonical = string.Join(
                "\n",
                sorted.Select(w => string.Create(CultureInfo.InvariantCulture, $"{w.Rank}|{w.AccountHash}|{w.Score}")));
            var hashHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

            var snapshot = new WeeklyRankingSnapshot
            {
                SnapshotKey = snapshotKey,
                RealmSlug = realmSlug,
                CategorySlug = catSlug,
                WeekKey = weekKey,
                SnapshotHashSha256 = hashHex,
                State = WeeklySnapshotState.Snapshotted,
                Winners = sorted,
            };

            this.SaveSnapshot(snapshot, nowUtc.UtcDateTime);
            return (snapshot, true);
        }
    }

    /// <summary>
    /// Distributes rewards for a committed snapshot (or resumes an interrupted <see cref="WeeklySnapshotState.Distributing"/> run)
    /// without ever double-paying already recorded ranks.
    /// </summary>
    /// <param name="snapshotKey">The snapshot key (<c>realm:category:weekKey</c>).</param>
    /// <param name="policy">Hub B1 policy state.</param>
    /// <param name="config">Host configuration.</param>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <param name="maxDeliveriesThisPass">Optional cap for simulating crash mid-distribution in tests.</param>
    /// <returns>Number of newly delivered Gift Box payouts in this pass.</returns>
    public int DistributeSnapshot(
        string snapshotKey,
        EngagementHubPolicyState? policy,
        WeeklyRankingsConfig config,
        DateTimeOffset nowUtc,
        int? maxDeliveriesThisPass = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotKey);
        ArgumentNullException.ThrowIfNull(config);

        if (!EngagementPolicyHelper.IsHubFeatureEnabled(policy, EngagementPolicyHelper.WeeklyRankingsFeatureId, nowUtc, out _)
            || !config.HostEnabled)
        {
            return 0;
        }

        lock (this._gate)
        {
            var snapshot = this.LoadSnapshot(snapshotKey);
            if (snapshot is null
                || snapshot.State is WeeklySnapshotState.Distributed or WeeklySnapshotState.SkippedHubOff or WeeklySnapshotState.SkippedHostOff)
            {
                return 0;
            }

            var payoutRows = new List<HnmoFeatureRow>();
            var delivered = 0;
            var allWinnersProcessed = true;
            foreach (var winner in snapshot.Winners)
            {
                if (maxDeliveriesThisPass is { } cap && delivered >= cap)
                {
                    allWinnersProcessed = false;
                    break;
                }

                if (!config.RewardTiers.TryGetValue(winner.Rank, out var reward) || reward.IsEmpty)
                {
                    continue;
                }

                var targets = ResolvePayoutTargets(snapshot.CategorySlug, config.GuildRewardRecipientPolicy, winner, reward);
                var anyDeliveredForWinner = false;
                foreach (var (targetAccountId, targetHash, targetReward) in targets)
                {
                    if (targetReward.IsEmpty)
                    {
                        continue;
                    }

                    var distKey = $"weekly-rank:{snapshot.RealmSlug}:{snapshot.CategorySlug}:{snapshot.WeekKey}:{winner.Rank}:{targetHash}";
                    if (this.FindRow(PayoutFeature, distKey) is not null)
                    {
                        continue;
                    }

                    var sendId = EngagementPolicyHelper.DeriveDeterministicGuid(distKey);
                    var utc = nowUtc.UtcDateTime;
                    this._giftBoxDispatch.Send(
                        id: sendId,
                        actor: EngagementPolicyHelper.WeeklyRankingsFeatureId,
                        reason: distKey,
                        accountIds: [targetAccountId],
                        titleEn: $"Weekly Ranking #{winner.Rank} ({snapshot.WeekKey})",
                        titleVi: $"Xếp hạng tuần #{winner.Rank} ({snapshot.WeekKey})",
                        messageEn: $"Reward for rank #{winner.Rank} in {snapshot.CategorySlug}.",
                        messageVi: $"Phần thưởng hạng #{winner.Rank} mục {snapshot.CategorySlug}.",
                        reward: targetReward,
                        nowUtc: utc,
                        expiresAtUtc: null,
                        isBound: true);

                    payoutRows.Add(new(PayoutFeature, distKey, JsonSerializer.Serialize(new WeeklyPayoutRecord { SendId = sendId, Utc = utc }, JsonOptions), utc));

                    anyDeliveredForWinner = true;
                }

                if (anyDeliveredForWinner)
                {
                    delivered++;
                }
            }

            if (allWinnersProcessed)
            {
                snapshot.State = WeeklySnapshotState.Distributed;
            }
            else if (snapshot.State == WeeklySnapshotState.Snapshotted)
            {
                snapshot.State = WeeklySnapshotState.Distributing;
            }

            payoutRows.Add(new(SnapshotFeature, snapshot.SnapshotKey, JsonSerializer.Serialize(snapshot, JsonOptions), nowUtc.UtcDateTime));
            this._backend.UpsertBatch(payoutRows, []);

            return delivered;
        }
    }

    /// <summary>
    /// Returns the privacy-safe public leaderboard for <paramref name="snapshotKey"/>,
    /// filtering out opted-out accounts before public display.
    /// </summary>
    /// <param name="snapshotKey">The snapshot key.</param>
    /// <param name="config">Host configuration.</param>
    /// <returns>Public leaderboard rows with zero raw IPs, logins, or emails.</returns>
    public IReadOnlyList<PublicWeeklyRankingRow> GetPublicLeaderboard(string snapshotKey, WeeklyRankingsConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (this._gate)
        {
            var snapshot = this.LoadSnapshot(snapshotKey);
            if (snapshot is null
                || snapshot.State is WeeklySnapshotState.SkippedHubOff or WeeklySnapshotState.SkippedHostOff)
            {
                return [];
            }

            return snapshot.Winners
                .Where(w => !config.ExcludedOptOutAccounts.Contains(w.AccountHash))
                .Select(w => new PublicWeeklyRankingRow(w.Rank, w.AccountHash, w.DisplayName, w.Score))
                .ToList();
        }
    }

    private static List<(Guid AccountId, string Hash16, GiftCodeReward Reward)> ResolvePayoutTargets(
        string categorySlug,
        GuildRewardRecipientPolicy guildPolicy,
        WeeklySnapshotWinner winner,
        GiftCodeReward baseReward)
    {
        if (string.Equals(categorySlug, "top_guild", StringComparison.Ordinal)
            && guildPolicy == GuildRewardRecipientPolicy.SplitActiveMembersGiftBox
            && winner.GuildActiveMemberAccountIds.Count > 0)
        {
            var count = winner.GuildActiveMemberAccountIds.Count;
            var splitCoins = baseReward.Coins / count;
            var coinRemainder = baseReward.Coins % count;
            var splitZen = baseReward.Zen / count;
            var zenRemainder = baseReward.Zen % count;
            var list = new List<(Guid, string, GiftCodeReward)>(count);
            for (var i = 0; i < count; i++)
            {
                var memberId = winner.GuildActiveMemberAccountIds[i];
                var memberReward = new GiftCodeReward
                {
                    Coins = splitCoins + (i < coinRemainder ? 1 : 0),
                    CoinType = baseReward.CoinType,
                    Zen = splitZen + (i < zenRemainder ? 1 : 0),
                    Items = i == 0 ? baseReward.Items : [],
                };
                list.Add((memberId, memberId.ToString("N")[..16], memberReward));
            }

            return list;
        }

        var hash16 = winner.AccountHash.Length >= 16 ? winner.AccountHash[..16] : winner.AccountHash;
        return [(winner.AccountId, hash16, baseReward)];
    }

    private HnmoFeatureRow? FindRow(string feature, string scopeId)
        => this._backend.LoadAll(feature).FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));

    private WeeklyRankingSnapshot? LoadSnapshot(string snapshotKey)
    {
        var row = this.FindRow(SnapshotFeature, snapshotKey);
        return row is null ? null : JsonSerializer.Deserialize<WeeklyRankingSnapshot>(row.PayloadJson, JsonOptions);
    }

    private void SaveSnapshot(WeeklyRankingSnapshot snapshot, DateTime utc)
        => this._backend.UpsertBatch(
            [new(SnapshotFeature, snapshot.SnapshotKey, JsonSerializer.Serialize(snapshot, JsonOptions), utc)],
            []);

    private sealed class WeeklyPayoutRecord
    {
        [System.Text.Json.Serialization.JsonPropertyName("sendId")]
        public Guid SendId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("utc")]
        public DateTime Utc { get; set; }
    }
}
