// <copyright file="EngagementPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;
using Microsoft.Extensions.Logging;

/// <summary>
/// Engagement suite providing host-configured daily quests, a strictly free-only milestone pass,
/// and automated weekly rankings with signed policy fail-closed gating.
/// </summary>
[Guid("A8C3E517-2D94-4F60-B1A8-7E5C4D209B60")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EngagementPlugIn_Name), Description = nameof(PlugInResources.EngagementPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class EngagementPlugIn :
    IFeaturePlugIn,
    IAttackableGotKilledPlugIn,
    IMiniGameEndedPlugIn,
    IItemCraftedPlugIn,
    IPlayerStateChangedPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<EngagementConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>State store section key for engagement progress, points, claims, and snapshots.</summary>
    public const string SectionKey = "engagement";

    /// <summary>State store section key for daily PK killer-victim pair anti-farming cache.</summary>
    public const string PairCacheSectionKey = "engagementPairs";

    private const string DailyPairSeparator = "|";

    private readonly ConcurrentQueue<ScoreBufferEntry> _scoreBuffer = new();
    private readonly ConcurrentDictionary<string, HashSet<string>> _fallbackPairs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextMinuteTick = [];
    private readonly object _flushLock = new();

    /// <inheritdoc />
    public EngagementConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the signed policy verifier (defaults to fail-closed <see cref="DisabledEngagementPolicyVerifier.Instance"/>).</summary>
    public IEngagementPolicyVerifier PolicyVerifier { get; set; } = DisabledEngagementPolicyVerifier.Instance;

    /// <summary>Gets or sets the persistent state store backing engagement data and gift-box deliveries.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <summary>Gets or sets an optional provider returning <c>(IpAddress, MachineId)</c> for PK anti-farming checks.</summary>
    public Func<Player, (string? Address, string? MachineId)>? SessionIdentityProvider { get; set; }

    /// <summary>Gets or sets an optional salt applied when hashing account identifiers.</summary>
    public string? AccountHashSalt { get; set; }

    /// <summary>Gets the count of score updates currently buffered awaiting batch flush.</summary>
    public int BufferedScoreCount => this._scoreBuffer.Count;

    /// <summary>Finds the <see cref="EngagementPlugIn"/> registered on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The plug-in instance, or <c>null</c> if absent.</returns>
    public static EngagementPlugIn? Find(IGameContext context)
        => context is GameContext gameContext
            ? gameContext.FeaturePlugIns.GetPlugIn<EngagementPlugIn>()
            : new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<EngagementPlugIn>();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new EngagementConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        if (player.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(player))
        {
            return;
        }

        var cfg = this.Configuration ?? new EngagementConfiguration();
        this.EnsureCurrentWeekResetRow(player, cfg);
        if (!cfg.DailyQuestsEnabled)
        {
            return;
        }

        await this.SendMissionWindowAsync(player, requested: false).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is null || killer is null)
        {
            return;
        }

        var killerPlayer = killer as Player ?? killer.Owner as Player;
        if (killerPlayer is null || killerPlayer.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(killerPlayer))
        {
            return;
        }

        if (killed is Player victimPlayer)
        {
            await this.HandlePlayerDefeatAsync(killerPlayer, victimPlayer).ConfigureAwait(false);
            return;
        }

        if (killed is not Monster monster || monster.Kind != CombatantKind.Monster || monster.SummonedBy is not null || IsGuard(monster))
        {
            return;
        }

        var cfg = this.Configuration ?? new EngagementConfiguration();
        var isBoss = IsEligibleBoss(killerPlayer.GameContext, cfg, monster);
        if (isBoss)
        {
            await this.OnObjectiveProgressAsync(killerPlayer, EngagementQuestObjective.BossKill, 1).ConfigureAwait(false);
            this.EnqueueRankingUpdate(killerPlayer, EngagementRankingCategory.BossKills, 1);
        }
        else
        {
            await this.OnObjectiveProgressAsync(killerPlayer, EngagementQuestObjective.MonsterKill, 1).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        if (finishers is null || finishers.Count == 0)
        {
            return;
        }

        foreach (var player in finishers)
        {
            if (player is null || player.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(player))
            {
                continue;
            }

            await this.OnObjectiveProgressAsync(player, EngagementQuestObjective.MiniGameFinish, 1).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ItemCraftedAsync(Player player, CraftingResult result)
    {
        if (result != CraftingResult.Success || player is null || player.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(player))
        {
            return;
        }

        await this.OnObjectiveProgressAsync(player, EngagementQuestObjective.CraftingMixSuccess, 1).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (gameContext.Realm == RealmKind.Arena)
        {
            return default;
        }

        var now = gameContext.Clock.UtcNow;
        var next = this._nextMinuteTick.GetValue(gameContext, _ => new(now));
        if (now < next.Value)
        {
            return default;
        }

        next.Value = now.AddMinutes(1);
        this.FlushRankingBuffer(gameContext.Realm);
        this.CatchUpMissedWeeklySnapshots(gameContext, now);
        this.ResumePendingDistributions(gameContext);
        return default;
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>Records a completed character reset for daily quests and weekly reset/guild rankings.</summary>
    /// <param name="player">The player who completed a reset.</param>
    /// <returns>The task.</returns>
    public async ValueTask OnResetCompletedAsync(Player player)
    {
        if (player is null || player.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(player))
        {
            return;
        }

        await this.OnObjectiveProgressAsync(player, EngagementQuestObjective.CharacterReset, 1).ConfigureAwait(false);
        this.EnqueueRankingUpdate(player, EngagementRankingCategory.Resets, 1);
    }

    /// <summary>Records progress for matching daily quests on <paramref name="player"/>, capping at target count and awarding season points once per day.</summary>
    /// <param name="player">The player.</param>
    /// <param name="objective">The quest objective completed.</param>
    /// <param name="amount">Positive increment amount.</param>
    /// <returns><c>true</c> if any quest progress changed; otherwise <c>false</c>.</returns>
    public ValueTask<bool> OnObjectiveProgressAsync(Player player, EngagementQuestObjective objective, int amount = 1)
    {
        if (player is null || amount <= 0 || player.Account is not { LoginName.Length: > 0 } account || player.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(player))
        {
            return new(false);
        }

        var cfg = this.Configuration ?? new EngagementConfiguration();
        var realm = player.GameContext.Realm;
        this.FlushRankingBuffer(realm);
        if (!cfg.DailyQuestsEnabled || !EngagementConfigValidator.Validate(cfg, realm).IsValid)
        {
            return new(false);
        }

        var decision = this.PolicyVerifier.Verify(realm, EngagementSubsystem.DailyQuestsPass, player.GameContext.Clock.UtcNow);
        if (!decision.Allowed)
        {
            return new(false);
        }

        var matching = cfg.DailyQuests.Where(q => q is not null && q.Objective == objective).ToList();
        if (matching.Count == 0)
        {
            return new(false);
        }

        var accountHash = EngagementHashing.HashAccount(account.LoginName, this.AccountHashSalt);
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        var dayKey = EngagementTime.GetLocalDayKey(player.GameContext.Clock.UtcNow, cfg.TimeZone);
        var dailyKey = BuildDailyKey(realmKey, cfg.SeasonKey, dayKey, accountHash);
        var pointsKey = BuildSeasonPointsKey(realmKey, cfg.SeasonKey, accountHash);
        var changed = false;

        this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (!next.DailyProgress.TryGetValue(dailyKey, out var progress))
            {
                progress = new();
                next.DailyProgress[dailyKey] = progress;
            }

            foreach (var quest in matching)
            {
                progress.CountsByQuestId.TryGetValue(quest.Id, out var prev);
                if (prev >= quest.TargetCount)
                {
                    continue;
                }

                var updated = Math.Min(quest.TargetCount, prev + amount);
                if (updated == prev)
                {
                    continue;
                }

                progress.CountsByQuestId[quest.Id] = updated;
                changed = true;

                if (updated >= quest.TargetCount && progress.CompletedQuestIds.Add(quest.Id) && quest.PointsReward > 0)
                {
                    next.SeasonPoints.TryGetValue(pointsKey, out var existingPoints);
                    next.SeasonPoints[pointsKey] = existingPoints + quest.PointsReward;
                }
            }

            return next;
        });

        return new(changed);
    }

    /// <summary>Claims a free pass milestone tier into the player's gift box with no expiry and a permanent claim marker.</summary>
    /// <param name="player">The claiming player.</param>
    /// <param name="tier">The milestone tier to claim.</param>
    /// <param name="accountHashOverride">Optional explicit account hash (for validation testing of malformed hashes).</param>
    /// <returns>Outcome flag and localized EN/VI message.</returns>
    public async ValueTask<(bool Success, string Message)> ClaimMilestoneAsync(Player player, int tier, string? accountHashOverride = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var realm = player.GameContext.Realm;
        if (realm == RealmKind.Arena)
        {
            var arenaMsg = player.GetText("Engagement pass claims are unavailable during Arena matches.", "Không thể nhận thưởng vé miễn phí trong Arena.");
            await this.SendMissionWindowAsync(player, true, false, arenaMsg).ConfigureAwait(false);
            return (false, arenaMsg);
        }

        if (player.Account is not { LoginName.Length: > 0 } account || BotFairnessRules.IsBot(player))
        {
            var authMsg = player.GetText("Please enter the game with a valid account before claiming.", "Vui lòng vào game bằng tài khoản hợp lệ trước khi nhận thưởng.");
            await this.SendMissionWindowAsync(player, true, false, authMsg).ConfigureAwait(false);
            return (false, authMsg);
        }

        var cfg = this.Configuration ?? new EngagementConfiguration();
        var utcNow = player.GameContext.Clock.UtcNow;
        this.FlushRankingBuffer(realm);
        var decision = this.PolicyVerifier.Verify(realm, EngagementSubsystem.DailyQuestsPass, utcNow);
        if (!decision.Allowed)
        {
            var frozenMsg = player.GetText(decision.MessageEn, decision.MessageVi);
            await this.SendMissionWindowAsync(player, true, false, frozenMsg).ConfigureAwait(false);
            return (false, frozenMsg);
        }

        if (!cfg.DailyQuestsEnabled)
        {
            var disabledMsg = player.GetText("Daily quests and free pass are currently disabled.", "Nhiệm vụ ngày và vé miễn phí hiện đang tắt.");
            await this.SendMissionWindowAsync(player, true, false, disabledMsg).ConfigureAwait(false);
            return (false, disabledMsg);
        }

        var validation = EngagementConfigValidator.Validate(cfg, realm);
        if (!validation.IsValid)
        {
            var invalidMsg = player.GetText(
                $"Engagement configuration is invalid: {validation.ErrorsEn[0]}",
                $"Cấu hình không hợp lệ: {validation.ErrorsVi[0]}");
            await this.SendMissionWindowAsync(player, true, false, invalidMsg).ConfigureAwait(false);
            return (false, invalidMsg);
        }

        var accountHash = accountHashOverride ?? EngagementHashing.HashAccount(account.LoginName, this.AccountHashSalt);
        if (!EngagementHashing.IsValidAccountHash(accountHash))
        {
            var badHash = player.GetText("Invalid account identifier for pass claim.", "Mã tài khoản không hợp lệ để nhận thưởng.");
            await this.SendMissionWindowAsync(player, true, false, badHash).ConfigureAwait(false);
            return (false, badHash);
        }

        var milestone = cfg.PassMilestones.FirstOrDefault(m => m is not null && m.Tier == tier);
        if (milestone is null)
        {
            var missingMsg = player.GetText($"Pass milestone tier {tier} does not exist.", $"Không tồn tại mốc vé miễn phí số {tier}.");
            await this.SendMissionWindowAsync(player, true, false, missingMsg).ConfigureAwait(false);
            return (false, missingMsg);
        }

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        var pointsKey = BuildSeasonPointsKey(realmKey, cfg.SeasonKey, accountHash);
        var markerKey = EngagementHashing.BuildClaimMarkerKey(realm, cfg.SeasonKey, accountHash, tier);
        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey) ?? new();

        if (state.ClaimMarkers.Contains(markerKey))
        {
            var alreadyMsg = player.GetText($"Pass milestone tier {tier} has already been claimed.", $"Mốc vé miễn phí {tier} đã được nhận rồi.");
            await this.SendMissionWindowAsync(player, true, false, alreadyMsg).ConfigureAwait(false);
            return (false, alreadyMsg);
        }

        state.SeasonPoints.TryGetValue(pointsKey, out var currentPoints);
        if (currentPoints < milestone.RequiredPoints)
        {
            var shortMsg = player.GetText(
                $"Need {milestone.RequiredPoints} season points to claim tier {tier} (current: {currentPoints}).",
                $"Cần {milestone.RequiredPoints} điểm mùa để nhận mốc {tier} (hiện có: {currentPoints}).");
            await this.SendMissionWindowAsync(player, true, false, shortMsg).ConfigureAwait(false);
            return (false, shortMsg);
        }

        var deliveryRef = $"eng-pass:{markerKey}";
        var totalPieces = milestone.Reward.Items.Where(i => i is not null && i.Count > 0).Sum(i => i.Count);
        var delivered = EngagementGiftBoxDelivery.DeliverNoExpiryBoundLetter(
            this.StateStore,
            cfg.FileName,
            account.LoginName,
            deliveryRef,
            player.GetText($"Free Pass Tier {tier}: {milestone.TitleEn}", $"Vé Miễn Phí Mốc {tier}: {milestone.TitleVi}"),
            player.GetText("Bound season pass reward (no expiry).", "Phần thưởng vé mùa khóa tài khoản (không hết hạn)."),
            milestone.Reward.Zen,
            milestone.Reward.Coins,
            milestone.Reward.CoinType,
            totalPieces,
            utcNow);

        if (!delivered)
        {
            var failMsg = player.GetText("Could not deliver milestone reward to your Gift Box.", "Không thể gửi phần thưởng mốc vào Hộp Quà.");
            await this.SendMissionWindowAsync(player, true, false, failMsg).ConfigureAwait(false);
            return (false, failMsg);
        }

        this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.ClaimMarkers.Add(markerKey);
            return next;
        });

        var okMsg = player.GetText(
            $"Delivered bound reward for tier {tier} to your Gift Box (no expiry).",
            $"Đã gửi phần thưởng khóa tài khoản của mốc {tier} vào Hộp Quà (không hết hạn).");
        await this.SendMissionWindowAsync(player, true, true, okMsg).ConfigureAwait(false);
        return (true, okMsg);
    }

    /// <summary>Builds the localized mission-window JSON snapshot for <paramref name="player"/>.</summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="success">Outcome flag for the optional status event.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>Serialized JSON string.</returns>
    public string BuildMissionWindowSnapshotJson(Player player, bool success = true, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new EngagementConfiguration();
        var realm = player.GameContext.Realm;
        this.FlushRankingBuffer(realm);
        var utcNow = player.GameContext.Clock.UtcNow;
        var policy = this.PolicyVerifier.Verify(realm, EngagementSubsystem.DailyQuestsPass, utcNow);
        var validation = EngagementConfigValidator.Validate(cfg, realm);
        var active = realm != RealmKind.Arena && cfg.DailyQuestsEnabled && policy.Allowed && validation.IsValid;

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        var dayKey = EngagementTime.GetLocalDayKey(utcNow, cfg.TimeZone);
        var accountHash = player.Account is { LoginName.Length: > 0 } account
            ? EngagementHashing.HashAccount(account.LoginName, this.AccountHashSalt)
            : string.Empty;

        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey) ?? new();
        var dailyKey = string.IsNullOrEmpty(accountHash) ? string.Empty : BuildDailyKey(realmKey, cfg.SeasonKey, dayKey, accountHash);
        var pointsKey = string.IsNullOrEmpty(accountHash) ? string.Empty : BuildSeasonPointsKey(realmKey, cfg.SeasonKey, accountHash);

        state.DailyProgress.TryGetValue(dailyKey, out var dailyProgress);
        state.SeasonPoints.TryGetValue(pointsKey, out var seasonPoints);

        var quests = cfg.DailyQuests.Select(q =>
        {
            var count = dailyProgress is not null && dailyProgress.CountsByQuestId.TryGetValue(q.Id, out var c) ? Math.Min(c, q.TargetCount) : 0;
            return new
            {
                id = q.Id,
                titleEn = q.TitleEn,
                titleVi = q.TitleVi,
                title = player.GetText(q.TitleEn, q.TitleVi),
                objective = q.Objective.ToString(),
                progress = count,
                target = q.TargetCount,
                completed = dailyProgress?.CompletedQuestIds.Contains(q.Id) is true,
                pointsReward = q.PointsReward,
            };
        });

        var milestones = cfg.PassMilestones.OrderBy(m => m.Tier).Select(m =>
        {
            var markerKey = string.IsNullOrEmpty(accountHash)
                ? string.Empty
                : EngagementHashing.BuildClaimMarkerKey(realm, cfg.SeasonKey, accountHash, m.Tier);
            var claimed = !string.IsNullOrEmpty(markerKey) && state.ClaimMarkers.Contains(markerKey);
            return new
            {
                tier = m.Tier,
                titleEn = m.TitleEn,
                titleVi = m.TitleVi,
                title = player.GetText(m.TitleEn, m.TitleVi),
                requiredPoints = m.RequiredPoints,
                claimed,
                claimable = active && !claimed && seasonPoints >= m.RequiredPoints,
                bound = true,
                expiresAtUtc = (string?)null,
            };
        });

        return JsonSerializer.Serialize(new
        {
            v = 1,
            enabled = active,
            freeOnly = true,
            seasonKey = cfg.SeasonKey,
            day = dayKey,
            seasonPoints,
            policyReason = policy.Allowed ? null : policy.ReasonCode,
            dailyQuests = quests,
            milestones,
            @event = string.IsNullOrEmpty(message) ? null : new
            {
                type = "engagement",
                result = success ? "ok" : "error",
                text = message,
            },
        });
    }

    /// <summary>Sends the localized mission-window snapshot to <see cref="IHnmoMissionsViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Status flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendMissionWindowAsync(Player player, bool requested = true, bool success = true, string? message = null)
        => player.GameContext.Realm == RealmKind.Arena
            ? default
            : player.InvokeViewPlugInAsync<IHnmoMissionsViewPlugIn>(v => v.ShowMissionsAsync(this.BuildMissionWindowSnapshotJson(player, success, message), requested));

    /// <summary>Enqueues a ranking delta into the batch buffer without blocking gameplay.</summary>
    /// <param name="entry">The buffered score update.</param>
    public void BufferRankingScore(EngagementRankingEntry entry, long delta)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (delta <= 0 || !EngagementHashing.IsValidAccountHash(entry.AccountHash))
        {
            return;
        }

        this._scoreBuffer.Enqueue(new ScoreBufferEntry(entry, delta));
    }

    /// <summary>Flushes buffered weekly ranking score updates in batches into the persistent store.</summary>
    /// <param name="realm">The realm key scope to log under.</param>
    /// <returns>Total buffered score updates flushed.</returns>
    public int FlushRankingBuffer(RealmKind realm)
    {
        var cfg = this.Configuration ?? new EngagementConfiguration();
        if (this._scoreBuffer.IsEmpty || realm == RealmKind.Arena)
        {
            return 0;
        }

        var batchSize = Math.Max(1, cfg.RankingFlushBatchSize);
        var flushed = 0;

        lock (this._flushLock)
        {
            while (!this._scoreBuffer.IsEmpty)
            {
                var batch = new List<ScoreBufferEntry>(batchSize);
                while (batch.Count < batchSize && this._scoreBuffer.TryDequeue(out var item))
                {
                    batch.Add(item);
                }

                if (batch.Count == 0)
                {
                    break;
                }

                this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    foreach (var item in batch)
                    {
                        var e = item.Entry;
                        var entryKey = BuildRankingEntryKey(e.RealmKey, e.Category, e.WeekKey, e.AccountHash);
                        if (!next.RankingEntries.TryGetValue(entryKey, out var existing))
                        {
                            existing = new EngagementRankingEntry
                            {
                                RealmKey = e.RealmKey,
                                Category = e.Category,
                                WeekKey = e.WeekKey,
                                AccountHash = e.AccountHash,
                                DeliveryAccountKey = e.DeliveryAccountKey,
                                DisplayName = e.DisplayName,
                                GuildId = e.GuildId,
                                GuildName = e.GuildName,
                                Score = 0,
                                FirstAchievedAtUtc = e.FirstAchievedAtUtc,
                                Level = e.Level,
                                IsBanned = e.IsBanned,
                                IsStaff = e.IsStaff,
                                IsBot = e.IsBot,
                                IsSoftDeleted = e.IsSoftDeleted,
                                ActiveGuildMembers = [.. e.ActiveGuildMembers],
                            };
                            next.RankingEntries[entryKey] = existing;
                        }

                        existing.Score += item.Delta;
                        existing.Level = Math.Max(existing.Level, e.Level);
                        if (!string.IsNullOrWhiteSpace(e.DisplayName))
                        {
                            existing.DisplayName = e.DisplayName;
                        }

                        if (!string.IsNullOrWhiteSpace(e.DeliveryAccountKey))
                        {
                            existing.DeliveryAccountKey = e.DeliveryAccountKey;
                        }

                        existing.IsBanned |= e.IsBanned;
                        existing.IsStaff |= e.IsStaff;
                        existing.IsBot |= e.IsBot;
                        existing.IsSoftDeleted |= e.IsSoftDeleted;

                        if (e.FirstAchievedAtUtc != default && (existing.FirstAchievedAtUtc == default || e.FirstAchievedAtUtc > existing.FirstAchievedAtUtc))
                        {
                            existing.FirstAchievedAtUtc = e.FirstAchievedAtUtc;
                        }

                        MergeGuildMembers(existing.ActiveGuildMembers, e.ActiveGuildMembers);
                    }

                    return next;
                });

                flushed += batch.Count;
            }
        }

        return flushed;
    }

    /// <summary>Seals one immutable snapshot for <c>(realm, category, weekKey)</c>, refusing duplicates and recording skipped snapshots when policy/host switches are off.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="category">The ranking category.</param>
    /// <param name="weekKey">The completed ISO week key.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <returns>Outcome flag, status code, and the snapshot (existing or newly sealed).</returns>
    public (bool Created, string Status, EngagementWeeklySnapshot Snapshot) TryTakeWeeklySnapshot(
        RealmKind realm,
        EngagementRankingCategory category,
        string weekKey,
        DateTime utcNow)
    {
        var cfg = this.Configuration ?? new EngagementConfiguration();
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        var snapshotKey = EngagementHashing.BuildSnapshotKey(realm, category, weekKey);
        this.FlushRankingBuffer(realm);

        EngagementWeeklySnapshot? result = null;
        var created = false;
        var status = "ok";

        this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (next.Snapshots.TryGetValue(snapshotKey, out var existing))
            {
                result = existing;
                created = false;
                status = "duplicate_snapshot";
                return next;
            }

            var policy = this.PolicyVerifier.Verify(realm, EngagementSubsystem.WeeklyRankings, utcNow);
            var validationCfg = realm == RealmKind.Classic
                && category != EngagementRankingCategory.BossKills
                && cfg.EligibleBossMonsterNumbers.Count == 0
                && cfg.IsCategoryEnabled(EngagementRankingCategory.BossKills)
                ? CloneWithoutBossCategory(cfg)
                : cfg;
            var validation = EngagementConfigValidator.Validate(validationCfg, realm);
            string? skipReason = null;
            if (realm == RealmKind.Arena)
            {
                skipReason = "arena_excluded";
            }
            else if (!policy.Allowed)
            {
                skipReason = policy.ReasonCode;
            }
            else if (!cfg.WeeklyRankingsEnabled)
            {
                skipReason = "host_disabled";
            }
            else if (!cfg.IsCategoryEnabled(category))
            {
                skipReason = "category_disabled";
            }
            else if (realm == RealmKind.Classic && category == EngagementRankingCategory.BossKills && cfg.EligibleBossMonsterNumbers.Count == 0)
            {
                skipReason = "no_eligible_bosses";
            }
            else if (!validation.IsValid)
            {
                skipReason = "invalid_config";
            }

            if (skipReason is not null)
            {
                var skipped = new EngagementWeeklySnapshot
                {
                    SnapshotKey = snapshotKey,
                    RealmKey = realmKey,
                    Category = category,
                    WeekKey = weekKey,
                    TakenAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
                    Skipped = true,
                    SkipReason = skipReason,
                    IntegrityHash = EngagementHashing.ComputeSnapshotIntegrityHash([]),
                    Winners = [],
                };
                next.Snapshots[snapshotKey] = skipped;
                result = skipped;
                created = true;
                status = $"skipped:{skipReason}";
                return next;
            }

            var optedOut = BuildOptOutSet(cfg);
            var limit = Math.Clamp(cfg.WinnerLimit, 1, EngagementConfigValidator.MaxWinnerLimit);
            var ordered = next.RankingEntries.Values
                .Where(e => string.Equals(e.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
                    && e.Category == category
                    && string.Equals(e.WeekKey, weekKey, StringComparison.OrdinalIgnoreCase)
                    && !e.IsBanned
                    && !e.IsStaff
                    && !e.IsBot
                    && !e.IsSoftDeleted
                    && e.Score >= cfg.MinimumActivityThreshold
                    && (cfg.PrivacyOptOutMode != EngagementPrivacyOptOutMode.ExcludeFromBoardAndRanking || !optedOut.Contains(e.AccountHash)))
                .OrderByDescending(e => e.Score)
                .ThenBy(e => e.FirstAchievedAtUtc)
                .ThenByDescending(e => e.Level)
                .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.DisplayName, StringComparer.Ordinal)
                .Take(limit)
                .ToList();

            var winners = new List<EngagementSnapshotWinner>(ordered.Count);
            for (var i = 0; i < ordered.Count; i++)
            {
                var entry = ordered[i];
                winners.Add(new EngagementSnapshotWinner
                {
                    Rank = i + 1,
                    AccountHash = entry.AccountHash,
                    DeliveryAccountKey = entry.DeliveryAccountKey,
                    DisplayName = entry.DisplayName,
                    Score = entry.Score,
                    Level = entry.Level,
                    GuildId = entry.GuildId,
                    GuildName = entry.GuildName,
                    ActiveGuildMembers = [.. entry.ActiveGuildMembers.OrderBy(m => m.FirstActiveAtUtc)],
                });
            }

            var snapshot = new EngagementWeeklySnapshot
            {
                SnapshotKey = snapshotKey,
                RealmKey = realmKey,
                Category = category,
                WeekKey = weekKey,
                TakenAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
                Skipped = false,
                IntegrityHash = EngagementHashing.ComputeSnapshotIntegrityHash(winners),
                Winners = winners,
            };

            next.Snapshots[snapshotKey] = snapshot;
            result = snapshot;
            created = true;
            status = "sealed";
            return next;
        });

        return (created, status, result!);
    }

    /// <summary>Catches up the completed prior ISO week after Sunday 23:59 cutover if missed.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>Count of snapshots newly sealed or skipped.</returns>
    public int CatchUpMissedWeeklySnapshots(IGameContext gameContext, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (gameContext.Realm == RealmKind.Arena)
        {
            return 0;
        }

        var cfg = this.Configuration ?? new EngagementConfiguration();
        var utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var tz = EngagementTime.ResolveTimeZone(cfg.TimeZone);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(gameContext.Realm);

        // If Sunday 23:59 in the host's configured time zone has been reached, snapshot and distribute the current week.
        if (localNow.DayOfWeek == DayOfWeek.Sunday && localNow.Hour == 23 && localNow.Minute >= 59)
        {
            var currentWeekKey = EngagementTime.GetIsoWeekKey(DateOnly.FromDateTime(localNow));
            var cutoverCreated = 0;
            foreach (var category in Enum.GetValues<EngagementRankingCategory>())
            {
                var (created, _, snapshot) = this.TryTakeWeeklySnapshot(gameContext.Realm, category, currentWeekKey, utc);
                if (created)
                {
                    cutoverCreated++;
                }

                if (!snapshot.Skipped)
                {
                    this.DistributeWeeklySnapshot(gameContext, snapshot.SnapshotKey);
                }
            }

            this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                next.LastProcessedWeekByRealm[realmKey] = currentWeekKey;
                return next;
            });
            return cutoverCreated;
        }

        var completedWeekKey = EngagementTime.GetLastCompletedIsoWeekKey(utc, cfg.TimeZone);
        if (!EngagementTime.IsPastWeekCutover(utc, cfg.TimeZone, completedWeekKey))
        {
            return 0;
        }

        var existingState = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey);
        if (existingState is not null
            && existingState.LastProcessedWeekByRealm.TryGetValue(realmKey, out var lastProcessed)
            && string.CompareOrdinal(lastProcessed, completedWeekKey) >= 0)
        {
            return 0;
        }

        var createdCount = 0;
        foreach (var category in Enum.GetValues<EngagementRankingCategory>())
        {
            var (created, _, snapshot) = this.TryTakeWeeklySnapshot(gameContext.Realm, category, completedWeekKey, utc);
            if (created)
            {
                createdCount++;
            }

            if (!snapshot.Skipped)
            {
                this.DistributeWeeklySnapshot(gameContext, snapshot.SnapshotKey);
            }
        }

        this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.LastProcessedWeekByRealm[realmKey] = completedWeekKey;
            return next;
        });

        return createdCount;
    }

    /// <summary>Distributes bound, no-expiry gift-box rewards for a sealed snapshot, resuming cleanly after interruptions without double-paying.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="snapshotKey">The snapshot key.</param>
    /// <param name="deliverOverride">Optional custom delivery callback (returning <c>false</c> pauses payout cleanly).</param>
    /// <param name="stopAfterCount">Optional limit simulating interruption after N deliveries.</param>
    /// <returns>Outcome counts for delivered, already-delivered, and remaining recipients.</returns>
    public (int DeliveredNow, int AlreadyDelivered, int Remaining, string Status) DistributeWeeklySnapshot(
        IGameContext gameContext,
        string snapshotKey,
        Func<EngagementRecipientDelivery, bool>? deliverOverride = null,
        int? stopAfterCount = null)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        var cfg = this.Configuration ?? new EngagementConfiguration();
        var utcNow = gameContext.Clock.UtcNow;

        var policy = this.PolicyVerifier.Verify(gameContext.Realm, EngagementSubsystem.WeeklyRankings, utcNow);
        if (!policy.Allowed)
        {
            return (0, 0, 0, policy.ReasonCode);
        }

        if (!cfg.WeeklyRankingsEnabled)
        {
            return (0, 0, 0, "host_disabled");
        }

        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey);
        if (state is null || !state.Snapshots.TryGetValue(snapshotKey, out var snapshot))
        {
            return (0, 0, 0, "snapshot_not_found");
        }

        if (snapshot.Skipped)
        {
            return (0, 0, 0, "snapshot_skipped");
        }

        var expectedHash = EngagementHashing.ComputeSnapshotIntegrityHash(snapshot.Winners);
        if (!string.Equals(expectedHash, snapshot.IntegrityHash, StringComparison.OrdinalIgnoreCase))
        {
            return (0, 0, snapshot.Winners.Count, "integrity_mismatch");
        }

        var plan = new List<EngagementRecipientDelivery>();
        foreach (var winner in snapshot.Winners.OrderBy(w => w.Rank))
        {
            var reward = winner.Rank >= 1 && winner.Rank <= cfg.WeeklyRankRewards.Count
                ? cfg.WeeklyRankRewards[winner.Rank - 1]
                : null;
            if (reward is null || !reward.HasReward)
            {
                continue;
            }

            if (snapshot.Category == EngagementRankingCategory.Guilds
                && cfg.GuildPayoutMode == EngagementGuildPayoutMode.SplitActiveMembers
                && winner.ActiveGuildMembers.Count > 0)
            {
                var orderedMembers = winner.ActiveGuildMembers.OrderBy(m => m.FirstActiveAtUtc).ToList();
                var allocations = EngagementGiftBoxDelivery.SplitGuildReward(reward, orderedMembers);
                foreach (var alloc in allocations)
                {
                    if (alloc.Zen <= 0 && alloc.Coins <= 0 && alloc.Pieces <= 0)
                    {
                        continue;
                    }

                    plan.Add(new EngagementRecipientDelivery
                    {
                        Reference = $"eng-rank:{snapshotKey}:r{winner.Rank}:{alloc.AccountHash}",
                        Rank = winner.Rank,
                        AccountHash = alloc.AccountHash,
                        DeliveryAccountKey = alloc.DeliveryAccountKey,
                        Zen = alloc.Zen,
                        Coins = alloc.Coins,
                        CoinType = HnmoRewardHelper.ToCoinTypeName(alloc.CoinType),
                        Pieces = alloc.Pieces,
                    });
                }
            }
            else
            {
                var totalPieces = reward.Items.Where(i => i is not null && i.Count > 0).Sum(i => i.Count);
                plan.Add(new EngagementRecipientDelivery
                {
                    Reference = $"eng-rank:{snapshotKey}:r{winner.Rank}:{winner.AccountHash}",
                    Rank = winner.Rank,
                    AccountHash = winner.AccountHash,
                    DeliveryAccountKey = winner.DeliveryAccountKey,
                    Zen = reward.Zen,
                    Coins = reward.Coins,
                    CoinType = HnmoRewardHelper.ToCoinTypeName(reward.CoinType),
                    Pieces = totalPieces,
                });
            }
        }

        // Persist delivery plan while keeping any already-delivered markers intact.
        this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (!next.Snapshots.TryGetValue(snapshotKey, out var target))
            {
                return next;
            }

            foreach (var entry in plan)
            {
                if (!target.Deliveries.ContainsKey(entry.Reference))
                {
                    target.Deliveries[entry.Reference] = entry;
                }
            }

            return next;
        });

        var deliveredNow = 0;
        var alreadyDelivered = 0;
        var paused = false;

        foreach (var entry in plan)
        {
            var latest = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey);
            if (latest is not null
                && latest.Snapshots.TryGetValue(snapshotKey, out var latestSnap)
                && latestSnap.Deliveries.TryGetValue(entry.Reference, out var stored)
                && stored.Delivered)
            {
                alreadyDelivered++;
                continue;
            }

            if (stopAfterCount is { } limit && deliveredNow >= limit)
            {
                paused = true;
                break;
            }

            bool ok;
            if (deliverOverride is not null)
            {
                ok = deliverOverride(entry);
            }
            else
            {
                var coinType = Enum.TryParse<CashShopCoinType>(entry.CoinType, true, out var parsed)
                    ? parsed
                    : CashShopCoinType.GoblinPoints;
                ok = EngagementGiftBoxDelivery.DeliverNoExpiryBoundLetter(
                    this.StateStore,
                    cfg.FileName,
                    entry.DeliveryAccountKey,
                    entry.Reference,
                    $"Weekly Ranking #{entry.Rank} ({snapshot.Category} {snapshot.WeekKey})",
                    "Bound weekly ranking reward (no expiry).",
                    entry.Zen,
                    entry.Coins,
                    coinType,
                    entry.Pieces,
                    utcNow);
            }

            if (!ok)
            {
                paused = true;
                break;
            }

            this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                if (next.Snapshots.TryGetValue(snapshotKey, out var target)
                    && target.Deliveries.TryGetValue(entry.Reference, out var delivery))
                {
                    delivery.Delivered = true;
                    delivery.DeliveredAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
                }

                return next;
            });

            deliveredNow++;
        }

        var finalSnap = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey)?.Snapshots.GetValueOrDefault(snapshotKey);
        var remaining = finalSnap is null ? 0 : finalSnap.Deliveries.Values.Count(d => !d.Delivered);
        return (deliveredNow, alreadyDelivered, remaining, paused ? "paused" : "complete");
    }

    /// <summary>Returns a privacy-safe public leaderboard containing only rank, hashed account, display name, and score, with opted-out accounts removed before display.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="category">The ranking category.</param>
    /// <param name="weekKey">The ISO week key.</param>
    /// <returns>Redacted public leaderboard rows.</returns>
    public IReadOnlyList<EngagementPublicBoardRow> GetPublicLeaderboard(RealmKind realm, EngagementRankingCategory category, string weekKey)
    {
        this.FlushRankingBuffer(realm);
        var cfg = this.Configuration ?? new EngagementConfiguration();
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        var snapshotKey = EngagementHashing.BuildSnapshotKey(realm, category, weekKey);
        var optedOut = BuildOptOutSet(cfg);
        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey) ?? new();

        if (state.Snapshots.TryGetValue(snapshotKey, out var snapshot))
        {
            if (snapshot.Skipped)
            {
                return [];
            }

            return snapshot.Winners
                .Where(w => !optedOut.Contains(w.AccountHash))
                .OrderBy(w => w.Rank)
                .Select(w => new EngagementPublicBoardRow(w.Rank, w.AccountHash, w.DisplayName, w.Score))
                .ToList();
        }

        var limit = Math.Clamp(cfg.WinnerLimit, 1, EngagementConfigValidator.MaxWinnerLimit);
        var live = state.RankingEntries.Values
            .Where(e => string.Equals(e.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
                && e.Category == category
                && string.Equals(e.WeekKey, weekKey, StringComparison.OrdinalIgnoreCase)
                && !e.IsBanned
                && !e.IsStaff
                && !e.IsBot
                && !e.IsSoftDeleted
                && e.Score >= cfg.MinimumActivityThreshold
                && !optedOut.Contains(e.AccountHash))
            .OrderByDescending(e => e.Score)
            .ThenBy(e => e.FirstAchievedAtUtc)
            .ThenByDescending(e => e.Level)
            .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.DisplayName, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        var rows = new List<EngagementPublicBoardRow>(live.Count);
        for (var i = 0; i < live.Count; i++)
        {
            rows.Add(new EngagementPublicBoardRow(i + 1, live[i].AccountHash, live[i].DisplayName, live[i].Score));
        }

        return rows;
    }

    /// <summary>Gets read-only snapshot metadata (<c>Exists</c>, <c>Skipped</c>, <c>IntegrityHash</c>) without exposing internal delivery data.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="category">The ranking category.</param>
    /// <param name="weekKey">The ISO week key.</param>
    /// <returns>Read-only metadata for the requested snapshot key.</returns>
    public (bool Exists, bool Skipped, string? IntegrityHash) GetPublicSnapshotMetadata(RealmKind realm, EngagementRankingCategory category, string weekKey)
    {
        var cfg = this.Configuration ?? new EngagementConfiguration();
        var snapshotKey = EngagementHashing.BuildSnapshotKey(realm, category, weekKey);
        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey);
        if (state is null || !state.Snapshots.TryGetValue(snapshotKey, out var snapshot))
        {
            return (false, false, null);
        }

        return (true, snapshot.Skipped, snapshot.IntegrityHash);
    }

    /// <summary>Gets a player's live season points when engagement is enabled, or <c>0</c> when disabled, missing account, or on Arena.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The player's season points (<c>0</c> if disabled or untracked).</returns>
    public long GetPlayerSeasonPoints(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration;
        if (cfg is null || !cfg.DailyQuestsEnabled || player.GameContext.Realm == RealmKind.Arena)
        {
            return 0;
        }

        if (player.Account is not { LoginName.Length: > 0 } account)
        {
            return 0;
        }

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm);
        var accountHash = EngagementHashing.HashAccount(account.LoginName, this.AccountHashSalt);
        var pointsKey = BuildSeasonPointsKey(realmKey, cfg.SeasonKey, accountHash);
        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey);
        return state is not null && state.SeasonPoints.TryGetValue(pointsKey, out var points) ? Math.Max(0, points) : 0;
    }

    /// <summary>Parses JSON host settings via <see cref="EngagementConfigValidator.TryLoadFromJson"/>, falling back safely to disabled defaults on empty or malformed input.</summary>
    /// <param name="json">Raw JSON settings text.</param>
    /// <param name="logger">Optional logger warned when non-empty JSON fails to parse.</param>
    /// <returns><c>true</c> if parsed cleanly; <c>false</c> if fallback defaults were applied.</returns>
    public bool TryApplySettingsJson(string? json, ILogger? logger = null)
    {
        var ok = EngagementConfigValidator.TryLoadFromJson(json, out var config, out var error);
        this.Configuration = config;
        if (!ok && !string.IsNullOrWhiteSpace(json))
        {
            logger?.LogWarning("Malformed engagement settings JSON; falling back to disabled defaults. Error: {Error}", error);
        }

        return ok;
    }

    private static bool IsGuard(Monster monster) => monster.Definition.ObjectKind == NpcObjectKind.Guard;

    private static bool IsEligibleBoss(IGameContext context, EngagementConfiguration cfg, Monster monster)
    {
        if (context.Realm == RealmKind.Classic)
        {
            return cfg.EligibleBossMonsterNumbers.Contains(monster.Definition.Number);
        }

        return context.BossRules.IsBoss(monster.Definition, monster)
            || cfg.EligibleBossMonsterNumbers.Contains(monster.Definition.Number);
    }

    private static bool IsStaffAccount(Player player)
        => player.Account?.State is AccountState.GameMaster or AccountState.GameMasterInvisible or AccountState.Spectator
            || player.SelectedCharacter?.CharacterStatus == CharacterStatus.GameMaster;

    private static bool IsBannedAccount(Player player)
        => player.Account?.State is AccountState.Banned or AccountState.TemporarilyBanned
            || player.SelectedCharacter?.CharacterStatus == CharacterStatus.Banned;

    private static string BuildDailyKey(string realmKey, string seasonKey, string dayKey, string accountHash)
        => $"{realmKey}:{seasonKey}:{dayKey}:{accountHash}";

    private static string BuildSeasonPointsKey(string realmKey, string seasonKey, string accountHash)
        => $"{realmKey}:{seasonKey}:{accountHash}";

    private static string BuildRankingEntryKey(string realmKey, EngagementRankingCategory category, string weekKey, string accountHash)
        => $"{realmKey}:{category}:{weekKey}:{accountHash}";

    private static HashSet<string> BuildOptOutSet(EngagementConfiguration cfg)
        => new(cfg.OptedOutAccountHashes.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()), StringComparer.OrdinalIgnoreCase);

    private static void MergeGuildMembers(List<EngagementGuildMemberRecord> target, List<EngagementGuildMemberRecord> incoming)
    {
        foreach (var member in incoming)
        {
            var existing = target.FirstOrDefault(m => string.Equals(m.AccountHash, member.AccountHash, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                target.Add(new EngagementGuildMemberRecord
                {
                    AccountHash = member.AccountHash,
                    DeliveryAccountKey = member.DeliveryAccountKey,
                    FirstActiveAtUtc = member.FirstActiveAtUtc,
                });
            }
            else if (member.FirstActiveAtUtc < existing.FirstActiveAtUtc)
            {
                existing.FirstActiveAtUtc = member.FirstActiveAtUtc;
            }
        }
    }

    private static EngagementConfiguration CloneWithoutBossCategory(EngagementConfiguration cfg)
    {
        var copy = JsonSerializer.Deserialize<EngagementConfiguration>(JsonSerializer.Serialize(cfg)) ?? new EngagementConfiguration();
        copy.EnabledRankingCategories[EngagementRankingCategory.BossKills] = false;
        return copy;
    }

    private async ValueTask HandlePlayerDefeatAsync(Player killer, Player victim)
    {
        if (killer == victim
            || BotFairnessRules.IsBot(killer)
            || BotFairnessRules.IsBot(victim)
            || killer.Account is not { LoginName.Length: > 0 } killerAcc
            || victim.Account is not { LoginName.Length: > 0 } victimAcc)
        {
            return;
        }

        if (string.Equals(killerAcc.LoginName, victimAcc.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (this.SessionIdentityProvider is { } provider)
        {
            var (killerIp, killerMachine) = provider(killer);
            var (victimIp, victimMachine) = provider(victim);
            if (!string.IsNullOrWhiteSpace(killerIp) && string.Equals(killerIp.Trim(), victimIp?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(killerMachine) && string.Equals(killerMachine.Trim(), victimMachine?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        var cfg = this.Configuration ?? new EngagementConfiguration();
        var dayKey = EngagementTime.GetLocalDayKey(killer.GameContext.Clock.UtcNow, cfg.TimeZone);
        var killerHash = EngagementHashing.HashAccount(killerAcc.LoginName, this.AccountHashSalt);
        var victimHash = EngagementHashing.HashAccount(victimAcc.LoginName, this.AccountHashSalt);
        var pairKey = $"{killerHash}{DailyPairSeparator}{victimHash}";

        if (!this.TryRecordDailyPair(cfg, dayKey, pairKey, killer.Logger))
        {
            return;
        }

        await this.OnObjectiveProgressAsync(killer, EngagementQuestObjective.PlayerDefeat, 1).ConfigureAwait(false);
        this.EnqueueRankingUpdate(killer, EngagementRankingCategory.PlayerKills, 1);
    }

    private bool TryRecordDailyPair(EngagementConfiguration cfg, string dayKey, string pairKey, ILogger logger)
    {
        var cutoffKey = DateOnly.TryParse(dayKey, System.Globalization.CultureInfo.InvariantCulture, out var parsedDay)
            ? parsedDay.AddDays(-2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : null;
        try
        {
            var added = false;
            this.StateStore.Update<EngagementDailyPairCacheState>(cfg.PairCacheFileName, PairCacheSectionKey, current =>
            {
                var next = current ?? new();
                if (cutoffKey is not null)
                {
                    foreach (var staleKey in next.PairsByDay.Keys.Where(k => string.CompareOrdinal(k, cutoffKey) < 0).ToList())
                    {
                        next.PairsByDay.Remove(staleKey);
                    }
                }

                if (!next.PairsByDay.TryGetValue(dayKey, out var set))
                {
                    set = new(StringComparer.OrdinalIgnoreCase);
                    next.PairsByDay[dayKey] = set;
                }

                added = set.Add(pairKey);
                return next;
            });
            return added;
        }
#pragma warning disable CA1031 // Unreadable daily-pair cache must fall back safely without interrupting gameplay.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Daily PK pair cache unavailable; falling back to in-memory cache.");
            if (cutoffKey is not null)
            {
                foreach (var staleKey in this._fallbackPairs.Keys.Where(k => string.CompareOrdinal(k, cutoffKey) < 0).ToList())
                {
                    this._fallbackPairs.TryRemove(staleKey, out _);
                }
            }

            var set = this._fallbackPairs.GetOrAdd(dayKey, _ => new(StringComparer.OrdinalIgnoreCase));
            lock (set)
            {
                return set.Add(pairKey);
            }
        }
    }

    private void EnsureCurrentWeekResetRow(Player player, EngagementConfiguration cfg)
    {
        var realm = player.GameContext.Realm;
        if (!cfg.WeeklyRankingsEnabled
            || !cfg.IsCategoryEnabled(EngagementRankingCategory.Resets)
            || realm == RealmKind.Arena
            || player.Account is not { LoginName.Length: > 0 } account)
        {
            return;
        }

        var utcNow = player.GameContext.Clock.UtcNow;
        if (!this.PolicyVerifier.Verify(realm, EngagementSubsystem.WeeklyRankings, utcNow).Allowed)
        {
            return;
        }

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        var weekKey = EngagementTime.GetIsoWeekKey(utcNow, cfg.TimeZone);
        var accountHash = EngagementHashing.HashAccount(account.LoginName, this.AccountHashSalt);
        var entryKey = BuildRankingEntryKey(realmKey, EngagementRankingCategory.Resets, weekKey, accountHash);
        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var displayName = player.SelectedCharacter?.Name ?? accountHash[..12];

        this.StateStore.Update<EngagementStoreState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (next.RankingEntries.ContainsKey(entryKey))
            {
                return next;
            }

            next.RankingEntries[entryKey] = new EngagementRankingEntry
            {
                RealmKey = realmKey,
                Category = EngagementRankingCategory.Resets,
                WeekKey = weekKey,
                AccountHash = accountHash,
                DeliveryAccountKey = account.LoginName,
                DisplayName = displayName,
                GuildId = player.GuildStatus?.GuildId ?? 0,
                Score = 0,
                FirstAchievedAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
                Level = level,
                IsBanned = IsBannedAccount(player),
                IsStaff = IsStaffAccount(player),
                IsBot = BotFairnessRules.IsBot(player),
            };
            return next;
        });
    }

    private void EnqueueRankingUpdate(Player player, EngagementRankingCategory category, long delta)
    {
        var cfg = this.Configuration ?? new EngagementConfiguration();
        if (!cfg.WeeklyRankingsEnabled || player.GameContext.Realm == RealmKind.Arena || player.Account is not { LoginName.Length: > 0 } account)
        {
            return;
        }

        var utcNow = player.GameContext.Clock.UtcNow;
        if (!this.PolicyVerifier.Verify(player.GameContext.Realm, EngagementSubsystem.WeeklyRankings, utcNow).Allowed)
        {
            return;
        }

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm);
        var weekKey = EngagementTime.GetIsoWeekKey(utcNow, cfg.TimeZone);
        var accountHash = EngagementHashing.HashAccount(account.LoginName, this.AccountHashSalt);
        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var displayName = player.SelectedCharacter?.Name ?? accountHash[..12];

        if (cfg.IsCategoryEnabled(category))
        {
            this.BufferRankingScore(
                new EngagementRankingEntry
                {
                    RealmKey = realmKey,
                    Category = category,
                    WeekKey = weekKey,
                    AccountHash = accountHash,
                    DeliveryAccountKey = account.LoginName,
                    DisplayName = displayName,
                    GuildId = player.GuildStatus?.GuildId ?? 0,
                    Score = 0,
                    FirstAchievedAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
                    Level = level,
                    IsBanned = IsBannedAccount(player),
                    IsStaff = IsStaffAccount(player),
                    IsBot = BotFairnessRules.IsBot(player),
                },
                delta);
        }

        if (cfg.IsCategoryEnabled(EngagementRankingCategory.Guilds) && player.GuildStatus is { GuildId: > 0 } guildStatus)
        {
            var guildHash = EngagementHashing.HashAccount($"guild:{guildStatus.GuildId}", this.AccountHashSalt);
            this.BufferRankingScore(
                new EngagementRankingEntry
                {
                    RealmKey = realmKey,
                    Category = EngagementRankingCategory.Guilds,
                    WeekKey = weekKey,
                    AccountHash = guildHash,
                    DeliveryAccountKey = account.LoginName,
                    DisplayName = $"Guild #{guildStatus.GuildId}",
                    GuildId = guildStatus.GuildId,
                    Score = 0,
                    FirstAchievedAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
                    Level = level,
                    IsBanned = IsBannedAccount(player),
                    IsStaff = IsStaffAccount(player),
                    IsBot = BotFairnessRules.IsBot(player),
                    ActiveGuildMembers =
                    [
                        new EngagementGuildMemberRecord
                        {
                            AccountHash = accountHash,
                            DeliveryAccountKey = account.LoginName,
                            FirstActiveAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
                        },
                    ],
                },
                delta);
        }
    }

    private void ResumePendingDistributions(IGameContext gameContext)
    {
        var cfg = this.Configuration ?? new EngagementConfiguration();
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(gameContext.Realm);
        var state = this.StateStore.Read<EngagementStoreState>(cfg.FileName, SectionKey);
        if (state is null)
        {
            return;
        }

        var pending = state.Snapshots.Values
            .Where(s => !s.Skipped
                && string.Equals(s.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
                && s.Deliveries.Values.Any(d => !d.Delivered))
            .Select(s => s.SnapshotKey)
            .ToList();

        foreach (var key in pending)
        {
            this.DistributeWeeklySnapshot(gameContext, key);
        }
    }

    private sealed record ScoreBufferEntry(EngagementRankingEntry Entry, long Delta);
}
