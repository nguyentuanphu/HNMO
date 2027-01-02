// <copyright file="MuunCompanion.Exchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.Text.Json;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>The Wizardry Stone exchange of the Muuns (client table <c>MuunExchange.bmd</c>).</summary>
/// <remarks>
/// One exchange is one asset operation: the stones leaving, the Muun and the Evolution Stones arriving, the receipt and the
/// feature state are written in one database transaction, and the player sees the inventory changes and the success only after
/// that commit. The client names its intent with an identifier; the same identifier is the same exchange however often it is
/// sent (a replay answers from the receipt and changes nothing), another click is another identifier.
/// </remarks>
public sealed partial class MuunCompanion
{
    /// <summary>The Wizardry Stone.</summary>
    internal const short WizardryStoneNumber = 240;

    /// <summary>The kind of the receipt of an exchange.</summary>
    internal const string ExchangeKind = "muun-exchange";

    /// <summary>Gets or sets a replacement of the commit (tests); <c>null</c> is <see cref="AssetOperationCommitter.CommitAsync"/>.</summary>
    internal Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? ExchangeCommitHook { get; set; }

    /// <summary>
    /// The Evolution Stones one exchange gives: the configured number, at least 1 and at most 255 (a stack's byte). The offer the
    /// player sees and the exchange itself both use this one number.
    /// </summary>
    /// <param name="configured">The configured number.</param>
    /// <returns>The number of Evolution Stones.</returns>
    internal static int ClampRewardCount(int configured) => Math.Clamp(configured, 1, byte.MaxValue);

    /// <summary>The most pieces one stack of the item holds.</summary>
    /// <param name="definition">The item.</param>
    /// <returns>The stack size.</returns>
    internal static int MaxStack(ItemDefinition definition) => Math.Max((int)definition.Durability, 1);

    /// <summary>What an exchange does, as text: the same intent always gives the same text, so its hash is the intent's.</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="characterId">The character.</param>
    /// <param name="exchange">The exchange.</param>
    /// <param name="rewardCount">The Evolution Stones.</param>
    /// <returns>The text.</returns>
    internal static string ExchangePayload(Guid accountId, Guid characterId, SeasonNineSystemsCatalog.MuunExchangeSpec exchange, int rewardCount) =>
        $"{ExchangeKind}|{accountId:N}|{characterId:N}|{exchange.Index}|{exchange.WizardryStones}|{exchange.ResultGroup}:{exchange.ResultNumber}|{exchange.RewardGroup}:{exchange.RewardNumber}x{rewardCount}";

    /// <summary>
    /// Exchanges Wizardry Stones of the bag for a Muun (and Evolution Stones) as a new intent.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="option">The row of <see cref="SeasonNineSystemsCatalog.MuunExchanges"/>.</param>
    /// <returns>A task.</returns>
    public ValueTask ExchangeAsync(Player player, byte option) => this.ExchangeAsync(player, option, operationId: null);

    /// <summary>
    /// Exchanges Wizardry Stones of the bag for a Muun. With an <paramref name="operationId"/> (the client's intent) a second
    /// request of the same intent only answers what the first one did. Two requests of one player run one after the other
    /// (the player's persistence lock), so the stones can't be spent twice.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="option">The row of <see cref="SeasonNineSystemsCatalog.MuunExchanges"/>.</param>
    /// <param name="operationId">The intent's identifier; <c>null</c> for a request which can't be replayed.</param>
    /// <returns>A task.</returns>
    public async ValueTask ExchangeAsync(Player player, byte option, Guid? operationId)
    {
        if (!await this.EnsureOnAsync(player).ConfigureAwait(false)
            || await this.RefuseIfWindowOpenAsync(player).ConfigureAwait(false))
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(() => this.ExchangeLockedAsync(player, option, operationId == Guid.Empty ? null : operationId)).ConfigureAwait(false);
    }

