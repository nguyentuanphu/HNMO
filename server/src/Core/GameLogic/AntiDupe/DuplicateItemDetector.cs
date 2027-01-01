// <copyright file="DuplicateItemDetector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AntiDupe;

using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Periodically scans bags, vaults, closed vault pages, market holdings, and escrow contracts for duplicate items sharing a permanent origin ID,
/// freezes duplicate copies by default, and retains the last known frozen list across load or scan failures.
/// </summary>
public sealed class DuplicateItemDetector
{
    /// <summary>Section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "duplicateItems";

    /// <summary>English notice shown when a player attempts a blocked action on a frozen duplicate item.</summary>
    public const string FrozenMessageEn = "This item is frozen because a duplicate copy was detected. Please contact an administrator.";

    /// <summary>Vietnamese notice shown when a player attempts a blocked action on a frozen duplicate item.</summary>
    public const string FrozenMessageVi = "Vật phẩm này đang bị đóng băng do phát hiện bản sao trùng lặp. Vui lòng liên hệ quản trị viên.";

    private static readonly ConditionalWeakTable<IGameContext, DuplicateItemDetector> ContextDetectors = new();

    private readonly Lock _lock = new();
    private readonly IHnmoStateStore _stateStore;
    private readonly ILogger _logger;
    private DuplicateItemState _lastKnownState = new();
    private FrozenSet<Guid> _frozenSnapshot = FrozenSet<Guid>.Empty;
    private bool _hasLoadedOnce;

    /// <summary>Initializes a new instance of the <see cref="DuplicateItemDetector"/> class.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="options">Optional detector settings.</param>
    /// <param name="logger">Optional logger.</param>
    public DuplicateItemDetector(IHnmoStateStore stateStore, DuplicateItemDetectorOptions? options = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        this._stateStore = stateStore;
        this.Options = options ?? new DuplicateItemDetectorOptions();
        this._logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        _ = this.ReloadState();
    }

    /// <summary>Gets the detector configuration options.</summary>
    public DuplicateItemDetectorOptions Options { get; }

    /// <summary>Gets the last known scan error, if any.</summary>
    public string? LastError
    {
        get
        {
            lock (this._lock)
            {
                return this._lastKnownState.LastError;
            }
        }
    }

    /// <summary>Gets the UTC timestamp of the last completed scan, if any.</summary>
    public DateTime? LastScanUtc
    {
        get
        {
            lock (this._lock)
            {
                return this._lastKnownState.LastScanUtc;
            }
        }
    }

