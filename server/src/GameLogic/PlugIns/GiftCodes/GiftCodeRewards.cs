// <copyright file="GiftCodeRewards.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GiftCodes;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The result of giving a redemption's coins.
/// </summary>
public enum GiftCodeCoinsResult
{
    /// <summary>Given now.</summary>
    Given,

    /// <summary>Its reference was given before (nothing more to do).</summary>
    AlreadyGiven,

    /// <summary>The account doesn't exist (nothing more to do).</summary>
    NoAccount,

    /// <summary>Not saved; it's tried again later.</summary>
    Failed,
}

/// <summary>
/// Gives the rewards of gift codes: the coins as cash shop coin grants with the redemption's reference (so they count
/// once and are in the coins history), the zen and items into a character's bag, all or nothing.
/// </summary>
public static class GiftCodeRewards
{
    /// <summary>
    /// Saves the coins of a redemption as a cash shop coin grant. A player in the game gets it applied by the caller
    /// (<see cref="CashShopCoinExtensions.ApplyPendingCashShopCoinGrantsAsync"/>); otherwise it's applied when the
    /// player opens the cash shop.
    /// </summary>
    /// <param name="persistence">The persistence context provider.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="coins">The coins.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="sharedPersistence">Optional shared-account persistence provider (<c>hnmo</c>).</param>
    /// <returns>The result.</returns>
    public static async ValueTask<GiftCodeCoinsResult> GrantCoinsAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        GiftCodePendingCoins coins,
        ILogger logger,
        ISharedPersistenceContextProvider? sharedPersistence = null)
    {
        if (coins.Amount <= 0 || !Enum.IsDefined(coins.CoinType))
        {
            return GiftCodeCoinsResult.AlreadyGiven;
        }

        var resolved = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        try
        {
            using var context = resolved.CreateNewPlayerContext(configuration);
            if (await context.GetCashShopCoinGrantByReferenceAsync(coins.Reference).ConfigureAwait(false) is not null)
            {
                return GiftCodeCoinsResult.AlreadyGiven;
            }

            if (await context.GetAccountIdByLoginNameAsync(coins.Login).ConfigureAwait(false) is not { } accountId)
            {
                return GiftCodeCoinsResult.NoAccount;
            }

            var entry = context.CreateNew<CashShopCoinGrant>();
            entry.AccountId = accountId;
            entry.CoinType = coins.CoinType;
            entry.Amount = coins.Amount;
            entry.Reason = coins.Reason;
            entry.Reference = coins.Reference;
            entry.GrantedBy = GiftCodeEngine.GrantedBy;
            entry.CreatedAt = DateTime.UtcNow;

            // A save that reports failure keeps the coins waiting (tried again), instead of dropping them as given.
            if (!await context.SaveChangesAsync().ConfigureAwait(false))
            {
                logger.LogWarning("Gift codes: the coins {Reference} for {Login} weren't saved yet.", coins.Reference, coins.Login);
                return GiftCodeCoinsResult.Failed;
            }

            return GiftCodeCoinsResult.Given;
        }
        catch (Exception ex)
        {
            // The unique reference refuses a second grant which raced this one; probe with a fresh context before retrying.
            try
            {
                using var probe = resolved.CreateNewPlayerContext(configuration);
                if (await probe.GetCashShopCoinGrantByReferenceAsync(coins.Reference).ConfigureAwait(false) is not null)
                {
                    return GiftCodeCoinsResult.AlreadyGiven;
                }
            }
            catch
            {
                // Keep waiting for next retry.
            }

            logger.LogWarning(ex, "Gift codes: the coins {Reference} for {Login} weren't saved yet.", coins.Reference, coins.Login);
            return GiftCodeCoinsResult.Failed;
        }
    }

    /// <summary>
    /// Gives the zen and items of a reward to a player, all or nothing (staged in <see cref="Player.PersistenceContext"/>).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="reward">The reward.</param>
    /// <returns><c>true</c>, if it was given; <c>false</c>, if it didn't fit (nothing was given).</returns>
    public static ValueTask<bool> GiveGoodsAsync(Player player, GiftCodeOwedReward reward)
        => GiveGoodsCoreAsync(player, reward, recordAudit: true);

    /// <summary>
    /// Delivers a gift code's owed items and Zen under <see cref="Player.RunPersistenceExclusiveAsync"/> and
    /// persists an <see cref="AssetOperation"/> delivery proof in the exact same DB save so crashes never
    /// duplicate items or lose rewards.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="reward">The owed reward.</param>
    /// <param name="commit">Optional test commit delegate replacing <see cref="AssetOperationCommitter.CommitAsync"/>.</param>
    /// <returns>The delivery outcome.</returns>
    public static async ValueTask<GiveOutcome> GiveGoodsOnceAsync(
        Player player,
        GiftCodeOwedReward reward,
        Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? commit = null)
    {
        if (player.Inventory is null)
        {
            return GiveOutcome.NotGiven;
        }

        var scope = string.IsNullOrWhiteSpace(reward.Reference)
            ? $"{reward.CodeId}:{player.SelectedCharacter?.Id}"
            : reward.Reference;
        var operationId = Escrow.EscrowContractsPlugIn.DeterministicOperationId($"giftcode:goods:{scope}");
        var accountId = player.Account?.GetId() ?? Guid.Empty;

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.SavesDisabled || (accountId != Guid.Empty && AssetOperationCommitter.IsUncertain(accountId, player.Logger)))
            {
                return GiveOutcome.Unknown;
            }

            if (await player.PersistenceContext.GetAssetOperationAsync(operationId).ConfigureAwait(false) is not null)
            {
                player.Logger.LogInformation("Gift codes: goods for {Reference} already proved in database; skipping duplicate delivery.", reward.Reference);
                return GiveOutcome.Given;
            }

            var itemsBefore = player.Inventory.Items.ToHashSet();
            var moneyBefore = player.Money;
            if (!await GiveGoodsCoreAsync(player, reward, recordAudit: false).ConfigureAwait(false))
            {
                return GiveOutcome.NotGiven;
            }

            var payload = $"giftcode-goods|{scope}|{reward.Zen}|{reward.Items.Sum(i => i.Count)}|{Guid.NewGuid():N}";
            var request = new AssetOperationRequest(
                operationId,
                accountId,
                "giftcode-goods",
                AssetOperationCommitter.PayloadHash(payload),
                "game",
                payload,
                []);
            var status = commit is not null
                ? await commit(player, request).ConfigureAwait(false)
                : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);

            var givenItems = player.Inventory.Items.Where(i => !itemsBefore.Contains(i)).ToList();
            var givenZen = Math.Max(0, player.Money - moneyBefore);

            if (status == AssetCommitStatus.Committed)
            {
                if (reward.IsGiftCode)
                {
                    GiftCodeClaimAudit.Record(new GiftCodeClaim(
                        reward.Reference,
                        reward.Code,
                        reward.GrantedBy,
                        reward.Reason,
                        player.Account?.LoginName ?? string.Empty,
                        player.SelectedCharacter?.Name,
                        givenItems.Count,
                        0,
                        DateTime.UtcNow,
                        null,
                        givenZen));
                }

                return GiveOutcome.Given;
            }

            if (status is null)
            {
                if (commit is not null)
                {
                    AssetOperationCommitter.MarkOutcomeLost(player, request);
                }

                return GiveOutcome.Unknown;
            }

            foreach (var back in givenItems)
            {
                if (player.Inventory.Items.Contains(back))
                {
                    await player.Inventory.RemoveItemAsync(back).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(back).ConfigureAwait(false);
                    await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(back.ItemSlot)).ConfigureAwait(false);
                }
            }

            if (givenZen > 0)
            {
                var backZen = Math.Min(givenZen, player.Money);
                if (backZen > 0)
                {
                    player.TryRemoveMoney(backZen);
                    await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
                }
            }

            return status is AssetCommitStatus.AlreadyCommitted or AssetCommitStatus.Conflict
                ? GiveOutcome.Given
                : GiveOutcome.NotGiven;
        }).ConfigureAwait(false);
    }

    private static async ValueTask<bool> GiveGoodsCoreAsync(Player player, GiftCodeOwedReward reward, bool recordAudit)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        var added = new List<Item>();
        var inherited = HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(reward.BoundSourceSerial);
        var bound = (HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? new HostSettings()).GiftBoundByDefault;
        async ValueTask TakeBackAsync()
        {
            foreach (var back in added)
            {
                await inventory.RemoveItemAsync(back).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(back).ConfigureAwait(false);
            }
        }

        foreach (var entry in reward.Items.Where(i => i.Count > 0))
        {
            var definition = player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == entry.Group && d.Number == entry.Number);
            if (definition is null)
            {
                player.Logger.LogWarning("Gift codes: the reward item {Group} {Number} doesn't exist; it's left out.", entry.Group, entry.Number);
                continue;
            }

            if (!definition.IsActive)
            {
                player.Logger.LogWarning("Gift codes: the reward item {Group} {Number} is inactive in this realm; delivery refused.", entry.Group, entry.Number);
                await TakeBackAsync().ConfigureAwait(false);
                return false;
            }

            var level = Math.Min(entry.Level, definition.MaximumItemLevel);
            var specification = new ItemSpecification((byte)entry.Group, entry.Number, level, entry.Skill, entry.Luck, entry.OptionLevel, entry.ExcellentOptions);
            if (!GameMasterItemFactory.IsValid(definition, specification))
            {
                player.Logger.LogWarning("Gift codes: the options of the item {Group} {Number} don't fit it; it's given without them.", entry.Group, entry.Number);
                specification = new ItemSpecification((byte)entry.Group, entry.Number, level, entry.Skill && definition.Skill is not null);
            }

            for (var i = 0; i < Math.Min(entry.Count, 50); i++)
            {
                var temporary = GameMasterItemFactory.CreateItem(definition, specification);
                if (temporary.IsStackable())
                {
                    temporary.Durability = Math.Clamp(entry.Durability == 0 ? definition.Durability : entry.Durability, 1, Math.Max(1, (int)definition.Durability));
                }
                else
                {
                    var maximum = temporary.GetMaximumDurabilityOfOnePiece();
                    temporary.Durability = entry.Durability == 0 ? maximum : Math.Min(entry.Durability, maximum);
                }

                if (inventory.CheckInvSpace(temporary) is not { } slot)
                {
                    await TakeBackAsync().ConfigureAwait(false);
                    return false;
                }

                // K3: a gift code's items get their tag before they are in the bag, with the code's own bound choice and
                // trace (the admin who saved the code and its reason). A code from before K3 has none: the host's
                // default. Goods that are not a gift code (a Jewel Bank withdrawal, a market purchase) get no tag.
                GiftItemTag? giftTag = null;
                if (reward.IsGiftCode)
                {
                    giftTag = new GiftItemTag(
                        temporary.EnsureSerial(),
                        IsGift: true,
                        IsBound: reward.Bound ?? bound,
                        GiftId: Guid.NewGuid(),
                        Source: "GiftCode",
                        GrantedBy: string.IsNullOrWhiteSpace(reward.GrantedBy) ? "GiftCode" : reward.GrantedBy,
                        Reason: string.IsNullOrWhiteSpace(reward.Reason) ? $"Gift code {reward.Code}" : reward.Reason,
                        CreatedAtUtc: DateTimeOffset.UtcNow);
                    GiftItemRegistry.Register(giftTag);
                }

                // K3: goods made from a bound item (a leftover combine, a mount craft) are bound, before they are in the bag.
                HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.BindResults(inherited, [temporary], "BoundReward");
                var item = temporary.MakePersistent(player.PersistenceContext);
                if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
                {
                    player.PersistenceContext.Detach(item);
                    await TakeBackAsync().ConfigureAwait(false);
                    return false;
                }

                added.Add(item);
                if (giftTag is not null)
                {
                    ItemTraceHelper.RecordGiftOrigin(item, giftTag, player.Account?.LoginName, player.SelectedCharacter?.Name);
                }
            }
        }

        if (reward.Zen > 0 && !player.TryAddMoney(reward.Zen))
        {
            await TakeBackAsync().ConfigureAwait(false);
            return false;
        }

        foreach (var item in added)
        {
            if (!reward.IsGiftCode)
            {
                // K4: goods of other features (Jewel Bank, lucky number, milestones, ...); gift code items got their gift origin above.
                ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.Reward, string.IsNullOrEmpty(reward.Reference) ? "Feature reward" : reward.Reference, player);
            }

            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        }

        if (reward.Zen > 0)
        {
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        if (recordAudit && reward.IsGiftCode)
        {
            // K4: the weekly gift summary counts the items a player really got, not the most the code can give.
            GiftCodeClaimAudit.Record(new GiftCodeClaim(reward.Reference, reward.Code, reward.GrantedBy, reward.Reason, player.Account?.LoginName ?? string.Empty, player.SelectedCharacter?.Name, added.Count, 0, DateTime.UtcNow, null, reward.Zen));
        }

        return true;
    }
}
