// <copyright file="MountChainPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MountChain;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Progressive Mount Chain plug-in (OFF by default, hotkey <kbd>Shift+U</kbd>):
/// Golden Boss kills grant Mount Shards; duplicate bag mounts craft next tiers or salvage into shards;
/// unlocked collection tiers grant modest PvE-only bonuses (monster defence only, never PvP; never in the Arena) and display on the website collection widget.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MountChainPlugIn_Name), Description = nameof(PlugInResources.MountChainPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B93F5E71-2C64-48D3-8E1A-4D7F6B209145")]
public sealed class MountChainPlugIn :
    IPlayerStateChangedPlugIn,
    IAttackableGotKilledPlugIn,
    ISupportCustomConfiguration<MountChainConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>Effect number outside desktop visual effect range.</summary>
    public const short BuffEffectNumber = 242;

    private static readonly TimeSpan BuffDuration = TimeSpan.FromMinutes(30);
    private static readonly MagicEffectDefinition BuffDefinition = new()
    {
        Number = BuffEffectNumber,
        Name = "HNMO mount collection",
        SubType = 242,
        InformObservers = false,
        StopByDeath = false,
        SendDuration = false,
    };

    private (MountChainConfiguration Config, bool Enabled, MountChainEngine Engine)? _engine;

    /// <summary>Gets or sets a test override of the "this program is the Arena" check (<c>null</c> = read the real season).</summary>
    public static bool? ArenaOverride { get; set; }

    /// <summary>Gets a value indicating whether this program is the HNMO Arena, where Mount Chain never works.</summary>
    public static bool IsArenaProgram => ArenaOverride ?? HnmoSeasonInstance.IsArena;

    /// <inheritdoc />
    public MountChainConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets a replacement of the database commit (tests).</summary>
    internal Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? CommitHook { get; set; }

    /// <summary>Gets the active <see cref="MountChainPlugIn"/> for <paramref name="gameContext"/>, or <c>null</c>.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <returns>Active plug-in or <c>null</c>.</returns>
    public static MountChainPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<MountChainPlugIn>().FirstOrDefault();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MountChainConfiguration();

    /// <summary>Gets or creates the engine.</summary>
    /// <returns>Engine.</returns>
    public MountChainEngine GetEngine()
    {
        var cfg = this.Configuration ?? new MountChainConfiguration();
        var enabled = this.Configuration is not null && !IsArenaProgram && !ClassicRules.Active;
        if (this._engine is { } cached && ReferenceEquals(cached.Config, cfg) && cached.Enabled == enabled)
        {
            return cached.Engine;
        }

        var engine = new MountChainEngine(cfg, MountChainStore.Open(cfg.FileName), enabled);
        this._engine = (cfg, enabled, engine);
        return engine;
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (this.Configuration is null || currentState != PlayerState.EnteredWorld || IsArenaProgram || ClassicRules.Active)
        {
            return;
        }

        await this.TryDeliverOwedAsync(player).ConfigureAwait(false);
        await this.ApplyActiveBuffAsync(player).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (this.Configuration is null
            || killed is not Monster monster
            || monster.Definition is not { } def
            || killer is not Player player
            || player.Account is not { } account
            || IsArenaProgram
            || ClassicRules.Active)
        {
            return;
        }

        var engine = this.GetEngine();
        if (!engine.Enabled || !engine.IsGoldenBoss(def.Number, def.Designation))
        {
            return;
        }

        if (engine.Configuration.GoldenDropChancePercent < 100
            && Random.Shared.Next(100) >= engine.Configuration.GoldenDropChancePercent)
        {
            return;
        }

        var shards = Math.Max(1, engine.Configuration.ShardsPerGoldenBoss);
        var total = engine.AwardShards(account.LoginName, shards);
        ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordMountShards(player, shards, total, "GoldenBoss");
        await player.ShowBlueMessageAsync(IsVietnamese(player)
            ? $"Boss Hoàng Kim rơi +{shards} Mảnh Thú Cưỡi (Tổng: {total}). Nhấn Shift+U để nâng cấp."
            : $"Golden Boss dropped +{shards} Mount Shards (Total: {total}). Press Shift+U to upgrade mounts.").ConfigureAwait(false);
        await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
    }

    /// <summary>Sends the player's current Mount Chain collection state.</summary>
    /// <param name="player">Player.</param>
    /// <param name="requested">Whether requested by UI.</param>
    /// <param name="notice">Optional feedback notice.</param>
    /// <returns>A task representing the send.</returns>
    public async ValueTask SendStateAsync(
        Player player,
        bool requested,
        (string Status, string MessageEn, string MessageVi)? notice = null)
    {
        var engine = this.GetEngine();
        var bag = this.ReadPlayerBag(player);
        var json = MountChainStateWriter.WriteForPlayer(engine, player, bag, notice);
        await player.InvokeViewPlugInAsync<IHnmoMountChainViewPlugIn>(p => p.ShowMountChainAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Crafts/upgrades into <paramref name="tierId"/> consuming shards, Zen, and previous-tier bag mounts.</summary>
    /// <param name="player">Player.</param>
    /// <param name="tierId">Target tier ID.</param>
    /// <returns>A task.</returns>
    public ValueTask CraftTierAsync(Player player, string tierId)
        => player.RunPersistenceExclusiveAsync(() => this.CraftTierLockedAsync(player, tierId));

    private async ValueTask CraftTierLockedAsync(Player player, string tierId)
    {
        if (player.SelectedCharacter is null || player.Account is null || player.Inventory is null)
        {
            return;
        }

        if (IsArenaProgram)
        {
            await this.RefuseInArenaAsync(player).ConfigureAwait(false);
            return;
        }

        if (await this.RefuseBusyAsync(player).ConfigureAwait(false))
        {
            return;
        }

        var login = player.Account.LoginName;
        var engine = this.GetEngine();
        var bag = this.ReadPlayerBag(player);
        var check = engine.PlanCraft(login, tierId, bag, player.Money, out var consumedSlots);
        if (check != MountActionResult.Ok)
        {
            var (en, vi) = DescribeFailure(check);
            await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
            return;
        }

        var tier = engine.Configuration.Tiers.First(t => string.Equals(t.Id, tierId.Trim(), StringComparison.OrdinalIgnoreCase));

        // K3: bound mounts that go in, or bound shards (from salvaging bound mounts) that the craft spends, make the new
        // mount bound. Only the bound part binds: free mounts are picked first (ReadPlayerBag), and bound shards are
        // spent first, so a craft is bound only while bound shards are left.
        var shardKey = BoundShardsKey(player);
        var boundSource = BoundItemInheritance.FindBound(consumedSlots.Distinct().Select(s => player.Inventory.GetItem(s)).OfType<Item>().ToList());
        if (engine.CountBoundShardsOfCraft(login, tier) > 0)
        {
            // Bound shards never make a free mount, even if their marker was lost.
            var shardMarker = BoundItemInheritance.FindBound(shardKey)
                ?? new HNMO.Interfaces.GiftItemTag(shardKey, IsGift: true, IsBound: true, Guid.NewGuid(), "MountSalvage", "system", "Bound mount shards", DateTimeOffset.UtcNow);
            boundSource = BoundItemInheritance.Newest(boundSource, shardMarker);
        }

        // The reward may wait for room (owed), and the shard marker may be closed below: it keeps a copy of its own.
        boundSource = BoundItemInheritance.Keep(boundSource, "MountCraft");
        var reward = new GiftCodeOwedReward
        {
            Reference = $"mount-craft:{tier.Id}:{Guid.NewGuid():N}",
            CodeId = tier.Id,
            Code = tier.Id,
            Zen = 0,
            Items = [new GiftCodeItem { Group = tier.ItemGroup, Number = tier.ItemNumber, Level = tier.ItemLevel }],
            BoundSourceSerial = boundSource?.Serial,
        };
        var characterId = player.SelectedCharacter.GetId().ToString();
        var operation = new MountPendingOperation
        {
            OperationId = Guid.NewGuid(),
            TierId = tier.Id,
            ShardsTaken = tier.ShardsRequired,
            CharacterId = characterId,
            Reward = reward,
            StartedAtUtc = DateTime.UtcNow,
        };
        if (!await this.CommitBagChangeAsync(player, operation, consumedSlots, tier.ZenCost).ConfigureAwait(false))
        {
            return;
        }

        if (engine.Store.Read(d => d.Accounts.TryGetValue(login, out var a) ? a.BoundShards : 0) <= 0)
        {
            // The bound shards are spent; the marker is closed (its trace stays).
            BoundItemInheritance.TakePending(shardKey);
        }

        await this.DeliverOwedLockedAsync(player).ConfigureAwait(false);
        var delivered = !engine.Store.Read(d => d.Owed.TryGetValue(characterId, out var owed) && owed.Any(o => o.Reference == reward.Reference));
        await this.ApplyActiveBuffAsync(player).ConfigureAwait(false);

        var msgEn = delivered
            ? $"Unlocked & forged {tier.NameEn}!"
            : $"Unlocked {tier.NameEn}! Bag full — the mount item will be delivered when space is free.";
        var msgVi = delivered
            ? $"Đã mở khóa & chế tạo {tier.NameVi}!"
            : $"Đã mở khóa {tier.NameVi}! Túi đồ đầy — vật phẩm sẽ tự động giao khi còn chỗ.";

        await player.ShowBlueMessageAsync(IsVietnamese(player) ? msgVi : msgEn).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("ok", msgEn, msgVi)).ConfigureAwait(false);
    }

    /// <summary>Activates an already-unlocked collection tier for its modest PvE bonuses.</summary>
    /// <param name="player">Player.</param>
    /// <param name="tierId">Tier ID.</param>
    /// <returns>A task.</returns>
    public async ValueTask ActivateTierAsync(Player player, string tierId)
    {
        if (player.Account is null)
        {
            return;
        }

        if (IsArenaProgram)
        {
            await this.RefuseInArenaAsync(player).ConfigureAwait(false);
            return;
        }

        var engine = this.GetEngine();
        var res = engine.ActivateTier(player.Account.LoginName, tierId);
        if (res != MountActionResult.Ok)
        {
            var (en, vi) = DescribeFailure(res);
            await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
            return;
        }

        await this.ApplyActiveBuffAsync(player).ConfigureAwait(false);
        var tier = engine.GetActiveTier(player.Account.LoginName);
        var msgEn = $"Active mount aura switched to {tier?.NameEn ?? tierId}.";
        var msgVi = $"Đã kích hoạt hiệu ứng thú cưỡi: {tier?.NameVi ?? tierId}.";
        await player.ShowBlueMessageAsync(IsVietnamese(player) ? msgVi : msgEn).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("ok", msgEn, msgVi)).ConfigureAwait(false);
    }

    /// <summary>Salvages one unlocked duplicate bag mount of <paramref name="tierId"/> into Mount Shards.</summary>
    /// <param name="player">Player.</param>
    /// <param name="tierId">Tier ID.</param>
    /// <returns>A task.</returns>
    public ValueTask SalvageDuplicateAsync(Player player, string tierId)
        => player.RunPersistenceExclusiveAsync(() => this.SalvageDuplicateLockedAsync(player, tierId));

    private async ValueTask SalvageDuplicateLockedAsync(Player player, string tierId)
    {
        if (player.SelectedCharacter is null || player.Account is null || player.Inventory is null)
        {
            return;
        }

        if (IsArenaProgram)
        {
            await this.RefuseInArenaAsync(player).ConfigureAwait(false);
            return;
        }

        if (await this.RefuseBusyAsync(player).ConfigureAwait(false))
        {
            return;
        }

        var login = player.Account.LoginName;
        var engine = this.GetEngine();
        var bag = this.ReadPlayerBag(player);
        var check = engine.PlanSalvage(tierId, bag, out var slot);
        if (check != MountActionResult.Ok)
        {
            var (en, vi) = DescribeFailure(check);
            await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
            return;
        }

        var tier = engine.Configuration.Tiers.First(t => string.Equals(t.Id, tierId.Trim(), StringComparison.OrdinalIgnoreCase));

        // K3: shards from a bound mount are counted as bound shards, and its tag is kept in a saved per-account marker for
        // the trace; a mount crafted with bound shards is bound.
        var boundSalvaged = player.Inventory.GetItem(slot) is { } salvaged ? BoundItemInheritance.FindBound([salvaged]) : null;
        BoundItemInheritance.AddPending(BoundShardsKey(player), boundSalvaged, "MountSalvage");

        var operation = new MountPendingOperation
        {
            OperationId = Guid.NewGuid(),
            TierId = tier.Id,
            ShardsGiven = Math.Max(0, tier.ShardsOnSalvage),
            BoundShards = boundSalvaged is not null,
            CharacterId = player.SelectedCharacter.GetId().ToString(),
            StartedAtUtc = DateTime.UtcNow,
        };
        if (!await this.CommitBagChangeAsync(player, operation, [slot], zen: 0).ConfigureAwait(false))
        {
            return;
        }

        var total = engine.Store.Read(d => d.Accounts.TryGetValue(login, out var a) ? a.Shards : 0);
        var msgEn = $"Salvaged duplicate {tier.NameEn} for +{tier.ShardsOnSalvage} Shards (Total: {total}).";
        var msgVi = $"Đã tách {tier.NameVi} trùng nhận +{tier.ShardsOnSalvage} Mảnh (Tổng: {total}).";
        await player.ShowBlueMessageAsync(IsVietnamese(player) ? msgVi : msgEn).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("ok", msgEn, msgVi)).ConfigureAwait(false);
    }

    private async ValueTask RefuseInArenaAsync(Player player)
    {
        const string En = "Mount Chain is not available in the Arena.";
        const string Vi = "Chuỗi thú cưỡi không áp dụng trong Đấu trường.";
        await player.ShowBlueMessageAsync(IsVietnamese(player) ? Vi : En).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("error", En, Vi)).ConfigureAwait(false);
    }

    private static (string En, string Vi) DescribeFailure(MountActionResult result) => result switch
    {
        MountActionResult.Disabled => ("Mount Chain is currently disabled.", "Chuỗi thú cưỡi đang tắt."),
        MountActionResult.NotFound => ("Mount tier not found.", "Không tìm thấy bậc thú cưỡi."),
        MountActionResult.NotEnoughShards => ("Not enough Mount Shards (hunt Golden Bosses or salvage duplicates).", "Không đủ Mảnh Thú Cưỡi (săn Boss Vàng hoặc tách thú trùng)."),
        MountActionResult.NotEnoughZen => ("Not enough Zen.", "Không đủ Zen."),
        MountActionResult.MissingPreviousMount => ("Missing required previous-tier unlocked mount in your bag.", "Thiếu thú cưỡi bậc trước (chưa khóa) trong túi đồ."),
        MountActionResult.MissingDuplicateToSalvage => ("No unlocked mount of that tier in your bag to salvage.", "Không có thú cưỡi chưa khóa thuộc bậc đó trong túi để tách."),
        MountActionResult.NotUnlocked => ("Mount tier not unlocked on your account yet.", "Tài khoản chưa mở khóa bậc thú cưỡi này."),
        _ => ("Mount action failed.", "Không thể thực hiện."),
    };

    private static void RecordShards(Player player, MountChainEngine engine, string login, MountPendingOperation operation)
    {
        var total = engine.Store.Read(d => d.Accounts.TryGetValue(login, out var a) ? a.Shards : 0);
        ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordMountShards(
            player,
            operation.ShardsGiven - operation.ShardsTaken,
            total,
            $"{(operation.Reward is null ? "Salvage" : "Craft")} {operation.TierId}");
    }

    // The saved marker that tells whether the account's Mount Shards came from salvaging a bound mount.
    private static Guid BoundShardsKey(Player player)
        => BoundItemInheritance.PendingKey("MountShards", player.Account?.GetId() ?? Guid.Empty);

    // True when the player has to finish something else first (it is told so): the bag may have a backup which would
    // come back, or the outcome of the last action isn't known yet.
    private async ValueTask<bool> RefuseBusyAsync(Player player)
    {
        if (!MarketPlugIn.IsReadyForAccountFeatureAction(player))
        {
            await this.SendErrorAsync(player, "Finish trading, NPC dialog, or duel before using the Mount Chain.", "Vui lòng đóng giao dịch, NPC hoặc đấu trường trước khi dùng Chuỗi thú cưỡi.").ConfigureAwait(false);
            return true;
        }

        if (player.SavesDisabled
            || AssetOperationCommitter.IsUncertain(player.Account!.GetId(), player.Logger)
            || !await this.SettlePendingAsync(player).ConfigureAwait(false))
        {
            await this.SendErrorAsync(player, "Your last action is still being checked; please try again in a moment.", "Thao tác trước đang được kiểm tra; vui lòng thử lại sau ít phút.").ConfigureAwait(false);
            return true;
        }

        return false;
    }

    private async ValueTask SendErrorAsync(Player player, string en, string vi)
    {
        await player.ShowBlueMessageAsync(IsVietnamese(player) ? vi : en).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, ("error", en, vi)).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes the mounts and the Zen and writes them with a receipt; the shards follow only when that is in the database.
    /// Nothing is taken when it can't be written, and the player is told.
    /// </summary>
    private async ValueTask<bool> CommitBagChangeAsync(Player player, MountPendingOperation operation, IReadOnlyList<byte> slots, int zen)
    {
        if (zen > 0)
        {
            if (!player.TryRemoveMoney(zen))
            {
                var (en, vi) = DescribeFailure(MountActionResult.NotEnoughZen);
                await this.SendErrorAsync(player, en, vi).ConfigureAwait(false);
                return false;
            }

            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        var engine = this.GetEngine();
        var login = player.Account!.LoginName;
        engine.BeginOperation(login, operation);

        var inventory = player.Inventory!;
        var taken = new List<(Item Item, byte Slot)>();
        foreach (var slot in slots)
        {
            if (inventory.GetItem(slot) is not { } item)
            {
                continue;
            }

            taken.Add((item, slot));
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
        }

        var request = new AssetOperationRequest(
            operation.OperationId,
            player.Account.GetId(),
            operation.Reward is null ? "mount-salvage" : "mount-craft",
            PayloadHashOf(operation),
            "game",
            PayloadOf(operation),
            []);
        var status = this.CommitHook is { } hook
            ? await hook(player, request).ConfigureAwait(false)
            : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
        if (status == AssetCommitStatus.Committed)
        {
            engine.EndOperation(login, operation.OperationId, committed: true, DateTime.UtcNow);
            RecordShards(player, engine, login, operation);
            return true;
        }

        if (status is null)
        {
            // Nobody knows yet: the player is disconnected without a save, and the next login settles the note.
            return false;
        }

        // Nothing was written: everything goes back, so that the running game matches the database again.
        engine.EndOperation(login, operation.OperationId, committed: false, DateTime.UtcNow);
        foreach (var (item, slot) in taken)
        {
            player.PersistenceContext.RestoreDeleted(item);
            if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
            {
                player.Logger.LogError("Mount Chain: the item {Item} of {Player} couldn't be put back into slot {Slot}.", item, player.Name, slot);
                continue;
            }

            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        }

        if (zen > 0)
        {
            player.TryAddMoney(zen);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        await this.SendErrorAsync(player, "It couldn't be saved; nothing was taken. Please try again.", "Không lưu được, chưa lấy gì cả. Vui lòng thử lại.").ConfigureAwait(false);
        return false;
    }

    // An operation which a stop or a lost answer left open: its receipt in the database decides. False = can't tell yet.
    private async ValueTask<bool> SettlePendingAsync(Player player)
    {
        var engine = this.GetEngine();
        if (player.Account?.LoginName is not { Length: > 0 } login || engine.GetPendingOperation(login) is not { } operation)
        {
            return true;
        }

        var (read, receipt) = await AssetOperationCommitter.TryReadReceiptAsync(player, operation.OperationId).ConfigureAwait(false);
        if (!read)
        {
            return false;
        }

        var committed = receipt is not null && receipt.PayloadHash == PayloadHashOf(operation);
        engine.EndOperation(login, operation.OperationId, committed, DateTime.UtcNow);
        if (committed)
        {
            RecordShards(player, engine, login, operation);
        }

        player.Logger.LogWarning("Mount Chain: the open operation {Operation} of {Player} is settled (written: {Committed}).", operation.OperationId, player.Name, committed);
        return true;
    }

    private static string PayloadOf(MountPendingOperation operation) =>
        $"mount|{operation.TierId}|+{operation.ShardsGiven}|-{operation.ShardsTaken}|{operation.CharacterId}";

    private static string PayloadHashOf(MountPendingOperation operation) => AssetOperationCommitter.PayloadHash(PayloadOf(operation));

    private static bool IsVietnamese(Player player) =>
        player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private List<MountBagItem> ReadPlayerBag(Player player)
    {
        var safety = AccountSafetyPlugIn.Get(player.GameContext)?.GetEngine();
        var login = player.Account?.LoginName;
        Func<Item, bool>? isLocked = safety is not null && !string.IsNullOrEmpty(login)
            ? item => safety.IsLocked(login, item.GetId(), DateTime.UtcNow)
            : null;

        // K3: free mounts first (a stable sort keeps the slot order otherwise): a bound one goes into a craft or a
        // salvage only when there isn't a free one.
        return MountChainStateWriter.ReadBag(player, isLocked)
            .OrderBy(b => HNMO.Interfaces.GiftItemRegistry.IsBound(player.Inventory?.GetItem(b.Slot)?.Serial))
            .ToList();
    }

    private async ValueTask ApplyActiveBuffAsync(Player player)
    {
        if (player.Account is not { } acc)
        {
            return;
        }

        var tier = this.GetEngine().GetActiveTier(acc.LoginName);

        // Only this plug-in's own effect is removed; other buffs (e.g. marriage 241) stay.
        foreach (var existing in player.MagicEffectList.GetActiveEffectsSnapshot()
                     .Where(e => e.Definition.Number == BuffEffectNumber).ToList())
        {
            await existing.DisposeAsync().ConfigureAwait(false);
        }

        if (tier is null)
        {
            return;
        }

        var elements = new List<MagicEffect.ElementWithTarget>();
        if (tier.BonusExpPercent > 0)
        {
            elements.Add(new MagicEffect.ElementWithTarget(new ConstantElement((float)(tier.BonusExpPercent / 100.0), AggregateType.AddRaw), Stats.BonusExperienceRate));
        }

        if (tier.BonusZenPercent > 0)
        {
            elements.Add(new MagicEffect.ElementWithTarget(new ConstantElement((float)(1 + (tier.BonusZenPercent / 100.0)), AggregateType.Multiplicate), Stats.MoneyAmountRate));
        }

        if (tier.PveDefenseBonus > 0)
        {
            elements.Add(new MagicEffect.ElementWithTarget(new ConstantElement(tier.PveDefenseBonus, AggregateType.AddFinal), Stats.DefensePvm));
        }

        if (elements.Count > 0)
        {
            await player.MagicEffectList.AddEffectAsync(new MagicEffect(BuffDuration, BuffDefinition, elements.ToArray())).ConfigureAwait(false);
        }
    }

    private async ValueTask TryDeliverOwedAsync(Player player)
    {
        // While the bag has a backup (a trade which is just being closed), a delivery would be replaced by that backup.
        if (player.SelectedCharacter is null || player.Account is null || player.Inventory is null
            || !MarketPlugIn.IsReadyForAccountFeatureAction(player, requireAlive: false))
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (await this.SettlePendingAsync(player).ConfigureAwait(false))
            {
                await this.DeliverOwedLockedAsync(player).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    // A crafted mount leaves the file only after it is in the saved bag; its receipt keeps it from being given twice.
    private async ValueTask DeliverOwedLockedAsync(Player player)
    {
        var characterId = player.SelectedCharacter!.GetId().ToString();
        var engine = this.GetEngine();
        var owed = engine.Store.Read(d => d.Owed.TryGetValue(characterId, out var list) ? list.ToList() : []);
        foreach (var reward in owed)
        {
            if (await GiftCodeRewards.GiveGoodsOnceAsync(player, reward).ConfigureAwait(false) != GiveOutcome.Given)
            {
                continue;
            }

            engine.Store.Update(d =>
            {
                if (d.Owed.TryGetValue(characterId, out var list))
                {
                    list.RemoveAll(o => o.Reference == reward.Reference);
                    if (list.Count == 0)
                    {
                        d.Owed.Remove(characterId);
                    }
                }
            });
        }
    }
}
