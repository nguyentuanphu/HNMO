// <copyright file="MissionsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;

/// <summary>Manages daily/weekly missions, streaks, login calendar, play-time coins, milestones, and referrals.</summary>
[Guid("6b1f2e84-3c5d-4a97-8e20-f4d7a1b9c356")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MissionsPlugIn_Name), Description = nameof(PlugInResources.MissionsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MissionsPlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
    IAttackableGotKilledPlugIn,
    IMiniGameEndedPlugIn,
    IItemCraftedPlugIn,
    IMoneyPickedUpPlugIn,
    ICharacterLevelUpPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<MissionsConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "missions";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextMinuteTick = [];
    private readonly ConditionalWeakTable<Player, StrongBox<double>> _onlineMinuteCredit = [];

    /// <inheritdoc />
    public MissionsConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MissionsConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        await this.TryCheckLoginCalendarAsync(player).ConfigureAwait(false);
        await this.TryDeliverPendingInviterRewardsAsync(player).ConfigureAwait(false);
        await this.CheckLevelMilestonesAndInvitesAsync(player).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is not Monster monster || killer is not Player player)
        {
            return;
        }

        var mapNumber = player.CurrentMap?.Definition.Number ?? -1;
        var changed = this.AdvanceMissions(
            player,
            m => string.Equals(m.Kind, "KillMonsters", StringComparison.OrdinalIgnoreCase)
                && (m.MonsterNumber == 0 || m.MonsterNumber == monster.Definition.Number)
                && (m.MapNumber < 0 || m.MapNumber == mapNumber),
            1);

        if (changed)
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        var eventName = miniGame.Definition.Type.ToString();
        foreach (var player in finishers)
        {
            var isWinner = winner == player;
            var changed = this.AdvanceMissions(
                player,
                m => (string.Equals(m.Kind, "FinishEvent", StringComparison.OrdinalIgnoreCase)
                        || (isWinner && string.Equals(m.Kind, "WinEvent", StringComparison.OrdinalIgnoreCase)))
                    && (string.Equals(m.EventType, "Any", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.EventType, eventName, StringComparison.OrdinalIgnoreCase)),
                1);

            if (changed)
            {
                await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask ItemCraftedAsync(Player player, CraftingResult result)
    {
        if (result != CraftingResult.Success)
        {
            return;
        }

        if (this.AdvanceMissions(player, m => string.Equals(m.Kind, "ChaosMachineMix", StringComparison.OrdinalIgnoreCase), 1))
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask MoneyPickedUpAsync(Player player, uint amount)
    {
        var delta = (int)Math.Min(amount, int.MaxValue);
        if (delta <= 0)
        {
            return;
        }

        if (this.AdvanceMissions(player, m => string.Equals(m.Kind, "PickUpZen", StringComparison.OrdinalIgnoreCase), delta))
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask CharacterLeveledUpAsync(Player player)
    {
        var changed = this.AdvanceMissions(player, m => string.Equals(m.Kind, "LevelUp", StringComparison.OrdinalIgnoreCase), 1);
        changed |= await this.CheckLevelMilestonesAndInvitesAsync(player).ConfigureAwait(false);
        if (changed)
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        var now = gameContext.Clock.UtcNow;
        var next = this._nextMinuteTick.GetValue(gameContext, _ => new(now));
        if (now < next.Value)
        {
            return;
        }

        next.Value = now.AddMinutes(1);
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.Account is not { IsBot: false } || player.SelectedCharacter is null || player.PlayerState.CurrentState != PlayerState.EnteredWorld)
            {
                continue;
            }

            var isOffline = player is Offline.OfflinePlayer;
            if (!isOffline)
            {
                this.AdvanceMissions(player, m => string.Equals(m.Kind, "PlayMinutes", StringComparison.OrdinalIgnoreCase), 1);
            }

            if (settings.OnlineTime.Enabled && settings.OnlineTime.CoinsPerHour > 0)
            {
                var credit = isOffline && settings.OnlineTime.AutoPlayCountsHalf ? 0.5 : (isOffline ? 0.0 : 1.0);
                if (credit > 0)
                {
                    var box = this._onlineMinuteCredit.GetOrCreateValue(player);
                    box.Value += credit;
                    if (box.Value >= 60.0)
                    {
                        box.Value -= 60.0;
                        await this.TryAwardCappedCoinsAsync(
                            player,
                            settings.OnlineTime.CoinType,
                            settings.OnlineTime.CoinsPerHour,
                            reference: $"online:{player.Account!.LoginName}:{now:yyyyMMddHHmm}",
                            reason: "Online play time reward",
                            subCap: settings.OnlineTime.DailyCap,
                            isOnlineTime: true).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>Awards reset milestone coins when configured.</summary>
    /// <param name="player">The player who completed a reset.</param>
    /// <returns>The task.</returns>
    public async ValueTask OnResetCompletedAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Milestones.Enabled || settings.Milestones.CoinsPerReset <= 0 || player.Account is null)
        {
            return;
        }

        var resetsCount = (int)(player.Attributes?[Stats.Resets] ?? 0);
        await this.TryAwardCappedCoinsAsync(
            player,
            settings.Milestones.CoinType,
            settings.Milestones.CoinsPerReset,
            reference: $"milestone:{player.Account.LoginName}:rr:{resetsCount}",
            reason: $"Reset milestone #{resetsCount}").ConfigureAwait(false);
    }

    /// <summary>Registers a referral invite from <paramref name="inviterAccount"/> for <paramref name="invitedAccount"/>.</summary>
    /// <param name="inviterAccount">Inviter account login name.</param>
    /// <param name="invitedAccount">Invited account login name.</param>
    /// <param name="inviterAddress">Optional IP address of inviter.</param>
    /// <param name="invitedAddress">Optional IP address of invited player.</param>
    /// <returns><c>true</c> if registered; <c>false</c> if invalid or refused.</returns>
    public bool TryRegisterInvite(string inviterAccount, string invitedAccount, string? inviterAddress = null, string? invitedAddress = null)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Invite.Enabled || string.IsNullOrWhiteSpace(inviterAccount) || string.IsNullOrWhiteSpace(invitedAccount))
        {
            return false;
        }

        if (string.Equals(inviterAccount.Trim(), invitedAccount.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (settings.Invite.RefuseSameAddress
            && !string.IsNullOrWhiteSpace(inviterAddress)
            && string.Equals(inviterAddress.Trim(), invitedAddress?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var recorded = false;
        this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var key = invitedAccount.Trim();
            if (next.InvitesByInvitedAccount.ContainsKey(key))
            {
                return next;
            }

            next.InvitesByInvitedAccount[key] = new InviteEntry
            {
                InviterAccount = inviterAccount.Trim(),
                InvitedAccount = key,
                InvitedEligible = false,
                InvitedRewarded = false,
                InviterRewarded = false,
            };
            recorded = true;
            return next;
        });

        return recorded;
    }

    /// <summary>Claims a completed daily or weekly mission reward.</summary>
    /// <param name="player">The player.</param>
    /// <param name="missionId">The mission identifier.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> ClaimMissionAsync(Player player, string missionId)
    {
        var settings = this.Configuration ??= new();
        if (player.Account is not { } account || player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        var def = settings.Missions.FirstOrDefault(m => m.Enabled && string.Equals(m.Id, missionId, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            var unknown = player.GetText($"Unknown mission '{missionId}'.", $"Không tìm thấy nhiệm vụ '{missionId}'.");
            await this.SendStateAsync(player, requested: true, success: false, unknown).ConfigureAwait(false);
            return (false, unknown);
        }

        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                var now = player.GameContext.Clock.UtcNow;
                var periodKey = this.GetPeriodKey(now, def.Period, settings);
                var dayKey = this.GetPeriodKey(now, "Daily", settings);
                var slotKey = $"{periodKey}:{def.Id}";

                if (player.SavesDisabled)
                {
                    var disabled = player.GetText("Cannot claim right now; please relogin.", "Không thể nhận thưởng lúc này; vui lòng đăng nhập lại.");
                    await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
                    return (false, disabled);
                }

                var cappedCoins = 0;
                string? preCheckError = null;
                this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    var acc = GetOrCreateAccount(next, account.LoginName);
                    acc.ProgressBySlot.TryGetValue(slotKey, out var progress);
                    if (progress < def.Target)
                    {
                        preCheckError = player.GetText("Mission is not completed yet.", "Nhiệm vụ chưa hoàn thành.");
                        return next;
                    }

                    if (acc.ClaimedSlots.Contains(slotKey))
                    {
                        preCheckError = player.GetText("Mission reward already claimed.", "Phần thưởng nhiệm vụ đã được nhận rồi.");
                        return next;
                    }

                    acc.InProgressSlots ??= new(StringComparer.OrdinalIgnoreCase);
                    if (acc.InProgressSlots.Contains(slotKey))
                    {
                        preCheckError = player.GetText("A previous mission claim is recovering; please contact an administrator if it persists.", "Một lượt nhận thưởng nhiệm vụ trước đó đang khôi phục; vui lòng liên hệ quản trị nếu vẫn tiếp diễn.");
                        return next;
                    }

                    // Persist a write-ahead marker BEFORE calling TryGrantRewardsDetailedAsync so a stop before commit cannot double-grant.
                    acc.InProgressSlots.Add(slotKey);
                    cappedCoins = this.GetRemainingDailyCoins(acc, now, settings, def.Reward.Coins);
                    RecordEarnedCoins(acc, dayKey, cappedCoins);
                    return next;
                });

                if (preCheckError is not null)
                {
                    await this.SendStateAsync(player, requested: true, success: false, preCheckError).ConfigureAwait(false);
                    return (false, preCheckError);
                }

                var outcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(
                        player,
                        def.Reward.Zen,
                        cappedCoins,
                        def.Reward.CoinType,
                        def.Reward.Items,
                        coinReference: $"mission:{account.LoginName}:{slotKey}",
                        coinReason: $"Mission {def.Id}").ConfigureAwait(false);
                if (outcome is not (RewardGrantOutcome.Granted or RewardGrantOutcome.GoodsGrantedCoinsWaiting))
                {
                    if (outcome != RewardGrantOutcome.SaveUnknown && !player.SavesDisabled)
                    {
                        this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            var acc = GetOrCreateAccount(next, account.LoginName);
                            acc.InProgressSlots?.Remove(slotKey);
                            if (cappedCoins > 0)
                            {
                                RevertEarnedCoins(acc, dayKey, cappedCoins);
                            }

                            return next;
                        });
                    }

                    var error = outcome switch
                    {
                        RewardGrantOutcome.InventoryFull => player.GetText("Make space in your inventory before claiming.", "Hãy dọn trống hành trang trước khi nhận."),
                        RewardGrantOutcome.ZenLimit => player.GetText("Zen limit reached. Free some Zen before claiming.", "Đã đạt giới hạn Zen. Hãy giảm bớt Zen trước khi nhận."),
                        RewardGrantOutcome.CoinLimit => player.GetText("Coin balance limit reached. Spend some coins before claiming.", "Đã đạt giới hạn xu. Hãy chi bớt xu trước khi nhận."),
                        RewardGrantOutcome.CoinAlreadyGranted => player.GetText("Mission reward coin grant was already issued.", "Xu thưởng của nhiệm vụ này đã được cấp trước đó."),
                        RewardGrantOutcome.SaveUnknown => player.GetText("Could not confirm saving your reward. Please relog before retrying.", "Không thể xác nhận việc lưu phần thưởng. Vui lòng đăng nhập lại trước khi thử lại."),
                        RewardGrantOutcome.SaveFailed => player.GetText("Failed to save your reward. Please try again later.", "Lưu phần thưởng thất bại. Vui lòng thử lại sau."),
                        _ => player.GetText("Could not grant mission reward right now.", "Không thể trao phần thưởng nhiệm vụ lúc này."),
                    };
                    await this.SendStateAsync(player, requested: true, success: false, error).ConfigureAwait(false);
                    return (false, error);
                }

                var streakBonusCoins = 0;
                var totalClaimed = 0;
                var streakBonusReady = false;
                this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    var entry = GetOrCreateAccount(next, account.LoginName);
                    entry.InProgressSlots?.Remove(slotKey);
                    entry.ClaimedSlots.Add(slotKey);
                    entry.TotalMissionsClaimed++;
                    totalClaimed = entry.TotalMissionsClaimed;

                    if (string.Equals(def.Period, "Daily", StringComparison.OrdinalIgnoreCase))
                    {
                        var dailyCount = settings.Missions.Count(m => m.Enabled
                            && string.Equals(m.Period, "Daily", StringComparison.OrdinalIgnoreCase)
                            && entry.ClaimedSlots.Contains($"{dayKey}:{m.Id}"));
                        var req = Math.Max(1, settings.StreakMissionsRequired);
                        if (dailyCount >= req && !string.Equals(entry.LastStreakDayKey, dayKey, StringComparison.Ordinal))
                        {
                            var yesterday = DateOnly.ParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(-1).ToString("yyyy-MM-dd");
                            entry.StreakCount = string.Equals(entry.LastStreakDayKey, yesterday, StringComparison.Ordinal)
                                ? entry.StreakCount + 1
                                : 1;
                            entry.LastStreakDayKey = dayKey;
                        }

                        if (settings.StreakBonusDay > 0 && entry.StreakCount >= settings.StreakBonusDay && !entry.StreakBonusClaimed)
                        {
                            streakBonusCoins = this.GetRemainingDailyCoins(entry, now, settings, settings.StreakBonus.Coins);
                            RecordEarnedCoins(entry, dayKey, streakBonusCoins);
                            streakBonusReady = true;
                        }
                    }

                    return next;
                });

                string? streakMessage = null;
                if (streakBonusReady)
                {
                    var streakOutcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(
                        player,
                        settings.StreakBonus.Zen,
                        streakBonusCoins,
                        settings.StreakBonus.CoinType,
                        settings.StreakBonus.Items,
                        coinReference: $"streak:{account.LoginName}:{dayKey}",
                        coinReason: "Mission streak bonus").ConfigureAwait(false);
                    if (streakOutcome is RewardGrantOutcome.Granted or RewardGrantOutcome.GoodsGrantedCoinsWaiting)
                    {
                        this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            GetOrCreateAccount(next, account.LoginName).StreakBonusClaimed = true;
                            return next;
                        });

                        if (streakOutcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting)
                        {
                            streakMessage = player.GetText(
                                "Streak bonus items/Zen were delivered; the coins are waiting until the shop is back on.",
                                "Vật phẩm/Zen thưởng chuỗi đã được trao; phần xu đang chờ đến khi cửa hàng mở lại.");
                        }
                    }
                    else
                    {
                        if (!player.SavesDisabled && streakOutcome != RewardGrantOutcome.SaveUnknown && streakBonusCoins > 0)
                        {
                            this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                            {
                                var next = current ?? new();
                                RevertEarnedCoins(GetOrCreateAccount(next, account.LoginName), dayKey, streakBonusCoins);
                                return next;
                            });
                        }

                        streakMessage = streakOutcome switch
                        {
                            RewardGrantOutcome.InventoryFull => player.GetText("Streak bonus waiting: make space in your inventory.", "Thưởng chuỗi đang chờ: hãy dọn trống hành trang."),
                            RewardGrantOutcome.ZenLimit => player.GetText("Streak bonus waiting: Zen limit reached.", "Thưởng chuỗi đang chờ: đã đạt giới hạn Zen."),
                            RewardGrantOutcome.CoinLimit => player.GetText("Streak bonus waiting: coin balance limit reached.", "Thưởng chuỗi đang chờ: đã đạt giới hạn xu."),
                            RewardGrantOutcome.CoinAlreadyGranted => player.GetText("Streak bonus coin grant was already issued.", "Xu thưởng chuỗi đã được cấp trước đó."),
                            RewardGrantOutcome.SaveUnknown => player.GetText("Streak bonus could not be confirmed saved; please relog before retrying.", "Không thể xác nhận việc lưu thưởng chuỗi; vui lòng đăng nhập lại trước khi thử lại."),
                            RewardGrantOutcome.SaveFailed => player.GetText("Failed to save your streak bonus. Please try again later.", "Lưu thưởng chuỗi thất bại. Vui lòng thử lại sau."),
                            _ => player.GetText("Could not grant streak bonus right now.", "Không thể trao thưởng chuỗi lúc này."),
                        };
                    }
                }

                if (GuildsPlugIn.Find(player.GameContext) is { } guilds)
                {
                    await guilds.AwardMissionXpAsync(player).ConfigureAwait(false);
                }

                CustomRanksPlugIn.Find(player.GameContext)?.UpdateProgress(character.Name, missionsClaimed: totalClaimed);

                var ok = outcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting
                    ? player.GetText(
                        $"Claimed reward for '{def.TitleEn}'! Your items/Zen were delivered; the coins are waiting until the shop is back on.",
                        $"Đã nhận thưởng nhiệm vụ '{def.TitleVi}'! Vật phẩm/Zen đã được trao; phần xu đang chờ đến khi cửa hàng mở lại.")
                    : player.GetText($"Claimed reward for '{def.TitleEn}'.", $"Đã nhận thưởng nhiệm vụ '{def.TitleVi}'.");
                if (streakMessage is not null)
                {
                    ok = $"{ok} {streakMessage}";
                }

                await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
                return (true, ok);
            }).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>Sends missions, streak, login calendar, and milestone status JSON to <see cref="IHnmoMissionsViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var now = player.GameContext.Clock.UtcNow;
        var state = this.StateStore.Read<MissionsState>(settings.FileName, SectionKey) ?? new();
        var accName = player.Account?.LoginName ?? string.Empty;
        var accState = !string.IsNullOrEmpty(accName) && state.Accounts.TryGetValue(accName, out var found) ? found : new();

        var dayKey = this.GetPeriodKey(now, "Daily", settings);
        var weekKey = this.GetPeriodKey(now, "Weekly", settings);
        var nowMs = new DateTimeOffset(DateTime.SpecifyKind(now, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        accState.DailyCoinsEarned.TryGetValue(dayKey, out var earnedToday);
        accState.DailyOnlineCoinsEarned.TryGetValue(dayKey, out var onlineCoinsToday);
        var localToday = HnmoRewardHelper.GetLocalDate(now, settings.TimeZone);
        var monthKey = localToday.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var daysInMonth = DateTime.DaysInMonth(localToday.Year, localToday.Month);
        var dailyReq = Math.Max(1, settings.StreakMissionsRequired);

        var missions = settings.Missions.Where(m => m.Enabled).Select(m =>
        {
            var pk = this.GetPeriodKey(now, m.Period, settings);
            var slotKey = $"{pk}:{m.Id}";
            accState.ProgressBySlot.TryGetValue(slotKey, out var prog);
            return new
            {
                id = m.Id,
                period = string.Equals(m.Period, "Weekly", StringComparison.OrdinalIgnoreCase) ? "weekly" : "daily",
                kind = m.Kind,
                titleEn = m.TitleEn,
                titleVi = m.TitleVi,
                value = Math.Min(prog, m.Target),
                target = m.Target,
                claimed = accState.ClaimedSlots.Contains(slotKey),
                reward = new
                {
                    zen = m.Reward.Zen,
                    coins = m.Reward.Coins,
                    coinType = HnmoRewardHelper.ToCoinTypeName(m.Reward.CoinType),
                    items = m.Reward.Items.Select(i => new { group = i.Group, number = i.Number, level = i.Level, count = i.Count }),
                },
            };
        });

        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            now = nowMs,
            day = dayKey,
            week = weekKey,
            nextDaily = nowMs,
            nextWeekly = nowMs,
            missions,
            streak = new
            {
                days = accState.StreakCount,
                todayCounted = string.Equals(accState.LastStreakDayKey, dayKey, StringComparison.Ordinal),
                required = dailyReq,
                bonusDay = settings.StreakBonusDay,
                bonusClaimable = settings.StreakBonusDay > 0 && accState.StreakCount >= settings.StreakBonusDay && !accState.StreakBonusClaimed,
                bonus = new
                {
                    zen = settings.StreakBonus.Zen,
                    coins = settings.StreakBonus.Coins,
                    coinType = HnmoRewardHelper.ToCoinTypeName(settings.StreakBonus.CoinType),
                    items = settings.StreakBonus.Items.Select(i => new { group = i.Group, number = i.Number, level = i.Level, count = i.Count }),
                },
            },
            calendar = new
            {
                enabled = settings.LoginCalendar.Enabled,
                month = monthKey,
                claimedDays = accState.LoginDays.Count,
                claimedToday = accState.LoginDays.Contains(dayKey),
                daysInMonth,
                coinType = HnmoRewardHelper.ToCoinTypeName(settings.LoginCalendar.CoinType),
                rewards = settings.LoginCalendar.Days.Select(d => d.Coins).ToArray(),
            },
            online = new
            {
                enabled = settings.OnlineTime.Enabled,
                coinsToday = onlineCoinsToday,
                cap = settings.OnlineTime.DailyCap,
                minutesToday = 0,
                coinsPerHour = settings.OnlineTime.CoinsPerHour,
                coinType = HnmoRewardHelper.ToCoinTypeName(settings.OnlineTime.CoinType),
                autoPlayHalf = settings.OnlineTime.AutoPlayCountsHalf,
            },
            earned = new
            {
                today = earnedToday,
                cap = settings.EarnedDailyCap,
                owed = 0,
            },
            milestones = new
            {
                enabled = settings.Milestones.Enabled,
                coinType = HnmoRewardHelper.ToCoinTypeName(settings.Milestones.CoinType),
                levels = settings.Milestones.Levels.Select(l => new { level = l.Level, coins = l.Coins }),
                coinsPerReset = settings.Milestones.CoinsPerReset,
            },
            invite = new
            {
                enabled = settings.Invite.Enabled,
                code = accName,
                invitedBy = state.InvitesByInvitedAccount.TryGetValue(accName, out var inv) ? inv.InviterAccount : null,
                rewarded = inv?.InvitedRewarded is true,
                requiredLevel = settings.Invite.RequiredLevel,
                inviterCoins = settings.Invite.InviterCoins,
                invitedCoins = settings.Invite.InvitedCoins,
                coinType = HnmoRewardHelper.ToCoinTypeName(settings.Invite.CoinType),
            },
            @event = string.IsNullOrEmpty(message) ? null : new
            {
                type = "status",
                result = success ? "ok" : "error",
                text = message,
            },
        });

        return player.InvokeViewPlugInAsync<IHnmoMissionsViewPlugIn>(x => x.ShowMissionsAsync(json, requested));
    }

    internal static MissionsPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<MissionsPlugIn>();

    private static AccountMissionsState GetOrCreateAccount(MissionsState state, string accountName)
    {
        if (!state.Accounts.TryGetValue(accountName, out var acc))
        {
            acc = new();
            state.Accounts[accountName] = acc;
        }

        return acc;
    }

    private static void RecordEarnedCoins(AccountMissionsState acc, string dayKey, int coins, bool isOnlineTime = false)
    {
        if (coins <= 0)
        {
            return;
        }

        acc.DailyCoinsEarned.TryGetValue(dayKey, out var total);
        acc.DailyCoinsEarned[dayKey] = total + coins;
        if (isOnlineTime)
        {
            acc.DailyOnlineCoinsEarned.TryGetValue(dayKey, out var onlineTotal);
            acc.DailyOnlineCoinsEarned[dayKey] = onlineTotal + coins;
        }
    }

    private static void RevertEarnedCoins(AccountMissionsState acc, string dayKey, int coins, bool isOnlineTime = false)
    {
        if (coins <= 0)
        {
            return;
        }

        if (acc.DailyCoinsEarned.TryGetValue(dayKey, out var total))
        {
            acc.DailyCoinsEarned[dayKey] = Math.Max(0, total - coins);
        }

        if (isOnlineTime && acc.DailyOnlineCoinsEarned.TryGetValue(dayKey, out var onlineTotal))
        {
            acc.DailyOnlineCoinsEarned[dayKey] = Math.Max(0, onlineTotal - coins);
        }
    }

    private string GetPeriodKey(DateTime utcNow, string period, MissionsConfiguration settings)
    {
        var shifted = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), HnmoRewardHelper.ResolveTimeZone(settings.TimeZone))
            .AddHours(-settings.ResetHour);
        var date = DateOnly.FromDateTime(shifted);
        if (string.Equals(period, "Weekly", StringComparison.OrdinalIgnoreCase))
        {
            var cal = CultureInfo.InvariantCulture.Calendar;
            var dt = date.ToDateTime(TimeOnly.MinValue);
            var week = cal.GetWeekOfYear(dt, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
            return $"{dt.Year:D4}-W{week:D2}";
        }

        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private int GetRemainingDailyCoins(AccountMissionsState acc, DateTime utcNow, MissionsConfiguration settings, int requestedCoins, int? subCap = null, bool isOnlineTime = false)
    {
        if (requestedCoins <= 0)
        {
            return 0;
        }

        var dayKey = this.GetPeriodKey(utcNow, "Daily", settings);
        acc.DailyCoinsEarned.TryGetValue(dayKey, out var usedToday);
        var globalCap = settings.EarnedDailyCap > 0 ? Math.Max(0, settings.EarnedDailyCap - usedToday) : requestedCoins;

        var localCap = requestedCoins;
        if (isOnlineTime && subCap is { } cap and > 0)
        {
            acc.DailyOnlineCoinsEarned.TryGetValue(dayKey, out var usedOnline);
            localCap = Math.Max(0, cap - usedOnline);
        }

        return Math.Min(requestedCoins, Math.Min(globalCap, localCap));
    }

    private async ValueTask<int> TryAwardCappedCoinsAsync(
        Player player,
        CashShopCoinType coinType,
        int requestedCoins,
        string reference,
        string reason,
        int? subCap = null,
        bool isOnlineTime = false)
    {
        var (outcome, granted) = await this.TryAwardCappedCoinsCoreAsync(player, coinType, requestedCoins, reference, reason, subCap, isOnlineTime).ConfigureAwait(false);
        return outcome == CoinGrantOutcome.Granted ? granted : 0;
    }

    private async ValueTask<(CoinGrantOutcome Outcome, int Granted)> TryAwardCappedCoinsCoreAsync(
        Player player,
        CashShopCoinType coinType,
        int requestedCoins,
        string reference,
        string reason,
        int? subCap = null,
        bool isOnlineTime = false)
    {
        if (requestedCoins <= 0 || player.Account is not { } account)
        {
            return (CoinGrantOutcome.Granted, 0);
        }

        if (player.SavesDisabled)
        {
            return (CoinGrantOutcome.Failed, 0);
        }

        var settings = this.Configuration ??= new();
        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                var now = player.GameContext.Clock.UtcNow;
                var dayKey = this.GetPeriodKey(now, "Daily", settings);
                var granted = 0;
                this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    var accState = GetOrCreateAccount(next, account.LoginName);
                    granted = this.GetRemainingDailyCoins(accState, now, settings, requestedCoins, subCap, isOnlineTime);
                    if (granted > 0)
                    {
                        RecordEarnedCoins(accState, dayKey, granted, isOnlineTime);
                    }

                    return next;
                });

                if (granted <= 0)
                {
                    return (CoinGrantOutcome.Failed, 0);
                }

                var outcome = await HnmoRewardHelper.TryGrantCoinsDetailedAsync(player, coinType, granted, reference, reason).ConfigureAwait(false);
                if (outcome != CoinGrantOutcome.Granted && !player.SavesDisabled)
                {
                    this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                    {
                        var next = current ?? new();
                        RevertEarnedCoins(GetOrCreateAccount(next, account.LoginName), dayKey, granted, isOnlineTime);
                        return next;
                    });
                }

                return (outcome, outcome == CoinGrantOutcome.Granted ? granted : 0);
            }).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    private async ValueTask TryCheckLoginCalendarAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.LoginCalendar.Enabled || player.Account is not { } account)
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        var dayKey = this.GetPeriodKey(now, "Daily", settings);
        var state = this.StateStore.Read<MissionsState>(settings.FileName, SectionKey) ?? new();
        var accState = state.Accounts.TryGetValue(account.LoginName, out var found) ? found : new();
        if (accState.LoginDays.Contains(dayKey))
        {
            return;
        }

        var dayNumber = accState.LoginDays.Count + 1;
        var dayOverride = settings.LoginCalendar.Days.FirstOrDefault(d => d.Day == dayNumber);
        var rewardCoins = dayOverride?.Coins ?? settings.LoginCalendar.DefaultCoins;

        if (rewardCoins > 0)
        {
            var (outcome, _) = await this.TryAwardCappedCoinsCoreAsync(
                player,
                settings.LoginCalendar.CoinType,
                rewardCoins,
                reference: $"calendar:{account.LoginName}:{dayKey}",
                reason: $"Login calendar {dayKey}").ConfigureAwait(false);
            if (outcome == CoinGrantOutcome.Failed)
            {
                return;
            }
        }

        this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            GetOrCreateAccount(next, account.LoginName).LoginDays.Add(dayKey);
            return next;
        });
    }

    private async ValueTask<bool> CheckLevelMilestonesAndInvitesAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (player.Account is not { } account || player.Attributes is not { } attrs)
        {
            return false;
        }

        var level = (int)attrs[Stats.Level];
        var changed = false;

        if (settings.Milestones.Enabled)
        {
            var state = this.StateStore.Read<MissionsState>(settings.FileName, SectionKey) ?? new();
            var accState = state.Accounts.TryGetValue(account.LoginName, out var found) ? found : new();
            foreach (var milestone in settings.Milestones.Levels.Where(m => level >= m.Level && !accState.ClaimedLevelMilestones.Contains(m.Level)).ToList())
            {
                if (milestone.Coins > 0)
                {
                    var (outcome, _) = await this.TryAwardCappedCoinsCoreAsync(
                        player,
                        settings.Milestones.CoinType,
                        milestone.Coins,
                        reference: $"milestone:{account.LoginName}:lv:{milestone.Level}",
                        reason: $"Level {milestone.Level} milestone").ConfigureAwait(false);
                    if (outcome == CoinGrantOutcome.Failed)
                    {
                        continue;
                    }
                }

                this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    GetOrCreateAccount(next, account.LoginName).ClaimedLevelMilestones.Add(milestone.Level);
                    return next;
                });
                changed = true;
            }
        }

        if (settings.Invite.Enabled && level >= settings.Invite.RequiredLevel)
        {
            var state = this.StateStore.Read<MissionsState>(settings.FileName, SectionKey) ?? new();
            if (state.InvitesByInvitedAccount.TryGetValue(account.LoginName, out var invite))
            {
                if (!invite.InvitedEligible)
                {
                    this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                    {
                        var next = current ?? new();
                        if (next.InvitesByInvitedAccount.TryGetValue(account.LoginName, out var target))
                        {
                            target.InvitedEligible = true;
                        }

                        return next;
                    });
                }

                if (!invite.InvitedRewarded)
                {
                    var markInvited = settings.Invite.InvitedCoins <= 0;
                    if (!markInvited)
                    {
                        var (outcome, _) = await this.TryAwardCappedCoinsCoreAsync(
                            player,
                            settings.Invite.CoinType,
                            settings.Invite.InvitedCoins,
                            reference: $"invite:invited:{account.LoginName}",
                            reason: "Referral welcome reward").ConfigureAwait(false);
                        markInvited = outcome is CoinGrantOutcome.Granted or CoinGrantOutcome.AlreadyGranted;
                    }

                    if (markInvited)
                    {
                        this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                        {
                            var next = current ?? new();
                            if (next.InvitesByInvitedAccount.TryGetValue(account.LoginName, out var target))
                            {
                                target.InvitedRewarded = true;
                            }

                            return next;
                        });
                        changed = true;
                    }
                }

                if (!invite.InviterRewarded)
                {
                    var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
                    var inviter = players.FirstOrDefault(p =>
                        p.SelectedCharacter is not null
                        && p.PlayerState.CurrentState == PlayerState.EnteredWorld
                        && string.Equals(p.Account?.LoginName, invite.InviterAccount, StringComparison.OrdinalIgnoreCase));
                    if (inviter is not null)
                    {
                        var markInviter = settings.Invite.InviterCoins <= 0;
                        if (!markInviter)
                        {
                            var (outcome, _) = await this.TryAwardCappedCoinsCoreAsync(
                                inviter,
                                settings.Invite.CoinType,
                                settings.Invite.InviterCoins,
                                reference: $"invite:inviter:{invite.InviterAccount}:{account.LoginName}",
                                reason: $"Referral reward for {account.LoginName}").ConfigureAwait(false);
                            markInviter = outcome is CoinGrantOutcome.Granted or CoinGrantOutcome.AlreadyGranted;
                        }

                        if (markInviter)
                        {
                            this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                            {
                                var next = current ?? new();
                                if (next.InvitesByInvitedAccount.TryGetValue(account.LoginName, out var target))
                                {
                                    target.InviterRewarded = true;
                                }

                                return next;
                            });
                            changed = true;
                        }
                    }
                }
            }
        }

        return changed;
    }

    private async ValueTask TryDeliverPendingInviterRewardsAsync(Player inviter)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Invite.Enabled || inviter.Account is not { } account)
        {
            return;
        }

        var state = this.StateStore.Read<MissionsState>(settings.FileName, SectionKey) ?? new();
        var pending = state.InvitesByInvitedAccount.Values
            .Where(i => i.InvitedEligible
                && !i.InviterRewarded
                && string.Equals(i.InviterAccount, account.LoginName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var invite in pending)
        {
            var markInviter = settings.Invite.InviterCoins <= 0;
            if (!markInviter)
            {
                var (outcome, _) = await this.TryAwardCappedCoinsCoreAsync(
                    inviter,
                    settings.Invite.CoinType,
                    settings.Invite.InviterCoins,
                    reference: $"invite:inviter:{invite.InviterAccount}:{invite.InvitedAccount}",
                    reason: $"Referral reward for {invite.InvitedAccount}").ConfigureAwait(false);
                markInviter = outcome is CoinGrantOutcome.Granted or CoinGrantOutcome.AlreadyGranted;
            }

            if (markInviter)
            {
                this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    if (next.InvitesByInvitedAccount.TryGetValue(invite.InvitedAccount, out var target))
                    {
                        target.InviterRewarded = true;
                    }

                    return next;
                });
            }
        }
    }

    private bool AdvanceStepsOrMissionsCore(Player player, Func<MissionDefinitionConfig, bool> predicate, int delta)
    {
        var settings = this.Configuration ??= new();
        if (player.Account is not { } account)
        {
            return false;
        }

        var matching = settings.Missions.Where(m => m.Enabled && predicate(m)).ToList();
        if (matching.Count == 0 || delta <= 0)
        {
            return false;
        }

        var now = player.GameContext.Clock.UtcNow;
        var changed = false;
        this.StateStore.Update<MissionsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var entry = GetOrCreateAccount(next, account.LoginName);
            foreach (var mission in matching)
            {
                var pk = this.GetPeriodKey(now, mission.Period, settings);
                var slotKey = $"{pk}:{mission.Id}";
                entry.ProgressBySlot.TryGetValue(slotKey, out var prev);
                if (prev >= mission.Target)
                {
                    continue;
                }

                var updated = Math.Min(mission.Target, prev + delta);
                if (updated > prev)
                {
                    entry.ProgressBySlot[slotKey] = updated;
                    changed = true;
                }
            }

            return next;
        });

        return changed;
    }

    private bool AdvanceMissions(Player player, Func<MissionDefinitionConfig, bool> predicate, int delta)
        => this.AdvanceStepsOrMissionsCore(player, predicate, delta);

    private sealed class MissionsState
    {
        public Dictionary<string, AccountMissionsState> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, InviteEntry> InvitesByInvitedAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class AccountMissionsState
    {
        public Dictionary<string, int> ProgressBySlot { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> ClaimedSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> InProgressSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public int TotalMissionsClaimed { get; set; }

        public int StreakCount { get; set; }

        public string? LastStreakDayKey { get; set; }

        public bool StreakBonusClaimed { get; set; }

        public HashSet<string> LoginDays { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<int> ClaimedLevelMilestones { get; set; } = [];

        public Dictionary<string, int> DailyCoinsEarned { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> DailyOnlineCoinsEarned { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class InviteEntry
    {
        public string InviterAccount { get; set; } = string.Empty;

        public string InvitedAccount { get; set; } = string.Empty;

        public bool InvitedEligible { get; set; }

        public bool InvitedRewarded { get; set; }

        public bool InviterRewarded { get; set; }
    }
}
