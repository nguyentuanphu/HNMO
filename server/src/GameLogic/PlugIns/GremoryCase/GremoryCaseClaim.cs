// <copyright file="GremoryCaseClaim.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

using System.Runtime.CompilerServices;
using System.Text.Json;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Why a claim was refused (the reference game server's reasons, plus a failed save).</summary>
public enum GremoryCaseClaimError
{
    /// <summary>The claim went through.</summary>
    None,

    /// <summary>The list wasn't loaded from the database in this session ("Data not loaded from DB").</summary>
    NotLoaded,

    /// <summary>No such reward for this character (wrong id, auth code, owner or Realm) ("Item not found").</summary>
    NotFound,

    /// <summary>The reward was claimed or removed before, or expired, or its item doesn't exist any more ("Item not Exists in DB").</summary>
    Gone,

    /// <summary>The bag has no room for the item ("Not enough empty space").</summary>
    NoSpace,

    /// <summary>The player is busy: trade, personal store, an NPC window (vault, shop, chaos machine) or dead ("IfState check error").</summary>
    Busy,

    /// <summary>The database didn't take the claim; nothing changed (or the outcome is still being checked).</summary>
    SaveFailed,
}

/// <summary>
/// Claims a Gremory Case reward for the player, server-authoritative: the reward must exist in this Realm's database,
/// belong to the player's account and be in the view of the selected character, carry the auth code the client
/// names, not be expired, and fit in the bag while the player isn't busy. The item is put in the bag and the reward's
/// waiting row is taken in one database transaction (<see cref="AssetOperationCommitter"/>); the claim row's id
/// follows from the reward, so a double click, a reconnect or a restart can never claim it twice.
/// </summary>
public static class GremoryCaseClaim
{
    private static readonly ConditionalWeakTable<Player, StrongBox<Guid>> Loaded = new();

    /// <summary>Remembers that the list of the selected character was loaded from the database.</summary>
    /// <param name="player">The player.</param>
    public static void MarkLoaded(Player player)
    {
        if (player.SelectedCharacter is { } character)
        {
            Loaded.AddOrUpdate(player, new StrongBox<Guid>(character.GetId()));
        }
    }

    /// <summary>Forgets the loaded list (e.g. the player left the world).</summary>
    /// <param name="player">The player.</param>
    public static void Forget(Player player) => Loaded.Remove(player);

    /// <summary>Gets whether the selected character's list was loaded in this session.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> when it was.</returns>
    public static bool IsLoaded(Player player)
        => player.SelectedCharacter is { } character && Loaded.TryGetValue(player, out var box) && box.Value == character.GetId();

    /// <summary>
    /// Gets whether the player is busy (the reference's state check): dead, not plainly in the world (trade, NPC windows
    /// such as the vault, a shop or the chaos machine) or with an open personal store.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> when busy.</returns>
    public static bool IsBusy(Player player)
        => !player.IsAlive
           || player.PlayerState.CurrentState != PlayerState.EnteredWorld
           || (player.ShopStorage?.StoreOpen ?? false);

    /// <summary>Claims a reward.</summary>
    /// <param name="player">The player.</param>
    /// <param name="rewardId">The reward's id.</param>
    /// <param name="authCode">The reward's auth code.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<GremoryCaseClaimError> ClaimAsync(Player player, Guid rewardId, int authCode)
        => player.RunPersistenceExclusiveAsync(() => ClaimLockedAsync(player, rewardId, authCode));

    private static async ValueTask<GremoryCaseClaimError> ClaimLockedAsync(Player player, Guid rewardId, int authCode)
    {
        if (player.Account is not { } account || player.SelectedCharacter is not { } character || player.Inventory is not { } inventory)
        {
            return GremoryCaseClaimError.NotLoaded;
        }

        if (!IsLoaded(player))
        {
            return GremoryCaseClaimError.NotLoaded;
        }

        if (IsBusy(player))
        {
            return GremoryCaseClaimError.Busy;
        }

        var accountId = account.GetId();
        if (accountId == Guid.Empty || rewardId == Guid.Empty || authCode <= 0)
        {
            return GremoryCaseClaimError.NotFound;
        }

        if (AssetOperationCommitter.IsUncertain(accountId))
        {
            return GremoryCaseClaimError.SaveFailed;
        }

        var (read, row) = await AssetOperationCommitter.TryReadReceiptAsync(player, rewardId).ConfigureAwait(false);
        if (!read)
        {
            return GremoryCaseClaimError.NotLoaded;
        }

        if (row is null || row.Kind != GremoryCaseStore.Kind || row.AccountId != accountId
            || GremoryCaseStore.Read(row.Detail) is not { } reward
            || !string.Equals(reward.Realm, GremoryCaseStore.CurrentRealm(), StringComparison.OrdinalIgnoreCase)
            || reward.AuthCode != authCode
            || !(row.PendingKey == GremoryCaseStore.AccountKey || row.PendingKey == GremoryCaseStore.CharacterKey(character.GetId())))
        {
            return GremoryCaseClaimError.NotFound;
        }

        if (row.PendingCount <= 0)
        {
            return GremoryCaseClaimError.Gone;
        }

        var logger = player.Logger;
        if (reward.IsExpired(GremoryCaseStore.UtcNow()))
        {
            await GremoryCaseStore.RemoveAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, accountId, rewardId, "expired", logger).ConfigureAwait(false);
            return GremoryCaseClaimError.Gone;
        }

        if (reward.Item.CreateItem(player.GameContext.Configuration, out var missing) is not { } temporary)
        {
            return GremoryCaseClaimError.Gone;
        }

        if (missing > 0)
        {
            logger.LogWarning("Gremory Case: {Missing} option(s) of reward {Reward} aren't configured on this server; the item is given without them.", missing, rewardId);
        }

        if (inventory.CheckInvSpace(temporary) is not { } slot)
        {
            return GremoryCaseClaimError.NoSpace;
        }

        if (!player.IsEveryItemStored)
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Hãy cất vật phẩm ở cửa sổ khác vào túi đồ trước."
                : "Put the items from the other window back into your bag first.").ConfigureAwait(false);
            return GremoryCaseClaimError.NotLoaded;
        }

        var activity = ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
        GiftItemTag? giftTag = null;
        if (reward.IsGift)
        {
            // K3: the tag is written before the item exists, so a gift is never in the bag without its tag. A bound item
            // that went into the case keeps its original binding time (auto-unbind counts from it).
            var origin = reward.Bound ? HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(GremoryCaseService.BoundOriginKey(rewardId)) : null;
            try
            {
                giftTag = new GiftItemTag(
                    temporary.EnsureSerial(),
                    IsGift: true,
                    IsBound: reward.Bound,
                    GiftId: rewardId,
                    Source: "GremoryCase",
                    GrantedBy: string.IsNullOrWhiteSpace(reward.GrantedBy) ? "unknown" : reward.GrantedBy,
                    Reason: reward.Reason,
                    CreatedAtUtc: origin?.CreatedAtUtc ?? DateTimeOffset.UtcNow);
                GiftItemRegistry.Register(giftTag);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // No tag, no item: the reward stays in the case and the player gets an error (F5 64).
                logger.LogWarning(ex, "Gremory Case: the gift tag of reward {Reward} couldn't be written; nothing was claimed.", rewardId);
                return GremoryCaseClaimError.SaveFailed;
            }
        }
        else
        {
            // The serial is saved with the claim, so the K4 origin written after the commit names the saved item.
            temporary.EnsureSerial();
        }

        var item = temporary.MakePersistent(player.PersistenceContext);
        if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            player.PersistenceContext.Detach(item);
            return GremoryCaseClaimError.NoSpace;
        }

        var detail = JsonSerializer.Serialize(new
        {
            reward = rewardId.ToString("N"),
            character = character.GetId().ToString("N"),
            characterName = character.Name,
            serial = item.Serial?.ToString("N"),
            slot,
        });
        var request = new AssetOperationRequest(
            GremoryCaseStore.ClaimIdOf(rewardId),
            accountId,
            GremoryCaseStore.ClaimKind,
            AssetOperationCommitter.PayloadHash($"{GremoryCaseStore.ClaimKind}|{rewardId:N}"),
            "game",
            detail,
            [],
            DeliveredOperationId: rewardId,
            DeliveredCount: 1);
        var status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
        if (status == AssetCommitStatus.Committed)
        {
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
            activity?.RecordGrant(player, item, "GremoryCase");

            GremoryCaseService.ForgetBoundOrigin(rewardId, logger);

            // K4: the origin is written only once the claim is committed; an uncommitted claim gives no item.
            if (giftTag is not null)
            {
                ItemTraceHelper.RecordGiftOrigin(item, giftTag, account.LoginName, character.Name);
            }
            else
            {
                ItemTraceHelper.RecordOrigin(item, ItemOriginKinds.GremoryCase, $"Gremory Case reward {rewardId:N} ({reward.Source})", player);
            }
            logger.LogInformation("Gremory Case: {Player} claimed reward {Reward} ({Item}).", player.Name, rewardId, item.Definition?.Name);
            return GremoryCaseClaimError.None;
        }

        if (status is null)
        {
            // The outcome is unknown (AssetOperationCommitter keeps the account's asset operations waiting). The item
            // leaves the bag in memory without a delete, so no later save writes it: if the claim went through, the
            // database has it and the next login shows it; if not, the reward stays claimable once.
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            player.PersistenceContext.Detach(item);
            return GremoryCaseClaimError.SaveFailed;
        }

        // Not written: the item leaves the bag again.
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        if (status == AssetCommitStatus.AlreadyCommitted)
        {
            return GremoryCaseClaimError.Gone;
        }

        var (again, now) = await AssetOperationCommitter.TryReadReceiptAsync(player, rewardId).ConfigureAwait(false);
        return again && now is { PendingCount: <= 0 } ? GremoryCaseClaimError.Gone : GremoryCaseClaimError.SaveFailed;
    }
}
