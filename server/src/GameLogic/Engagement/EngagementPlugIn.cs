// <copyright file="EngagementPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Engagement;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Security.Core;

/// <summary>
/// Wires <see cref="DailyQuestsAndPassService"/> and <see cref="WeeklyRankingsService"/> into
/// <see cref="IGameContext"/> lifecycle events (monster/boss/PK kills, events, crafting, resets,
/// sign-in, weekly Sunday 23:59 Sydney timer) and the player Missions (<c>J</c>) window.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EngagementPlugIn_Name), Description = nameof(PlugInResources.EngagementPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8D4F3E21-9A6B-4C72-B512-3F8E9D1A4C70")]
public sealed class EngagementPlugIn :
    IAttackableGotKilledPlugIn,
    IMiniGameEndedPlugIn,
    IItemCraftedPlugIn,
    IPlayerStateChangedPlugIn,
    IPeriodicTaskPlugIn
{
    private const string WeeklyScoreFeature = "engagement.weeklyScore";
    private const string DailyPkPairsFeature = "engagement.dailyPkPairs";
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly PerServerSchedule _schedule = new(TickInterval);
    private readonly IHnmoPlayerStateRowBackend? _injectedBackend;
    private readonly Func<EngagementHubPolicyState?>? _policyProvider;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _scoreGate = new();
    private readonly Func<TimeZoneInfo> _timeZoneProvider;
    private DailyQuestsAndPassService? _dailyService;
    private WeeklyRankingsService? _weeklyService;

    /// <summary>Initializes a new instance of the <see cref="EngagementPlugIn"/> class.</summary>
    public EngagementPlugIn()
        : this(null, null, null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="EngagementPlugIn"/> class with test dependencies.</summary>
    /// <param name="backend">Player-state backend.</param>
    /// <param name="policyProvider">Optional Hub policy provider.</param>
    /// <param name="utcNow">Optional UTC clock.</param>
    /// <param name="timeZoneProvider">Optional host timezone provider.</param>
    internal EngagementPlugIn(
        IHnmoPlayerStateRowBackend? backend,
        Func<EngagementHubPolicyState?>? policyProvider,
        Func<DateTimeOffset>? utcNow,
        Func<TimeZoneInfo>? timeZoneProvider = null)
    {
        this._injectedBackend = backend;
        this._policyProvider = policyProvider;
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._timeZoneProvider = timeZoneProvider ?? (() => EngagementPolicyHelper.ResolveHostTimeZone());
    }

    private IHnmoPlayerStateRowBackend Backend => this._injectedBackend
        ?? HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(
            Path.GetDirectoryName(DeveloperHub.StateFile) is { Length: > 0 } dir ? dir : Path.Combine(AppContext.BaseDirectory, "save"),
            HnmoStateStore.StateFileName));

    private DailyQuestsAndPassService DailyService => this._dailyService ??= new DailyQuestsAndPassService(this.Backend, this._timeZoneProvider);

    private WeeklyRankingsService WeeklyService => this._weeklyService ??= new WeeklyRankingsService(this.Backend);

    /// <summary>Gets the active <see cref="EngagementPlugIn"/> for <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plugin, or <see langword="null"/>.</returns>
    public static EngagementPlugIn? Get(IGameContext gameContext)
        => gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<EngagementPlugIn>().FirstOrDefault();

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (PlugIns.Arena.ArenaRules.Active)
        {
            return ValueTask.CompletedTask;
        }

        var killerPlayer = killer as Player ?? (killer as IPlayerSurrogate)?.Owner ?? (killer as Monster)?.SummonedBy;
        if (killerPlayer is null || killerPlayer.Account is not { IsBot: false } account)
        {
            return ValueTask.CompletedTask;
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        var realm = DetectRealm();
        var policy = this.CurrentPolicy();
        var dailyCfg = this.LoadDailyConfig(realm);

        if (killed is Monster { SummonedBy: null } monster)
        {
            if (monster.Definition.ObjectKind == NpcObjectKind.Guard)
            {
                return ValueTask.CompletedTask;
            }

            this.DailyService.RecordProgress(account.GetId(), DailyQuestObjectiveKind.MonsterKills, 1, policy, dailyCfg, now, killerPlayer.GameContext.ServerTimeZone);

            if (IsBossMonster(monster))
            {
                this.DailyService.RecordProgress(account.GetId(), DailyQuestObjectiveKind.BossHit, 1, policy, dailyCfg, now, killerPlayer.GameContext.ServerTimeZone);
                this.IncrementWeeklyScore(killerPlayer, WeeklyRankingCategory.TopBoss, 1, now);
            }
        }
        else if (killed is Player victim && victim != killerPlayer && victim.Account is { IsBot: false } victimAccount)
        {
            if (!IsSameMachineOrIp(killerPlayer, victim)
                && this.TryRecordDailyPkTarget(account.GetId(), victimAccount.GetId(), now, killerPlayer.GameContext.ServerTimeZone))
            {
                this.IncrementWeeklyScore(killerPlayer, WeeklyRankingCategory.TopPk, 1, now);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        if (PlugIns.Arena.ArenaRules.Active)
        {
            return ValueTask.CompletedTask;
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        var policy = this.CurrentPolicy();
        var cfg = this.LoadDailyConfig(DetectRealm());
        foreach (var player in finishers)
        {
            if (player.Account is not { IsBot: false } account)
            {
                continue;
            }

            this.DailyService.RecordProgress(account.GetId(), DailyQuestObjectiveKind.EventClear, 1, policy, cfg, now, player.GameContext.ServerTimeZone);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ItemCraftedAsync(Player player, CraftingResult result)
    {
        if (PlugIns.Arena.ArenaRules.Active || result != CraftingResult.Success || player.Account is not { IsBot: false } account)
        {
            return ValueTask.CompletedTask;
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        this.DailyService.RecordProgress(account.GetId(), DailyQuestObjectiveKind.CraftMix, 1, this.CurrentPolicy(), this.LoadDailyConfig(DetectRealm()), now, player.GameContext.ServerTimeZone);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (PlugIns.Arena.ArenaRules.Active
            || previousState != PlayerState.CharacterSelection
            || currentState != PlayerState.EnteredWorld
            || player.Account is not { IsBot: false })
        {
            return ValueTask.CompletedTask;
        }

        this.IncrementWeeklyScore(player, WeeklyRankingCategory.TopReset, 0, this._utcNow());
        return ValueTask.CompletedTask;
    }

    /// <summary>Records a completed character reset for Daily Quests and Weekly Top Reset.</summary>
    /// <param name="player">The player who completed a reset.</param>
    public void RecordReset(Player player)
    {
        if (PlugIns.Arena.ArenaRules.Active || player.Account is not { IsBot: false } account)
        {
            return;
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        this.DailyService.RecordProgress(account.GetId(), DailyQuestObjectiveKind.ResetComplete, 1, this.CurrentPolicy(), this.LoadDailyConfig(DetectRealm()), now, player.GameContext.ServerTimeZone);
        this.IncrementWeeklyScore(player, WeeklyRankingCategory.TopReset, 1, now);
    }

    private string? _checkedPrevWeekKey;

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (PlugIns.Arena.ArenaRules.Active || !this._schedule.TryStartRun(gameContext, TickInterval))
        {
            return ValueTask.CompletedTask;
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        var hostZone = this._timeZoneProvider();
        string weekKey;
        var isPrevWeekCheck = false;
        if (!WeeklyRankingsService.IsSundayCutoverWindow(now, out weekKey, hostZone))
        {
            var (currentWeekKey, _) = EngagementPolicyHelper.GetWeekInfo(now, hostZone);
            var (prevWeekKey, _) = EngagementPolicyHelper.GetWeekInfo(now.AddDays(-7), hostZone);
            if (string.Equals(prevWeekKey, currentWeekKey, StringComparison.Ordinal)
                || string.Equals(this._checkedPrevWeekKey, prevWeekKey, StringComparison.Ordinal))
            {
                return ValueTask.CompletedTask;
            }

            weekKey = prevWeekKey;
            isPrevWeekCheck = true;
        }

        var realm = DetectRealm();
        var policy = this.CurrentPolicy();
        var config = this.LoadWeeklyConfig(realm);
        var scores = this.LoadWeeklyScores(realm.ToSlug(), weekKey);

        foreach (var category in new[]
        {
            WeeklyRankingCategory.TopReset,
            WeeklyRankingCategory.TopPk,
            WeeklyRankingCategory.TopBoss,
        })
        {
            var catSlug = WeeklyRankingsConfig.CategorySlug(category);
            var candidates = scores
                .Where(s => string.Equals(s.CategorySlug, catSlug, StringComparison.Ordinal))
                .Select(s => new WeeklyRankingCandidate(
                    s.AccountId,
                    s.AccountHash,
                    s.DisplayName,
                    s.Score,
                    s.LastUpdatedUtc,
                    s.Level))
                .ToList();

            var (snapshot, _) = this.WeeklyService.CreateSnapshot(category, weekKey, candidates, policy, config, now);
            this.WeeklyService.DistributeSnapshot(snapshot.SnapshotKey, policy, config, now);
        }

        if (isPrevWeekCheck)
        {
            this._checkedPrevWeekKey = weekKey;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void ForceStart() => this._schedule.ForceStart();

    /// <summary>Claims a Free Battle Pass milestone tier for <paramref name="player"/> into Gift Box (<c>Alt+G</c>).</summary>
    /// <param name="player">The player.</param>
    /// <param name="tier">The milestone tier.</param>
    /// <returns>The claim result.</returns>
    public FreePassClaimResult ClaimPassTier(Player player, int tier)
    {
        if (PlugIns.Arena.ArenaRules.Active || player.Account is not { IsBot: false } account)
        {
            return new FreePassClaimResult(false, "invalid_account", string.Empty, null);
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        var hash16 = ComputeAccountHash(account.GetId())[..16];
        return this.DailyService.ClaimMilestone(account.GetId(), hash16, tier, this.CurrentPolicy(), this.LoadDailyConfig(DetectRealm()), now);
    }

    /// <summary>Builds the engagement state payload for the player Missions (<c>J</c>) window.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A serializable snapshot, or <see langword="null"/> when all engagement features are disabled.</returns>
    public object? BuildBoardSnapshot(Player player)
    {
        if (PlugIns.Arena.ArenaRules.Active || player.Account is not { IsBot: false } account)
        {
            return null;
        }

        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        var policy = this.CurrentPolicy();
        var realm = DetectRealm();
        var dailyCfg = this.LoadDailyConfig(realm);
        var weeklyCfg = this.LoadWeeklyConfig(realm);

        var dailyEnabled = DailyQuestsAndPassService.IsEffectivelyEnabled(policy, dailyCfg, now, out _);
        var weeklyEnabled = EngagementPolicyHelper.IsHubFeatureEnabled(policy, EngagementPolicyHelper.WeeklyRankingsFeatureId, now, out _)
            && weeklyCfg.HostEnabled;

        if (!dailyEnabled && !weeklyEnabled)
        {
            return null;
        }

        var hash16 = ComputeAccountHash(account.GetId())[..16];
        var (points, claimed) = dailyEnabled ? this.DailyService.GetPassProgress(account.GetId(), hash16, dailyCfg) : (0, new HashSet<int>());
        var questProgress = dailyEnabled ? this.DailyService.GetDailyQuestProgress(account.GetId(), dailyCfg, now) : [];

        return new
        {
            DailyQuestsEnabled = dailyEnabled,
            WeeklyRankingsEnabled = weeklyEnabled,
            SeasonKey = dailyCfg.SeasonKey,
            Quests = questProgress.Select(q => new
            {
                Id = q.Quest.QuestId,
                q.Quest.TitleEn,
                q.Quest.TitleVi,
                q.Current,
                Target = q.Quest.TargetCount,
                q.Completed,
                q.Quest.PointsReward,
            }).ToList(),
            Milestones = dailyEnabled
                ? dailyCfg.Milestones.Select(m =>
                {
                    var isClaimed = claimed.Contains(m.Tier);
                    return new
                    {
                        Id = $"eng-tier:{m.Tier}",
                        m.Tier,
                        Points = points,
                        m.RequiredPoints,
                        Claimed = isClaimed,
                        Claimable = !isClaimed && points >= m.RequiredPoints,
                        m.TitleEn,
                        m.TitleVi,
                    };
                }).ToList()
                : [],
        };
    }

    /// <summary>Formats a localized EN/VI refusal reason for a pass claim status code.</summary>
    /// <param name="statusCode">Status code returned by <see cref="DailyQuestsAndPassService.ClaimMilestone"/>.</param>
    /// <param name="isVi">Whether to return Vietnamese text.</param>
    /// <returns>Localized refusal message.</returns>
    public string FormatClaimRefusal(string statusCode, bool isVi)
    {
        if (string.Equals(statusCode, "already_claimed", StringComparison.Ordinal))
        {
            return isVi ? "Bạn đã nhận phần thưởng này rồi." : "You already claimed this reward.";
        }

        if (string.Equals(statusCode, "insufficient_points", StringComparison.Ordinal))
        {
            return isVi ? "Chưa đủ điểm Free Pass để nhận mốc này." : "Not enough Free Pass points to claim this tier.";
        }

        if (string.Equals(statusCode, "unknown_tier", StringComparison.Ordinal))
        {
            return isVi ? "Mốc phần thưởng không tồn tại." : "Unknown Free Pass tier.";
        }

        if (string.Equals(statusCode, "invalid_account", StringComparison.Ordinal))
        {
            return isVi ? "Tài khoản không hợp lệ để nhận thưởng." : "Invalid account for reward claim.";
        }

        if (statusCode.StartsWith("freeze_claims_", StringComparison.Ordinal))
        {
            return isVi ? "Tính năng nhận thưởng đang tạm khóa hoặc chưa bật." : "Reward claims are currently disabled or frozen.";
        }

        return isVi ? "Chưa thể nhận phần thưởng này lúc này." : "Cannot claim this reward right now.";
    }

    private static EngagementRealmId DetectRealm()
    {
        if (PlugIns.Arena.ArenaRules.Active)
        {
            return EngagementRealmId.Arena;
        }

        if (ClassicRules.Active)
        {
            return EngagementRealmId.Classic;
        }

        return HnmoSeasonInstance.IsSeasonNine
            ? EngagementRealmId.S9
            : EngagementRealmId.S6;
    }

    private static string ComputeAccountHash(Guid accountId)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accountId.ToString("N")))).ToLowerInvariant()[..32];

    private EngagementHubPolicyState? CurrentPolicy()
    {
        if (this._policyProvider is not null)
        {
            return this._policyProvider();
        }

        var state = HubFeatureGate.Default.CurrentPolicy;
        var realmSlug = DetectRealm().ToSlug();
        var disabled = new HashSet<string>(state.DisabledFeatures, StringComparer.OrdinalIgnoreCase);
        if (!HubFeatureGate.Default.IsRealmAllowed(realmSlug))
        {
            disabled.Add(EngagementPolicyHelper.DailyQuestsPassFeatureId);
            disabled.Add(EngagementPolicyHelper.WeeklyRankingsFeatureId);
        }

        foreach (var paused in HubFeatureGate.Default.GetHostPausedFeatures(realmSlug))
        {
            disabled.Add(paused);
        }

        return new EngagementHubPolicyState(
            state.Status,
            state.IsVerified,
            state.ExpiresAt,
            state.EnabledFeatures,
            [.. disabled],
            state.GlobalDisable);
    }

    private DailyQuestsAndPassConfig LoadDailyConfig(EngagementRealmId realm)
    {
        var hostEnabled = this.ReadHostFlag("dailyQuests", "hostEnabled", defaultValue: false);
        var seasonKey = SanitizeSeasonKey(this.ReadHostString("dailyQuests", "seasonKey"));
        var durationDays = Math.Clamp(this.ReadHostInt("dailyQuests", "durationDays", 30), 7, 180);
        var quests = new List<DailyQuestDefinition>
        {
            new("dq_kills", "Hunt 50 Monsters", "Săn 50 Quái vật", DailyQuestObjectiveKind.MonsterKills, 50, 25),
            new("dq_event", "Clear 1 Event", "Hoàn thành 1 Sự kiện", DailyQuestObjectiveKind.EventClear, 1, 25),
            new("dq_craft", "Chaos Mix 1 Time", "Ép đồ Chaos 1 lần", DailyQuestObjectiveKind.CraftMix, 1, 25),
        };
        if (!ClassicRules.Active)
        {
            quests.Add(new("dq_reset", "Complete 1 Reset", "Hoàn thành 1 lần Reset", DailyQuestObjectiveKind.ResetComplete, 1, 25));
        }

        return new DailyQuestsAndPassConfig
        {
            HostEnabled = hostEnabled,
            Realm = realm,
            SeasonKey = seasonKey,
            DurationDays = durationDays,
            Quests = quests,
            Milestones =
            [
                new FreePassMilestone(1, 25, "Free Pass Tier 1", "Thẻ miễn phí Bậc 1", new PlugIns.GiftCodes.GiftCodeReward { Zen = 100_000 }),
                new FreePassMilestone(2, 50, "Free Pass Tier 2", "Thẻ miễn phí Bậc 2", new PlugIns.GiftCodes.GiftCodeReward { Zen = 250_000 }),
                new FreePassMilestone(3, 100, "Free Pass Tier 3", "Thẻ miễn phí Bậc 3", new PlugIns.GiftCodes.GiftCodeReward { Zen = 500_000 }),
            ],
        };
    }

    private WeeklyRankingsConfig LoadWeeklyConfig(EngagementRealmId realm)
    {
        var optOutRaw = this.ReadHostString("weeklyRankings", "optOutMode");
        var optOutMode = string.Equals(optOutRaw, "exclude_from_public_and_ranking", StringComparison.Ordinal)
            ? WeeklyRankingOptOutMode.ExcludeFromPublicAndRanking
            : WeeklyRankingOptOutMode.HidePublicNameKeepEligibility;

        return new WeeklyRankingsConfig
        {
            HostEnabled = this.ReadHostFlag("weeklyRankings", "hostEnabled", defaultValue: false),
            Realm = realm,
            TopResetEnabled = this.ReadHostFlag("weeklyRankings", "topResetEnabled", defaultValue: true),
            TopPkEnabled = this.ReadHostFlag("weeklyRankings", "topPkEnabled", defaultValue: true),
            TopBossEnabled = this.ReadHostFlag("weeklyRankings", "topBossEnabled", defaultValue: true),
            TopGuildEnabled = this.ReadHostFlag("weeklyRankings", "topGuildEnabled", defaultValue: true),
            MinActivityThreshold = Math.Max(1, this.ReadHostLong("weeklyRankings", "minActivityThreshold", 1)),
            TopN = Math.Clamp(this.ReadHostInt("weeklyRankings", "topN", 10), 1, 100),
            OptOutMode = optOutMode,
            ExcludedOptOutAccounts = this.ReadHostStringSet("weeklyRankings", "excludedOptOutAccounts"),
            RewardTiers = Enumerable.Range(1, 10).ToDictionary(
                r => r,
                r => new PlugIns.GiftCodes.GiftCodeReward { Zen = Math.Max(100_000, (11 - r) * 100_000) }),
        };
    }

    private static string SanitizeSeasonKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "s1";
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 32)
        {
            return "s1";
        }

        foreach (var ch in trimmed)
        {
            if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '-')
            {
                return "s1";
            }
        }

        return trimmed;
    }

    private long ReadHostLong(string section, string property, long defaultValue)
    {
        try
        {
            var json = this.ReadSettingsJsonCached();
            if (string.IsNullOrEmpty(json))
            {
                return defaultValue;
            }

            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(section, out var sec)
                && sec.TryGetProperty(property, out var prop)
                && prop.ValueKind == JsonValueKind.Number
                && prop.TryGetInt64(out var val)
                ? val
                : defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private int ReadHostInt(string section, string property, int defaultValue)
        => (int)Math.Clamp(this.ReadHostLong(section, property, defaultValue), int.MinValue, int.MaxValue);

    private HashSet<string> ReadHostStringSet(string section, string property)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var json = this.ReadSettingsJsonCached();
            if (string.IsNullOrEmpty(json))
            {
                return result;
            }

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(section, out var sec)
                && sec.TryGetProperty(property, out var prop)
                && prop.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in prop.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s && !string.IsNullOrWhiteSpace(s))
                    {
                        result.Add(s.Trim());
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed host settings JSON.
        }

        return result;
    }

    private static string ResolveSettingsPath()
    {
        var dir = Path.GetDirectoryName(DeveloperHub.StateFile);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            return Path.Combine(dir, "engagement-admin-settings.json");
        }

        return Path.Combine(AppContext.BaseDirectory, "save", "engagement-admin-settings.json");
    }

    private DateTimeOffset _cachedSettingsCheckedUtc;
    private DateTime _cachedSettingsMtimeUtc;
    private string? _cachedSettingsJson;

    private string? ReadSettingsJsonCached()
    {
        this.FlushDirtyWeeklyScores();
        var now = this._utcNow();
        if (now - this._cachedSettingsCheckedUtc < TimeSpan.FromSeconds(2))
        {
            return this._cachedSettingsJson;
        }

        var path = ResolveSettingsPath();
        if (!File.Exists(path))
        {
            this._cachedSettingsCheckedUtc = now;
            this._cachedSettingsMtimeUtc = DateTime.MinValue;
            this._cachedSettingsJson = null;
            return null;
        }

        var mtime = File.GetLastWriteTimeUtc(path);
        if (this._cachedSettingsJson is null || mtime != this._cachedSettingsMtimeUtc)
        {
            this._cachedSettingsJson = File.ReadAllText(path);
            this._cachedSettingsMtimeUtc = mtime;
        }

        this._cachedSettingsCheckedUtc = now;
        return this._cachedSettingsJson;
    }

    private bool ReadHostFlag(string section, string property, bool defaultValue)
    {
        try
        {
            var json = this.ReadSettingsJsonCached();
            if (string.IsNullOrEmpty(json))
            {
                return defaultValue;
            }

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(section, out var sec) && sec.TryGetProperty(property, out var prop))
            {
                return prop.ValueKind == JsonValueKind.True;
            }

            return defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private string? ReadHostString(string section, string property)
    {
        try
        {
            var json = this.ReadSettingsJsonCached();
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(section, out var sec)
                && sec.TryGetProperty(property, out var prop)
                && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    private Dictionary<string, WeeklyScoreEntry>? _weeklyScoreCache;
    private readonly HashSet<string> _dirtyWeeklyScoreKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dailyPkPairs = new(StringComparer.Ordinal);
    private string? _dailyPkDayKey;

    private static bool IsBossMonster(Monster monster)
        => HNMO.GameLogic.PlugIns.WorldBosses.WorldBossesPlugIn.IsWorldBoss(monster)
           || IsKnownRealmBossNumber(monster.Definition.Number);

    private static bool IsKnownRealmBossNumber(short number) => number is
        43 or 44 or 49 or 53 or 54 or 59 or 63 or 77 or 78 or 79 or 80 or 81 or 82 or 83
        or 275 or 295 or 340 or 349 or 361 or 362 or 363 or 459
        or (>= 493 and <= 502) or 561 or 673 or 716 or 746;

    private bool TryRecordDailyPkTarget(Guid killerAccountId, Guid victimAccountId, DateTimeOffset nowUtc, TimeZoneInfo? timeZone = null)
    {
        var dayKey = EngagementPolicyHelper.GetDateKey(nowUtc, timeZone ?? this._timeZoneProvider());
        var scope = $"{DetectRealm().ToSlug()}:{dayKey}";
        lock (this._scoreGate)
        {
            if (!string.Equals(this._dailyPkDayKey, dayKey, StringComparison.Ordinal))
            {
                this._dailyPkPairs.Clear();
                this._dailyPkDayKey = dayKey;
                var existing = this.Backend.LoadAll(DailyPkPairsFeature)
                    .FirstOrDefault(r => string.Equals(r.ScopeId, scope, StringComparison.Ordinal));
                if (existing is not null)
                {
                    try
                    {
                        var loaded = JsonSerializer.Deserialize<List<string>>(existing.PayloadJson, JsonOptions);
                        if (loaded is not null)
                        {
                            foreach (var item in loaded)
                            {
                                this._dailyPkPairs.Add(item);
                            }
                        }
                    }
                    catch
                    {
                        // Ignore malformed persisted PK pair cache.
                    }
                }
            }

            if (!this._dailyPkPairs.Add($"{killerAccountId:N}:{victimAccountId:N}"))
            {
                return false;
            }

            var payload = JsonSerializer.Serialize(this._dailyPkPairs.ToList(), JsonOptions);
            this.Backend.UpsertBatch([new(DailyPkPairsFeature, scope, payload, nowUtc.UtcDateTime, nowUtc.UtcDateTime.AddDays(2))], []);
            return true;
        }
    }

    private void EnsureScoreCacheLoadedLocked()
    {
        if (this._weeklyScoreCache is not null)
        {
            return;
        }

        this._weeklyScoreCache = new Dictionary<string, WeeklyScoreEntry>(StringComparer.Ordinal);
        foreach (var row in this.Backend.LoadAll(WeeklyScoreFeature))
        {
            var parsed = JsonSerializer.Deserialize<WeeklyScoreEntry>(row.PayloadJson, JsonOptions);
            if (parsed is not null)
            {
                this._weeklyScoreCache[row.ScopeId] = parsed;
            }
        }
    }

    /// <summary>Flushes any in-memory weekly score updates to persistence in a single batch.</summary>
    public void FlushDirtyWeeklyScores()
    {
        List<HnmoFeatureRow> batch;
        lock (this._scoreGate)
        {
            if (this._weeklyScoreCache is null || this._dirtyWeeklyScoreKeys.Count == 0)
            {
                return;
            }

            batch = new List<HnmoFeatureRow>(this._dirtyWeeklyScoreKeys.Count);
            foreach (var key in this._dirtyWeeklyScoreKeys)
            {
                if (this._weeklyScoreCache.TryGetValue(key, out var entry))
                {
                    batch.Add(new(WeeklyScoreFeature, key, JsonSerializer.Serialize(entry, JsonOptions), entry.LastUpdatedUtc.UtcDateTime));
                }
            }

            this._dirtyWeeklyScoreKeys.Clear();
        }

        if (batch.Count > 0)
        {
            this.Backend.UpsertBatch(batch, []);
        }
    }

    internal void IncrementWeeklyScore(Player player, WeeklyRankingCategory category, long delta, DateTimeOffset nowUtc)
    {
        if (player.Account is not { IsBot: false } account || player.SelectedCharacter is not { } ch)
        {
            return;
        }

        var policy = this.CurrentPolicy();
        var realm = DetectRealm();
        var cfg = this.LoadWeeklyConfig(realm);
        if (!EngagementPolicyHelper.IsHubFeatureEnabled(policy, EngagementPolicyHelper.WeeklyRankingsFeatureId, nowUtc, out _)
            || !cfg.HostEnabled
            || !cfg.IsCategoryEnabled(category))
        {
            return;
        }

        var (weekKey, _) = EngagementPolicyHelper.GetWeekInfo(nowUtc, player.GameContext.ServerTimeZone);
        var catSlug = WeeklyRankingsConfig.CategorySlug(category);
        var accountId = account.GetId();
        var scopeId = $"{realm.ToSlug()}:{catSlug}:{weekKey}:{accountId:N}";

        lock (this._scoreGate)
        {
            this.EnsureScoreCacheLoadedLocked();
            var hasExisting = this._weeklyScoreCache!.TryGetValue(scopeId, out var existing);
            var entry = existing ?? new WeeklyScoreEntry
            {
                RealmSlug = realm.ToSlug(),
                CategorySlug = catSlug,
                WeekKey = weekKey,
                AccountId = accountId,
                AccountHash = ComputeAccountHash(accountId),
                DisplayName = ch.Name,
                Score = 0,
                Level = player.Level,
                LastUpdatedUtc = nowUtc,
            };
            if (delta <= 0 && hasExisting)
            {
                return;
            }

            entry.DisplayName = ch.Name;
            entry.Score = entry.Score + Math.Max(0, delta);
            entry.Level = player.Level;
            entry.LastUpdatedUtc = nowUtc;
            this._weeklyScoreCache[scopeId] = entry;
            this._dirtyWeeklyScoreKeys.Add(scopeId);
        }
    }

    private List<WeeklyScoreEntry> LoadWeeklyScores(string realmSlug, string weekKey)
    {
        this.FlushDirtyWeeklyScores();
        lock (this._scoreGate)
        {
            this.EnsureScoreCacheLoadedLocked();
            return this._weeklyScoreCache!.Values
                .Where(s => s.RealmSlug == realmSlug && s.WeekKey == weekKey)
                .ToList();
        }
    }

    private static bool IsSameMachineOrIp(Player killer, Player victim)
    {
        var killerPc = (killer as IHasClientMachineId)?.ClientMachineId?.Trim();
        var victimPc = (victim as IHasClientMachineId)?.ClientMachineId?.Trim();
        if (!string.IsNullOrEmpty(killerPc)
            && !string.IsNullOrEmpty(victimPc)
            && string.Equals(killerPc, victimPc, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var killerIp = AntiCheatEngine.NormalizeIp((killer as IHasIpAddress)?.IpAddress);
        var victimIp = AntiCheatEngine.NormalizeIp((victim as IHasIpAddress)?.IpAddress);
        return !string.IsNullOrEmpty(killerIp)
            && !string.IsNullOrEmpty(victimIp)
            && string.Equals(killerIp, victimIp, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class WeeklyScoreEntry
    {
        [System.Text.Json.Serialization.JsonPropertyName("realmSlug")]
        public string RealmSlug { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("categorySlug")]
        public string CategorySlug { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("weekKey")]
        public string WeekKey { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("accountId")]
        public Guid AccountId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("accountHash")]
        public string AccountHash { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("score")]
        public long Score { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("level")]
        public int Level { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("lastUpdatedUtc")]
        public DateTimeOffset LastUpdatedUtc { get; set; }
    }
}
