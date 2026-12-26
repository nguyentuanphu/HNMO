// <copyright file="CombiningLeftoversPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CombiningLeftovers;

using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Combining Leftovers &amp; Surplus Material Exchange plug-in (OFF by default, hotkey <kbd>Shift+O</kbd> or Exchange NPC):
/// lets players upgrade leftover Kundun boxes using jewels + Zen, and trade surplus boss/event items for coins/Zen/items.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CombiningLeftoversPlugIn_Name), Description = nameof(PlugInResources.CombiningLeftoversPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D62C91E4-4A18-4D72-8F1B-3C5E9A204711")]
public sealed class CombiningLeftoversPlugIn :
    IPlayerStateChangedPlugIn,
    IPlayerTalkToNpcPlugIn,
    ISupportCustomConfiguration<CombiningLeftoversConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>The kind of a waiting reward row.</summary>
    public const string WaitingRewardKind = "leftover-reward";

    private (CombiningLeftoversConfiguration Config, CombiningLeftoversEngine Engine)? _engine;

    /// <inheritdoc />
    public CombiningLeftoversConfiguration? Configuration { get; set; }

    /// <summary>Gets the active <see cref="CombiningLeftoversPlugIn"/> for a game context, or <c>null</c>.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <returns>Active plug-in or <c>null</c>.</returns>
    public static CombiningLeftoversPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<CombiningLeftoversPlugIn>().FirstOrDefault();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CombiningLeftoversConfiguration();

    /// <summary>Gets or creates the engine.</summary>
    /// <returns>Leftovers engine.</returns>
    public CombiningLeftoversEngine GetEngine()
    {
        var cfg = this.Configuration ??= new CombiningLeftoversConfiguration();
        if (this._engine is { } cached && ReferenceEquals(cached.Config, cfg))
        {
            return cached.Engine;
        }

        var engine = new CombiningLeftoversEngine(cfg, CombiningLeftoversStore.Open(cfg.FileName), enabled: true);
        this._engine = (cfg, engine);
        return engine;
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld)
        {
            await this.TryDeliverOwedAsync(player).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        var cfg = this.Configuration ??= new CombiningLeftoversConfiguration();
        if (cfg.ExchangeNpcNumber <= 0 || npc.Definition.Number != cfg.ExchangeNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = false;
        await this.SendStateAsync(player, requested: true).ConfigureAwait(false);
        await player.ShowBlueMessageAsync(IsVietnamese(player)
            ? "Mở bảng Đổi đồ dư & Nâng cấp Hộp (Shift+O)."
            : "Opened Combining Leftovers & Surplus Exchange (Shift+O).").ConfigureAwait(false);
    }

    /// <summary>Sends the player's current recipes, offers, bag item counts, and optional action notice.</summary>
    /// <param name="player">Player.</param>
    /// <param name="requested">Whether requested by client.</param>
    /// <param name="notice">Optional feedback notice.</param>
    /// <returns>A task representing the send.</returns>
    public async ValueTask SendStateAsync(
        Player player,
        bool requested,
        (string Status, string MessageEn, string MessageVi)? notice = null)
    {
        var engine = this.GetEngine();
        var bag = this.ReadPlayerBag(player);
        var seasonCap = GetSeasonCapOverride(player.GameContext);
        var json = CombiningLeftoversStateWriter.WriteForPlayer(engine, player, bag, seasonCap, notice);
        await player.InvokeViewPlugInAsync<IHnmoLeftoversViewPlugIn>(p => p.ShowLeftoversAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Executes a leftover upgrade recipe for <paramref name="player"/>.</summary>
    /// <param name="player">Player.</param>
    /// <param name="recipeId">Recipe ID.</param>
    /// <returns>A task representing the combine.</returns>
    public ValueTask CombineAsync(Player player, string recipeId)
        => player.RunPersistenceExclusiveAsync(() => this.CombineLockedAsync(player, recipeId));

    private async ValueTask CombineLockedAsync(Player player, string recipeId)
    {
        if (player.SelectedCharacter is null || player.Account is null || player.Inventory is null)
        {
            return;
        }

        if (!MarketPlugIn.IsReadyForAccountFeatureAction(player))
        {
            await this.RefuseBusyAsync(player).ConfigureAwait(false);
            return;
        }

        var engine = this.GetEngine();
        var bag = this.ReadPlayerBag(player);
        var check = engine.PlanCombine(recipeId, bag, player.Money, GetSeasonCapOverride(player.GameContext), out var pickedSlots);
        if (check != LeftoversCheckResult.Ok)
        {
            var (en, vi) = DescribeFailure(check);
            await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
            return;
        }

        var recipe = engine.Configuration.Recipes.First(r => r.Enabled && string.Equals(r.Id, recipeId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (recipe.ZenCost > 0)
        {
            if (!player.TryRemoveMoney(recipe.ZenCost))
            {
                var (en, vi) = DescribeFailure(LeftoversCheckResult.NotEnoughZen);
                await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
                await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
                return;
            }

            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        // K3: read before the materials go; a bound material makes the output bound (also when it waits for room).
        var boundSource = FindBoundMaterial(player, pickedSlots);
        await RemoveBagSlotsAsync(player, pickedSlots).ConfigureAwait(false);

        var success = recipe.SuccessRatePercent >= 100 || Random.Shared.Next(100) < recipe.SuccessRatePercent;
        string msgEn;
        string msgVi;
        string status;
        if (success)
        {
            var reward = new GiftCodeOwedReward
            {
                Reference = $"leftover-cb:{recipe.Id}:{Guid.NewGuid():N}",
                CodeId = recipe.Id,
                Code = recipe.Id,
                Zen = 0,
                Items = [new GiftCodeItem { Group = recipe.OutputGroup, Number = recipe.OutputNumber, Level = recipe.OutputLevel }],
                BoundSourceSerial = boundSource?.Serial,
            };

            var delivered = await GiftCodeRewards.GiveGoodsAsync(player, reward).ConfigureAwait(false);

            // The materials, the Zen and the reward go into one save: into the bag, or as a waiting reward row of this
            // player's own database context. A failed save keeps all of them for the next save; a stop writes none.
            if (!delivered)
            {
                CreateWaitingReward(player, reward);
            }

            await SaveAsync(player).ConfigureAwait(false);

            engine.Store.AppendLog(new LeftoversLogEntry
            {
                AtUtc = DateTime.UtcNow,
                LoginName = player.Account.LoginName,
                Action = "Combine",
                TargetId = recipe.Id,
                Detail = delivered ? recipe.NameEn : $"{recipe.NameEn} (owed)",
            });

            status = "ok";
            msgEn = delivered
                ? $"Combined: {recipe.NameEn}."
                : $"Combined: {recipe.NameEn}. Your bag is full — the output item was saved and will be delivered when space is free.";
            msgVi = delivered
                ? $"Ghép thành công: {recipe.NameVi}."
                : $"Ghép thành công: {recipe.NameVi}. Túi đồ đầy — vật phẩm sẽ tự động giao khi túi còn chỗ.";
        }
        else
        {
            await SaveAsync(player).ConfigureAwait(false);
            engine.Store.AppendLog(new LeftoversLogEntry
            {
                AtUtc = DateTime.UtcNow,
                LoginName = player.Account.LoginName,
                Action = "CombineFail",
                TargetId = recipe.Id,
                Detail = $"{recipe.NameEn} ({recipe.SuccessRatePercent}%)",
            });

            status = "fail";
            msgEn = $"Combine failed ({recipe.SuccessRatePercent}% chance): {recipe.NameEn}. Materials were consumed.";
            msgVi = $"Ghép thất bại (tỉ lệ {recipe.SuccessRatePercent}%): {recipe.NameVi}. Nguyên liệu đã bị tiêu hao.";
        }

        await player.ShowBlueMessageAsync(IsVietnamese(player) ? msgVi : msgEn).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, (status, msgEn, msgVi)).ConfigureAwait(false);
        await this.TryDeliverOwedAsync(player).ConfigureAwait(false);
    }

    /// <summary>Executes a surplus material exchange offer for <paramref name="player"/>.</summary>
    /// <param name="player">Player.</param>
    /// <param name="offerId">Offer ID.</param>
    /// <returns>A task representing the exchange.</returns>
    public ValueTask ExchangeAsync(Player player, string offerId)
        => player.RunPersistenceExclusiveAsync(() => this.ExchangeLockedAsync(player, offerId));

    private async ValueTask ExchangeLockedAsync(Player player, string offerId)
    {
        if (player.SelectedCharacter is null || player.Account is null || player.Inventory is null)
        {
            return;
        }

        if (!MarketPlugIn.IsReadyForAccountFeatureAction(player))
        {
            await this.RefuseBusyAsync(player).ConfigureAwait(false);
            return;
        }

        var engine = this.GetEngine();
        var bag = this.ReadPlayerBag(player);
        var check = engine.PlanExchange(offerId, bag, out var pickedSlots);
        if (check != LeftoversCheckResult.Ok)
        {
            var (en, vi) = DescribeFailure(check);
            await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
            return;
        }

        var offer = engine.Configuration.ExchangeOffers.First(o => o.Enabled && string.Equals(o.Id, offerId.Trim(), StringComparison.OrdinalIgnoreCase));

        // Where no new coins are given, an exchange for coins alone isn't made: the materials stay.
        var givesCoins = MissionCoinGranter.CoinRewardsAllowed(player.GameContext);
        if (offer.RewardCoins > 0 && !givesCoins && offer.RewardZen <= 0 && offer.RewardItemCount <= 0)
        {
            await player.ShowBlueMessageAsync(IsVietnamese(player) ? NoCoinsNowVi : NoCoinsNowEn).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: true, ("error", NoCoinsNowEn, NoCoinsNowVi)).ConfigureAwait(false);
            return;
        }

        // K3: coins can leave the account (escrow, market, player shops), so bound materials never pay coins: the
        // exchange is made without its coins (owner decision 12 Dec 2026); item rewards of bound materials are bound.
        // Free materials are picked before bound ones (ReadPlayerBag).
        var boundSource = FindBoundMaterial(player, pickedSlots);
        var rewardCoins = boundSource is null && givesCoins ? offer.RewardCoins : 0;

        await RemoveBagSlotsAsync(player, pickedSlots).ConfigureAwait(false);

        // The materials, the coins (a grant of this player's own database context) and the reward (into the bag, or a
        // waiting reward row of the same context) go into one save: the next good save writes all of them, or a stop
        // writes none.
        var opId = Guid.NewGuid().ToString("N");
        var login = player.Account.LoginName;
        if (rewardCoins > 0 && Enum.IsDefined(offer.RewardCoinType))
        {
            var grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            grant.AccountId = player.Account.GetId();
            grant.CoinType = offer.RewardCoinType;
            grant.Amount = rewardCoins;
            grant.Reason = $"Surplus exchange: {offer.NameEn}";
            grant.Reference = $"leftover-ex:{login}:{offer.Id}:{opId}";
            grant.GrantedBy = "HNMO leftovers";
            grant.CreatedAt = DateTime.UtcNow;
        }

        var deliveredAll = true;
        if (offer.RewardZen > 0 || offer.RewardItemCount > 0)
        {
            var items = new List<GiftCodeItem>();
            for (var i = 0; i < offer.RewardItemCount; i++)
            {
                items.Add(new GiftCodeItem
                {
                    Group = offer.RewardGroup,
                    Number = offer.RewardNumber,
                    Level = offer.RewardLevel,
                });
            }

            var reward = new GiftCodeOwedReward
            {
                Reference = $"leftover-ex-item:{offer.Id}:{opId}",
                CodeId = offer.Id,
                Code = offer.Id,
                Zen = offer.RewardZen,
                Items = items,
                BoundSourceSerial = boundSource?.Serial,
            };

            deliveredAll = await GiftCodeRewards.GiveGoodsAsync(player, reward).ConfigureAwait(false);
            if (!deliveredAll)
            {
                CreateWaitingReward(player, reward);
            }
        }

        if (await SaveAsync(player).ConfigureAwait(false) && rewardCoins > 0)
        {
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        }

        engine.Store.AppendLog(new LeftoversLogEntry
        {
            AtUtc = DateTime.UtcNow,
            LoginName = login,
            Action = "Exchange",
            TargetId = offer.Id,
            Detail = offer.NameEn,
        });

        var msgEn = deliveredAll
            ? $"Exchanged: {offer.NameEn}."
            : $"Exchanged: {offer.NameEn}. Bag is full — item/Zen reward saved for delivery when space is free.";
        var msgVi = deliveredAll
            ? $"Đổi thành công: {offer.NameVi}."
            : $"Đổi thành công: {offer.NameVi}. Túi đồ đầy — phần thưởng sẽ tự động giao khi túi còn chỗ.";
        if (rewardCoins < offer.RewardCoins)
        {
            msgEn += " " + (givesCoins ? NoCoinsForBoundEn : NoCoinsNowEn);
            msgVi += " " + (givesCoins ? NoCoinsForBoundVi : NoCoinsNowVi);
        }

        await player.ShowBlueMessageAsync(IsVietnamese(player) ? msgVi : msgEn).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("ok", msgEn, msgVi)).ConfigureAwait(false);
    }

    private async ValueTask RefuseBusyAsync(Player player)
    {
        const string En = "Finish trading, NPC dialog, or duel before combining or exchanging.";
        const string Vi = "Vui lòng đóng giao dịch, NPC hoặc đấu trường trước khi ghép hoặc đổi đồ.";
        await player.ShowBlueMessageAsync(IsVietnamese(player) ? Vi : En).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("error", En, Vi)).ConfigureAwait(false);
    }

    private static async ValueTask<bool> SaveAsync(Player player)
    {
        try
        {
            if (await player.SaveProgressAsync().ConfigureAwait(false))
            {
                return true;
            }

            player.Logger.LogWarning("Combining leftovers: the progress of {Player} couldn't be saved; the next save tries again.", player.Name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Combining leftovers: the progress of {Player} couldn't be saved; the next save tries again.", player.Name);
        }

        return false;
    }

    // A reward which has to wait for room: a row of this player's own context, so it goes into the save which takes its
    // materials, with an identifier of its own for its delivery.
    private static void CreateWaitingReward(Player player, GiftCodeOwedReward reward)
    {
        var row = player.PersistenceContext.CreateNew<AssetOperation>();
        row.AccountId = player.Account!.GetId();
        row.Kind = WaitingRewardKind;
        row.PayloadHash = AssetOperationCommitter.PayloadHash(reward.Reference);
        row.Source = "game";
        row.Detail = JsonSerializer.Serialize(reward);
        row.PendingKey = player.SelectedCharacter!.GetId().ToString("N");
        row.PendingCount = 1;
        row.CreatedAt = DateTime.UtcNow;
    }

    private static (string En, string Vi) DescribeFailure(LeftoversCheckResult result) => result switch
    {
        LeftoversCheckResult.Disabled => ("Combining leftovers is currently disabled.", "Tính năng Đổi đồ dư đang tắt."),
        LeftoversCheckResult.NotFound => ("Recipe or exchange offer not found.", "Không tìm thấy công thức hoặc gói đổi."),
        LeftoversCheckResult.BlockedByAdminCap => ("Blocked by the box level cap set by the server admin.", "Đang bị giới hạn bởi cấp Hộp tối đa do quản trị đặt."),
        LeftoversCheckResult.BlockedBySeasonStage => ("Blocked by the current Season Plan box level cap.", "Đang bị giới hạn bởi mốc cấp Hộp của Lộ trình mùa."),
        LeftoversCheckResult.NotEnoughZen => ("Not enough Zen.", "Không đủ Zen."),
        LeftoversCheckResult.MissingIngredients => ("Missing required unlocked items in your bag.", "Thiếu vật phẩm chưa khóa trong túi đồ."),
        _ => ("Action could not be completed.", "Không thể thực hiện."),
    };

    private static int? GetSeasonCapOverride(IGameContext gameContext)
    {
        var cap = SeasonPlan.SeasonPlanPlugIn.GetCurrentMaxBoxLevel(gameContext);
        return cap > 0 ? cap : null;
    }

    // The newest bound tag among the materials in the picked slots (K3), or null when none is bound.
    internal static HNMO.Interfaces.GiftItemTag? FindBoundMaterial(Player player, IReadOnlyList<byte> slots)
        => HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(
            slots.Distinct().Select(slot => player.Inventory?.GetItem(slot)).OfType<Item>().ToList());

    internal static async ValueTask RemoveBagSlotsAsync(Player player, IReadOnlyList<byte> slots)
    {
        if (player.Inventory is not { } inventory)
        {
            return;
        }

        foreach (var group in slots.GroupBy(s => s))
        {
            var slot = group.Key;
            var consumeCount = group.Count();
            var item = inventory.GetItem(slot);
            if (item is null)
            {
                continue;
            }

            if (!item.IsWearable() && item.Durability > consumeCount)
            {
                item.Durability -= (byte)consumeCount;
                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
                continue;
            }

            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
        }
    }

    // Owner decision 12 Dec 2026: an exchange of bound items is made, without its coins.
    private const string NoCoinsNowEn = "Coins aren't available right now.";
    private const string NoCoinsNowVi = "Hiện chưa thể phát coin.";
    private const string NoCoinsForBoundEn = "No coins are given for bound items.";
    private const string NoCoinsForBoundVi = "Vật phẩm đã khóa không được đổi ra xu.";

    private static bool IsVietnamese(Player player) =>
        player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private List<BagItemDescriptor> ReadPlayerBag(Player player)
    {
        var safety = AccountSafetyPlugIn.Get(player.GameContext)?.GetEngine();
        var login = player.Account?.LoginName;
        Func<Item, bool>? isLocked = safety is not null && !string.IsNullOrEmpty(login)
            ? item => safety.IsLocked(login, item.GetId(), DateTime.UtcNow)
            : null;

        // K3: free materials first (a stable sort keeps the slot order otherwise), so bound ones are used only when
        // there aren't enough free ones, and only then does the output become bound.
        return CombiningLeftoversStateWriter.ReadBag(player, isLocked)
            .OrderBy(b => HNMO.Interfaces.GiftItemRegistry.IsBound(player.Inventory?.GetItem(b.Slot)?.Serial))
            .ToList();
    }

    private async ValueTask TryDeliverOwedAsync(Player player)
    {
        // While the bag has a backup (a trade which is just being closed), a delivery would be replaced by that backup.
        if (player.SelectedCharacter is null || player.Account is null || !MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: false))
        {
            return;
        }

        var deliveredCount = await player.RunPersistenceExclusiveAsync(() => this.DeliverWaitingLockedAsync(player)).ConfigureAwait(false);
        if (deliveredCount > 0)
        {
            await player.ShowBlueMessageAsync(IsVietnamese(player)
                ? $"Đã giao {deliveredCount} phần thưởng Đổi đồ dư còn thiếu từ túi đồ trước đó."
                : $"Delivered {deliveredCount} pending Combining Leftovers reward(s) to your bag.").ConfigureAwait(false);
        }
    }

    // Each waiting reward which fits goes into the bag, and its row is marked delivered in the same transaction as that
    // bag; when the commit doesn't go through, the reward leaves the bag again and keeps waiting.
    private async ValueTask<int> DeliverWaitingLockedAsync(Player player)
    {
        var accountId = player.Account!.GetId();
        if (AssetOperationCommitter.IsUncertain(accountId))
        {
            return 0;
        }

        await this.ImportJsonRewardsAsync(player).ConfigureAwait(false);
        var characterKey = player.SelectedCharacter!.GetId().ToString("N");
        var waiting = (await player.PersistenceContext.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false))
            .Where(row => row.Kind == WaitingRewardKind && row.PendingKey == characterKey)
            .ToList();
        var delivered = 0;
        foreach (var row in waiting)
        {
            if (row.Detail is not { } detail || JsonSerializer.Deserialize<GiftCodeOwedReward>(detail) is not { } reward)
            {
                continue;
            }

            var before = player.Inventory!.Items.ToHashSet();
            if (!await GiftCodeRewards.GiveGoodsAsync(player, reward).ConfigureAwait(false))
            {
                continue;
            }

            var payload = $"leftover-delivery|{row.Id:N}";
            var request = new AssetOperationRequest(Guid.NewGuid(), accountId, "leftover-delivery", AssetOperationCommitter.PayloadHash(payload), "game", payload, [], DeliveredOperationId: row.Id, DeliveredCount: 1);
            var status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            if (status is null)
            {
                return delivered;
            }

            if (status == AssetCommitStatus.Committed)
            {
                delivered++;
                continue;
            }

            // Not written (e.g. another process delivered it first): the reward leaves the bag again.
            foreach (var item in player.Inventory.Items.Where(i => !before.Contains(i)).ToList())
            {
                await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            }

            if (reward.Zen > 0)
            {
                player.TryRemoveMoney(reward.Zen);
            }
        }

        return delivered;
    }

    // Rewards which an earlier version wrote to the JSON state file become waiting reward rows, each with an identifier
    // derived from the character and the reward: written first, then taken from the file, so a stop in between can't
    // lose one or count it twice.
    private async ValueTask ImportJsonRewardsAsync(Player player)
    {
        var characterId = player.SelectedCharacter!.GetId();
        var store = this.GetEngine().Store;
        var owed = store.TakeOwed(characterId.ToString());
        if (owed.Count == 0)
        {
            return;
        }

        var kept = new List<GiftCodeOwedReward>();
        foreach (var reward in owed)
        {
            var id = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"hnmo-leftover-import|{characterId:N}|{reward.Reference}")).AsSpan(0, 16));
            var request = new AssetOperationRequest(
                id,
                player.Account!.GetId(),
                WaitingRewardKind,
                AssetOperationCommitter.PayloadHash(reward.Reference),
                "import",
                JsonSerializer.Serialize(reward),
                [],
                characterId.ToString("N"),
                1);
            try
            {
                using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                var status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
                if (status is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
                {
                    kept.Add(reward);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                player.Logger.LogWarning(ex, "Combining leftovers: the waiting reward {Reference} couldn't be moved into the database yet.", reward.Reference);
                kept.Add(reward);
            }
        }

        store.ReturnOwed(characterId.ToString(), kept);
    }
}