    /// <summary>Binds a <see cref="DuplicateItemDetector"/> to <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="detector">The detector instance.</param>
    public static void ConfigureForContext(IGameContext context, DuplicateItemDetector detector)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(detector);
        ContextDetectors.AddOrUpdate(context, detector);
    }

    /// <summary>Gets the <see cref="DuplicateItemDetector"/> configured for <paramref name="context"/>, if any.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The detector, or <c>null</c> when not configured.</returns>
    public static DuplicateItemDetector? ForContext(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ContextDetectors.TryGetValue(context, out var detector) ? detector : null;
    }

    /// <summary>Checks whether <paramref name="item"/> is frozen by the duplicate detector on <paramref name="player"/>'s game context.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item to check.</param>
    /// <returns><c>true</c> if frozen; otherwise <c>false</c>.</returns>
    public static bool IsItemFrozen(Player player, Item? item)
    {
        ArgumentNullException.ThrowIfNull(player);
        return item?.Serial is { } serial
            && serial != Guid.Empty
            && ForContext(player.GameContext)?.IsFrozen(serial) is true;
    }

    /// <summary>Refuses the action with a localized EN/VI notice when <paramref name="item"/> is a frozen duplicate.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item involved.</param>
    /// <param name="showFailure">Optional failure view callback.</param>
    /// <returns><c>true</c> if the action was refused; otherwise <c>false</c>.</returns>
    public static ValueTask<bool> RefuseIfFrozenAsync(Player player, Item? item, Action? showFailure = null)
    {
        if (!IsItemFrozen(player, item))
        {
            return new(false);
        }

        ActivityLogEmitter.EmitAntiCheatStrike(player, "FrozenDuplicate", item, "Blocked");
        showFailure?.Invoke();
        player.ShowMessage(() => player.GetText(FrozenMessageEn, FrozenMessageVi));
        return new(true);
    }

    /// <summary>Returns whether <paramref name="originId"/> is currently frozen.</summary>
    /// <param name="originId">The permanent item origin ID.</param>
    /// <returns><c>true</c> if frozen and <see cref="DuplicateItemDetectorOptions.FreezeDuplicates"/> is enabled.</returns>
    public bool IsFrozen(Guid originId)
        => this.Options.FreezeDuplicates && originId != Guid.Empty && Volatile.Read(ref this._frozenSnapshot).Contains(originId);

    /// <summary>Returns a snapshot of all currently frozen origin IDs.</summary>
    /// <returns>The frozen origin IDs.</returns>
    public IReadOnlyCollection<Guid> GetFrozenOriginIds()
        => Volatile.Read(ref this._frozenSnapshot);

    /// <summary>Returns snapshots of tracked cases.</summary>
    /// <param name="includeClosed">Whether to include closed cases.</param>
    /// <returns>The case snapshots.</returns>
    public IReadOnlyList<DuplicateItemCase> GetCases(bool includeClosed = false)
    {
        lock (this._lock)
        {
            return this._lastKnownState.Cases.Values
                .Where(c => includeClosed || !c.IsClosed)
                .OrderByDescending(c => c.FoundAtUtc)
                .Select(CloneCase)
                .ToList();
        }
    }

    /// <summary>Returns a snapshot of one tracked case by origin ID, if present.</summary>
    /// <param name="originId">The permanent item origin ID.</param>
    /// <returns>The case snapshot, or <c>null</c>.</returns>
    public DuplicateItemCase? GetCase(Guid originId)
    {
        lock (this._lock)
        {
            return this._lastKnownState.Cases.TryGetValue(originId, out var existing) ? CloneCase(existing) : null;
        }
    }

    /// <summary>
    /// Attempts to load the duplicate/frozen list from <see cref="IHnmoStateStore"/>.
    /// On failure (or unexpected null after a previous load), keeps the last known frozen list intact and logs an error.
    /// </summary>
    /// <returns><c>true</c> if the store read succeeded; otherwise <c>false</c> (last known state preserved).</returns>
    public bool ReloadState()
    {
        try
        {
            var loaded = this._stateStore.Read<DuplicateItemState>(this.Options.FileName, SectionKey);
            lock (this._lock)
            {
                if (loaded is null)
                {
                    if (this._hasLoadedOnce)
                    {
                        this._logger.LogError("Duplicate item state returned null after a previous load; keeping last known frozen list ({Count} item(s)).", this._lastKnownState.FrozenOriginIds.Count);
                        this._lastKnownState.LastError = "State store returned null; kept last known list.";
                        return false;
                    }

                    this._lastKnownState = new DuplicateItemState();
                    Volatile.Write(ref this._frozenSnapshot, FrozenSet<Guid>.Empty);
                    this._hasLoadedOnce = true;
                    return true;
                }

                this._lastKnownState = CloneState(loaded);
                Volatile.Write(ref this._frozenSnapshot, this._lastKnownState.FrozenOriginIds.ToFrozenSet());
                this._hasLoadedOnce = true;
                return true;
            }
        }
#pragma warning disable CA1031 // Never clear frozen duplicate items when loading fails.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            lock (this._lock)
            {
                this._lastKnownState.LastError = ex.Message;
                this._logger.LogError(ex, "Failed to load duplicate item state; keeping last known frozen list ({Count} item(s)).", this._lastKnownState.FrozenOriginIds.Count);
            }

            return false;
        }
    }

    /// <summary>
    /// Scans online player bags, personal stores, temporary storage, open vaults, closed vault pages, market holdings, and escrow contracts.
    /// On any error, logs the failure and preserves the last known frozen list without unfreezing any item.
    /// </summary>
    /// <param name="gameContext">The game context to scan.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the scan completed and updated state; otherwise <c>false</c> (last known state preserved).</returns>
    public async ValueTask<bool> ScanAsync(IGameContext gameContext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        try
        {
            var nowUtc = gameContext.Clock.UtcNow.ToUniversalTime();
            var observations = new Dictionary<Guid, List<DuplicateItemCopy>>();
            var openVaultStorageIds = new HashSet<Guid>();
            var openVaultAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var onlineCharacterIds = new HashSet<Guid>();
            var onlineCharacterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var onlineInventoryStorageIds = new HashSet<Guid>();

            var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
            foreach (var player in players)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var owner = ResolveOwner(player);
                if (player.SelectedCharacter is { } selectedCharacter)
                {
                    var characterId = selectedCharacter.GetId();
                    if (characterId != Guid.Empty)
                    {
                        onlineCharacterIds.Add(characterId);
                    }

                    if (!string.IsNullOrWhiteSpace(selectedCharacter.Name))
                    {
                        onlineCharacterNames.Add(selectedCharacter.Name);
                    }
                }

                if (player.Inventory?.ItemStorage is { } invStorage)
                {
                    var invId = invStorage.GetId();
                    if (invId != Guid.Empty)
                    {
                        onlineInventoryStorageIds.Add(invId);
                    }
                }

                ScanLiveStorage(player.Inventory, "Bag", owner, observations);
                ScanLiveStorage(player.ShopStorage, "PersonalStore", owner, observations);
                ScanLiveStorage(player.TemporaryStorage, "Temporary", owner, observations);

                if (player.Vault is { } vault)
                {
                    if (vault.ItemStorage is { } vaultStorage)
                    {
                        var vaultStorageId = vaultStorage.GetId();
                        if (vaultStorageId != Guid.Empty)
                        {
                            openVaultStorageIds.Add(vaultStorageId);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(player.Account?.LoginName))
                    {
                        openVaultAccounts.Add(player.Account.LoginName);
                    }

                    ScanLiveStorage(vault, "Vault", owner, observations);
                }
            }

            await ScanOfflineCharacterBagsAsync(gameContext, onlineCharacterIds, onlineCharacterNames, onlineInventoryStorageIds, observations, cancellationToken).ConfigureAwait(false);
            await ScanClosedVaultPagesAsync(gameContext, openVaultStorageIds, openVaultAccounts, observations, cancellationToken).ConfigureAwait(false);
            ScanMarketHoldings(gameContext, observations);
            ScanEscrowHoldings(gameContext, observations);

            DuplicateItemState nextState;
            lock (this._lock)
            {
                nextState = CloneState(this._lastKnownState);
                ApplyScanResults(nextState, observations, nowUtc);
                this._lastKnownState = nextState;
                Volatile.Write(ref this._frozenSnapshot, nextState.FrozenOriginIds.ToFrozenSet());
                this._hasLoadedOnce = true;
            }

            this.PersistState(nextState);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Never unfreeze items on a failed scan; keep the last known state and retry next cycle.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            lock (this._lock)
            {
                this._lastKnownState.LastError = ex.Message;
                this._logger.LogError(ex, "Duplicate item scan failed; keeping last known frozen list ({Count} item(s)) for retry on the next scan.", this._lastKnownState.FrozenOriginIds.Count);
            }

            return false;
        }
    }

    /// <summary>Allows the currently observed copies of a duplicate case until more copies appear or another owner holds one.</summary>
    /// <param name="originId">The permanent item origin ID.</param>
    /// <param name="decidedBy">The administrator identifier.</param>
    /// <param name="nowUtc">The decision UTC timestamp.</param>
    /// <param name="note">Optional administrator note.</param>
    /// <returns><c>true</c> if the case existed and was updated; otherwise <c>false</c>.</returns>
    public bool AllowCase(Guid originId, string decidedBy, DateTime nowUtc, string? note = null)
    {
        DuplicateItemState? snapshot;
        lock (this._lock)
        {
            if (!this._lastKnownState.Cases.TryGetValue(originId, out var existing))
            {
                return false;
            }

            existing.Decision = DuplicateItemDecision.Allow;
            existing.DecidedBy = decidedBy;
            existing.DecidedAtUtc = nowUtc.ToUniversalTime();
            existing.Note = note;
            existing.AllowedCopyCount = existing.Copies.Count;
            existing.AllowedOwners = new HashSet<string>(
                existing.Copies.Select(c => c.Owner).Where(o => !string.IsNullOrWhiteSpace(o)),
                StringComparer.OrdinalIgnoreCase);

            this._lastKnownState.FrozenOriginIds.Remove(originId);
            Volatile.Write(ref this._frozenSnapshot, this._lastKnownState.FrozenOriginIds.ToFrozenSet());
            snapshot = CloneState(this._lastKnownState);
        }

        this.PersistState(snapshot);
        return true;
    }

    /// <summary>Records an administrator decision to remove duplicate copies, deleting and saving online copies when <paramref name="gameContext"/> is supplied. Closing and unfreezing happen on the next scan once at most one copy remains.</summary>
    /// <param name="originId">The permanent item origin ID.</param>
    /// <param name="decidedBy">The administrator identifier.</param>
    /// <param name="nowUtc">The decision UTC timestamp.</param>
    /// <param name="gameContext">Optional game context whose online copies should be removed immediately.</param>
    /// <param name="note">Optional administrator note.</param>
    /// <returns>The number of online item copies removed.</returns>
    public async ValueTask<int> RemoveCopiesAsync(Guid originId, string decidedBy, DateTime nowUtc, IGameContext? gameContext = null, string? note = null)
    {
        var removedCount = 0;
        if (gameContext is not null)
        {
            var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
            foreach (var player in players)
            {
                var playerRemoved = 0;
                await player.RunPersistenceExclusiveAsync(async () =>
                {
                    playerRemoved += await RemoveMatchingFromStorageAsync(player, player.Inventory, originId).ConfigureAwait(false);
                    playerRemoved += await RemoveMatchingFromStorageAsync(player, player.ShopStorage, originId).ConfigureAwait(false);
                    playerRemoved += await RemoveMatchingFromStorageAsync(player, player.TemporaryStorage, originId).ConfigureAwait(false);
                    playerRemoved += await RemoveMatchingFromStorageAsync(player, player.Vault, originId).ConfigureAwait(false);
                    if (playerRemoved > 0)
                    {
                        _ = await player.SaveProgressAsync().ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
                removedCount += playerRemoved;
            }
        }

        DuplicateItemState? snapshot;
        lock (this._lock)
        {
            if (!this._lastKnownState.Cases.TryGetValue(originId, out var existing))
            {
                return removedCount;
            }

            existing.Decision = DuplicateItemDecision.Remove;
            existing.DecidedBy = decidedBy;
            existing.DecidedAtUtc = nowUtc.ToUniversalTime();
            existing.Note = note;

            Volatile.Write(ref this._frozenSnapshot, this._lastKnownState.FrozenOriginIds.ToFrozenSet());
            snapshot = CloneState(this._lastKnownState);
        }

        this.PersistState(snapshot);
        return removedCount;
    }

    private static string ResolveOwner(Player player)
        => player.Account?.LoginName is { Length: > 0 } login
            ? login
            : player.SelectedCharacter?.Name ?? "unknown";

    private static void AddObservation(Dictionary<Guid, List<DuplicateItemCopy>> observations, Guid originId, DuplicateItemCopy copy)
    {
        if (originId == Guid.Empty)
        {
            return;
        }

        if (!observations.TryGetValue(originId, out var list))
        {
            list = [];
            observations[originId] = list;
        }

        list.Add(copy);
    }

    private static void ScanLiveStorage(IStorage? storage, string location, string owner, Dictionary<Guid, List<DuplicateItemCopy>> observations)
    {
        if (storage is null)
        {
            return;
        }

        foreach (var item in storage.Items.ToList())
        {
            var serial = item.EnsureSerial();
            AddObservation(observations, serial, new DuplicateItemCopy
            {
                Location = location,
                Owner = owner,
                Name = item.Definition?.Name.ToString() ?? string.Empty,
                Level = item.Level,
                Slot = item.ItemSlot,
            });
        }
    }

    private static async ValueTask ScanOfflineCharacterBagsAsync(
        IGameContext gameContext,
        HashSet<Guid> onlineCharacterIds,
        HashSet<string> onlineCharacterNames,
        HashSet<Guid> onlineInventoryStorageIds,
        Dictionary<Guid, List<DuplicateItemCopy>> observations,
        CancellationToken cancellationToken)
    {
        using var context = gameContext.PersistenceContextProvider.CreateNewContext();
        var seenCharacterIds = new HashSet<Guid>();
        var seenStorageIds = new HashSet<Guid>();

        var accounts = await context.GetAsync<Account>(cancellationToken).ConfigureAwait(false);
        foreach (var account in accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var owner = !string.IsNullOrWhiteSpace(account.LoginName) ? account.LoginName : "unknown";
            foreach (var character in account.Characters)
            {
                ScanOfflineCharacter(character, owner, onlineCharacterIds, onlineCharacterNames, onlineInventoryStorageIds, seenCharacterIds, seenStorageIds, observations);
            }
        }

        var characters = await context.GetAsync<Character>(cancellationToken).ConfigureAwait(false);
        foreach (var character in characters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ScanOfflineCharacter(character, character.Name, onlineCharacterIds, onlineCharacterNames, onlineInventoryStorageIds, seenCharacterIds, seenStorageIds, observations);
        }
    }

    private static void ScanOfflineCharacter(
        Character character,
        string fallbackOwner,
        HashSet<Guid> onlineCharacterIds,
        HashSet<string> onlineCharacterNames,
        HashSet<Guid> onlineInventoryStorageIds,
        HashSet<Guid> seenCharacterIds,
        HashSet<Guid> seenStorageIds,
        Dictionary<Guid, List<DuplicateItemCopy>> observations)
    {
        var charId = character.GetId();
        if (charId != Guid.Empty && (onlineCharacterIds.Contains(charId) || !seenCharacterIds.Add(charId)))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(character.Name) && onlineCharacterNames.Contains(character.Name))
        {
            return;
        }

        if (character.Inventory is not { Items: not null } inventory)
        {
            return;
        }

        var storageId = inventory.GetId();
        if (storageId != Guid.Empty && (onlineInventoryStorageIds.Contains(storageId) || !seenStorageIds.Add(storageId)))
        {
            return;
        }

        var owner = !string.IsNullOrWhiteSpace(fallbackOwner) ? fallbackOwner : character.Name;
        foreach (var item in inventory.Items)
        {
            if (item.Serial is { } serial && serial != Guid.Empty)
            {
                AddObservation(observations, serial, new DuplicateItemCopy
                {
                    Location = "OfflineBag",
                    Owner = owner,
                    Name = item.Definition?.Name.ToString() ?? string.Empty,
                    Level = item.Level,
                    Slot = item.ItemSlot,
                });
            }
        }
    }

    private static async ValueTask ScanClosedVaultPagesAsync(
        IGameContext gameContext,
        HashSet<Guid> openVaultStorageIds,
        HashSet<string> openVaultAccounts,
        Dictionary<Guid, List<DuplicateItemCopy>> observations,
        CancellationToken cancellationToken)
    {
        if (MultiVaultPlugIn.Find(gameContext) is not { } multiVault)
        {
            return;
        }

        var cfg = multiVault.Configuration ?? new MultiVaultConfiguration();
        var state = multiVault.StateStore.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey);
        if (state is null || state.Accounts.Count == 0)
        {
            return;
        }

        var seenDbStorageIds = new HashSet<Guid>();
        using var context = gameContext.PersistenceContextProvider.CreateNewContext();
        foreach (var (login, meta) in state.Accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (meta is null)
            {
                continue;
            }

            foreach (var (pageIndex, storageId) in meta.StorageIds)
            {
                if (storageId == Guid.Empty || openVaultStorageIds.Contains(storageId) || !seenDbStorageIds.Add(storageId))
                {
                    continue;
                }

                var storage = await context.GetByIdAsync<ItemStorage>(storageId, cancellationToken).ConfigureAwait(false);
                if (storage?.Items is null)
                {
                    continue;
                }

                foreach (var item in storage.Items)
                {
                    if (item.Serial is { } serial && serial != Guid.Empty)
                    {
                        AddObservation(observations, serial, new DuplicateItemCopy
                        {
                            Location = $"ClosedVaultPage:{pageIndex + 1}",
                            Owner = login,
                            Name = item.Definition?.Name.ToString() ?? string.Empty,
                            Level = item.Level,
                            Slot = item.ItemSlot,
                        });
                    }
                }
            }

            foreach (var (pageIndex, items) in meta.Pages)
            {
                if (pageIndex == meta.ActivePage && openVaultAccounts.Contains(login))
                {
                    continue;
                }

                if (meta.StorageIds.ContainsKey(pageIndex) || items is null)
                {
                    continue;
                }

                foreach (var item in items)
                {
                    if (item.Serial is { } serial && serial != Guid.Empty)
                    {
                        AddObservation(observations, serial, new DuplicateItemCopy
                        {
                            Location = $"ClosedVaultPage:{pageIndex + 1}",
                            Owner = login,
                            Name = $"{item.Group}:{item.Number}",
                            Level = item.Level,
                            Slot = item.ItemSlot,
                        });
                    }
                }
            }
        }
    }

    private static void ScanMarketHoldings(IGameContext gameContext, Dictionary<Guid, List<DuplicateItemCopy>> observations)
    {
        if (MarketPlugIn.Find(gameContext) is not { } market)
        {
            return;
        }

        var cfg = market.Configuration ?? new MarketConfiguration();
        var state = market.StateStore.Read<MarketPlugIn.MarketState>(cfg.FileName, MarketPlugIn.SectionKey);
        if (state is null)
        {
            return;
        }

        foreach (var listing in state.Listings)
        {
            var serial = listing.Serial ?? listing.ItemSnapshot?.Serial;
            if (serial is { } id && id != Guid.Empty)
            {
                AddObservation(observations, id, new DuplicateItemCopy
                {
                    Location = $"MarketListing:{listing.Id}",
                    Owner = listing.SellerLogin,
                    Name = $"{listing.Group}:{listing.Number}",
                    Level = listing.Level,
                });
            }
        }

        foreach (var delivery in state.PendingDeliveries)
        {
            var serial = delivery.Serial ?? delivery.ItemSnapshot?.Serial;
            if (serial is { } id && id != Guid.Empty)
            {
                AddObservation(observations, id, new DuplicateItemCopy
                {
                    Location = $"MarketDelivery:{delivery.ReferenceId}",
                    Owner = delivery.RecipientLogin,
                    Name = $"{delivery.Group}:{delivery.Number}",
                    Level = delivery.Level,
                });
            }
        }

        foreach (var hold in state.BoundHolds)
        {
            var serial = hold.ItemSnapshot?.Serial;
            if (serial is { } id && id != Guid.Empty)
            {
                AddObservation(observations, id, new DuplicateItemCopy
                {
                    Location = $"MarketBoundHold:{hold.ReferenceId}",
                    Owner = hold.OriginalListingId,
                    Name = hold.ItemSnapshot is { } snap ? $"{snap.Group}:{snap.Number}" : string.Empty,
                    Level = hold.ItemSnapshot?.Level ?? 0,
                });
            }
        }
    }

    private static void ScanEscrowHoldings(IGameContext gameContext, Dictionary<Guid, List<DuplicateItemCopy>> observations)
    {
        if (EscrowContractsPlugIn.Find(gameContext) is not { } escrow)
        {
            return;
        }

        var cfg = escrow.Configuration ?? new EscrowConfiguration();
        var state = escrow.StateStore.Read<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey);
        if (state is null)
        {
            return;
        }

        foreach (var contract in state.OpenContracts)
        {
            if (contract.Status is EscrowContractsPlugIn.EscrowContractStatus.Released
                or EscrowContractsPlugIn.EscrowContractStatus.Resolved
                or EscrowContractsPlugIn.EscrowContractStatus.Cancelled)
            {
                continue;
            }

            if (contract.ItemSerial is { } serial && serial != Guid.Empty)
            {
                AddObservation(observations, serial, new DuplicateItemCopy
                {
                    Location = $"EscrowContract:{contract.Id}",
                    Owner = contract.SellerLogin,
                    Name = contract.ItemName ?? string.Empty,
                    Level = contract.ItemLevel ?? 0,
                });
            }
        }
    }

    private static void ApplyScanResults(DuplicateItemState state, Dictionary<Guid, List<DuplicateItemCopy>> observations, DateTime nowUtc)
    {
        var nextFrozen = new HashSet<Guid>();

        foreach (var (originId, copies) in observations)
        {
            if (copies.Count < 2)
            {
                continue;
            }

            if (!state.Cases.TryGetValue(originId, out var existing))
            {
                state.Cases[originId] = new DuplicateItemCase
                {
                    OriginId = originId,
                    FoundAtUtc = nowUtc,
                    Copies = copies,
                    Decision = DuplicateItemDecision.None,
                    IsClosed = false,
                };
                nextFrozen.Add(originId);
                continue;
            }

            if (existing.IsClosed)
            {
                existing.IsClosed = false;
                existing.ClosedAtUtc = null;
                existing.FoundAtUtc = nowUtc;
                existing.Decision = DuplicateItemDecision.None;
                existing.DecidedBy = null;
                existing.DecidedAtUtc = null;
                existing.Note = null;
                existing.AllowedCopyCount = 0;
                existing.AllowedOwners.Clear();
                existing.Copies = copies;
                nextFrozen.Add(originId);
                continue;
            }

            if (existing.Decision == DuplicateItemDecision.Allow)
            {
                var hasMoreCopies = copies.Count > existing.AllowedCopyCount;
                var hasNewOwner = copies.Any(c => !string.IsNullOrWhiteSpace(c.Owner) && !existing.AllowedOwners.Contains(c.Owner));
                if (hasMoreCopies || hasNewOwner)
                {
                    existing.FoundAtUtc = nowUtc;
                    existing.Decision = DuplicateItemDecision.None;
                    existing.DecidedBy = null;
                    existing.DecidedAtUtc = null;
                    existing.Note = null;
                    existing.AllowedCopyCount = 0;
                    existing.AllowedOwners.Clear();
                    existing.Copies = copies;
                    nextFrozen.Add(originId);
                }
                else
                {
                    existing.Copies = copies;
                }

                continue;
            }

            existing.Copies = copies;
            nextFrozen.Add(originId);
        }

        foreach (var (originId, existing) in state.Cases)
        {
            var count = observations.TryGetValue(originId, out var observed) ? observed.Count : 0;
            if (count <= 1 && !existing.IsClosed)
            {
                existing.Copies = observed ?? [];
                existing.IsClosed = true;
                existing.ClosedAtUtc = nowUtc;
            }
        }

        state.FrozenOriginIds = nextFrozen;
        state.LastScanUtc = nowUtc;
        state.LastError = null;
    }

    private static async ValueTask<int> RemoveMatchingFromStorageAsync(Player player, IStorage? storage, Guid originId)
    {
        if (storage is null)
        {
            return 0;
        }

        var removed = 0;
        foreach (var item in storage.Items.Where(i => i.Serial == originId).ToList())
        {
            var slot = item.ItemSlot;
            if (await storage.RemoveItemAsync(item).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                if (ReferenceEquals(storage, player.Inventory))
                {
                    player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
                }

                removed++;
            }
        }

        return removed;
    }

    private static DuplicateItemState CloneState(DuplicateItemState source)
    {
        var copy = new DuplicateItemState
        {
            FrozenOriginIds = new HashSet<Guid>(source.FrozenOriginIds ?? []),
            LastScanUtc = source.LastScanUtc,
            LastError = source.LastError,
        };
        if (source.Cases is not null)
        {
            foreach (var (id, itemCase) in source.Cases)
            {
                copy.Cases[id] = CloneCase(itemCase);
            }
        }

        return copy;
    }

    private static DuplicateItemCase CloneCase(DuplicateItemCase source)
        => new()
        {
            OriginId = source.OriginId,
            FoundAtUtc = source.FoundAtUtc,
            Copies = source.Copies.Select(c => new DuplicateItemCopy
            {
                Location = c.Location,
                Owner = c.Owner,
                Name = c.Name,
                Level = c.Level,
                Slot = c.Slot,
            }).ToList(),
            Decision = source.Decision,
            DecidedBy = source.DecidedBy,
            DecidedAtUtc = source.DecidedAtUtc,
            Note = source.Note,
            IsClosed = source.IsClosed,
            ClosedAtUtc = source.ClosedAtUtc,
            AllowedCopyCount = source.AllowedCopyCount,
            AllowedOwners = new HashSet<string>(source.AllowedOwners ?? [], StringComparer.OrdinalIgnoreCase),
        };

    private void PersistState(DuplicateItemState state)
    {
        try
        {
            var snapshot = CloneState(state);
            _ = this._stateStore.Update<DuplicateItemState>(this.Options.FileName, SectionKey, _ => snapshot);
        }
#pragma warning disable CA1031 // Keep the in-memory frozen state intact if persisting fails transiently.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger.LogError(ex, "Failed to persist duplicate item state; keeping last known frozen list in memory ({Count} item(s)).", state.FrozenOriginIds.Count);
        }
    }
}
