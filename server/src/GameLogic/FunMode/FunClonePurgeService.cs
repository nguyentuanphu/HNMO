// <copyright file="FunClonePurgeService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.FunMode;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Result of the Admin Panel 1-click <c>Purge all Fun-Clone items</c> action.
/// </summary>
/// <param name="Succeeded">Whether the purge executed.</param>
/// <param name="PurgedCount">Exact count of <c>[Fun/Clone]</c> items removed.</param>
/// <param name="ErrorCode">Optional machine-readable error code when <paramref name="Succeeded"/> is <see langword="false"/>.</param>
/// <param name="MessageEn">Localized English status message.</param>
/// <param name="MessageVi">Localized Vietnamese status message.</param>
public sealed record FunClonePurgeResult(
    bool Succeeded,
    int PurgedCount,
    string? ErrorCode,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Executes the <c>Administrator</c>-guarded 1-click purge of all <c>[Fun/Clone]</c> items
/// across inventories, vaults, and active sessions while leaving 100% of normal player items untouched.
/// </summary>
public sealed class FunClonePurgeService
{
    /// <summary>Required confirmation keyword for inline purge confirmation.</summary>
    public const string RequiredConfirmationKeyword = "PURGE";

    private readonly Func<DateTimeOffset> _utcNow;

    /// <summary>
    /// Initializes a new instance of the <see cref="FunClonePurgeService"/> class.
    /// </summary>
    /// <param name="utcNow">Optional UTC clock for deterministic tests.</param>
    public FunClonePurgeService(Func<DateTimeOffset>? utcNow = null)
    {
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Counts how many items across <paramref name="itemContainers"/> carry <c>FunCloneTag</c>
    /// so the Admin Panel confirm modal can preview the affected count before purging.
    /// </summary>
    /// <param name="itemContainers">Inventories, vaults, and active session item collections.</param>
    /// <returns>The count of <c>[Fun/Clone]</c> items.</returns>
    public static int CountFunCloneItems(IEnumerable<IEnumerable<Item>> itemContainers)
    {
        ArgumentNullException.ThrowIfNull(itemContainers);

        var count = 0;
        foreach (var container in itemContainers)
        {
            if (container is null)
            {
                continue;
            }

            foreach (var item in container)
            {
                if (FunCloneTag.IsFunClone(item))
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Atomically removes strictly items carrying <c>FunCloneTag</c> across all provided containers.
    /// Requires <c>Administrator</c> policy and explicit confirmation (<paramref name="confirmed"/> or <c>"PURGE"</c>).
    /// </summary>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="isAdministrator">Whether the actor satisfies the <c>Administrator</c> authorization policy.</param>
    /// <param name="confirmed">Explicit confirmation flag.</param>
    /// <param name="confirmationText">Optional typed confirmation keyword (<c>"PURGE"</c>).</param>
    /// <param name="actorName">Admin actor name for audit logging.</param>
    /// <param name="itemContainers">Mutable inventories, vaults, and active session item lists.</param>
    /// <param name="auditService">Optional <see cref="FunLuckyModeService"/> to record the purge audit entry.</param>
    /// <returns>A <see cref="FunClonePurgeResult"/> with purged count and EN/VI messages.</returns>
    public FunClonePurgeResult PurgeAllFunClones(
        string seasonKey,
        bool isAdministrator,
        bool confirmed,
        string? confirmationText,
        string actorName,
        IEnumerable<ICollection<Item>> itemContainers,
        FunLuckyModeService? auditService = null)
    {
        ArgumentNullException.ThrowIfNull(itemContainers);

        if (!isAdministrator)
        {
            return new FunClonePurgeResult(
                false,
                0,
                "forbidden",
                "Administrator authorization is required to purge Fun-Clone items.",
                "Cần quyền Administrator để xóa toàn bộ vật phẩm Fun-Clone.");
        }

        var isConfirmed = confirmed
            || string.Equals(confirmationText?.Trim(), RequiredConfirmationKeyword, StringComparison.Ordinal);
        if (!isConfirmed)
        {
            return new FunClonePurgeResult(
                false,
                0,
                "confirmation_required",
                "Explicit confirmation is required before purging Fun-Clone items.",
                "Cần xác nhận rõ ràng trước khi xóa vật phẩm Fun-Clone.");
        }

        var purged = 0;
        foreach (var container in itemContainers)
        {
            if (container is null)
            {
                continue;
            }

            var toRemove = container.Where(FunCloneTag.IsFunClone).ToList();
            foreach (var item in toRemove)
            {
                if (container.Remove(item))
                {
                    purged++;
                }
            }
        }

        var actor = string.IsNullOrWhiteSpace(actorName) ? "admin" : actorName.Trim();
        auditService?.RecordAudit(new FunModeAuditEntry(
            "Purge",
            seasonKey?.Trim() ?? string.Empty,
            actor,
            "All [Fun/Clone] items",
            purged,
            null,
            this._utcNow()));

        return new FunClonePurgeResult(
            true,
            purged,
            null,
            $"Purged {purged} [Fun/Clone] item(s).",
            $"Đã xóa {purged} vật phẩm [Vui/Bản sao].");
    }

    /// <summary>
    /// Reserves an offline account via <see cref="ILoginServer.TryReserveAccountAsync"/> before loading and purging
    /// <c>[Fun/Clone]</c> items, skipping if reservation fails and always releasing in <see langword="finally"/>.
    /// </summary>
    /// <param name="accountId">Candidate account ID.</param>
    /// <param name="lookupContext">Lightweight context to resolve login name.</param>
    /// <param name="createAccountContext">Factory for the isolated account mutation context.</param>
    /// <param name="loginServers">Login servers to reserve against.</param>
    /// <param name="onlineLoginNames">Already-known online login names to skip.</param>
    /// <param name="dryRun">When <see langword="true"/>, counts without reserving or mutating.</param>
    /// <returns>Count of purged (or found in dry-run) items and whether the account was skipped due to reservation.</returns>
    public static async Task<(int Count, bool SkippedReserved)> PurgeOfflineAccountWithReservationAsync(
        Guid accountId,
        IPlayerContext lookupContext,
        Func<IPlayerContext> createAccountContext,
        IReadOnlyList<ILoginServer> loginServers,
        IReadOnlySet<string> onlineLoginNames,
        bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(lookupContext);
        ArgumentNullException.ThrowIfNull(createAccountContext);
        ArgumentNullException.ThrowIfNull(loginServers);
        ArgumentNullException.ThrowIfNull(onlineLoginNames);

        var loginName = await lookupContext.GetAccountLoginNameByIdAsync(accountId).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(loginName) || onlineLoginNames.Contains(loginName))
        {
            return (0, false);
        }

        var reservationId = Random.Shared.Next(256, int.MaxValue);
        var reservedServers = new List<ILoginServer>();
        try
        {
            if (!dryRun)
            {
                foreach (var loginServer in loginServers)
                {
                    if (!await loginServer.TryReserveAccountAsync(loginName, reservationId).ConfigureAwait(false))
                    {
                        return (0, true);
                    }

                    reservedServers.Add(loginServer);
                }
            }

            using var accCtx = createAccountContext();
            var acc = await accCtx.GetByIdAsync<Account>(accountId).ConfigureAwait(false);
            if (acc is null)
            {
                return (0, false);
            }

            var offlineContainers = new List<ICollection<Item>>();
            if (acc.Vault?.Items is ICollection<Item> offlineVault)
            {
                offlineContainers.Add(offlineVault);
            }

            foreach (var ch in acc.Characters)
            {
                if (ch.Inventory?.Items is ICollection<Item> offlineInv)
                {
                    offlineContainers.Add(offlineInv);
                }
            }

            if (dryRun)
            {
                return (CountFunCloneItems(offlineContainers), false);
            }

            var removedOffline = 0;
            foreach (var container in offlineContainers)
            {
                var clones = container.Where(FunCloneTag.IsFunClone).ToList();
                foreach (var item in clones)
                {
                    if (container.Remove(item))
                    {
                        await accCtx.DeleteAsync(item).ConfigureAwait(false);
                        removedOffline++;
                    }
                }
            }

            if (removedOffline > 0)
            {
                await accCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            return (removedOffline, false);
        }
        finally
        {
            foreach (var loginServer in reservedServers)
            {
                await loginServer.ReleaseAccountReservationAsync(loginName, reservationId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Counts or purges <c>[Fun/Clone]</c> items for an online player's inventory and account vault
    /// (supporting both open <see cref="Player.Vault"/> and closed <see cref="Account.Vault"/>).
    /// </summary>
    /// <param name="player">The online player (must be called inside <c>RunPersistenceExclusiveAsync</c>).</param>
    /// <param name="dryRun">When <see langword="true"/>, counts without mutating.</param>
    /// <returns>Number of cloned items found or purged.</returns>
    public static async Task<int> PurgeOnlinePlayerAsync(Player player, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(player);
        return await PurgeOnlineStorageAsync(
            player.Inventory?.ItemStorage?.Items,
            player.Vault,
            player.Account?.Vault?.Items,
            player.PersistenceContext,
            item => player.DestroyInventoryItemAsync(item),
            () => player.SaveProgressAsync(),
            dryRun).ConfigureAwait(false);
    }

    /// <summary>
    /// Counts or purges <c>[Fun/Clone]</c> items across online inventory and open or closed account vault.
    /// </summary>
    internal static async Task<int> PurgeOnlineStorageAsync(
        ICollection<Item>? inventoryItems,
        IStorage? openVault,
        ICollection<Item>? closedAccountVaultItems,
        IPlayerContext persistenceContext,
        Func<Item, ValueTask> destroyInventoryItemAsync,
        Func<ValueTask<bool>> saveProgressAsync,
        bool dryRun)
    {
        var invClones = inventoryItems?.Where(FunCloneTag.IsFunClone).ToList() ?? [];
        var vaultItems = openVault?.ItemStorage?.Items ?? closedAccountVaultItems;
        var vaultClones = vaultItems?.Where(FunCloneTag.IsFunClone).ToList() ?? [];

        if (dryRun)
        {
            return invClones.Count + vaultClones.Count;
        }

        var removedHere = 0;
        foreach (var item in invClones)
        {
            await destroyInventoryItemAsync(item).ConfigureAwait(false);
            removedHere++;
        }

        if (openVault is not null)
        {
            foreach (var item in vaultClones)
            {
                await openVault.RemoveItemAsync(item).ConfigureAwait(false);
                await persistenceContext.DeleteAsync(item).ConfigureAwait(false);
                removedHere++;
            }
        }
        else if (closedAccountVaultItems is not null)
        {
            foreach (var item in vaultClones)
            {
                if (closedAccountVaultItems.Remove(item))
                {
                    await persistenceContext.DeleteAsync(item).ConfigureAwait(false);
                    removedHere++;
                }
            }
        }

        if (removedHere > 0)
        {
            await saveProgressAsync().ConfigureAwait(false);
        }

        return removedHere;
    }

    /// <summary>
    /// Counts non-empty closed additional vault pages (<see cref="MultiVaultPlugIn.StorageFeatureKey"/>),
    /// because serialized <see cref="MultiVaultItemSnapshot"/> rows do not retain item serials.
    /// </summary>
    /// <param name="backend">The player-state row backend.</param>
    /// <returns>Number of non-empty closed additional vault pages.</returns>
    public static int CountNonEmptyMultiVaultClosedPages(IHnmoPlayerStateRowBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        return backend.LoadAll(MultiVaultPlugIn.StorageFeatureKey)
            .Count(r => !string.IsNullOrWhiteSpace(r.PayloadJson) && r.PayloadJson.Contains("\"items\":[{", StringComparison.Ordinal));
    }
}
