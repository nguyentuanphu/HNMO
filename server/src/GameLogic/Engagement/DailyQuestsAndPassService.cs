// <copyright file="DailyQuestsAndPassService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Engagement;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.Persistence;
using HNMO.Security.Core;

/// <summary>
/// Server-side coordinator for <c>engagement:daily-quests-pass</c>: fail-closed Hub B1 gating,
/// <c>Australia/Sydney</c> 00:00 DST-safe resets, Classic <c>0.97d</c> purity guard, free-only pass,
/// and idempotent Gift Box (<c>Alt+G</c>) delivery.
/// </summary>
public sealed class DailyQuestsAndPassService
{
    /// <summary>Player-state feature key for daily quest progress rows.</summary>
    public const string ProgressFeature = "engagement.dailyProgress";

    /// <summary>Player-state feature key for free pass season points.</summary>
    public const string PassPointsFeature = "engagement.passPoints";

    /// <summary>Player-state feature key for idempotent pass milestone claims.</summary>
    public const string PassClaimFeature = "engagement.passClaim";

    private static readonly Regex AccountHashRegex = new("^[0-9a-f]{16,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex GitHubWordRegex = new("[gG][iI][tT][hH][uU][bB]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IHnmoPlayerStateRowBackend _backend;
    private readonly GiftBoxDispatch _giftBoxDispatch;
    private readonly Func<TimeZoneInfo> _timeZoneProvider;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="DailyQuestsAndPassService"/> class.</summary>
    /// <param name="backend">The player-state row backend.</param>
    /// <param name="timeZoneProvider">Optional host timezone provider; defaults to <see cref="EngagementPolicyHelper.ResolveHostTimeZone"/>.</param>
    public DailyQuestsAndPassService(IHnmoPlayerStateRowBackend backend, Func<TimeZoneInfo>? timeZoneProvider = null)
    {
        this._backend = backend ?? throw new ArgumentNullException(nameof(backend));
        this._giftBoxDispatch = new GiftBoxDispatch(backend);
        this._timeZoneProvider = timeZoneProvider ?? (() => EngagementPolicyHelper.ResolveHostTimeZone());
    }

    /// <summary>Validates config invariants (free-only, Classic 0.97d purity, 0 GitHub links).</summary>
    /// <param name="config">Candidate configuration.</param>
    /// <param name="error">Validation error code if invalid.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool ValidateConfig(DailyQuestsAndPassConfig config, out string error)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.PaidTrackEnabled)
        {
            error = "paid_track_forbidden";
            return false;
        }

        if (config.EnforceFeatureGates)
        {
            error = "enforce_feature_gates_must_be_false";
            return false;
        }

        if (string.IsNullOrWhiteSpace(config.SeasonKey) || config.DurationDays is < 7 or > 180)
        {
            error = "invalid_season_config";
            return false;
        }

        if (config.Quests.Count > 64 || config.Milestones.Count > 100)
        {
            error = "config_limit_exceeded";
            return false;
        }

        foreach (var q in config.Quests)
        {
            if (string.IsNullOrWhiteSpace(q.QuestId)
                || string.IsNullOrWhiteSpace(q.TitleEn) || string.IsNullOrWhiteSpace(q.TitleVi)
                || GitHubWordRegex.IsMatch(q.TitleEn) || GitHubWordRegex.IsMatch(q.TitleVi)
                || q.TargetCount < 1 || q.PointsReward < 0)
            {
                error = "invalid_quest_definition";
                return false;
            }

            if (config.Realm == EngagementRealmId.Classic
                && (DailyQuestsAndPassConfig.IsPost097dObjective(q.ObjectiveKind) || q.UsesPost097dItemOrSkill))
            {
                error = "classic_purity_violation";
                return false;
            }
        }

        foreach (var m in config.Milestones)
        {
            if (m.Tier < 1 || m.RequiredPoints < 0 || m.Reward is null || m.Reward.IsEmpty
                || string.IsNullOrWhiteSpace(m.TitleEn) || string.IsNullOrWhiteSpace(m.TitleVi)
                || GitHubWordRegex.IsMatch(m.TitleEn) || GitHubWordRegex.IsMatch(m.TitleVi))
            {
                error = "invalid_milestone_definition";
                return false;
            }

            if (config.Realm == EngagementRealmId.Classic && m.Post097dItem)
            {
                error = "classic_purity_violation";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Evaluates whether Daily Quests &amp; Free Pass is effectively enabled.</summary>
    /// <param name="policy">Hub B1 policy state.</param>
    /// <param name="config">Host configuration.</param>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <param name="reason">Denial reason when disabled.</param>
    /// <returns><c>true</c> only when Hub, host, and config guards all pass.</returns>
    public static bool IsEffectivelyEnabled(
        EngagementHubPolicyState? policy,
        DailyQuestsAndPassConfig config,
        DateTimeOffset nowUtc,
        out string reason)
    {
        if (!EngagementPolicyHelper.IsHubFeatureEnabled(policy, EngagementPolicyHelper.DailyQuestsPassFeatureId, nowUtc, out reason))
        {
            return false;
        }

        if (!config.HostEnabled)
        {
            reason = "host_disabled";
            return false;
        }

        if (!ValidateConfig(config, out reason))
        {
            return false;
        }

        return true;
    }

    /// <summary>Records progress toward matching daily quests for the current <c>Australia/Sydney</c> date.</summary>
    /// <param name="accountId">Player account ID.</param>
    /// <param name="kind">Objective kind.</param>
    /// <param name="delta">Progress increment.</param>
    /// <param name="policy">Hub B1 policy state.</param>
    /// <param name="config">Host configuration.</param>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <returns>The progress update result.</returns>
    public DailyProgressResult RecordProgress(
        Guid accountId,
        DailyQuestObjectiveKind kind,
        int delta,
        EngagementHubPolicyState? policy,
        DailyQuestsAndPassConfig config,
        DateTimeOffset nowUtc,
        TimeZoneInfo? timeZone = null)
    {
        var dateKey = EngagementPolicyHelper.GetDateKey(nowUtc, timeZone ?? this._timeZoneProvider());
        if (accountId == Guid.Empty || delta <= 0)
        {
            return new DailyProgressResult(false, "invalid_request", dateKey, 0, 0);
        }

        if (!IsEffectivelyEnabled(policy, config, nowUtc, out var reason))
        {
            return new DailyProgressResult(false, reason, dateKey, 0, 0);
        }

        lock (this._gate)
        {
            var progressScope = $"{config.Realm.ToSlug()}:{dateKey}:{accountId:N}";
            var progressState = this.LoadRow<DailyAccountProgress>(ProgressFeature, progressScope) ?? new DailyAccountProgress();
            var pointsScope = $"{config.Realm.ToSlug()}:{config.SeasonKey}:{accountId:N}";
            var pointsState = this.LoadRow<PassPointsState>(PassPointsFeature, pointsScope) ?? new PassPointsState();

            var newlyCompleted = 0;
            var changed = false;
            foreach (var quest in config.Quests.Where(q => q.ObjectiveKind == kind))
            {
                progressState.Counts.TryGetValue(quest.QuestId, out var current);
                if (current >= quest.TargetCount)
                {
                    continue;
                }

                var next = Math.Min(quest.TargetCount, current + delta);
                progressState.Counts[quest.QuestId] = next;
                changed = true;

                if (next >= quest.TargetCount && progressState.CompletedQuestIds.Add(quest.QuestId))
                {
                    newlyCompleted++;
                    pointsState.Points += quest.PointsReward;
                }
            }

            if (changed)
            {
                var utc = nowUtc.UtcDateTime;
                var upserts = new List<HnmoFeatureRow>
                {
                    new(ProgressFeature, progressScope, JsonSerializer.Serialize(progressState, JsonOptions), utc),
                };
                if (newlyCompleted > 0)
                {
                    upserts.Add(new(PassPointsFeature, pointsScope, JsonSerializer.Serialize(pointsState, JsonOptions), utc));
                }

                this._backend.UpsertBatch(upserts, []);
            }

            return new DailyProgressResult(true, "ok", dateKey, newlyCompleted, pointsState.Points);
        }
    }

    /// <summary>
    /// Claims a Free Battle Pass milestone tier idempotently and delivers the reward via Gift Box (<c>Alt+G</c>)
    /// with <c>expiresAtUtc: null</c> so bag-full overflow never expires.
    /// </summary>
    /// <param name="accountId">Player account ID.</param>
    /// <param name="accountHash16">16..64 lowercase hex account hash.</param>
    /// <param name="tier">Milestone tier number.</param>
    /// <param name="policy">Hub B1 policy state.</param>
    /// <param name="config">Host configuration.</param>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <returns>The claim result.</returns>
    public FreePassClaimResult ClaimMilestone(
        Guid accountId,
        string accountHash16,
        int tier,
        EngagementHubPolicyState? policy,
        DailyQuestsAndPassConfig config,
        DateTimeOffset nowUtc)
    {
        if (accountId == Guid.Empty || string.IsNullOrWhiteSpace(accountHash16) || !AccountHashRegex.IsMatch(accountHash16))
        {
            return new FreePassClaimResult(false, "invalid_account", string.Empty, null);
        }

        var claimKey = $"eng-pass:{config.Realm.ToSlug()}:{config.SeasonKey}:{accountHash16}:tier-{tier}";
        if (!IsEffectivelyEnabled(policy, config, nowUtc, out var reason))
        {
            return new FreePassClaimResult(false, $"freeze_claims_{reason}", claimKey, null);
        }

        var milestone = config.Milestones.FirstOrDefault(m => m.Tier == tier);
        if (milestone is null)
        {
            return new FreePassClaimResult(false, "milestone_not_found", claimKey, null);
        }

        lock (this._gate)
        {
            var existingClaim = this.FindRow(PassClaimFeature, claimKey);
            if (existingClaim is not null)
            {
                return new FreePassClaimResult(false, "already_claimed", claimKey, EngagementPolicyHelper.DeriveDeterministicGuid(claimKey));
            }

            var pointsScope = $"{config.Realm.ToSlug()}:{config.SeasonKey}:{accountId:N}";
            var pointsState = this.LoadRow<PassPointsState>(PassPointsFeature, pointsScope) ?? new PassPointsState();
            if (pointsState.Points < milestone.RequiredPoints)
            {
                return new FreePassClaimResult(false, "insufficient_points", claimKey, null);
            }

            var sendId = EngagementPolicyHelper.DeriveDeterministicGuid(claimKey);
            var utc = nowUtc.UtcDateTime;
            this._giftBoxDispatch.Send(
                id: sendId,
                actor: EngagementPolicyHelper.DailyQuestsPassFeatureId,
                reason: claimKey,
                accountIds: [accountId],
                titleEn: milestone.TitleEn,
                titleVi: milestone.TitleVi,
                messageEn: $"Free Pass Tier {tier} reward ({config.SeasonKey}).",
                messageVi: $"Phần thưởng Thẻ miễn phí bậc {tier} ({config.SeasonKey}).",
                reward: milestone.Reward,
                nowUtc: utc,
                expiresAtUtc: null,
                isBound: true);

            var claimRecord = new PassClaimRecord
            {
                AccountId = accountId,
                Tier = tier,
                GiftBoxSendId = sendId,
                ClaimedAtUtc = utc,
            };
            this._backend.UpsertBatch(
                [new(PassClaimFeature, claimKey, JsonSerializer.Serialize(claimRecord, JsonOptions), utc)],
                []);

            return new FreePassClaimResult(true, "claimed", claimKey, sendId);
        }
    }

    /// <summary>Reads the player's current season points and claimed milestone tiers.</summary>
    /// <param name="accountId">Player account ID.</param>
    /// <param name="accountHash16">16..64 lowercase hex account hash.</param>
    /// <param name="config">Host configuration.</param>
    /// <returns>Current points and claimed tier set.</returns>
    public (int Points, HashSet<int> ClaimedTiers) GetPassProgress(
        Guid accountId,
        string accountHash16,
        DailyQuestsAndPassConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (this._gate)
        {
            var pointsScope = $"{config.Realm.ToSlug()}:{config.SeasonKey}:{accountId:N}";
            var points = (this.LoadRow<PassPointsState>(PassPointsFeature, pointsScope) ?? new PassPointsState()).Points;
            var prefix = $"eng-pass:{config.Realm.ToSlug()}:{config.SeasonKey}:{accountHash16}:tier-";
            var claimed = new HashSet<int>();
            foreach (var row in this._backend.LoadAll(PassClaimFeature))
            {
                if (row.ScopeId.StartsWith(prefix, StringComparison.Ordinal)
                    && int.TryParse(row.ScopeId.AsSpan(prefix.Length), out var tier))
                {
                    claimed.Add(tier);
                }
            }

            return (points, claimed);
        }
    }

    /// <summary>Reads the player's current daily quest progress for <paramref name="nowUtc"/>.</summary>
    /// <param name="accountId">Player account ID.</param>
    /// <param name="config">Host configuration.</param>
    /// <param name="nowUtc">Authoritative UTC timestamp.</param>
    /// <returns>Per-quest progress rows.</returns>
    public IReadOnlyList<(DailyQuestDefinition Quest, int Current, bool Completed)> GetDailyQuestProgress(
        Guid accountId,
        DailyQuestsAndPassConfig config,
        DateTimeOffset nowUtc,
        TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var dateKey = EngagementPolicyHelper.GetDateKey(nowUtc, timeZone ?? this._timeZoneProvider());
        var progressScope = $"{config.Realm.ToSlug()}:{dateKey}:{accountId:N}";
        lock (this._gate)
        {
            var state = this.LoadRow<DailyAccountProgress>(ProgressFeature, progressScope) ?? new DailyAccountProgress();
            return config.Quests
                .Select(q => (
                    Quest: q,
                    Current: state.Counts.TryGetValue(q.QuestId, out var c) ? Math.Min(c, q.TargetCount) : 0,
                    Completed: state.CompletedQuestIds.Contains(q.QuestId)))
                .ToList();
        }
    }

    private HnmoFeatureRow? FindRow(string feature, string scopeId)
        => this._backend.LoadAll(feature).FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));

    private T? LoadRow<T>(string feature, string scopeId)
        where T : class
    {
        var row = this.FindRow(feature, scopeId);
        return row is null ? null : JsonSerializer.Deserialize<T>(row.PayloadJson, JsonOptions);
    }

    private sealed class DailyAccountProgress
    {
        [System.Text.Json.Serialization.JsonPropertyName("counts")]
        public Dictionary<string, int> Counts { get; set; } = new(StringComparer.Ordinal);

        [System.Text.Json.Serialization.JsonPropertyName("completedQuestIds")]
        public HashSet<string> CompletedQuestIds { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class PassPointsState
    {
        [System.Text.Json.Serialization.JsonPropertyName("points")]
        public int Points { get; set; }
    }

    private sealed class PassClaimRecord
    {
        [System.Text.Json.Serialization.JsonPropertyName("accountId")]
        public Guid AccountId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("tier")]
        public int Tier { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("giftBoxSendId")]
        public Guid GiftBoxSendId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("claimedAtUtc")]
        public DateTime ClaimedAtUtc { get; set; }
    }
}
