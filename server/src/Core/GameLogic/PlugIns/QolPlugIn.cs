// <copyright file="QolPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Provides quality-of-life commands including session request blocking, single-line server info, and idle mining.</summary>
[Guid("6c9e4f12-3a8d-4b7e-9f10-2d5c8e7a1b34")]
[PlugIn]
[Display(Name = nameof(PlugInResources.QolPlugIn_Name), Description = nameof(PlugInResources.QolPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class QolPlugIn :
    IFeaturePlugIn,
    IPartyRequestingPlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<QolConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _lastMineUtc = [];
    private readonly ConditionalWeakTable<Player, StrongBox<bool>> _requestsBlocked = [];

    /// <inheritdoc />
    public QolConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new QolConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.Disconnected || currentState == PlayerState.CharacterSelection)
        {
            this._requestsBlocked.Remove(player);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask PartyRequestingAsync(PartyRequestingArgs args)
    {
        if (args.Cancel)
        {
            return default;
        }

        if (this.IsBlockingRequests(args.Receiver))
        {
            args.Cancel = true;
            args.Requester.ShowMessage(() => args.Requester.GetText(
                $"{args.Receiver.Name} is not accepting requests right now.",
                $"{args.Receiver.Name} hiện đang tắt nhận lời mời."));
        }

        return default;
    }

    /// <summary>Returns whether <paramref name="player"/> currently blocks incoming party, duel, and trade requests.</summary>
    /// <param name="player">The target player.</param>
    /// <returns><c>true</c> if requests are blocked.</returns>
    public bool IsBlockingRequests(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled || !settings.RequestsToggleEnabled || player.SelectedCharacter is null)
        {
            return false;
        }

        return this._requestsBlocked.TryGetValue(player, out var box) && box.Value;
    }

    /// <summary>Sets or toggles the session-scoped incoming request block flag for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="mode">Optional <c>on/1/enable</c> (allow), <c>off/0/disable</c> (block), or empty to toggle.</param>
    /// <returns>Outcome flag, new blocked state, and localized message.</returns>
    public (bool Success, bool Blocking, string Message) SetRequestsMode(Player player, string? mode)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled || !settings.RequestsToggleEnabled)
        {
            return (false, false, player.GetText("The /requests command is disabled.", "Lệnh /requests đang tắt."));
        }

        if (player.SelectedCharacter is null)
        {
            return (false, false, PlayerMessage.NotEnteredTheGame);
        }

        var box = this._requestsBlocked.GetOrCreateValue(player);
        var currentlyBlocked = box.Value;
        var nowBlocked = mode?.Trim().ToLowerInvariant() switch
        {
            "off" or "0" or "disable" or "block" => true,
            "on" or "1" or "enable" or "allow" => false,
            _ => !currentlyBlocked,
        };
        box.Value = nowBlocked;

        var msg = nowBlocked
            ? player.GetText("Incoming trade, party and duel requests are now blocked (/requests on to allow).", "Đã chặn lời mời giao dịch, tổ đội và thách đấu (/requests on để mở lại).")
            : player.GetText("Incoming trade, party and duel requests are now allowed.", "Đã mở lại nhận lời mời giao dịch, tổ đội và thách đấu.");
        return (true, nowBlocked, msg);
    }

    /// <summary>Performs one mining attempt for <paramref name="player"/>.</summary>
    /// <param name="player">The mining player.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public ValueTask<(bool Success, string Message)> TryMineAsync(Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled || !settings.MiningEnabled)
        {
            return (false, player.GetText("Mining is currently disabled.", "Tính năng đào khoáng đang tắt."));
        }

        if (player.SelectedCharacter is null || player.CurrentMap?.Definition is not { } mapDef)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (player.SavesDisabled)
        {
            return (false, player.GetText("Mining is unavailable right now; please relogin.", "Không thể đào khoáng lúc này; vui lòng đăng nhập lại."));
        }

        if (settings.MiningAllowedMapNumbers.Count > 0 && !settings.MiningAllowedMapNumbers.Contains(mapDef.Number))
        {
            return (false, player.GetText("You cannot mine on this map.", "Không thể đào khoáng tại bản đồ này."));
        }

        Item? toolItem = null;
        if (settings.MiningRequiredItemGroup >= 0)
        {
            toolItem = player.Inventory?.Items.FirstOrDefault(i =>
                i.Definition is { Group: var g, Number: var n }
                && g == settings.MiningRequiredItemGroup
                && n == settings.MiningRequiredItemNumber
                && i.Durability >= 1);
            if (toolItem is null)
            {
                return (false, player.GetText("You need a usable mining tool in your bag.", "Bạn cần có công cụ đào khoáng còn độ bền trong hành trang."));
            }
        }

        var now = player.GameContext.Clock.UtcNow;
        var box = this._lastMineUtc.GetOrCreateValue(player);
        var prevCooldown = box.Value;
        var cooldown = TimeSpan.FromSeconds(Math.Clamp(settings.MiningCooldownSeconds, 1, 3600));
        if (prevCooldown != default && now - prevCooldown < cooldown)
        {
            var waitSeconds = Math.Max(1, (int)Math.Ceiling((cooldown - (now - prevCooldown)).TotalSeconds));
            return (false, player.GetText($"Please wait {waitSeconds}s before mining again.", $"Vui lòng chờ {waitSeconds} giây trước khi đào tiếp."));
        }

        var validRewards = settings.MiningRewards
            .Where(r => r.Weight > 0
                && (r.ItemGroup < 0
                    || Administration.GameMasterItemFactory.FindDefinition(
                        player.GameContext,
                        new HNMO.Interfaces.ItemSpecification((byte)r.ItemGroup, (short)r.ItemNumber, 0, false, false, 0, 0)) is not null))
            .ToList();
        if (validRewards.Count == 0)
        {
            return (false, player.GetText("No mining rewards are configured.", "Chưa cấu hình phần thưởng đào khoáng."));
        }

        var reward = PickWeightedReward(validRewards);
        if (reward.Zen > 0)
        {
            var maxZen = player.GameContext.Configuration.MaximumInventoryMoney > 0
                ? player.GameContext.Configuration.MaximumInventoryMoney
                : int.MaxValue;
            if ((long)player.Money + reward.Zen > maxZen)
            {
                return (false, player.GetText("Cannot carry more Zen right now.", "Không thể mang thêm Zen lúc này."));
            }
        }

        List<HnmoRewardItemConfig>? items = reward.ItemGroup >= 0
            ? [new HnmoRewardItemConfig { Group = (byte)reward.ItemGroup, Number = (short)reward.ItemNumber, Level = 0, Count = 1 }]
            : null;

        if (!await HnmoRewardHelper.CanGrantRewardsAsync(player, reward.Zen, 0, CashShopCoinType.GoblinPoints, items).ConfigureAwait(false))
        {
            return (false, player.GetText("Free space in your inventory before mining.", "Hãy dọn trống hành trang trước khi đào khoáng."));
        }

        // Apply cooldown wait time and pickaxe wear BEFORE granting any reward.
        box.Value = now;
        var prevDurability = toolItem?.Durability ?? 0;
        var toolSlot = toolItem?.ItemSlot ?? 0;
        TemporaryItem? brokenToolCopy = null;
        var brokenRemoved = false;
        if (toolItem is not null)
        {
            if (player.Inventory is { } inv)
            {
                lock (inv.ItemStorage)
                {
                    toolItem.Durability = Math.Max(0, toolItem.Durability - 1);
                }

                if (toolItem.Durability <= 0)
                {
                    brokenToolCopy = new TemporaryItem();
                    brokenToolCopy.AssignValues(toolItem);
                    brokenToolCopy.Durability = prevDurability;
                    await inv.RemoveItemAsync(toolItem).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(toolItem).ConfigureAwait(false);
                    brokenRemoved = true;
                }
            }
            else
            {
                toolItem.Durability = Math.Max(0, toolItem.Durability - 1);
            }
        }

        Item? rewardItem = null;
        if (items is not null && player.Inventory is { } rewardInv)
        {
            var entry = items[0];
            var spec = new HNMO.Interfaces.ItemSpecification(entry.Group, entry.Number, entry.Level, entry.Skill, entry.Luck, entry.OptionLevel, 0);
            var def = Administration.GameMasterItemFactory.FindDefinition(player.GameContext, spec);
            if (def is null)
            {
                await RollbackWearAndCooldownAsync().ConfigureAwait(false);
                return (false, player.GetText("Mining reward item is invalid.", "Phần thưởng đào khoáng không hợp lệ."));
            }

            var sample = Administration.GameMasterItemFactory.CreateNewItem(player.GameContext, def, spec);
            if (sample.IsStackable())
            {
                sample.Durability = 1;
            }

            rewardItem = player.CreateStoredItem(sample);
            if (!await rewardInv.AddItemAsync(rewardItem).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(rewardItem).ConfigureAwait(false);
                rewardItem = null;
                await RollbackWearAndCooldownAsync().ConfigureAwait(false);
                return (false, player.GetText("Free space in your inventory before mining.", "Hãy dọn trống hành trang trước khi đào khoáng."));
            }
        }

        var addedZen = false;
        if (reward.Zen > 0)
        {
            if (!player.TryAddMoney(reward.Zen))
            {
                await RollbackRewardAsync().ConfigureAwait(false);
                await RollbackWearAndCooldownAsync().ConfigureAwait(false);
                return (false, player.GetText("Cannot carry more Zen right now.", "Không thể mang thêm Zen lúc này."));
            }

            addedZen = true;
        }

        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is not true)
        {
            if (saved is false)
            {
                await RollbackRewardAsync().ConfigureAwait(false);
                await RollbackWearAndCooldownAsync().ConfigureAwait(false);
            }

            return (false, player.GetText("Mining could not be saved; please try again.", "Không thể lưu kết quả đào khoáng; vui lòng thử lại."));
        }

        if (toolItem is not null)
        {
            if (brokenRemoved)
            {
                await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(x => x.RemoveItemAsync(toolSlot)).ConfigureAwait(false);
            }
            else
            {
                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(toolItem, false)).ConfigureAwait(false);
            }
        }

        if (rewardItem is not null)
        {
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(rewardItem));
            ItemExpirySender.QueueItemExpiry(player, rewardItem);
        }

        var label = player.GetText(reward.NameEn, reward.NameVi);
        return (true, player.GetText($"Mined successfully: {label}!", $"Đào thành công: {label}!"));

        async ValueTask RollbackRewardAsync()
        {
            if (addedZen)
            {
                player.TryRemoveMoney(reward.Zen);
            }

            if (rewardItem is not null && player.Inventory is { } inv)
            {
                await inv.RemoveItemAsync(rewardItem).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(rewardItem).ConfigureAwait(false);
            }
        }

        async ValueTask RollbackWearAndCooldownAsync()
        {
            box.Value = prevCooldown;
            if (toolItem is not null)
            {
                if (brokenRemoved && brokenToolCopy is not null && player.Inventory is { } inv)
                {
                    await inv.AddItemAsync(toolSlot, player.CreateStoredItem(brokenToolCopy)).ConfigureAwait(false);
                }
                else if (player.Inventory is { } invLock)
                {
                    lock (invLock.ItemStorage)
                    {
                        toolItem.Durability = prevDurability;
                    }
                }
                else
                {
                    toolItem.Durability = prevDurability;
                }
            }
        }
    });

    /// <summary>Builds a single-line server information summary for <c>/srvinfo</c>.</summary>
    /// <param name="player">The requesting player.</param>
    /// <returns>Single line with rates, max level, zen factor, life cap, coin balances, and requests flag.</returns>
    public (bool Enabled, string Line) BuildServerInfoLine(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled || !settings.ServerInfoEnabled)
        {
            return (false, player.GetText("Server info command is disabled.", "Lệnh thông tin máy chủ đang tắt."));
        }

        var context = player.GameContext;
        var rateTuning = RateBalanceTuningPlugIn.GetEnabledSettings(context);
        var expRate = context.Configuration.ExperienceRate;
        var masterExpRate = context.Configuration.MasterExperienceRate;
        var maxLevel = context.Leveling.Rules.MaximumLevel;
        var zenFactor = (rateTuning?.ZenDropMultiplierPercent ?? 100) / 100.0;
        var lifeCap = rateTuning?.MaxLifeOptionLevel ?? 7;
        var wCoinC = player.Account?.GetCoins(CashShopCoinType.WCoinC) ?? 0;
        var wCoinP = player.Account?.GetCoins(CashShopCoinType.WCoinP) ?? 0;
        var goblinPoints = player.Account?.GetCoins(CashShopCoinType.GoblinPoints) ?? 0;
        var reqState = this.IsBlockingRequests(player) ? player.GetText("OFF", "TẮT") : player.GetText("ON", "BẬT");

        var line = player.GetText(
            $"EXP x{expRate:0.##} | Master x{masterExpRate:0.##} | MaxLv {maxLevel} | Zen x{zenFactor:0.##} | Life +{lifeCap} | WCoinC {wCoinC} WCoinP {wCoinP} Goblin {goblinPoints} | Requests: {reqState}",
            $"EXP x{expRate:0.##} | Master x{masterExpRate:0.##} | Cấp tối đa {maxLevel} | Zen x{zenFactor:0.##} | Life +{lifeCap} | WCoinC {wCoinC} WCoinP {wCoinP} Goblin {goblinPoints} | Lời mời: {reqState}");

        return (true, line);
    }

    internal static QolPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<QolPlugIn>();

    private static QolMiningRewardConfig PickWeightedReward(IReadOnlyList<QolMiningRewardConfig> rewards)
    {
        var totalWeight = rewards.Sum(r => r.Weight);
        var roll = Rand.NextInt(0, totalWeight);
        var cumulative = 0;
        foreach (var reward in rewards)
        {
            cumulative += reward.Weight;
            if (roll < cumulative)
            {
                return reward;
            }
        }

        return rewards[^1];
    }
}