    private IReadOnlyList<object> ExchangeOffers(Player player)
    {
        var count = ClampRewardCount(this.Configuration.MuunExchangeEvolutionStones);
        var offers = new List<object>();
        foreach (var e in SeasonNineSystemsCatalog.MuunExchanges)
        {
            // An offer the transaction would refuse isn't shown: the Muun must exist and the reward must fit one stack.
            if (DefinitionOf(player, e.ResultGroup, e.ResultNumber) is null || DefinitionOf(player, e.RewardGroup, e.RewardNumber) is not { } reward || count > MaxStack(reward))
            {
                continue;
            }

            var isEvolution = e.RewardGroup == MuunGroup && e.RewardNumber == EvolutionStoneNumber;
            offers.Add(new
            {
                index = e.Index,
                name = e.Name,
                muunGroup = (int)e.ResultGroup,
                muunNumber = (int)e.ResultNumber,
                stones = e.WizardryStones,
                evolutionStones = count,
                rewardNameEn = isEvolution ? "Evolution Stone" : reward.Name.ToString(),
                rewardNameVi = isEvolution ? "Đá Tiến Hóa" : reward.Name.ToString(),
            });
        }

        return offers;
    }

    private static ItemDefinition? DefinitionOf(Player player, byte group, short number) =>
        player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == group && d.Number == number);

    private object ReceivedOf(SeasonNineSystemsCatalog.MuunExchangeSpec exchange, int rewardCount) => new
    {
        muun = exchange.Name,
        muunGroup = (int)exchange.ResultGroup,
        muunNumber = (int)exchange.ResultNumber,
        stones = exchange.WizardryStones,
        evolutionStones = rewardCount,
    };

    private ValueTask SendExchangeNoticeAsync(Player player, string result, string textEn, string textVi, Guid? operation = null, object? received = null, bool replayed = false) =>
        this.SendStateAsync(player, true, result, textEn, textVi, operation, received, replayed);

    private async ValueTask ExchangeLockedAsync(Player player, byte option, Guid? operationId)
    {
        if (!this.Configuration.MuunExchangeEnabled)
        {
            await this.SendExchangeNoticeAsync(player, "ExchangeOff", "The Muun exchange is off on this server.", "Server này đang tắt đổi Muun.", operationId).ConfigureAwait(false);
            return;
        }

        // An earlier exchange whose outcome nobody could read is settled first; until then nothing else is written.
        if (player.SuspectReconciler is { } settle && !await settle().ConfigureAwait(false)
            || player.Account is { } uncertain && AssetOperationCommitter.IsUncertain(uncertain.GetId()))
        {
            await this.SendExchangeNoticeAsync(player, "Uncertain", "The last exchange is still being confirmed; please wait a moment.", "Lần đổi trước vẫn đang được xác nhận, vui lòng chờ một chút.", operationId).ConfigureAwait(false);
            return;
        }

        var exchange = SeasonNineSystemsCatalog.MuunExchanges.FirstOrDefault(e => e.Index == option);
        var wizardry = DefinitionOf(player, MuunGroup, WizardryStoneNumber);
        var result = exchange.Name is null ? null : DefinitionOf(player, exchange.ResultGroup, exchange.ResultNumber);
        var reward = exchange.Name is null ? null : DefinitionOf(player, exchange.RewardGroup, exchange.RewardNumber);
        if (exchange.Name is null || wizardry is null || result is null || reward is null || player.Inventory is not { } inventory)
        {
            await this.SendExchangeNoticeAsync(player, "InvalidExchange", "This exchange isn't available.", "Không có lựa chọn đổi này.", operationId).ConfigureAwait(false);
            return;
        }

        var rewardCount = ClampRewardCount(this.Configuration.MuunExchangeEvolutionStones);
        if (rewardCount > MaxStack(reward))
        {
            await this.SendExchangeNoticeAsync(player, "InvalidExchange", "This exchange isn't available.", "Không có lựa chọn đổi này.", operationId).ConfigureAwait(false);
            return;
        }

        var received = this.ReceivedOf(exchange, rewardCount);
        var account = player.Account;
        var character = player.SelectedCharacter;
        var payloadHash = account is null || character is null ? string.Empty : AssetOperationCommitter.PayloadHash(ExchangePayload(account.GetId(), character.GetId(), exchange, rewardCount));

        // The receipt first: a replay of a committed intent changes nothing, whatever the bag holds now.
        if (operationId is { } intent && account is not null)
        {
            var (read, receipt) = await AssetOperationCommitter.TryReadReceiptAsync(player, intent).ConfigureAwait(false);
            if (!read)
            {
                await this.SendExchangeNoticeAsync(player, "TryAgain", "The exchange couldn't be checked; nothing changed. Please try again.", "Không kiểm tra được lần đổi, chưa có gì thay đổi. Vui lòng thử lại.", intent).ConfigureAwait(false);
                return;
            }

            if (receipt is not null)
            {
                if (receipt.AccountId == account.GetId() && receipt.PayloadHash == payloadHash && receipt.Kind == ExchangeKind)
                {
                    await this.SendExchangeNoticeAsync(player, "Exchanged", $"{exchange.WizardryStones} Wizardry Stones became {exchange.Name} (already done).", $"{exchange.WizardryStones} Đá Pháp Thuật đã đổi thành {exchange.Name} (đã xong từ trước).", intent, received, replayed: true).ConfigureAwait(false);
                }
                else
                {
                    await this.SendExchangeNoticeAsync(player, "IntentConflict", "That request was already used for something else; nothing changed.", "Yêu cầu này đã dùng cho việc khác, chưa có gì thay đổi.", intent).ConfigureAwait(false);
                }

                return;
            }
        }

        if (CountBag(player, WizardryStoneNumber) < exchange.WizardryStones)
        {
            await this.SendExchangeNoticeAsync(player, "NotEnoughStones", $"{exchange.WizardryStones} Wizardry Stones are needed in your bag.", $"Cần {exchange.WizardryStones} Đá Pháp Thuật trong túi đồ.", operationId).ConfigureAwait(false);
            return;
        }

        // Everything below changes the player's context only; what the player is told about it waits for the commit.
        var views = new List<Func<ValueTask>>();
        var undo = new List<Func<ValueTask>>();
        var remaining = exchange.WizardryStones;
        var taken = new List<Item>();
        var stacks = inventory.Items
            .Where(i => IsBagSlot(i.ItemSlot) && i.Definition is { Group: MuunGroup } d && d.Number == WizardryStoneNumber)
            .OrderBy(i => i.ItemSlot)
            .ToList();
        foreach (var stack in stacks)
        {
            if (remaining <= 0)
            {
                break;
            }

            var (stackSlot, stackCount) = (stack.ItemSlot, Math.Max(1, (int)stack.Durability));
            var take = Math.Min(remaining, stackCount);
            remaining -= take;
            taken.Add(stack);
            if (take >= stackCount)
            {
                await inventory.RemoveItemAsync(stack).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(stack).ConfigureAwait(false);
                views.Add(() => player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(stackSlot)));
                undo.Add(() => RestoreDeletedAsync(player, stack, stackSlot));
            }
            else
            {
                stack.Durability = (byte)(stackCount - take);
                views.Add(() => player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(stack, false)));
                undo.Add(() =>
                {
                    stack.Durability = (byte)stackCount;
                    return ValueTask.CompletedTask;
                });
            }
        }

        // K3: any bound Wizardry Stone taken makes the Muun and the Evolution Stones bound.
        var boundSource = BoundItemInheritance.FindBound(taken);

        // The Muun and the Evolution Stones; without room for them everything goes back as it was.
        var muun = await AddNewAsync(player, result, level: 1, count: 1).ConfigureAwait(false);
        if (muun is not null)
        {
            // Bound before the commit: the new Muun is never saved free. A rollback discards it with its tag.
            BoundItemInheritance.BindResults(boundSource, [muun], "MuunExchange");
            views.Add(() => player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(muun)));
            undo.Add(() => DiscardNewAsync(player, muun));
        }

        var gotReward = false;
        if (muun is not null)
        {
            var existing = inventory.Items
                .Where(i => IsBagSlot(i.ItemSlot) && i.Definition == reward && i.Level == 0 && !i.IsTimeLimited() && i.Durability + rewardCount <= MaxStack(reward)
                            && (boundSource is null || HNMO.Interfaces.GiftItemRegistry.IsBound(i.Serial)))
                .OrderBy(i => i.ItemSlot)
                .FirstOrDefault();
            if (existing is not null)
            {
                existing.Durability += rewardCount;
                gotReward = true;
                BoundItemInheritance.BindResults(boundSource, [existing], "MuunExchange");
                views.Add(() => player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(existing, false)));
                undo.Add(() =>
                {
                    existing.Durability -= rewardCount;
                    return ValueTask.CompletedTask;
                });
            }
            else if (await AddNewAsync(player, reward, level: 0, count: (byte)rewardCount).ConfigureAwait(false) is { } added)
            {
                gotReward = true;
                BoundItemInheritance.BindResults(boundSource, [added], "MuunExchange");
                views.Add(() => player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(added)));
                undo.Add(() => DiscardNewAsync(player, added));
            }
        }

        if (muun is null || !gotReward)
        {
            await RollBackAsync(undo).ConfigureAwait(false);
            await this.SendExchangeNoticeAsync(player, "NoSpace", "Your bag needs free room for the Muun and the Evolution Stones; nothing was taken.", "Túi đồ cần chỗ trống cho Muun và Đá Tiến Hóa; chưa lấy gì cả.", operationId).ConfigureAwait(false);
            return;
        }

        var detail = JsonSerializer.Serialize(new { option = exchange.Index, stones = exchange.WizardryStones, muun = $"{exchange.ResultGroup}:{exchange.ResultNumber}", evolutionStones = rewardCount });
        var status = await this.CommitExchangeAsync(player, operationId ?? Guid.NewGuid(), payloadHash, detail).ConfigureAwait(false);
        switch (status)
        {
            case AssetCommitStatus.Committed:
                await this.FinishExchangeAsync(player, exchange, rewardCount, operationId, views, replayed: false).ConfigureAwait(false);
                return;
            case null:
                // The outcome is unknown: the context keeps its changes, no save writes them, and the receipt decides later.
                var request = (operationId ?? Guid.Empty, payloadHash);
                player.SuspectReconciler = () => this.ReconcileExchangeAsync(player, request.Item1, request.payloadHash, exchange, rewardCount, views, undo);
                await this.SendExchangeNoticeAsync(player, "Uncertain", "The exchange is being confirmed; please wait a moment.", "Lần đổi đang được xác nhận, vui lòng chờ một chút.", operationId).ConfigureAwait(false);
                return;
            case AssetCommitStatus.AlreadyCommitted:
                // Written by an earlier attempt of this intent; this context's copy of it is taken back.
                await RollBackAsync(undo).ConfigureAwait(false);
                await this.SendExchangeNoticeAsync(player, "Exchanged", $"{exchange.WizardryStones} Wizardry Stones became {exchange.Name} (already done).", $"{exchange.WizardryStones} Đá Pháp Thuật đã đổi thành {exchange.Name} (đã xong từ trước).", operationId, received, replayed: true).ConfigureAwait(false);
                return;
            case AssetCommitStatus.Conflict:
                await RollBackAsync(undo).ConfigureAwait(false);
                await this.SendExchangeNoticeAsync(player, "IntentConflict", "That request was already used for something else; nothing changed.", "Yêu cầu này đã dùng cho việc khác, chưa có gì thay đổi.", operationId).ConfigureAwait(false);
                return;
            default:
                await RollBackAsync(undo).ConfigureAwait(false);
                await this.SendExchangeNoticeAsync(player, "SaveFailed", "The exchange couldn't be saved; nothing changed. Please try again.", "Không lưu được lần đổi, chưa có gì thay đổi. Vui lòng thử lại.", operationId).ConfigureAwait(false);
                return;
        }
    }

    // Commits the items, the receipt and the feature state of one exchange in one transaction.
    private async ValueTask<AssetCommitStatus?> CommitExchangeAsync(Player player, Guid operationId, string payloadHash, string detail)
    {
        var state = this.LoadState(player);
        if (player.Account is not { } account || player.SelectedCharacter is not { } character)
        {
            // No account to bind a receipt to (a player without one isn't in a real game): a plain save.
            if (!await player.SaveProgressAsync().ConfigureAwait(false))
            {
                return AssetCommitStatus.Refused;
            }

            this.SaveState(player, state);
            return AssetCommitStatus.Committed;
        }

        var request = new AssetOperationRequest(
            operationId,
            account.GetId(),
            ExchangeKind,
            payloadHash,
            "game",
            detail,
            [],
            FeatureState: new FeatureStateWrite(FeatureKey, character.GetId().ToString("N"), JsonSerializer.Serialize(state, JsonOptions), this.UtcNow(), this.ResolveStateFileKey()));
        return this.ExchangeCommitHook is { } hook
            ? await hook(player, request).ConfigureAwait(false)
            : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
    }

    // The durable result is in: now the player sees the changes and the success.
    private async ValueTask FinishExchangeAsync(Player player, SeasonNineSystemsCatalog.MuunExchangeSpec exchange, int rewardCount, Guid? operationId, List<Func<ValueTask>> views, bool replayed)
    {
        foreach (var view in views)
        {
            await view().ConfigureAwait(false);
        }

        player.Logger.LogInformation("Muun exchange of {Player}: {Stones} Wizardry Stones for {Muun} and {Reward} Evolution Stone(s).", player.Name, exchange.WizardryStones, exchange.Name, rewardCount);
        await this.SendExchangeNoticeAsync(player, "Exchanged", $"{exchange.WizardryStones} Wizardry Stones became {exchange.Name}.", $"{exchange.WizardryStones} Đá Pháp Thuật đã đổi thành {exchange.Name}.", operationId, this.ReceivedOf(exchange, rewardCount), replayed).ConfigureAwait(false);
    }

    // Settles an exchange whose outcome was unknown: the receipt is read with a context of its own; found, the context's
    // changes are accepted as saved, missing, they are taken back; unreadable, nothing is decided and saves stay blocked.
    private async ValueTask<bool> ReconcileExchangeAsync(
        Player player,
        Guid operationId,
        string payloadHash,
        SeasonNineSystemsCatalog.MuunExchangeSpec exchange,
        int rewardCount,
        List<Func<ValueTask>> views,
        List<Func<ValueTask>> undo)
    {
        var (read, receipt) = await AssetOperationCommitter.TryReadReceiptAsync(player, operationId).ConfigureAwait(false);
        if (!read)
        {
            return false;
        }

        player.SuspectReconciler = null;
        if (player.Account is { } account)
        {
            AssetOperationCommitter.ClearUncertain(account.GetId(), operationId);
        }

        if (receipt is not null && receipt.PayloadHash == payloadHash)
        {
            player.PersistenceContext.AcceptChangesOfCommittedOperation();
            await this.FinishExchangeAsync(player, exchange, rewardCount, operationId, views, replayed: false).ConfigureAwait(false);
        }
        else
        {
            await RollBackAsync(undo).ConfigureAwait(false);
            await this.SendExchangeNoticeAsync(player, "SaveFailed", "The exchange wasn't saved; nothing changed. Please try again.", "Lần đổi chưa được lưu, chưa có gì thay đổi. Vui lòng thử lại.", operationId).ConfigureAwait(false);
        }

        return true;
    }

    // Undoes what was done, last first. The player was told nothing yet, so nothing is sent.
    private static async ValueTask RollBackAsync(List<Func<ValueTask>> undo)
    {
        for (var i = undo.Count - 1; i >= 0; i--)
        {
            await undo[i]().ConfigureAwait(false);
        }
    }

    // Puts a deleted item back: the same object and identity, in its slot (or in a free one when that was taken meanwhile).
    private static async ValueTask RestoreDeletedAsync(Player player, Item item, byte slot)
    {
        if (player.Inventory is not { } inventory)
        {
            return;
        }

        player.PersistenceContext.RestoreDeleted(item);
        if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false) && inventory.CheckInvSpace(item) is { } free)
        {
            await inventory.AddItemAsync(free, item).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        }
    }

    // Removes an item this exchange created (it was never shown to the player).
    private static async ValueTask DiscardNewAsync(Player player, Item item)
    {
        if (player.Inventory is { } inventory && inventory.GetItem(item.ItemSlot) == item)
        {
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        }

        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
    }

    // Creates an item in any free slot of the inventory without telling the player; null when there's no room.
    private static async ValueTask<Item?> AddNewAsync(Player player, ItemDefinition definition, byte level, byte count)
    {
        if (player.Inventory is not { } inventory)
        {
            return null;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = level;
        item.Durability = count;
        if (inventory.CheckInvSpace(item) is not { } slot || !await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            return null;
        }

        ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.Muun, "Muun exchange", player);
        return item;
    }
}
