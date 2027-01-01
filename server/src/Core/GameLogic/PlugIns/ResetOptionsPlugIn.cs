// <copyright file="ResetOptionsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Implements tiered resets, VIP bonuses, relife (grand reset), and offline delegated auto-reset.</summary>
[Guid("c4d91e27-6a35-4b8e-9f02-7e1a53b6d948")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetOptionsPlugIn_Name), Description = nameof(PlugInResources.ResetOptionsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetOptionsPlugIn : IFeaturePlugIn, IPeriodicTaskPlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<ResetOptionsConfiguration>, ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "resets";

    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextDelegatedChecks = [];

    /// <inheritdoc />
    public ResetOptionsConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the state store adapter.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ResetOptionsConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld
            ? this.SendStateAsync(player, requested: false)
            : default;

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Delegated.Enabled)
        {
            return;
        }

        var now = gameContext.Clock.UtcNow;
        var checkSeconds = Math.Clamp(settings.Delegated.CheckSeconds, 1, 3600);
        var nextCheck = this._nextDelegatedChecks.GetValue(gameContext, _ => new(now));
        if (now < nextCheck.Value)
        {
            return;
        }

        nextCheck.Value = now + TimeSpan.FromSeconds(checkSeconds);
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player is not OfflinePlayer || player.SelectedCharacter is null || !this.IsDelegatedEnabled(player))
            {
                continue;
            }

            await player.RunLoggedAsync(async () => { _ = await this.TryResetAsync(player, npc: null, isDelegated: true).ConfigureAwait(false); }).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>Handles <c>IHnmoResetsViewPlugIn</c> state push for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested by the client.</param>
    /// <param name="success">Last command result flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
        => player.InvokeViewPlugInAsync<IHnmoResetsViewPlugIn>(x => x.ShowResetsAsync(this.BuildStateJson(player, success, message), requested));

    /// <summary>Builds the JSON payload sent via <see cref="IHnmoResetsViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>Serialized JSON string.</returns>
    public string BuildStateJson(Player player, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var character = player.SelectedCharacter;
        var attributes = player.Attributes;
        var resets = (int)(attributes?[Stats.Resets] ?? 0);
        var relifes = character is null ? 0 : this.GetRelifes(settings, character.Name);
        var tier = FindTier(settings, resets);
        var isVip = IsVip(settings, player);
        var (dayKey, _) = GetDayWindow(player.GameContext.Clock.UtcNow, settings);
        var dailyUsed = character is null ? 0 : this.GetDailyResetCount(settings, character.Name, dayKey);
        var dailyRelifeUsed = character is null ? 0 : this.GetDailyRelifeCount(settings, character.Name, dayKey);

        var nextReset = tier is null
            ? new
            {
                result = "NoTier",
                level = (int)(attributes?[Stats.Level] ?? 1),
                levelAfter = 1,
                resetsAfter = resets,
                relifesAfter = relifes,
                zen = 0,
                coins = Array.Empty<object>(),
                items = Array.Empty<object>(),
                mode = "Keep",
                points = 0,
                clearStats = false,
                vip = isVip,
                maximum = settings.MaximumResets,
            }
            : new
            {
                result = resets < settings.MaximumResets || settings.MaximumResets <= 0 ? "Ok" : "MaxResets",
                level = GetEffectiveRequiredLevel(tier.RequiredLevel, settings.Vip, isVip),
                levelAfter = tier.LevelAfterReset,
                resetsAfter = resets + 1,
                relifesAfter = relifes,
                zen = GetEffectiveZen(tier.Zen, tier.ZenTimesResetNumber ? resets + 1 : 1, settings.Vip, isVip, player.GameContext.Configuration.MaximumInventoryMoney),
                coins = new object[] { new { type = HnmoRewardHelper.ToCoinTypeName(tier.CoinType), amount = GetEffectiveCoins(tier.Coins, settings.Vip, isVip) } },
                items = tier.Items.Select(i => (object)new { group = i.Group, number = i.Number, level = i.Level, count = i.Count, name = string.Empty }).ToArray(),
                mode = tier.PointsMode switch { 0 => "Total", 1 => "Add", _ => "Keep" },
                points = GetResetPointsReward(tier, settings.Vip, isVip, relifes, settings.Relife),
                clearStats = tier.ClearStats,
                vip = isVip,
                maximum = settings.MaximumResets,
            };

        var relifeDiscount = isVip && settings.Vip.AppliesToRelife;
        var relifeObj = !settings.Relife.Enabled
            ? null
            : new
            {
                result = "Ok",
                level = GetEffectiveRequiredLevel(settings.Relife.RequiredLevel, settings.Vip, relifeDiscount),
                levelAfter = settings.Relife.LevelAfterRelife,
                resetsAfter = settings.Relife.KeepResetsPercent > 0 ? resets * settings.Relife.KeepResetsPercent / 100 : 0,
                relifesAfter = relifes + 1,
                resetsNeeded = settings.Relife.ResetsNeeded,
                zen = GetEffectiveZen(settings.Relife.Zen, 1, settings.Vip, relifeDiscount, player.GameContext.Configuration.MaximumInventoryMoney),
                coins = new object[] { new { type = HnmoRewardHelper.ToCoinTypeName(settings.Relife.CoinType), amount = GetEffectiveCoins(settings.Relife.Coins, settings.Vip, relifeDiscount) } },
                items = settings.Relife.Items.Select(i => (object)new { group = i.Group, number = i.Number, level = i.Level, count = i.Count, name = string.Empty }).ToArray(),
                mode = "Total",
                points = settings.Relife.PointsPerRelife,
                clearStats = true,
                vip = isVip,
                maximum = settings.Relife.MaximumRelifes,
            };

        return JsonSerializer.Serialize(new
        {
            v = 1,
            on = true,
            character = new
            {
                name = character?.Name ?? string.Empty,
                level = (int)(attributes?[Stats.Level] ?? 1),
                resets,
                relifes,
                vip = isVip,
                today = dailyUsed,
                dailyLimit = tier is null ? 0 : GetEffectiveDailyLimit(tier.DailyLimit, settings.Vip, isVip),
                todayRelifes = dailyRelifeUsed,
                relifeDailyLimit = settings.Relife.DailyLimit,
                month = 0,
                delegated = new
                {
                    allowed = settings.Delegated.Enabled,
                    on = this.IsDelegatedEnabled(player),
                    today = character is null ? 0 : this.GetDailyDelegatedCount(settings, character.Name, dayKey),
                    dailyLimit = settings.Delegated.DailyLimit,
                },
                next = nextReset,
                relife = relifeObj,
            },
            @event = string.IsNullOrEmpty(message) ? null : new
            {
                type = "info",
                result = success ? "Ok" : "Error",
                count = 1,
            },
        });
    }

    /// <summary>Gets whether delegated auto-reset is enabled for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public bool IsDelegatedEnabled(Player player)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return false;
        }

        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<ResetsStoreState>(settings.FileName, SectionKey);
        return state is not null && state.Characters.TryGetValue(character.Name, out var entry) && entry.DelegatedEnabled;
    }

    /// <summary>Enables or disables delegated auto-reset for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="enabled">Desired state.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> SetDelegatedAsync(Player player, bool enabled)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Delegated.Enabled)
        {
            var msg = player.GetText("Delegated auto-reset is disabled.", "Ủy thác tự reset đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, msg).ConfigureAwait(false);
            return (false, msg);
        }

        if (player.SelectedCharacter is not { } character)
        {
            return (false, player.GetText("Select a character first.", "Hãy chọn nhân vật trước."));
        }

        this.StateStore.Update<ResetsStoreState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var entry = GetOrCreateEntry(next, character.Name);
            entry.DelegatedEnabled = enabled;
            return next;
        });

        var text = enabled
            ? player.GetText("Delegated auto-reset is now ON.", "Đã BẬT ủy thác tự reset.")
            : player.GetText("Delegated auto-reset is now OFF.", "Đã TẮT ủy thác tự reset.");
        await this.SendStateAsync(player, requested: true, success: true, text).ConfigureAwait(false);
        return (true, text);
    }

    /// <summary>Performs a character reset using <see cref="ResetOptionsConfiguration"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The talking NPC, or <c>null</c> for command/UI.</param>
    /// <param name="isDelegated">Whether invoked automatically by delegated offline leveling.</param>
    /// <returns><c>true</c> if the attempt was handled (success or terminal refusal); <c>false</c> to fall back.</returns>
    public async ValueTask<bool> TryResetAsync(Player player, NonPlayerCharacter? npc, bool isDelegated = false)
    {
        var settings = this.Configuration ??= new();
        if (settings.Tiers.Count == 0)
        {
            return false;
        }

        var succeeded = await player.RunPersistenceExclusiveAsync(() => this.TryExecuteResetLockedAsync(player, settings, npc, isDelegated)).ConfigureAwait(false);
        if (succeeded && !player.SavesDisabled)
        {
            await ResetSteps.FinishAsync(player, settings.MoveHome, settings.LogOut && player is not OfflinePlayer).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: !isDelegated, success: true).ConfigureAwait(false);
        }

        return succeeded;
    }

    /// <summary>Performs a relife (grand reset) for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> RelifeAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Relife.Enabled)
        {
            var disabled = player.GetText("Relife is disabled.", "Chức năng Relife đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
            return (false, disabled);
        }

        var (success, message) = await player.RunPersistenceExclusiveAsync(() => this.TryExecuteRelifeLockedAsync(player, settings)).ConfigureAwait(false);
        if (player.SavesDisabled)
        {
            return (false, message);
        }

        if (success)
        {
            await ResetSteps.FinishAsync(player, settings.MoveHome, settings.LogOut && player is not OfflinePlayer).ConfigureAwait(false);
        }

        await this.SendStateAsync(player, requested: true, success, message).ConfigureAwait(false);
        return (success, message);
    }

    /// <summary>Builds a localized summary of reset/relife requirements for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="forRelife">Whether to summarize Relife requirements instead of standard reset.</param>
    /// <returns>Localized info string.</returns>
    public string BuildInfoText(Player player, bool forRelife = false)
    {
        var settings = this.Configuration ??= new();
        var character = player.SelectedCharacter;
        var attributes = player.Attributes;
        if (character is null || attributes is null)
        {
            return player.GetText("You are not in the world.", "Bạn chưa vào trò chơi.");
        }

        var resets = (int)attributes[Stats.Resets];
        var relifes = this.GetRelifes(settings, character.Name);
        var isVip = IsVip(settings, player);
        if (forRelife)
        {
            var r = settings.Relife;
            if (!r.Enabled)
            {
                return player.GetText("Relife is disabled.", "Chức năng Relife đang tắt.");
            }

            var vipApplies = isVip && settings.Vip.AppliesToRelife;
            var reqLevel = GetEffectiveRequiredLevel(r.RequiredLevel, settings.Vip, vipApplies);
            var zen = GetEffectiveZen(r.Zen, 1, settings.Vip, vipApplies, player.GameContext.Configuration.MaximumInventoryMoney);
            var coins = GetEffectiveCoins(r.Coins, settings.Vip, vipApplies);
            return player.GetText(
                $"Relife #{relifes + 1}: need {r.ResetsNeeded} resets (now {resets}), Lv {reqLevel}, {zen:N0} Zen, {coins} {r.CoinType}; rewards +{r.PointsPerRelife} bonus points per relife.",
                $"Relife lần {relifes + 1}: cần {r.ResetsNeeded} reset (hiện {resets}), cấp {reqLevel}, {zen:N0} Zen, {coins} {r.CoinType}; thưởng +{r.PointsPerRelife} điểm mỗi lần relife.");
        }

        var tier = FindTier(settings, resets);
        if (tier is null)
        {
            return player.GetText("No reset tier applies to your current resets.", "Không có mốc reset phù hợp với số lần reset hiện tại.");
        }

        var levelNeeded = GetEffectiveRequiredLevel(tier.RequiredLevel, settings.Vip, isVip);
        var zenNeeded = GetEffectiveZen(tier.Zen, tier.ZenTimesResetNumber ? resets + 1 : 1, settings.Vip, isVip, player.GameContext.Configuration.MaximumInventoryMoney);
        var coinsNeeded = GetEffectiveCoins(tier.Coins, settings.Vip, isVip);
        var points = GetResetPointsReward(tier, settings.Vip, isVip, relifes, settings.Relife);
        return player.GetText(
            $"Reset #{resets + 1}: Lv {levelNeeded}, {zenNeeded:N0} Zen, {coinsNeeded} {tier.CoinType}, reward {points} pts.",
            $"Reset lần {resets + 1}: cấp {levelNeeded}, {zenNeeded:N0} Zen, {coinsNeeded} {tier.CoinType}, nhận {points} điểm.");
    }

    internal static ResetOptionsPlugIn? Find(IGameContext gameContext)
        => new FeaturePlugInContainer(gameContext.PlugInManager).GetPlugIn<ResetOptionsPlugIn>();

    private static void AppendLog(ResetsStoreState state, int logKept, string charName, string kind, int resets, int relifes, DateTime utcNow)
    {
        var limit = Math.Clamp(logKept, 10, 50_000);
        state.Logs.Add(new(charName, kind, resets, relifes, utcNow));
        if (state.Logs.Count > limit)
        {
            state.Logs.RemoveRange(0, state.Logs.Count - limit);
        }
    }

    private static ResetTierConfig? FindTier(ResetOptionsConfiguration settings, int currentResets)
        => settings.Tiers.FirstOrDefault(x => currentResets >= x.FromResets && (x.ToResets < 0 || currentResets <= x.ToResets));

    private static bool IsVip(ResetOptionsConfiguration settings, Player player)
        => settings.Vip.Enabled && player.Attributes is { } attrs && attrs[Stats.IsVip] >= settings.Vip.MinimumVipLevel;

    private static int GetEffectiveRequiredLevel(int baseLevel, ResetVipConfig vip, bool isVip)
        => Math.Max(1, baseLevel - (isVip ? Math.Max(0, vip.LevelReduction) : 0));

    private static int GetEffectiveZen(long baseZen, int resetMultiplier, ResetVipConfig vip, bool isVip, int maxInventoryMoney)
    {
        var raw = Math.Max(0L, baseZen) * Math.Max(1, resetMultiplier);
        if (isVip && vip.ZenDiscountPercent > 0)
        {
            var discount = Math.Clamp(vip.ZenDiscountPercent, 0, 100);
            raw = (long)Math.Round(raw * (100 - discount) / 100.0);
        }

        var ceiling = maxInventoryMoney > 0 ? maxInventoryMoney : int.MaxValue;
        return (int)Math.Min(raw, ceiling);
    }

    private static int GetEffectiveCoins(int baseCoins, ResetVipConfig vip, bool isVip)
    {
        var coins = Math.Max(0, baseCoins);
        if (coins > 0 && isVip && vip.CoinsDiscountPercent > 0)
        {
            var discount = Math.Clamp(vip.CoinsDiscountPercent, 0, 100);
            coins = (int)Math.Round(coins * (100 - discount) / 100.0);
        }

        return Math.Max(0, coins);
    }

    private static int GetEffectiveDailyLimit(int tierDailyLimit, ResetVipConfig vip, bool isVip)
        => tierDailyLimit <= 0 ? 0 : tierDailyLimit + (isVip ? Math.Max(0, vip.ExtraDailyResets) : 0);

    private static int GetResetPointsReward(ResetTierConfig tier, ResetVipConfig vip, bool isVip, int relifes, ResetRelifeConfig relifeConfig)
    {
        long pts = Math.Max(0, tier.Points);
        if (isVip && vip.ExtraPointsPercent > 0)
        {
            pts = (long)Math.Round(pts * (100 + vip.ExtraPointsPercent) / 100.0);
        }

        if (relifeConfig.Enabled && relifes > 0 && relifeConfig.PointsPerRelife > 0)
        {
            pts += (long)relifes * relifeConfig.PointsPerRelife;
        }

        return (int)Math.Clamp(pts, 0, int.MaxValue);
    }

    private static List<Item>? SelectRequiredItems(Player player, IList<ResetItemRequirementConfig> requirements)
    {
        var selected = new List<Item>();
        if (requirements.Count == 0)
        {
            return selected;
        }

        var takenCounts = new Dictionary<Item, int>();
        var items = player.Inventory?.Items.Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount).OrderBy(x => x.ItemSlot).ToList() ?? [];
        foreach (var req in requirements)
        {
            var needed = Math.Max(0, req.Count);
            if (needed == 0)
            {
                continue;
            }

            foreach (var item in items)
            {
                if (item.Definition is not { } def || def.Group != req.Group || def.Number != req.Number)
                {
                    continue;
                }

                if (req.Level >= 0 && item.Level != req.Level)
                {
                    continue;
                }

                var pieces = item.IsStackable() ? Math.Max(1, (int)item.Durability) : 1;
                takenCounts.TryGetValue(item, out var already);
                var avail = pieces - already;
                if (avail <= 0)
                {
                    continue;
                }

                var take = Math.Min(needed, avail);
                takenCounts[item] = already + take;
                if (!selected.Contains(item))
                {
                    selected.Add(item);
                }

                needed -= take;
                if (needed == 0)
                {
                    break;
                }
            }

            if (needed > 0)
            {
                return null;
            }
        }

        return selected;
    }

    private static async ValueTask<(bool Success, List<TakenItemSnapshot> Snapshots)> TakeRequiredItemsUncommittedAsync(Player player, IList<ResetItemRequirementConfig> requirements)
    {
        var snapshots = new List<TakenItemSnapshot>();
        if (requirements.Count == 0 || player.Inventory is not { } inventory)
        {
            return (true, snapshots);
        }

        var bag = inventory.Items.Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount).OrderBy(x => x.ItemSlot).ToList();
        foreach (var req in requirements)
        {
            var remaining = Math.Max(0, req.Count);
            foreach (var item in bag.ToList())
            {
                if (remaining == 0)
                {
                    break;
                }

                if (item.Definition is not { } def || def.Group != req.Group || def.Number != req.Number)
                {
                    continue;
                }

                if (req.Level >= 0 && item.Level != req.Level)
                {
                    continue;
                }

                var pieces = item.IsStackable() ? Math.Max(1, (int)item.Durability) : 1;
                if (pieces > remaining)
                {
                    lock (inventory.ItemStorage)
                    {
                        item.Durability -= remaining;
                    }

                    snapshots.Add(new TakenItemSnapshot(item, item.ItemSlot, null, remaining));
                    remaining = 0;
                }
                else
                {
                    remaining -= pieces;
                    var slot = item.ItemSlot;
                    var copy = new TemporaryItem();
                    copy.AssignValues(item);
                    bag.Remove(item);
                    if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
                    {
                        await RestoreTakenItemsAsync(player, snapshots).ConfigureAwait(false);
                        return (false, []);
                    }

                    await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                    snapshots.Add(new TakenItemSnapshot(item, slot, copy, 0));
                }
            }

            if (remaining > 0)
            {
                await RestoreTakenItemsAsync(player, snapshots).ConfigureAwait(false);
                return (false, []);
            }
        }

        return (true, snapshots);
    }

    private static async ValueTask RestoreTakenItemsAsync(Player player, IReadOnlyList<TakenItemSnapshot> snapshots)
    {
        if (snapshots.Count == 0 || player.Inventory is not { } inventory)
        {
            return;
        }

        for (var i = snapshots.Count - 1; i >= 0; i--)
        {
            var snap = snapshots[i];
            if (snap.RemovedCopy is not null)
            {
                await inventory.AddItemAsync(snap.Slot, player.CreateStoredItem(snap.RemovedCopy)).ConfigureAwait(false);
            }
            else if (snap.ReducedDurability > 0)
            {
                lock (inventory.ItemStorage)
                {
                    snap.Item.Durability += snap.ReducedDurability;
                }
            }
        }
    }

    private static void NotifyTakenItems(Player player, IReadOnlyList<TakenItemSnapshot> snapshots)
    {
        foreach (var snap in snapshots)
        {
            if (snap.RemovedCopy is not null)
            {
                player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(snap.Slot));
            }
            else if (snap.ReducedDurability > 0)
            {
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(snap.Item, false));
            }
        }
    }

    private static List<(AttributeDefinition Attribute, float Value)> SnapshotStats(Character character, ItemAwareAttributeSystem attributes)
        => character.CharacterClass is null
            ? []
            : [.. character.CharacterClass.StatAttributes
                .Where(x => x is { IncreasableByPlayer: true, Attribute: not null })
                .Select(x => (x.Attribute!, attributes[x.Attribute!]))];

    private static void RestoreStats(ItemAwareAttributeSystem attributes, IReadOnlyList<(AttributeDefinition Attribute, float Value)> stats)
    {
        foreach (var (attr, value) in stats)
        {
            attributes[attr] = value;
        }
    }

    private static (string DayKey, DateTime UtcNow) GetDayWindow(DateTime utcNow, ResetOptionsConfiguration settings)
    {
        var tz = ResolveTimeZone(settings.TimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), tz);
        var shifted = local.AddHours(-Math.Clamp(settings.DayStartHour, 0, 23));
        return (shifted.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), utcNow);
    }

    private static TimeZoneInfo ResolveTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return TimeZoneInfo.Utc;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private static ResetCharEntry GetOrCreateEntry(ResetsStoreState state, string charName)
    {
        if (!state.Characters.TryGetValue(charName, out var entry))
        {
            entry = new();
            state.Characters[charName] = entry;
        }

        return entry;
    }

    private async ValueTask<bool> TryExecuteResetLockedAsync(Player player, ResetOptionsConfiguration settings, NonPlayerCharacter? npc, bool isDelegated)
    {
        if (npc is null && !isDelegated && !ResetSteps.IsFree(player))
        {
            return Refuse(player, npc, isDelegated, () => PlayerMessage.CantResetWithOpenedWindows);
        }

        if (player is not { SelectedCharacter: { } character, Attributes: { } attributes, Account: { } account })
        {
            return Refuse(player, npc, isDelegated, () => PlayerMessage.NotEnteredTheGame);
        }

        if (player.SavesDisabled)
        {
            return false;
        }

        if (CatchupLevelCapPlugIn.ShouldBlockReset(player))
        {
            return false;
        }

        var currentResets = (int)attributes[Stats.Resets];
        if (settings.MaximumResets > 0 && currentResets >= settings.MaximumResets)
        {
            return Refuse(player, npc, isDelegated, () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MaximumResetsReached, settings.MaximumResets));
        }

        var tier = FindTier(settings, currentResets);
        if (tier is null)
        {
            return Refuse(player, npc, isDelegated, () => player.GetText("No reset tier is available for your reset count.", "Không có bậc reset nào cho số lần reset của bạn."));
        }

        var isVip = IsVip(settings, player);
        var reqLevel = GetEffectiveRequiredLevel(tier.RequiredLevel, settings.Vip, isVip);
        if (attributes[Stats.Level] < reqLevel)
        {
            return Refuse(player, npc, isDelegated, () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.RequiredLevelForReset, reqLevel));
        }

        var (dayKey, nowUtc) = GetDayWindow(player.GameContext.Clock.UtcNow, settings);
        var dailyLimit = GetEffectiveDailyLimit(tier.DailyLimit, settings.Vip, isVip);
        var dailyUsed = this.GetDailyResetCount(settings, character.Name, dayKey);
        if (dailyLimit > 0 && dailyUsed >= dailyLimit)
        {
            return Refuse(player, npc, isDelegated, () => player.GetText(
                $"Daily reset limit reached ({dailyUsed}/{dailyLimit}).",
                $"Đã đạt giới hạn reset trong ngày ({dailyUsed}/{dailyLimit})."));
        }

        if (isDelegated && settings.Delegated.DailyLimit > 0)
        {
            var delUsed = this.GetDailyDelegatedCount(settings, character.Name, dayKey);
            if (delUsed >= settings.Delegated.DailyLimit)
            {
                return false;
            }
        }

        var zenCost = GetEffectiveZen(tier.Zen, tier.ZenTimesResetNumber ? currentResets + 1 : 1, settings.Vip, isVip, player.GameContext.Configuration.MaximumInventoryMoney);
        var totalZenLong = (long)zenCost + (isDelegated ? Math.Max(0, settings.Delegated.ExtraZen) : 0L);
        var totalZen = (int)Math.Min(totalZenLong, player.GameContext.Configuration.MaximumInventoryMoney > 0 ? player.GameContext.Configuration.MaximumInventoryMoney : int.MaxValue);
        if (player.Money < totalZen)
        {
            return Refuse(player, npc, isDelegated, () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.NotEnoughMoneyForReset, totalZen));
        }

        var tierCoins = GetEffectiveCoins(tier.Coins, settings.Vip, isVip);
        var extraCoins = isDelegated ? Math.Max(0, settings.Delegated.ExtraCoins) : 0;
        if (tierCoins > 0 && account.GetCoins(tier.CoinType) < tierCoins)
        {
            return Refuse(player, npc, isDelegated, () => player.GetText(
                $"You need {tierCoins} {tier.CoinType} to reset.",
                $"Bạn cần {tierCoins} {tier.CoinType} để reset."));
        }

        if (extraCoins > 0)
        {
            var sameType = settings.Delegated.ExtraCoinType == tier.CoinType;
            var requiredTotal = sameType ? tierCoins + extraCoins : extraCoins;
            if (account.GetCoins(settings.Delegated.ExtraCoinType) < requiredTotal)
            {
                return false;
            }
        }

        var items = SelectRequiredItems(player, tier.Items);
        if (items is null)
        {
            return Refuse(player, npc, isDelegated, () => player.GetText("You do not have the required items to reset.", "Bạn không đủ vật phẩm cần thiết để reset."));
        }

        if (await ResetSteps.RefuseLockedAsync(player, items).ConfigureAwait(false))
        {
            return false;
        }

        CashShopCoinGrant? tierReceipt = null;
        var tierCoinChange = 0;
        if (tierCoins > 0)
        {
            if (!account.TryChangeCoins(tier.CoinType, -tierCoins, out tierCoinChange))
            {
                return false;
            }

            tierReceipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (tier.CoinType, tierCoinChange), CashShopBalanceReason.Reset, null, nowUtc);
        }

        CashShopCoinGrant? extraReceipt = null;
        var extraCoinChange = 0;
        if (extraCoins > 0)
        {
            if (!account.TryChangeCoins(settings.Delegated.ExtraCoinType, -extraCoins, out extraCoinChange))
            {
                if (tierReceipt is not null)
                {
                    await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, tierReceipt).ConfigureAwait(false);
                    player.GiveCoinsBack(tier.CoinType, -tierCoinChange, CashShopBalanceReason.Reset);
                }

                return false;
            }

            extraReceipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (settings.Delegated.ExtraCoinType, extraCoinChange), CashShopBalanceReason.Reset, null, nowUtc);
        }

        if (totalZen > 0 && !player.TryRemoveMoney(totalZen))
        {
            if (extraReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, extraReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(settings.Delegated.ExtraCoinType, -extraCoinChange, CashShopBalanceReason.Reset);
            }

            if (tierReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, tierReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(tier.CoinType, -tierCoinChange, CashShopBalanceReason.Reset);
            }

            return false;
        }

        var (itemsTaken, takenItems) = await TakeRequiredItemsUncommittedAsync(player, tier.Items).ConfigureAwait(false);
        if (!itemsTaken)
        {
            if (totalZen > 0)
            {
                player.TryAddMoney(totalZen);
            }

            if (extraReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, extraReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(settings.Delegated.ExtraCoinType, -extraCoinChange, CashShopBalanceReason.Reset);
            }

            if (tierReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, tierReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(tier.CoinType, -tierCoinChange, CashShopBalanceReason.Reset);
            }

            return Refuse(player, npc, isDelegated, () => player.GetText("You do not have the required items to reset.", "Bạn không đủ vật phẩm cần thiết để reset."));
        }

        var prevStats = SnapshotStats(character, attributes);
        var prevPoints = character.LevelUpPoints;
        var prevLevel = (int)attributes[Stats.Level];
        var prevExperience = character.Experience;

        var nextResets = ResetProgressionCalculator.GetNextResetCount(currentResets);
        var relifes = this.GetRelifes(settings, character.Name);
        var grantedPoints = GetResetPointsReward(tier, settings.Vip, isVip, relifes, settings.Relife);
        ResetSteps.SetCount(player, character, nextResets);

        var clearStats = tier.ClearStats && !(isDelegated && settings.Delegated.KeepBuild);
        if (clearStats)
        {
            ResetSteps.ResetStats(character, attributes);
            character.LevelUpPoints = tier.PointsMode == 0
                ? (int)Math.Min((long)grantedPoints * nextResets, int.MaxValue)
                : grantedPoints;
        }
        else
        {
            character.LevelUpPoints = (int)Math.Min((long)character.LevelUpPoints + grantedPoints, int.MaxValue);
        }

        var targetLevel = Math.Clamp(tier.LevelAfterReset, 1, player.GameContext.Leveling.Rules.MaximumLevel);
        attributes[Stats.Level] = targetLevel;
        character.Experience = player.GameContext.Leveling.GetExperienceOfLevel(targetLevel, isMaster: false);

        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is false)
        {
            RestoreStats(attributes, prevStats);
            character.LevelUpPoints = prevPoints;
            attributes[Stats.Level] = prevLevel;
            character.Experience = prevExperience;
            ResetSteps.SetCount(player, character, currentResets);

            await RestoreTakenItemsAsync(player, takenItems).ConfigureAwait(false);
            if (totalZen > 0)
            {
                player.TryAddMoney(totalZen);
            }

            if (extraReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, extraReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(settings.Delegated.ExtraCoinType, -extraCoinChange, CashShopBalanceReason.Reset);
            }

            if (tierReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, tierReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(tier.CoinType, -tierCoinChange, CashShopBalanceReason.Reset);
            }

            return Refuse(player, npc, isDelegated, () => player.GetText("Could not save reset changes; charges were refunded.", "Lưu reset thất bại; chi phí đã được hoàn lại."));
        }

        if (saved is null)
        {
            return false;
        }

        NotifyTakenItems(player, takenItems);
        if (clearStats)
        {
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        }

        await player.InvokeViewPlugInAsync<IUpdateLevelPlugIn>(x => x.UpdateLevelAsync()).ConfigureAwait(false);
        CatchupLevelCapPlugIn.RecordResetCompleted(player, nextResets);

        this.RecordResetState(settings, character.Name, dayKey, nextResets, relifes, isDelegated, nowUtc);
        if (MissionsPlugIn.Find(player.GameContext) is { } missions)
        {
            await missions.OnResetCompletedAsync(player).ConfigureAwait(false);
        }

        if (Engagement.EngagementPlugIn.Find(player.GameContext) is { } engagement)
        {
            await engagement.OnResetCompletedAsync(player).ConfigureAwait(false);
        }

        if (!isDelegated)
        {
            var ok = player.GetText($"Reset #{nextResets} completed!", $"Đã reset thành công lần {nextResets}!");
            ResetSteps.Tell(player, npc, () => ok);
        }

        return true;

        static bool Refuse(Player target, NonPlayerCharacter? talkNpc, bool silent, Func<string> getText)
        {
            if (!silent)
            {
                ResetSteps.Tell(target, talkNpc, getText);
            }

            return false;
        }
    }

    private async ValueTask<(bool Success, string Message)> TryExecuteRelifeLockedAsync(Player player, ResetOptionsConfiguration settings)
    {
        if (!ResetSteps.IsFree(player))
        {
            return (false, PlayerMessage.CantResetWithOpenedWindows);
        }

        if (player is not { SelectedCharacter: { } character, Attributes: { } attributes, Account: { } account })
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (player.SavesDisabled)
        {
            return (false, player.GetText("Cannot relife right now; please relogin.", "Không thể relife lúc này; vui lòng đăng nhập lại."));
        }

        var relife = settings.Relife;
        var relifes = this.GetRelifes(settings, character.Name);
        if (relife.MaximumRelifes > 0 && relifes >= relife.MaximumRelifes)
        {
            return (false, player.GetText($"Maximum relifes reached ({relife.MaximumRelifes}).", $"Đã đạt giới hạn relife ({relife.MaximumRelifes})."));
        }

        var currentResets = (int)attributes[Stats.Resets];
        if (currentResets < relife.ResetsNeeded)
        {
            return (false, player.GetText(
                $"You need {relife.ResetsNeeded} resets to relife (currently {currentResets}).",
                $"Bạn cần {relife.ResetsNeeded} lần reset để relife (hiện có {currentResets})."));
        }

        var vipApplies = IsVip(settings, player) && settings.Vip.AppliesToRelife;
        var reqLevel = GetEffectiveRequiredLevel(relife.RequiredLevel, settings.Vip, vipApplies);
        if (attributes[Stats.Level] < reqLevel)
        {
            return (false, player.GetText($"You need level {reqLevel} to relife.", $"Bạn cần đạt cấp {reqLevel} để relife."));
        }

        var (dayKey, nowUtc) = GetDayWindow(player.GameContext.Clock.UtcNow, settings);
        var dailyUsed = this.GetDailyRelifeCount(settings, character.Name, dayKey);
        if (relife.DailyLimit > 0 && dailyUsed >= relife.DailyLimit)
        {
            return (false, player.GetText(
                $"Daily relife limit reached ({dailyUsed}/{relife.DailyLimit}).",
                $"Đã đạt giới hạn relife hôm nay ({dailyUsed}/{relife.DailyLimit})."));
        }

        var zen = GetEffectiveZen(relife.Zen, 1, settings.Vip, vipApplies, player.GameContext.Configuration.MaximumInventoryMoney);
        if (player.Money < zen)
        {
            return (false, player.GetText($"You need {zen:N0} Zen to relife.", $"Bạn cần {zen:N0} Zen để relife."));
        }

        var coins = GetEffectiveCoins(relife.Coins, settings.Vip, vipApplies);
        if (coins > 0 && account.GetCoins(relife.CoinType) < coins)
        {
            return (false, player.GetText($"You need {coins} {relife.CoinType} to relife.", $"Bạn cần {coins} {relife.CoinType} để relife."));
        }

        var items = SelectRequiredItems(player, relife.Items);
        if (items is null)
        {
            return (false, player.GetText("You do not have the required items to relife.", "Bạn không đủ vật phẩm cần thiết để relife."));
        }

        if (await ResetSteps.RefuseLockedAsync(player, items).ConfigureAwait(false))
        {
            return (false, player.GetText("Unlock locked items before relife.", "Hãy mở khóa vật phẩm trước khi relife."));
        }

        CashShopCoinGrant? coinReceipt = null;
        var coinChange = 0;
        if (coins > 0)
        {
            if (!account.TryChangeCoins(relife.CoinType, -coins, out coinChange))
            {
                return (false, player.GetText("Could not deduct coins.", "Không thể trừ xu."));
            }

            coinReceipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, (relife.CoinType, coinChange), CashShopBalanceReason.Relife, null, nowUtc);
        }

        if (zen > 0 && !player.TryRemoveMoney(zen))
        {
            if (coinReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, coinReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(relife.CoinType, -coinChange, CashShopBalanceReason.Relife);
            }

            return (false, player.GetText($"You need {zen:N0} Zen to relife.", $"Bạn cần {zen:N0} Zen để relife."));
        }

        var (itemsTaken, takenItems) = await TakeRequiredItemsUncommittedAsync(player, relife.Items).ConfigureAwait(false);
        if (!itemsTaken)
        {
            if (zen > 0)
            {
                player.TryAddMoney(zen);
            }

            if (coinReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, coinReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(relife.CoinType, -coinChange, CashShopBalanceReason.Relife);
            }

            return (false, player.GetText("You do not have the required items to relife.", "Bạn không đủ vật phẩm cần thiết để relife."));
        }

        var prevStats = SnapshotStats(character, attributes);
        var prevPoints = character.LevelUpPoints;
        var prevLevel = (int)attributes[Stats.Level];
        var prevExperience = character.Experience;

        var nextRelifes = relifes + 1;
        var keptResets = Math.Clamp((int)Math.Floor(currentResets * Math.Clamp(relife.KeepResetsPercent, 0, 100) / 100.0), 0, currentResets);
        ResetSteps.SetCount(player, character, keptResets);
        ResetSteps.ResetStats(character, attributes);
        character.LevelUpPoints = (int)Math.Min((long)nextRelifes * Math.Max(0, relife.PointsPerRelife), int.MaxValue);

        var targetLevel = Math.Clamp(relife.LevelAfterRelife, 1, player.GameContext.Leveling.Rules.MaximumLevel);
        attributes[Stats.Level] = targetLevel;
        character.Experience = player.GameContext.Leveling.GetExperienceOfLevel(targetLevel, isMaster: false);

        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is false)
        {
            RestoreStats(attributes, prevStats);
            character.LevelUpPoints = prevPoints;
            attributes[Stats.Level] = prevLevel;
            character.Experience = prevExperience;
            ResetSteps.SetCount(player, character, currentResets);

            await RestoreTakenItemsAsync(player, takenItems).ConfigureAwait(false);
            if (zen > 0)
            {
                player.TryAddMoney(zen);
            }

            if (coinReceipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, coinReceipt).ConfigureAwait(false);
                player.GiveCoinsBack(relife.CoinType, -coinChange, CashShopBalanceReason.Relife);
            }

            var saveFailed = player.GetText("Could not save relife changes; all fees and stats were restored.", "Lưu relife thất bại; chi phí và chỉ số đã được hoàn lại.");
            player.ShowMessage(() => saveFailed);
            return (false, saveFailed);
        }

        if (saved is null)
        {
            return (false, string.Empty);
        }

        NotifyTakenItems(player, takenItems);
        await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateLevelPlugIn>(x => x.UpdateLevelAsync()).ConfigureAwait(false);

        this.StateStore.Update<ResetsStoreState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var entry = GetOrCreateEntry(next, character.Name);
            entry.Relifes = nextRelifes;
            entry.TotalResets = keptResets;
            if (!string.Equals(entry.RelifeDayKey, dayKey, StringComparison.Ordinal))
            {
                entry.RelifeDayKey = dayKey;
                entry.RelifesToday = 0;
            }

            entry.RelifesToday++;
            AppendLog(next, settings.LogKept, character.Name, "relife", keptResets, nextRelifes, nowUtc);
            return next;
        });

        var msg = player.GetText($"Relife #{nextRelifes} completed!", $"Relife thành công lần {nextRelifes}!");
        player.ShowMessage(() => msg);
        return (true, msg);
    }

    private int GetRelifes(ResetOptionsConfiguration settings, string charName)
    {
        var state = this.StateStore.Read<ResetsStoreState>(settings.FileName, SectionKey);
        return state is not null && state.Characters.TryGetValue(charName, out var entry) ? entry.Relifes : 0;
    }

    private int GetDailyResetCount(ResetOptionsConfiguration settings, string charName, string dayKey)
    {
        var state = this.StateStore.Read<ResetsStoreState>(settings.FileName, SectionKey);
        return state is not null
            && state.Characters.TryGetValue(charName, out var entry)
            && string.Equals(entry.ResetDayKey, dayKey, StringComparison.Ordinal)
                ? entry.ResetsToday
                : 0;
    }

    private int GetDailyRelifeCount(ResetOptionsConfiguration settings, string charName, string dayKey)
    {
        var state = this.StateStore.Read<ResetsStoreState>(settings.FileName, SectionKey);
        return state is not null
            && state.Characters.TryGetValue(charName, out var entry)
            && string.Equals(entry.RelifeDayKey, dayKey, StringComparison.Ordinal)
                ? entry.RelifesToday
                : 0;
    }

    private int GetDailyDelegatedCount(ResetOptionsConfiguration settings, string charName, string dayKey)
    {
        var state = this.StateStore.Read<ResetsStoreState>(settings.FileName, SectionKey);
        return state is not null
            && state.Characters.TryGetValue(charName, out var entry)
            && string.Equals(entry.ResetDayKey, dayKey, StringComparison.Ordinal)
                ? entry.DelegatedToday
                : 0;
    }

    private void RecordResetState(ResetOptionsConfiguration settings, string charName, string dayKey, int totalResets, int relifes, bool isDelegated, DateTime nowUtc)
    {
        this.StateStore.Update<ResetsStoreState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var entry = GetOrCreateEntry(next, charName);
            entry.TotalResets = totalResets;
            entry.Relifes = relifes;
            if (!string.Equals(entry.ResetDayKey, dayKey, StringComparison.Ordinal))
            {
                entry.ResetDayKey = dayKey;
                entry.ResetsToday = 0;
                entry.DelegatedToday = 0;
            }

            entry.ResetsToday++;
            if (isDelegated)
            {
                entry.DelegatedToday++;
            }

            AppendLog(next, settings.LogKept, charName, isDelegated ? "delegated" : "reset", totalResets, relifes, nowUtc);
            return next;
        });
    }

    private sealed class ResetsStoreState
    {
        public Dictionary<string, ResetCharEntry> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<ResetLogEntry> Logs { get; set; } = [];
    }

    private sealed class ResetCharEntry
    {
        public int TotalResets { get; set; }

        public int Relifes { get; set; }

        public bool DelegatedEnabled { get; set; }

        public string? ResetDayKey { get; set; }

        public int ResetsToday { get; set; }

        public int DelegatedToday { get; set; }

        public string? RelifeDayKey { get; set; }

        public int RelifesToday { get; set; }
    }

    private sealed record ResetLogEntry(string CharacterName, string Kind, int Resets, int Relifes, DateTime TimestampUtc);

    private sealed record TakenItemSnapshot(
        Item Item,
        byte Slot,
        TemporaryItem? RemovedCopy,
        int ReducedDurability);
}
