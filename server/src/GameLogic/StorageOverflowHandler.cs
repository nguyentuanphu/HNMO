// <copyright file="StorageOverflowHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Handles storage load overflows non-destructively so characters never get blocked from entering the world,
/// vault opening never fails, and merchant NPCs never break map loading.
/// </summary>
internal static class StorageOverflowHandler
{
    /// <summary>Gets or sets the realm resolver (defaults to <see cref="HnmoSeasonInstance.Current"/>; overridable in tests).</summary>
    internal static Func<string> CurrentRealm { get; set; } = () => HnmoSeasonInstance.Current;

    /// <summary>
    /// Resolves any overflow items from <paramref name="inventory"/> or <paramref name="shopStorage"/>
    /// by moving them to free inventory slots, then to <see cref="Account.Vault"/>, and finally to
    /// <see cref="StorageOverflowRecoveryStore"/> if the vault is also full.
    /// </summary>
    /// <param name="player">The player entering the world.</param>
    /// <param name="inventory">The loaded inventory storage.</param>
    /// <param name="shopStorage">The loaded personal store storage.</param>
    /// <param name="recoveryBackend">Optional durable row backend for tests.</param>
    /// <returns>The task.</returns>
    public static async ValueTask HandleCharacterStorageOverflowAsync(
        Player player,
        IInventoryStorage inventory,
        IShopStorage shopStorage,
        IHnmoPlayerStateRowBackend? recoveryBackend = null)
    {
        var overflowEntries = new List<(Item Item, string SourceStorage)>();
        var relocatedShopItems = new List<(Storage TargetStorage, Item Item, byte OriginalSlot)>();

        if (shopStorage is ShopStorage concreteShop && concreteShop.OverflowItems.Count > 0)
        {
            foreach (var item in concreteShop.OverflowItems)
            {
                var originalSlot = item.ItemSlot;
                if (inventory is Storage invStorage && invStorage.TryPlaceExistingItemInAnyFreeSlot(item))
                {
                    relocatedShopItems.Add((invStorage, item, originalSlot));
                    continue;
                }

                overflowEntries.Add((item, "PersonalShop"));
            }
        }

        if (inventory is InventoryStorage concreteInventory && concreteInventory.OverflowItems.Count > 0)
        {
            foreach (var item in concreteInventory.OverflowItems)
            {
                overflowEntries.Add((item, "Inventory"));
            }
        }

        var character = player.SelectedCharacter;
        var account = player.Account;
        var accountLogin = account?.LoginName ?? string.Empty;
        var characterName = character?.Name ?? string.Empty;
        var realm = CurrentRealm();
        var backend = ResolveBackend(recoveryBackend);

        if (overflowEntries.Count == 0)
        {
            if (relocatedShopItems.Count > 0)
            {
                var shopRelocationSaved = await TrySaveOwnContextAsync(player, "relocating personal shop overflow into inventory").ConfigureAwait(false);
                if (!shopRelocationSaved)
                {
                    await RevertRelocatedShopItemsAsync(character, relocatedShopItems).ConfigureAwait(false);
                }
            }

            await TryRestoreFromRecoveryAsync(player, inventory, accountLogin, characterName, "Inventory", backend, recoveryBackend is not null).ConfigureAwait(false);
            await TryRestoreFromRecoveryAsync(player, inventory, accountLogin, characterName, "PersonalShop", backend, recoveryBackend is not null).ConfigureAwait(false);
            return;
        }

        var originalSlots = new Dictionary<Item, byte>(ReferenceEqualityComparer.Instance);
        foreach (var entry in overflowEntries)
        {
            originalSlots.TryAdd(entry.Item, entry.Item.ItemSlot);
        }

        var movedToVault = new List<(Item Item, string SourceStorage)>();
        var movedToRecovery = new List<(Item Item, string SourceStorage)>();

        Storage? vaultStorage = null;
        if (account is not null && player.PersistenceContext is not null)
        {
            account.Vault ??= player.PersistenceContext.CreateNew<ItemStorage>();
            if (account.Vault is { } vault)
            {
                var warehouseSize = account.IsVaultExtended
                    ? InventoryConstants.WarehouseSize * 2
                    : InventoryConstants.WarehouseSize;
                vaultStorage = new Storage(warehouseSize, vault, throwOnOverflow: false);
            }
        }

        foreach (var entry in overflowEntries)
        {
            var item = entry.Item;
            RemoveExactItem(character?.Inventory?.Items, item);

            if (vaultStorage is not null && await vaultStorage.AddItemAsync(item).ConfigureAwait(false))
            {
                movedToVault.Add(entry);
            }
            else
            {
                movedToRecovery.Add(entry);
            }
        }

        var useTransactionalFeatureWrites = recoveryBackend is null
            && player.PersistenceContext is { SupportsTransactionalFeatureStateWrites: true };

        var writtenRecoveryIds = new List<(string SourceStorage, List<Guid> Ids)>();
        var transactionalUpserts = new List<HnmoFeatureRow>();
        var recoveryWriteFailed = false;

        if (movedToRecovery.Count > 0)
        {
            foreach (var group in movedToRecovery.GroupBy(e => e.SourceStorage, StringComparer.Ordinal))
            {
                var snapshots = group.Select(e => ToSnapshot(e.Item, e.SourceStorage)).ToList();
                try
                {
                    if (useTransactionalFeatureWrites)
                    {
                        var (row, _) = StorageOverflowRecoveryStore.BuildAppendRow(backend, accountLogin, characterName, group.Key, snapshots);
                        transactionalUpserts.Add(row);
                    }
                    else
                    {
                        StorageOverflowRecoveryStore.SaveOverflowItems(backend, accountLogin, characterName, group.Key, snapshots);
                        writtenRecoveryIds.Add((group.Key, snapshots.Select(s => s.ItemId).ToList()));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    recoveryWriteFailed = true;
                    player.Logger.LogWarning(
                        ex,
                        "Failed to persist recovery overflow items for account {Account}, character {Character} in realm {Realm}; restoring in-memory storage.",
                        accountLogin,
                        characterName,
                        realm);
                    break;
                }
            }
        }

        var saved = false;
        if (!recoveryWriteFailed)
        {
            saved = useTransactionalFeatureWrites && transactionalUpserts.Count > 0
                ? await TrySaveOwnContextWithFeatureStatesAsync(player, transactionalUpserts, [], "moving storage overflow items").ConfigureAwait(false)
                : await TrySaveOwnContextAsync(player, "moving storage overflow items").ConfigureAwait(false);
        }

        if (!saved)
        {
            foreach (var (sourceStorage, ids) in writtenRecoveryIds)
            {
                TryRemoveOverflowItemsSafe(backend, accountLogin, characterName, sourceStorage, ids, player.Logger);
            }

            await RevertRelocatedShopItemsAsync(character, relocatedShopItems).ConfigureAwait(false);

            if (vaultStorage is not null)
            {
                foreach (var entry in movedToVault)
                {
                    await vaultStorage.RemoveItemAsync(entry.Item).ConfigureAwait(false);
                    entry.Item.ItemSlot = originalSlots[entry.Item];
                    AddExactItemIfMissing(character?.Inventory?.Items, entry.Item);
                }
            }

            foreach (var entry in movedToRecovery)
            {
                entry.Item.ItemSlot = originalSlots[entry.Item];
                AddExactItemIfMissing(character?.Inventory?.Items, entry.Item);
            }

            player.Logger.LogWarning(
                "Storage overflow persistence was not committed for account {Account}, character {Character} in realm {Realm}; restored in-memory items and rolled back recovery entries.",
                accountLogin,
                characterName,
                realm);
            return;
        }

        if (movedToVault.Count > 0)
        {
            var summary = FormatItemSummary(movedToVault.Select(e => e.Item));
            player.Logger.LogWarning(
                "Storage overflow on world entry for account {Account}, character {Character} in realm {Realm}: moved {Count} item(s) to AccountVault. Items: {Items}",
                accountLogin,
                characterName,
                realm,
                movedToVault.Count,
                summary);

            TryRecordNoticeSafe(
                new StorageOverflowNotice(
                    Guid.NewGuid(),
                    DateTime.UtcNow,
                    realm,
                    accountLogin,
                    characterName,
                    string.Join("+", movedToVault.Select(e => e.SourceStorage).Distinct(StringComparer.Ordinal)),
                    "AccountVault",
                    movedToVault.Count,
                    summary,
                    RequiresManualRecovery: false),
                player.Logger);
        }

        if (movedToRecovery.Count > 0)
        {
            var summary = FormatItemSummary(movedToRecovery.Select(e => e.Item));
            player.Logger.LogWarning(
                "Storage overflow on world entry for account {Account}, character {Character} in realm {Realm}: vault was full, moved {Count} item(s) to OverflowRecovery. Items: {Items}",
                accountLogin,
                characterName,
                realm,
                movedToRecovery.Count,
                summary);

            TryRecordNoticeSafe(
                new StorageOverflowNotice(
                    Guid.NewGuid(),
                    DateTime.UtcNow,
                    realm,
                    accountLogin,
                    characterName,
                    string.Join("+", movedToRecovery.Select(e => e.SourceStorage).Distinct(StringComparer.Ordinal)),
                    "OverflowRecovery",
                    movedToRecovery.Count,
                    summary,
                    RequiresManualRecovery: true),
                player.Logger);
        }

        await NotifyPlayerAsync(player, movedToVault.Count, movedToRecovery.Count).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves any overflow items from an account vault load by moving them to <see cref="StorageOverflowRecoveryStore"/>
    /// so opening the vault or switching vault pages never throws.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="vaultStorage">The loaded vault storage.</param>
    /// <param name="recoveryBackend">Optional durable row backend for tests.</param>
    /// <returns>The task.</returns>
    public static async ValueTask HandleVaultOverflowAsync(
        Player player,
        Storage vaultStorage,
        IHnmoPlayerStateRowBackend? recoveryBackend = null)
    {
        var accountLogin = player.Account?.LoginName ?? string.Empty;
        var characterName = player.SelectedCharacter?.Name ?? string.Empty;
        var realm = CurrentRealm();
        var backend = ResolveBackend(recoveryBackend);

        if (vaultStorage.OverflowItems.Count == 0)
        {
            await TryRestoreVaultFromRecoveryAsync(player, vaultStorage, accountLogin, backend, recoveryBackend is not null).ConfigureAwait(false);
            return;
        }

        var overflow = vaultStorage.OverflowItems.ToList();
        var originalSlots = new Dictionary<Item, byte>(ReferenceEqualityComparer.Instance);
        foreach (var item in overflow)
        {
            originalSlots.TryAdd(item, item.ItemSlot);
            RemoveExactItem(vaultStorage.ItemStorage.Items, item);
        }

        var snapshots = overflow.Select(i => ToSnapshot(i, "Vault")).ToList();
        var snapshotIds = snapshots.Select(s => s.ItemId).ToList();
        var useTransactionalFeatureWrites = recoveryBackend is null
            && player.PersistenceContext is { SupportsTransactionalFeatureStateWrites: true };

        HnmoFeatureRow? transactionalUpsert = null;
        var recoveryWriteFailed = false;
        try
        {
            if (useTransactionalFeatureWrites)
            {
                (transactionalUpsert, _) = StorageOverflowRecoveryStore.BuildAppendRow(backend, accountLogin, string.Empty, "Vault", snapshots);
            }
            else
            {
                StorageOverflowRecoveryStore.SaveOverflowItems(backend, accountLogin, string.Empty, "Vault", snapshots);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            recoveryWriteFailed = true;
            player.Logger.LogWarning(
                ex,
                "Failed to persist vault recovery overflow items for account {Account} in realm {Realm}; restoring in-memory vault.",
                accountLogin,
                realm);
        }

        var saved = false;
        if (!recoveryWriteFailed)
        {
            saved = useTransactionalFeatureWrites && transactionalUpsert is not null
                ? await TrySaveOwnContextWithFeatureStatesAsync(player, [transactionalUpsert], [], "moving vault overflow items").ConfigureAwait(false)
                : await TrySaveOwnContextAsync(player, "moving vault overflow items").ConfigureAwait(false);
        }

        if (!saved)
        {
            if (!recoveryWriteFailed && !useTransactionalFeatureWrites)
            {
                TryRemoveOverflowItemsSafe(backend, accountLogin, string.Empty, "Vault", snapshotIds, player.Logger);
            }

            foreach (var item in overflow)
            {
                item.ItemSlot = originalSlots[item];
                AddExactItemIfMissing(vaultStorage.ItemStorage.Items, item);
            }

            player.Logger.LogWarning(
                "Vault overflow persistence was not committed for account {Account} in realm {Realm}; restored in-memory vault items and rolled back recovery entries.",
                accountLogin,
                realm);
            return;
        }

        var summary = FormatItemSummary(overflow);
        player.Logger.LogWarning(
            "Vault overflow on load for account {Account} (character {Character}) in realm {Realm}: moved {Count} item(s) to OverflowRecovery. Items: {Items}",
            accountLogin,
            characterName,
            realm,
            overflow.Count,
            summary);

        TryRecordNoticeSafe(
            new StorageOverflowNotice(
                Guid.NewGuid(),
                DateTime.UtcNow,
                realm,
                accountLogin,
                characterName,
                "Vault",
                "OverflowRecovery",
                overflow.Count,
                summary,
                RequiresManualRecovery: true),
            player.Logger);

        await NotifyPlayerAsync(player, movedToVaultCount: 0, movedToRecoveryCount: overflow.Count).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs and records an admin-visible notice when a merchant NPC store has items that no longer fit in the NPC grid.
    /// </summary>
    /// <param name="stats">The merchant monster definition.</param>
    /// <param name="map">The map where the merchant is spawning.</param>
    /// <param name="merchantStorage">The loaded merchant storage.</param>
    /// <param name="logger">Optional logger.</param>
    public static void HandleMerchantOverflow(
        MonsterDefinition stats,
        GameMap map,
        Storage merchantStorage,
        ILogger? logger = null)
    {
        if (merchantStorage.OverflowItems.Count == 0)
        {
            return;
        }

        var realm = CurrentRealm();
        var mapName = map.Definition.Name.ValueInNeutralLanguage;
        if (string.IsNullOrWhiteSpace(mapName))
        {
            mapName = $"Map#{map.Definition.Number}";
        }

        var npcDesignation = stats.Designation.ValueInNeutralLanguage;
        var npcName = !string.IsNullOrWhiteSpace(npcDesignation)
            ? npcDesignation
            : $"NPC#{stats.Number}";
        var summary = FormatItemSummary(merchantStorage.OverflowItems);

        logger?.LogWarning(
            "Merchant store overflow for {Npc} (number {Number}) on map {Map} in realm {Realm}: {Count} item(s) do not fit and were skipped from the shop grid. Items: {Items}",
            npcName,
            stats.Number,
            mapName,
            realm,
            merchantStorage.OverflowItems.Count,
            summary);

        TryRecordNoticeSafe(
            new StorageOverflowNotice(
                Guid.NewGuid(),
                DateTime.UtcNow,
                realm,
                mapName,
                npcName,
                "MerchantStore",
                "SkippedFromNpcGrid",
                merchantStorage.OverflowItems.Count,
                summary,
                RequiresManualRecovery: true),
            logger);
    }

    private static async ValueTask RevertRelocatedShopItemsAsync(
        Character? character,
        List<(Storage TargetStorage, Item Item, byte OriginalSlot)> relocatedShopItems)
    {
        foreach (var (targetStorage, relocatedItem, originalSlot) in relocatedShopItems)
        {
            await targetStorage.RemoveItemAsync(relocatedItem).ConfigureAwait(false);
            relocatedItem.ItemSlot = originalSlot;
            AddExactItemIfMissing(character?.Inventory?.Items, relocatedItem);
        }
    }

    private static async ValueTask TryRestoreFromRecoveryAsync(
        Player player,
        IInventoryStorage inventory,
        string accountLogin,
        string characterName,
        string sourceStorage,
        IHnmoPlayerStateRowBackend? backend,
        bool explicitBackend)
    {
        if (player.PersistenceContext is null || string.IsNullOrWhiteSpace(accountLogin))
        {
            return;
        }

        IReadOnlyList<StorageOverflowItemSnapshot> saved;
        try
        {
            saved = StorageOverflowRecoveryStore.LoadOverflowItems(backend, accountLogin, characterName, sourceStorage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Failed to load {SourceStorage} overflow recovery items for account {Account}, character {Character}.", sourceStorage, accountLogin, characterName);
            return;
        }

        if (saved.Count == 0)
        {
            return;
        }

        var restored = new List<(Item Item, Guid SnapshotId)>();
        var staleDuplicateIds = new List<Guid>();
        foreach (var snap in saved)
        {
            if (IsAlreadyPresentInPlayerStorages(player, snap))
            {
                staleDuplicateIds.Add(snap.ItemId);
                continue;
            }

            var item = TryMaterializeItem(player, snap);
            if (item is null)
            {
                continue;
            }

            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                restored.Add((item, snap.ItemId));
            }
            else
            {
                player.PersistenceContext.Detach(item);
            }
        }

        if (restored.Count == 0 && staleDuplicateIds.Count == 0)
        {
            return;
        }

        var idsToRemove = restored.Select(r => r.SnapshotId).Concat(staleDuplicateIds).ToList();
        var useTransactionalFeatureWrites = !explicitBackend
            && player.PersistenceContext is { SupportsTransactionalFeatureStateWrites: true };

        var committed = false;
        if (useTransactionalFeatureWrites)
        {
            try
            {
                var (upsert, delete) = StorageOverflowRecoveryStore.BuildRemoveMutation(backend, accountLogin, characterName, sourceStorage, idsToRemove);
                var upserts = upsert is not null ? new[] { upsert } : Array.Empty<HnmoFeatureRow>();
                var deletes = delete.HasValue ? new[] { delete.Value } : Array.Empty<(string, string)>();
                committed = await TrySaveOwnContextWithFeatureStatesAsync(player, upserts, deletes, $"restoring {sourceStorage} overflow items").ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                player.Logger.LogWarning(
                    ex,
                    "Failed to build or commit transactional {SourceStorage} recovery removal for account {Account}, character {Character}.",
                    sourceStorage,
                    accountLogin,
                    characterName);
                committed = false;
            }
        }
        else
        {
            committed = restored.Count == 0
                || await TrySaveOwnContextAsync(player, $"restoring {sourceStorage} overflow items").ConfigureAwait(false);
        }

        if (!committed)
        {
            foreach (var (item, _) in restored)
            {
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                player.PersistenceContext.Detach(item);
            }

            return;
        }

        if (!useTransactionalFeatureWrites)
        {
            TryRemoveOverflowItemsSafe(backend, accountLogin, characterName, sourceStorage, idsToRemove, player.Logger);
        }

        try
        {
            if (StorageOverflowRecoveryStore.LoadOverflowItems(backend, accountLogin, characterName, sourceStorage).Count == 0)
            {
                StorageOverflowNoticeStore.Resolve(accountLogin, characterName, sourceStorage);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Failed to verify remaining {SourceStorage} recovery items for account {Account}, character {Character}.", sourceStorage, accountLogin, characterName);
        }

        if (restored.Count > 0)
        {
            player.Logger.LogInformation(
                "Recovered {Count} previously overflowed {SourceStorage} item(s) into inventory for account {Account}, character {Character}.",
                restored.Count,
                sourceStorage,
                accountLogin,
                characterName);
        }
    }

    private static async ValueTask TryRestoreVaultFromRecoveryAsync(
        Player player,
        Storage vaultStorage,
        string accountLogin,
        IHnmoPlayerStateRowBackend? backend,
        bool explicitBackend)
    {
        if (player.PersistenceContext is null || string.IsNullOrWhiteSpace(accountLogin))
        {
            return;
        }

        IReadOnlyList<StorageOverflowItemSnapshot> saved;
        try
        {
            saved = StorageOverflowRecoveryStore.LoadOverflowItems(backend, accountLogin, string.Empty, "Vault");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Failed to load vault overflow recovery items for account {Account}.", accountLogin);
            return;
        }

        if (saved.Count == 0)
        {
            return;
        }

        var restored = new List<(Item Item, Guid SnapshotId)>();
        var staleDuplicateIds = new List<Guid>();
        foreach (var snap in saved)
        {
            if (IsAlreadyPresentInPlayerStorages(player, snap))
            {
                staleDuplicateIds.Add(snap.ItemId);
                continue;
            }

            var item = TryMaterializeItem(player, snap);
            if (item is null)
            {
                continue;
            }

            if (await vaultStorage.AddItemAsync(item).ConfigureAwait(false))
            {
                restored.Add((item, snap.ItemId));
            }
            else
            {
                player.PersistenceContext.Detach(item);
            }
        }

        if (restored.Count == 0 && staleDuplicateIds.Count == 0)
        {
            return;
        }

        var idsToRemove = restored.Select(r => r.SnapshotId).Concat(staleDuplicateIds).ToList();
        var useTransactionalFeatureWrites = !explicitBackend
            && player.PersistenceContext is { SupportsTransactionalFeatureStateWrites: true };

        var committed = false;
        if (useTransactionalFeatureWrites)
        {
            try
            {
                var (upsert, delete) = StorageOverflowRecoveryStore.BuildRemoveMutation(backend, accountLogin, string.Empty, "Vault", idsToRemove);
                var upserts = upsert is not null ? new[] { upsert } : Array.Empty<HnmoFeatureRow>();
                var deletes = delete.HasValue ? new[] { delete.Value } : Array.Empty<(string, string)>();
                committed = await TrySaveOwnContextWithFeatureStatesAsync(player, upserts, deletes, "restoring vault overflow items").ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                player.Logger.LogWarning(
                    ex,
                    "Failed to build or commit transactional vault recovery removal for account {Account}.",
                    accountLogin);
                committed = false;
            }
        }
        else
        {
            committed = restored.Count == 0
                || await TrySaveOwnContextAsync(player, "restoring vault overflow items").ConfigureAwait(false);
        }

        if (!committed)
        {
            foreach (var (item, _) in restored)
            {
                await vaultStorage.RemoveItemAsync(item).ConfigureAwait(false);
                player.PersistenceContext.Detach(item);
            }

            return;
        }

        if (!useTransactionalFeatureWrites)
        {
            TryRemoveOverflowItemsSafe(backend, accountLogin, string.Empty, "Vault", idsToRemove, player.Logger);
        }

        try
        {
            if (StorageOverflowRecoveryStore.LoadOverflowItems(backend, accountLogin, string.Empty, "Vault").Count == 0)
            {
                StorageOverflowNoticeStore.Resolve(accountLogin, string.Empty, "Vault");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Failed to verify remaining vault recovery items for account {Account}.", accountLogin);
        }

        if (restored.Count > 0)
        {
            player.Logger.LogInformation(
                "Recovered {Count} previously overflowed vault item(s) into AccountVault for account {Account}.",
                restored.Count,
                accountLogin);
        }
    }

    private static bool IsAlreadyPresentInPlayerStorages(Player player, StorageOverflowItemSnapshot snap)
    {
        bool Matches(Item item) =>
            (snap.ItemId != Guid.Empty && item.GetId() == snap.ItemId)
            || (snap.Serial is { } serial && serial != Guid.Empty && item.Serial == serial);

        if (player.SelectedCharacter?.Inventory?.Items is { } invItems && invItems.Any(Matches))
        {
            return true;
        }

        if (player.Account?.Vault?.Items is { } vaultItems && vaultItems.Any(Matches))
        {
            return true;
        }

        if (player.Vault?.ItemStorage.Items is { } openVaultItems && openVaultItems.Any(Matches))
        {
            return true;
        }

        return false;
    }

    private static async ValueTask<bool> TrySaveOwnContextAsync(Player player, string operation)
    {
        if (player.PersistenceContext is null)
        {
            return false;
        }

        try
        {
            return await player.SaveOwnContextAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Failed to save player context while {Operation} for account {Account}.", operation, player.Account?.LoginName);
            return false;
        }
    }

    private static async ValueTask<bool> TrySaveOwnContextWithFeatureStatesAsync(
        Player player,
        IReadOnlyList<HnmoFeatureRow> upserts,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        string operation)
    {
        if (player.PersistenceContext is null)
        {
            return false;
        }

        try
        {
            return await player.SaveOwnContextAsync(upserts, deletes).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Failed to commit transactional context while {Operation} for account {Account}.", operation, player.Account?.LoginName);
            return false;
        }
    }

    private static void TryRemoveOverflowItemsSafe(
        IHnmoPlayerStateRowBackend? backend,
        string accountLogin,
        string characterName,
        string sourceStorage,
        IReadOnlyCollection<Guid> ids,
        ILogger logger)
    {
        try
        {
            StorageOverflowRecoveryStore.RemoveOverflowItems(backend, accountLogin, characterName, sourceStorage, ids);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to remove overflow recovery items for account {Account}, character {Character}, storage {SourceStorage}.", accountLogin, characterName, sourceStorage);
        }
    }

    private static void TryRecordNoticeSafe(StorageOverflowNotice notice, ILogger? logger)
    {
        try
        {
            StorageOverflowNoticeStore.Record(notice);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Failed to record storage overflow notice for {Account}/{Character}.", notice.AccountLogin, notice.CharacterName);
        }
    }

    private static Item? TryMaterializeItem(Player player, StorageOverflowItemSnapshot snap)
    {
        var config = player.GameContext.Configuration;
        var def = config.Items.FirstOrDefault(d => d.Group == snap.Group && d.Number == snap.Number);
        if (def is null)
        {
            return null;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Level = snap.Level;
        item.Durability = snap.Durability;
        item.HasSkill = snap.HasSkill;
        item.SocketCount = snap.SocketCount;
        item.Serial = snap.Serial;
        item.PetExperience = snap.PetExperience;
        item.ExpiresAtUtc = snap.ExpiresAtUtc is { } end ? TimedEffectPersistence.AsUtc(end) : null;
        item.PentagramElement = snap.PentagramElement;
        item.PentagramErrtels = snap.PentagramErrtels;
        item.StorePrice = snap.StorePrice;
        item.StorePriceCoinType = snap.StorePriceCoinTypeValue.HasValue
            ? (CashShopCoinType)snap.StorePriceCoinTypeValue.Value
            : null;
        if (snap.StorePriceItemGroup.HasValue && snap.StorePriceItemNumber.HasValue)
        {
            item.StorePriceItemDefinition = config.Items.FirstOrDefault(
                d => d.Group == snap.StorePriceItemGroup.Value && d.Number == snap.StorePriceItemNumber.Value);
        }

        var allOptions = config.ItemOptions.SelectMany(o => o.PossibleOptions).ToList();
        foreach (var opt in snap.Options)
        {
            var optionDef = allOptions.FirstOrDefault(o =>
                (opt.OptionId != Guid.Empty && o.GetId() == opt.OptionId)
                || (o.Number == opt.SubOptionNumber && opt.OptionTypeId != Guid.Empty && o.OptionType?.GetId() == opt.OptionTypeId));
            if (optionDef is null)
            {
                continue;
            }

            var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = optionDef;
            link.Level = opt.Level;
            link.Index = opt.Index;
            item.ItemOptions.Add(link);
        }

        if (snap.ItemSetGroups.Count > 0)
        {
            var allSetItems = config.ItemSetGroups.SelectMany(g => g.Items).ToList();
            foreach (var setSnap in snap.ItemSetGroups)
            {
                var setItem = allSetItems.FirstOrDefault(s =>
                    (setSnap.SetGroupId != Guid.Empty && s.GetId() == setSnap.SetGroupId)
                    || (s.ItemDefinition == def && string.Equals(s.ItemSetGroup?.Name, setSnap.ItemSetGroupName, StringComparison.Ordinal)));
                if (setItem is not null)
                {
                    item.ItemSetGroups.Add(setItem);
                }
            }
        }

        return item;
    }

    private static StorageOverflowItemSnapshot ToSnapshot(Item item, string sourceStorage)
    {
        var options = (item.ItemOptions ?? [])
            .Where(l => l.ItemOption is not null)
            .Select(l =>
            {
                var option = l.ItemOption!;
                return new StorageOverflowOptionSnapshot(
                    option.GetId(),
                    option.OptionType?.GetId() ?? Guid.Empty,
                    option.Number,
                    l.Level,
                    l.Index);
            })
            .ToList();

        var setGroups = (item.ItemSetGroups ?? [])
            .Select(s => new StorageOverflowSetGroupSnapshot(
                s.GetId(),
                s.ItemSetGroup?.Name,
                s.AncientSetDiscriminator))
            .ToList();

        return new StorageOverflowItemSnapshot(
            item.GetId() is var id && id != Guid.Empty ? id : Guid.NewGuid(),
            item.Definition?.Group ?? 0,
            item.Definition?.Number ?? 0,
            item.Level,
            item.Durability,
            item.HasSkill,
            item.SocketCount,
            item.Serial,
            item.PetExperience,
            item.PentagramElement,
            item.PentagramErrtels,
            item.StorePrice,
            item.StorePriceCoinType.HasValue ? (int)item.StorePriceCoinType.Value : null,
            item.StorePriceItemDefinition?.Group,
            item.StorePriceItemDefinition?.Number,
            options,
            setGroups,
            sourceStorage,
            item.ItemSlot,
            DateTime.UtcNow,
            item.GetExpiryUtc());
    }

    private static string FormatItemSummary(IEnumerable<Item> items)
    {
        return string.Join(
            ", ",
            items.Select(i => $"{i.Definition?.Name.ValueInNeutralLanguage ?? "Unknown"}(Slot:{i.ItemSlot},+{i.Level})"));
    }

    private static async ValueTask NotifyPlayerAsync(Player player, int movedToVaultCount, int movedToRecoveryCount)
    {
        var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        if (movedToVaultCount > 0)
        {
            var msg = isVi
                ? $"{movedToVaultCount} vật phẩm không vừa túi đồ đã được chuyển an toàn vào Rương đồ."
                : $"{movedToVaultCount} item(s) no longer fit in your inventory and were moved safely to your Vault.";
            await player.ShowBlueMessageAsync(msg).ConfigureAwait(false);
        }

        if (movedToRecoveryCount > 0)
        {
            var msg = isVi
                ? $"{movedToRecoveryCount} vật phẩm tràn kho đã được lưu an toàn vào kho khôi phục. Hãy dọn chỗ trống và đăng nhập lại hoặc liên hệ Admin."
                : $"{movedToRecoveryCount} overflow item(s) were moved to safe recovery storage. Free space and relog, or contact an admin.";
            await player.ShowBlueMessageAsync(msg).ConfigureAwait(false);
        }
    }

    private static void AddExactItemIfMissing(ICollection<Item>? items, Item target)
    {
        if (items is null)
        {
            return;
        }

        foreach (var existing in items)
        {
            if (ReferenceEquals(existing, target))
            {
                return;
            }
        }

        items.Add(target);
    }

    private static void RemoveExactItem(ICollection<Item>? items, Item target)
    {
        if (items is null)
        {
            return;
        }

        if (items is IList<Item> list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                {
                    list.RemoveAt(i);
                    return;
                }
            }
        }

        items.Remove(target);
    }

    private static IHnmoPlayerStateRowBackend? ResolveBackend(IHnmoPlayerStateRowBackend? explicitBackend)
    {
        if (explicitBackend is not null)
        {
            return explicitBackend;
        }

        if (!HnmoPlayerStateRowStoreRegistry.HasPostgresFactory)
        {
            return null;
        }

        return HnmoPlayerStateRowStoreRegistry.GetBackend(
            System.IO.Path.Combine(AppContext.BaseDirectory, "save", PlugIns.HnmoStateStore.StateFileName));
    }
}
