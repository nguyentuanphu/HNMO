// <copyright file="EventRewardLedger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventRewards;

using System.Security.Cryptography;
using System.Text;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Item and Zen rewards of events (S6 events, Season 9 events) are queued before they are given: each reward is a
/// waiting row (<see cref="AssetOperation"/> with a pending count of 1) with its own id and its original payload. It is
/// then given to the bag, and the bag, the money and the "delivered" mark of that row are saved in one transaction, so a
/// reward is never lost (a stop before the save leaves it waiting) and never given twice (a delivered row is no longer
/// waiting). A full bag or capped Zen leaves it waiting for the next login.
/// </summary>
internal static class EventRewardLedger
{
    /// <summary>The waiting rows of a character (any character of the account, when the reward named none).</summary>
    /// <param name="characterName">The character's name.</param>
    /// <returns>The pending key.</returns>
    public static string KeyOf(string? characterName) => (characterName ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// The id of a reward: the same reward (event, reference, account and character) always gets the same id, so a
    /// retried grant finds the row of the first one instead of queuing it again.
    /// </summary>
    /// <param name="kind">The kind of the waiting row (one per event plugin).</param>
    /// <param name="reference">The grant's reference.</param>
    /// <param name="loginName">The account.</param>
    /// <param name="characterName">The character.</param>
    /// <returns>The id.</returns>
    public static Guid RewardIdFor(string kind, string reference, string loginName, string characterName)
        => IdOf($"hnmo-event-reward|{kind}|{reference}|{loginName.ToLowerInvariant()}|{KeyOf(characterName)}");

    /// <summary>Gets the id of a reward which was kept in a JSON state file: its own id if it is one.</summary>
    /// <param name="kind">The kind of the waiting row.</param>
    /// <param name="rewardId">The id in the file.</param>
    /// <returns>The id.</returns>
    public static Guid IdOfStoredReward(string kind, string rewardId)
        => Guid.TryParse(rewardId, out var id) && id != Guid.Empty ? id : IdOf($"hnmo-event-reward-json|{kind}|{rewardId}");

    /// <summary>
    /// Writes a waiting reward row in its own transaction. Written twice with the same id and payload, the second write
    /// changes nothing.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="accountId">The account.</param>
    /// <param name="kind">The kind of the waiting row.</param>
    /// <param name="rewardId">The reward's id.</param>
    /// <param name="characterName">The character, or empty for any character of the account.</param>
    /// <param name="payloadJson">The reward, as the plugin gives it.</param>
    /// <param name="logger">The logger.</param>
    /// <returns><c>true</c>, if the row exists now (written now or before).</returns>
    public static async ValueTask<bool> QueueAsync(IGameContext gameContext, Guid accountId, string kind, Guid rewardId, string? characterName, string payloadJson, ILogger logger)
    {
        if (accountId == Guid.Empty)
        {
            return false;
        }

        var request = new AssetOperationRequest(
            rewardId,
            accountId,
            kind,
            AssetOperationCommitter.PayloadHash(payloadJson),
            "game",
            payloadJson,
            [],
            KeyOf(characterName),
            1);
        try
        {
            using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
            var status = await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            if (status is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
            {
                return true;
            }

            if (status == AssetCommitStatus.Conflict)
            {
                // The id follows from the grant, so a row with this id is this grant, queued before (e.g. with another
                // time stamp in its payload). The queue keeps the original payload; nothing is queued twice.
                logger.LogWarning("Event reward {Reward} ({Kind}) was queued before; the original payload is kept.", rewardId, kind);
                return true;
            }

            logger.LogWarning("Event reward {Reward} ({Kind}) wasn't queued: {Status}.", rewardId, kind, status);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Event reward {Reward} ({Kind}) couldn't be queued in the database.", rewardId, kind);
        }

        return false;
    }

    /// <summary>Finds the account id of a login, for a reward of a player who isn't online.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="loginName">The login.</param>
    /// <returns>The id, or <see cref="Guid.Empty"/>.</returns>
    public static async ValueTask<Guid> AccountIdOfAsync(IGameContext gameContext, string loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return Guid.Empty;
        }

        try
        {
            using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
            return await context.GetAccountIdByLoginNameAsync(loginName).ConfigureAwait(false) ?? Guid.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            gameContext.LoggerFactory.CreateLogger(typeof(EventRewardLedger)).LogWarning(ex, "The account of {Login} couldn't be read.", loginName);
            return Guid.Empty;
        }
    }

    /// <summary>
    /// Gives the waiting rewards of <paramref name="kind"/> of the player's character which fit, each saved with its
    /// "delivered" mark in one transaction. A reward which doesn't fit, or whose save doesn't go through, leaves the bag
    /// again and keeps waiting.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">The kind of the waiting rows.</param>
    /// <param name="give">Gives one reward (its payload) to the bag; <c>false</c> if it doesn't fit.</param>
    /// <returns>The payloads of the delivered rewards, with their ids.</returns>
    public static async ValueTask<IReadOnlyList<(Guid Id, string Payload)>> DeliverPendingAsync(Player player, string kind, Func<string, ValueTask<bool>> give)
    {
        if (player.Account is not { } account || player.SelectedCharacter is null || player.Inventory is null)
        {
            return [];
        }

        var accountId = account.GetId();
        if (accountId == Guid.Empty)
        {
            return [];
        }

        return await player.RunPersistenceExclusiveAsync(() => DeliverLockedAsync(player, accountId, kind, give)).ConfigureAwait(false);
    }

    private static async ValueTask<IReadOnlyList<(Guid Id, string Payload)>> DeliverLockedAsync(Player player, Guid accountId, string kind, Func<string, ValueTask<bool>> give)
    {
        var delivered = new List<(Guid Id, string Payload)>();
        if (AssetOperationCommitter.IsUncertain(accountId))
        {
            return delivered;
        }

        var key = KeyOf(player.SelectedCharacter!.Name);
        var waiting = (await player.PersistenceContext.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false))
            .Where(row => row.Kind == kind && (row.PendingKey is null || row.PendingKey.Length == 0 || row.PendingKey == key))
            .ToList();
        foreach (var row in waiting)
        {
            if (row.Detail is not { } payload)
            {
                continue;
            }

            var itemsBefore = player.Inventory!.Items.ToHashSet();
            var moneyBefore = player.Money;
            if (!await give(payload).ConfigureAwait(false))
            {
                continue;
            }

            // The delivery of a row always has the same id: a delivery whose answer was lost is found by its receipt.
            var deliveryPayload = $"{kind}-delivery|{row.Id:N}";
            var request = new AssetOperationRequest(
                IdOf(deliveryPayload),
                accountId,
                kind + "-delivery",
                AssetOperationCommitter.PayloadHash(deliveryPayload),
                "game",
                deliveryPayload,
                [],
                DeliveredOperationId: row.Id,
                DeliveredCount: 1);
            var status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            if (status is null)
            {
                // The outcome is unknown: the account's asset operations wait until it is known.
                return delivered;
            }

            if (status == AssetCommitStatus.Committed)
            {
                delivered.Add((row.Id, payload));
                continue;
            }

            // Not written (e.g. the save failed, or another server delivered it first): the reward leaves the bag again.
            foreach (var item in player.Inventory.Items.Where(i => !itemsBefore.Contains(i)).ToList())
            {
                await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<Views.Inventory.IItemRemovedPlugIn>(p => p.RemoveItemAsync(item.ItemSlot)).ConfigureAwait(false);
            }

            if (player.Money > moneyBefore)
            {
                player.TryRemoveMoney(player.Money - moneyBefore);
                await player.InvokeViewPlugInAsync<Views.Inventory.IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            }

            player.Logger.LogWarning("Event reward {Reward} ({Kind}) of {Player}: the delivery wasn't saved ({Status}); it keeps waiting.", row.Id, kind, player.Name, status);
        }

        return delivered;
    }

    private static Guid IdOf(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
}
