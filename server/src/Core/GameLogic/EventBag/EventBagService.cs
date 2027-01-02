// <copyright file="EventBagService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// 32-slot (8x4) event-bag storage per character per realm.
/// Deposits are off by default (Season 9 only by default) and fail closed on corrupt rows or invalid items/windows.
/// Withdrawals always work even after the host turns deposits off, strictly verifying definitions and option parts,
/// and re-checking operation receipts from a fresh database read when a save answer is lost.
/// </summary>
public sealed class EventBagService
{
    /// <summary>State store section key for event-bag rows.</summary>
    public const string SectionKey = "eventBag";

    /// <summary>Per-player request rate-limit burst size.</summary>
    public const int RateBurst = 16;

    /// <summary>Per-player sustained request rate (requests per second).</summary>
    public const double RatePerSecond = 5.0;

    private static readonly ConditionalWeakTable<IGameContext, EventBagService> ContextServices = new();

    private readonly IHnmoStateStore _stateStore;
    private readonly ILogger? _logger;
    private readonly ConcurrentDictionary<Guid, TokenBucket> _buckets = new();
    private bool _configurationReadFailed;
    private bool _loggedReadFailure;

    /// <summary>Initializes a new instance of the <see cref="EventBagService"/> class.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="configuration">Optional configuration (defaults to disabled, Season 9 only).</param>
    /// <param name="logger">Optional logger for startup read diagnostics.</param>
    public EventBagService(IHnmoStateStore? stateStore = null, EventBagConfiguration? configuration = null, ILogger? logger = null)
    {
        this._stateStore = stateStore ?? FileHnmoStateStore.Instance;
        this.Configuration = configuration ?? new EventBagConfiguration();
        this._logger = logger;
        this.LoadConfiguration();
    }

    /// <summary>Gets a value indicating whether loading persisted host switches failed at startup (protecting the file from overwrite).</summary>
    public bool ConfigurationReadFailed => this._configurationReadFailed;

    /// <summary>Gets or sets the event-bag configuration.</summary>
    public EventBagConfiguration Configuration { get; set; }

    /// <summary>Gets or sets an optional predicate identifying temporary fun/clone items refused by deposit.</summary>
    public Func<Player, Item, bool>? IsTemporaryFunOrClone { get; set; }

    /// <summary>Gets or sets an optional save seam returning commit/fail/unknown with an operation receipt ID.</summary>
    public Func<Player, Guid, ValueTask<EventBagSaveOutcome>>? SaveWithReceipt { get; set; }

    /// <summary>Gets or sets an optional fresh-DB receipt check invoked after an uncertain save outcome.</summary>
    public Func<Player, Guid, ValueTask<EventBagSaveOutcome>>? VerifyReceiptFromFreshRead { get; set; }

    /// <summary>Attaches <paramref name="service"/> to <paramref name="context"/> for login recovery and caller access.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="service">The event-bag service.</param>
    public static void ConfigureForContext(IGameContext context, EventBagService service)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(service);
        ContextServices.AddOrUpdate(context, service);
    }

    /// <summary>Gets the event-bag service attached to <paramref name="context"/>, if any.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The service, or <c>null</c>.</returns>
    public static EventBagService? ForContext(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ContextServices.TryGetValue(context, out var service) ? service : null;
    }

    /// <summary>Loads persisted host switches (<see cref="EventBagConfiguration.Enabled"/> and <see cref="EventBagConfiguration.RestrictToSeasonNine"/>) from the state store.</summary>
    public void LoadConfiguration()
    {
        try
        {
            var state = this._stateStore.Read<EventBagState>(this.Configuration.FileName, SectionKey);
            this._configurationReadFailed = false;
            if (state is null)
            {
                return;
            }

            if (state.Enabled is { } enabled)
            {
                this.Configuration.Enabled = enabled;
            }

            if (state.RestrictToSeasonNine is { } restrictToSeasonNine)
            {
                this.Configuration.RestrictToSeasonNine = restrictToSeasonNine;
            }
        }
#pragma warning disable CA1031 // Missing or unreadable state file keeps safe defaults on startup without crashing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._configurationReadFailed = true;
            if (!this._loggedReadFailure)
            {
                this._loggedReadFailure = true;
                this._logger?.LogWarning(ex, "Could not read event bag switches from '{FileName}'; using safe defaults and refusing to overwrite the unreadable file.", this.Configuration.FileName);
            }
        }
    }

    /// <summary>
    /// Persists the two event-bag host switches so they survive restarts without touching stored entries.
    /// Refuses to overwrite the file if reading the previous state failed at startup.
    /// </summary>
    /// <returns><c>true</c> if persisted; <c>false</c> if skipped because startup read failed.</returns>
    public bool SaveConfiguration()
    {
        if (this._configurationReadFailed)
        {
            this._logger?.LogWarning("Skipped saving event bag switches to '{FileName}' because the existing state could not be read at startup.", this.Configuration.FileName);
            return false;
        }

        var enabled = this.Configuration.Enabled;
        var restrictToSeasonNine = this.Configuration.RestrictToSeasonNine;
        this._stateStore.Update<EventBagState>(this.Configuration.FileName, SectionKey, current =>
        {
            var next = current ?? new EventBagState();
            next.Enabled = enabled;
            next.RestrictToSeasonNine = restrictToSeasonNine;
            return next;
        });
        return true;
    }

    /// <summary>Lists current event-bag entries (slots 0–31) for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The localized result containing current entries.</returns>
    public EventBagResult List(Player player, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!this.TryConsumeRateLimit(player, utcNow))
        {
            return new EventBagResult(false, "rateLimited", player.GetText("Too many event-bag requests; please wait a moment.", "Quá nhiều thao tác túi sự kiện; vui lòng thử lại sau."), this.ReadEntries(player));
        }

        return new EventBagResult(true, string.Empty, player.GetText("Event bag refreshed.", "Đã cập nhật túi sự kiện."), this.ReadEntries(player));
    }

    /// <summary>Safely handles a malformed event-bag request by returning a list refresh.</summary>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>A list refresh result.</returns>
    public EventBagResult HandleMalformedRequest(Player player, DateTime utcNow)
        => this.List(player, utcNow);

    /// <summary>Moves one item from the main inventory into an event-bag slot (automatic lowest free or explicit 0–31).</summary>
    /// <param name="player">The player.</param>
    /// <param name="inventorySlot">The source slot in the main inventory.</param>
    /// <param name="requestedEventSlot">Optional explicit target event-bag slot (0–31).</param>
    /// <param name="sourceLabel">Optional source label persisted with the entry.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The localized result with updated entries.</returns>
    public async ValueTask<EventBagResult> DepositAsync(
        Player player,
        byte inventorySlot,
        int? requestedEventSlot,
        string? sourceLabel,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!this.TryConsumeRateLimit(player, utcNow))
        {
            return this.Fail(player, "rateLimited", "Too many event-bag requests; please wait a moment.", "Quá nhiều thao tác túi sự kiện; vui lòng thử lại sau.");
        }

        var cfg = this.Configuration;
        if (!cfg.Enabled)
        {
            return this.Fail(player, "disabled", "Event bag deposits are currently disabled.", "Chức năng gửi đồ vào túi sự kiện hiện đang tắt.");
        }

        if (cfg.RestrictToSeasonNine && player.GameContext.Realm != RealmKind.SeasonNine)
        {
            return this.Fail(player, "seasonRestricted", "The event bag is only available on Season 9.", "Túi sự kiện chỉ khả dụng ở Season 9.");
        }

        if (player.SelectedCharacter is null || player.Inventory is not { } inventory)
        {
            return this.Fail(player, "notEntered", "You are not in the world.", "Bạn chưa vào trò chơi.");
        }

        if (player.TradeSession is not null || player.Vault is not null || player.TemporaryStorage is { Items.Count: > 0 } || player.OpenedNpc is not null)
        {
            return this.Fail(player, "windowOpen", "Close trade, vault, or crafting before depositing into the event bag.", "Hãy đóng giao dịch, rương đồ hoặc ghép đồ trước khi gửi vào túi sự kiện.");
        }

        if (inventorySlot < StorageLayout.Inventory.SingleSlotCount
            || inventorySlot >= StorageLayout.PersonalShop.FirstSlot
            || inventorySlot == EquipmentSlots.PentagramSlot)
        {
            return this.Fail(player, "invalidSourceSlot", "Only main inventory items can be deposited into the event bag.", "Chỉ có thể gửi vật phẩm từ hành trang chính vào túi sự kiện.");
        }

        var item = inventory.GetItem(inventorySlot);
        if (item is null || item.Definition is null)
        {
            return this.Fail(player, "emptySlot", "No valid item found in that inventory slot.", "Không tìm thấy vật phẩm hợp lệ ở ô này.");
        }

        if (AccountSafetyPlugIn.Find(player.GameContext)?.IsItemLocked(player, item) == true)
        {
            return this.Fail(player, "itemLocked", "Unlock this item before depositing it into the event bag.", "Hãy mở khóa vật phẩm trước khi gửi vào túi sự kiện.");
        }

        if (this.IsTemporaryFunOrClone?.Invoke(player, item) == true)
        {
            return this.Fail(player, "temporaryItem", "Temporary fun or clone items cannot be deposited into the event bag.", "Không thể gửi vật phẩm tạm thời/bản sao vào túi sự kiện.");
        }

        var entries = this.ReadEntries(player);
        var pendingOps = this.ReadPendingOps(player);
        if (entries.Any(IsEntryCorruptOrInvalid))
        {
            return this.Fail(player, "corruptRow", "Event bag contains an unreadable entry; deposits are paused to protect your items.", "Túi sự kiện có mục dữ liệu không đọc được; tạm ngưng gửi đồ để bảo vệ vật phẩm.");
        }

        if (pendingOps.Count > 0)
        {
            return this.Fail(player, "pendingOperation", "A previous event bag operation is recovering; please try again shortly.", "Một thao tác túi sự kiện trước đó đang khôi phục; vui lòng thử lại sau.");
        }

        var targetSlot = ResolveTargetSlot(entries, requestedEventSlot);
        if (targetSlot is null)
        {
            var err = requestedEventSlot is not null ? "invalidEventSlot" : "bagFull";
            var en = requestedEventSlot is not null ? "Event bag slot must be 0–31 and currently empty." : "Your event bag is full (32/32).";
            var vi = requestedEventSlot is not null ? "Ô túi sự kiện phải từ 0–31 và đang trống." : "Túi sự kiện đã đầy (32/32).";
            return this.Fail(player, err, en, vi);
        }

        var operationId = Guid.NewGuid();
        var snapshot = MarketItemSnapshot.Capture(item);
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var entry = new EventBagEntry
        {
            Slot = targetSlot.Value,
            OperationId = operationId,
            ItemJson = JsonSerializer.Serialize(snapshot),
            SourceLabel = string.IsNullOrWhiteSpace(sourceLabel) ? "inventory" : sourceLabel.Trim(),
            StoredAtUtc = nowUtc,
        };

        var bagKey = BuildBagKey(player);
        var pendingOp = new EventBagPendingOp
        {
            OperationId = operationId,
            Kind = "deposit",
            Slot = entry.Slot,
            ItemSerial = snapshot.Serial,
            Entry = entry,
            CreatedAtUtc = nowUtc,
        };

        // Write-ahead intent BEFORE mutating inventory so a stop between the two stores always recovers cleanly.
        this._stateStore.Update<EventBagState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new EventBagState();
            if (!next.PendingByCharacter.TryGetValue(bagKey, out var list))
            {
                list = [];
                next.PendingByCharacter[bagKey] = list;
            }

            list.Add(pendingOp);
            return next;
        });

        var previousSlot = item.ItemSlot;
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);

        var outcome = await this.SavePlayerAsync(player, operationId).ConfigureAwait(false);
        if (outcome == EventBagSaveOutcome.Unknown)
        {
            outcome = await this.RecheckReceiptAsync(player, operationId).ConfigureAwait(false);
        }

        if (outcome == EventBagSaveOutcome.Failed)
        {
            item.ItemSlot = previousSlot;
            await inventory.AddItemAsync(item).ConfigureAwait(false);
            this.RemovePendingOp(bagKey, operationId);
            return this.Fail(player, "saveFailed", "Could not save deposit; item was kept in your bag.", "Không thể lưu gửi đồ; vật phẩm vẫn nằm trong hành trang.");
        }

        if (outcome == EventBagSaveOutcome.Unknown)
        {
            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            return this.Fail(player, "saveUnknown", "Deposit outcome could not be confirmed; please log in again.", "Chưa thể xác nhận kết quả gửi đồ; vui lòng đăng nhập lại.");
        }

        this._stateStore.Update<EventBagState>(cfg.FileName, SectionKey, current =>
        {
            var next = current ?? new EventBagState();
            if (!next.BagsByCharacter.TryGetValue(bagKey, out var list))
            {
                list = [];
                next.BagsByCharacter[bagKey] = list;
            }

            if (list.All(e => e.OperationId == Guid.Empty || e.OperationId != operationId))
            {
                list.Add(entry);
            }

            if (next.PendingByCharacter.TryGetValue(bagKey, out var pending))
            {
                pending.RemoveAll(p => p.OperationId != Guid.Empty && p.OperationId == operationId);
            }

            return next;
        });

        return new EventBagResult(
            true,
            string.Empty,
            player.GetText($"Deposited item into event bag slot {entry.Slot}.", $"Đã gửi vật phẩm vào ô túi sự kiện {entry.Slot}."),
            this.ReadEntries(player));
    }

    /// <summary>
    /// Withdraws one stored entry back into free space in the main bag, preserving its exact original serial.
    /// Always works even when <see cref="EventBagConfiguration.Enabled"/> is turned off.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="eventSlot">The event-bag slot (0–31).</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The localized result with updated entries.</returns>
    public async ValueTask<EventBagResult> WithdrawAsync(Player player, int eventSlot, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!this.TryConsumeRateLimit(player, utcNow))
        {
            return this.Fail(player, "rateLimited", "Too many event-bag requests; please wait a moment.", "Quá nhiều thao tác túi sự kiện; vui lòng thử lại sau.");
        }

        if (player.SelectedCharacter is null || player.Inventory is not { } inventory)
        {
            return this.Fail(player, "notEntered", "You are not in the world.", "Bạn chưa vào trò chơi.");
        }

        if (eventSlot is < 0 or >= EventBagConfiguration.SlotCount)
        {
            return this.Fail(player, "invalidEventSlot", "Event bag slot must be between 0 and 31.", "Ô túi sự kiện phải từ 0 đến 31.");
        }

        var entries = this.ReadEntries(player);
        if (this.ReadPendingOps(player).Count > 0)
        {
            return this.Fail(player, "pendingOperation", "A previous event bag operation is recovering; please try again shortly.", "Một thao tác túi sự kiện trước đó đang khôi phục; vui lòng thử lại sau.");
        }

        var entry = entries.FirstOrDefault(e => e.Slot == eventSlot);
        if (entry is null)
        {
            return this.Fail(player, "emptyEventSlot", "That event bag slot is empty.", "Ô túi sự kiện này đang trống.");
        }

        if (IsEntryCorruptOrInvalid(entry) || !TryDeserializeSnapshot(entry.ItemJson, out var snapshot) || snapshot is null)
        {
            return this.Fail(player, "corruptEntry", "Stored entry is unreadable and was left untouched.", "Mục dữ liệu không đọc được nên vẫn được giữ nguyên.");
        }

        var definition = FindDefinition(player.GameContext.Configuration.Items, snapshot);
        if (definition is null)
        {
            return this.Fail(player, "unknownItem", "Item definition is unavailable; stored entry was left untouched.", "Không tìm thấy thông tin vật phẩm; mục dữ liệu vẫn được giữ nguyên.");
        }

        if (!AllOptionsAndSetsResolvable(definition, snapshot))
        {
            return this.Fail(player, "missingOptions", "One or more item options are missing; stored entry was left untouched.", "Thiếu thông tin dòng tùy chọn vật phẩm; mục dữ liệu vẫn được giữ nguyên.");
        }

        var bagKey = BuildBagKey(player);
        var operationId = entry.OperationId != Guid.Empty ? entry.OperationId : Guid.NewGuid();
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var pendingOp = new EventBagPendingOp
        {
            OperationId = operationId,
            Kind = "withdraw",
            Slot = eventSlot,
            ItemSerial = snapshot.Serial,
            CreatedAtUtc = nowUtc,
        };

        // Write-ahead intent BEFORE mutating inventory so a stop between the two stores never doubles or loses the item.
        this._stateStore.Update<EventBagState>(this.Configuration.FileName, SectionKey, current =>
        {
            var next = current ?? new EventBagState();
            if (!next.PendingByCharacter.TryGetValue(bagKey, out var list))
            {
                list = [];
                next.PendingByCharacter[bagKey] = list;
            }

            list.Add(pendingOp);
            return next;
        });

        var created = player.PersistenceContext.CreateNew<Item>();
        snapshot.Restore(created, definition, player.PersistenceContext);
        created.EnsureSerial();
        var placed = await inventory.AddItemAsync(created).ConfigureAwait(false);
        if (!placed)
        {
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            this.RemovePendingOp(bagKey, operationId);
            return this.Fail(player, "inventoryFull", "Not enough free space in your main bag.", "Hành trang chính không đủ chỗ trống.");
        }

        var outcome = await this.SavePlayerAsync(player, operationId).ConfigureAwait(false);
        if (outcome == EventBagSaveOutcome.Unknown)
        {
            outcome = await this.RecheckReceiptAsync(player, operationId).ConfigureAwait(false);
        }

        if (outcome == EventBagSaveOutcome.Failed)
        {
            await inventory.RemoveItemAsync(created).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            this.RemovePendingOp(bagKey, operationId);
            return this.Fail(player, "saveFailed", "Could not save withdrawal; stored entry was left untouched.", "Không thể lưu rút đồ; vật phẩm vẫn ở trong túi sự kiện.");
        }

        if (outcome == EventBagSaveOutcome.Unknown)
        {
            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            return this.Fail(player, "saveUnknown", "Withdrawal outcome could not be confirmed; please log in again.", "Chưa thể xác nhận kết quả rút đồ; vui lòng đăng nhập lại.");
        }

        this._stateStore.Update<EventBagState>(this.Configuration.FileName, SectionKey, current =>
        {
            var next = current ?? new EventBagState();
            if (next.BagsByCharacter.TryGetValue(bagKey, out var list))
            {
                list.RemoveAll(e => e.Slot == eventSlot);
            }

            if (next.PendingByCharacter.TryGetValue(bagKey, out var pending))
            {
                pending.RemoveAll(p => p.OperationId != Guid.Empty && p.OperationId == operationId);
            }

            return next;
        });

        return new EventBagResult(
            true,
            string.Empty,
            player.GetText($"Withdrew item from event bag slot {eventSlot}.", $"Đã rút vật phẩm từ ô túi sự kiện {eventSlot}."),
            this.ReadEntries(player));
    }

    /// <summary>
    /// Recovers any write-ahead pending deposit or withdraw operation on next login by checking
    /// whether the item's serial is present in the player's loaded inventory (or via fresh receipt check).
    /// Guarantees neither item loss nor duplication after a stop between the two writes.
    /// </summary>
    /// <param name="player">The player entering the world.</param>
    /// <returns>Count of pending operations resolved.</returns>
    public async ValueTask<int> RecoverPendingOnLoginAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is null || player.Inventory is not { } inventory)
        {
            return 0;
        }

        var pending = this.ReadPendingOps(player);
        if (pending.Count == 0)
        {
            return 0;
        }

        var bagKey = BuildBagKey(player);
        var resolved = 0;
        foreach (var op in pending)
        {
            bool? committed = null;
            if (this.VerifyReceiptFromFreshRead is not null && op.OperationId != Guid.Empty)
            {
                var receipt = await this.VerifyReceiptFromFreshRead(player, op.OperationId).ConfigureAwait(false);
                if (receipt == EventBagSaveOutcome.Committed)
                {
                    committed = true;
                }
                else if (receipt == EventBagSaveOutcome.Failed)
                {
                    committed = false;
                }
            }

            if (committed is null && op.ItemSerial is { } serial && serial != Guid.Empty)
            {
                var presentInBag = inventory.Items.Any(i => i.Serial is { } itemSerial && itemSerial != Guid.Empty && itemSerial == serial);
                committed = string.Equals(op.Kind, "deposit", StringComparison.OrdinalIgnoreCase)
                    ? !presentInBag
                    : presentInBag;
            }

            if (committed is not { } isCommitted)
            {
                continue;
            }

            this._stateStore.Update<EventBagState>(this.Configuration.FileName, SectionKey, current =>
            {
                var next = current ?? new EventBagState();
                if (string.Equals(op.Kind, "deposit", StringComparison.OrdinalIgnoreCase) && isCommitted && op.Entry is not null)
                {
                    if (!next.BagsByCharacter.TryGetValue(bagKey, out var list))
                    {
                        list = [];
                        next.BagsByCharacter[bagKey] = list;
                    }

                    var alreadyPresent = op.OperationId != Guid.Empty
                        ? list.Any(e => e.OperationId != Guid.Empty && e.OperationId == op.OperationId)
                        : list.Any(e => e.Slot == op.Slot);
                    if (!alreadyPresent)
                    {
                        list.Add(op.Entry);
                    }
                }
                else if (string.Equals(op.Kind, "withdraw", StringComparison.OrdinalIgnoreCase) && isCommitted)
                {
                    if (next.BagsByCharacter.TryGetValue(bagKey, out var list))
                    {
                        list.RemoveAll(e => e.Slot == op.Slot);
                    }
                }

                if (next.PendingByCharacter.TryGetValue(bagKey, out var pendingList))
                {
                    if (op.OperationId != Guid.Empty)
                    {
                        pendingList.RemoveAll(p => p.OperationId != Guid.Empty && p.OperationId == op.OperationId);
                    }
                    else
                    {
                        var idx = pendingList.FindIndex(p =>
                            p.OperationId == Guid.Empty
                            && p.Slot == op.Slot
                            && p.ItemSerial == op.ItemSerial
                            && string.Equals(p.Kind, op.Kind, StringComparison.OrdinalIgnoreCase)
                            && p.CreatedAtUtc == op.CreatedAtUtc);
                        if (idx >= 0)
                        {
                            pendingList.RemoveAt(idx);
                        }
                    }
                }

                return next;
            });

            resolved++;
        }

        return resolved;
    }

    private static string BuildBagKey(Player player)
        => $"{SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm)}:{player.SelectedCharacter!.Id:N}";

    private static bool IsEntryCorruptOrInvalid(EventBagEntry? entry)
        => entry is null
            || entry.IsCorrupt
            || entry.Slot is < 0 or >= EventBagConfiguration.SlotCount
            || string.IsNullOrWhiteSpace(entry.ItemJson)
            || !TryDeserializeSnapshot(entry.ItemJson, out _);

    private static bool TryDeserializeSnapshot(string? json, out MarketItemSnapshot? snapshot)
    {
        snapshot = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            snapshot = JsonSerializer.Deserialize<MarketItemSnapshot>(json);
            return snapshot is not null && snapshot.Durability >= 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static int? ResolveTargetSlot(IReadOnlyList<EventBagEntry> entries, int? requested)
    {
        var used = entries.Select(e => e.Slot).ToHashSet();
        if (requested is { } explicitSlot)
        {
            return explicitSlot is >= 0 and < EventBagConfiguration.SlotCount && !used.Contains(explicitSlot)
                ? explicitSlot
                : null;
        }

        for (var slot = 0; slot < EventBagConfiguration.SlotCount; slot++)
        {
            if (!used.Contains(slot))
            {
                return slot;
            }
        }

        return null;
    }

    private static ItemDefinition? FindDefinition(ICollection<ItemDefinition> items, MarketItemSnapshot snapshot)
        => (snapshot.DefinitionId is { } defId && defId != Guid.Empty
                ? items.FirstOrDefault(d => d.GetId() == defId)
                : null)
            ?? items.FirstOrDefault(d => d.Group == snapshot.Group && d.Number == snapshot.Number);

    private static bool AllOptionsAndSetsResolvable(ItemDefinition definition, MarketItemSnapshot snapshot)
    {
        if (snapshot.Options.Count > 0)
        {
            if (definition.PossibleItemOptions is not { Count: > 0 } optionDefs)
            {
                return false;
            }

            var allPossible = optionDefs.SelectMany(d => d.PossibleOptions).ToList();
            foreach (var optSnap in snapshot.Options)
            {
                var resolved = (optSnap.OptionId is { } optId && optId != Guid.Empty
                        ? allPossible.FirstOrDefault(o => o.GetId() == optId)
                        : null)
                    ?? allPossible.FirstOrDefault(o =>
                        o.OptionType?.Id == optSnap.OptionTypeId
                        && o.Number == optSnap.Number);
                if (resolved is null)
                {
                    return false;
                }
            }
        }

        if (snapshot.ItemSets.Count > 0)
        {
            if (definition.PossibleItemSetGroups is not { Count: > 0 } setGroups)
            {
                return false;
            }

            var allSetItems = setGroups.SelectMany(g => g.Items).ToList();
            foreach (var setSnap in snapshot.ItemSets)
            {
                var resolved = allSetItems.FirstOrDefault(i => i.ItemSetGroup?.GetId() == setSnap.ItemSetGroupId);
                if (resolved is null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private IReadOnlyList<EventBagEntry> ReadEntries(Player player)
    {
        if (player.SelectedCharacter is null)
        {
            return [];
        }

        var state = this._stateStore.Read<EventBagState>(this.Configuration.FileName, SectionKey);
        if (state is null || !state.BagsByCharacter.TryGetValue(BuildBagKey(player), out var list))
        {
            return [];
        }

        return [.. list.OrderBy(e => e.Slot)];
    }

    private bool TryConsumeRateLimit(Player player, DateTime utcNow)
    {
        var key = player.SelectedCharacter?.Id ?? Guid.Empty;
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var bucket = this._buckets.GetOrAdd(key, _ => new TokenBucket(RateBurst, RatePerSecond, nowUtc));
        return bucket.TryTake(nowUtc);
    }

    private async ValueTask<EventBagSaveOutcome> SavePlayerAsync(Player player, Guid operationId)
    {
        if (this.SaveWithReceipt is { } custom)
        {
            return await custom(player, operationId).ConfigureAwait(false);
        }

        var saved = await player.TrySaveProgressAsync().ConfigureAwait(false);
        return saved switch
        {
            true => EventBagSaveOutcome.Committed,
            false => EventBagSaveOutcome.Failed,
            null => EventBagSaveOutcome.Unknown,
        };
    }

    private ValueTask<EventBagSaveOutcome> RecheckReceiptAsync(Player player, Guid operationId)
        => this.VerifyReceiptFromFreshRead is { } check
            ? check(player, operationId)
            : new(EventBagSaveOutcome.Unknown);

    private EventBagResult Fail(Player player, string code, string en, string vi)
        => new(false, code, player.GetText(en, vi), this.ReadEntries(player));

    private List<EventBagPendingOp> ReadPendingOps(Player player)
    {
        var state = this._stateStore.Read<EventBagState>(this.Configuration.FileName, SectionKey);
        if (state is null)
        {
            return [];
        }

        var bagKey = BuildBagKey(player);
        return state.PendingByCharacter.TryGetValue(bagKey, out var list) ? [.. list] : [];
    }

    private void RemovePendingOp(string bagKey, Guid operationId)
    {
        if (operationId == Guid.Empty)
        {
            return;
        }

        this._stateStore.Update<EventBagState>(this.Configuration.FileName, SectionKey, current =>
        {
            var next = current ?? new EventBagState();
            if (next.PendingByCharacter.TryGetValue(bagKey, out var list))
            {
                list.RemoveAll(p => p.OperationId != Guid.Empty && p.OperationId == operationId);
            }

            return next;
        });
    }

    private sealed class TokenBucket(int burst, double ratePerSecond, DateTime nowUtc)
    {
        private readonly Lock _gate = new();
        private double _tokens = burst;
        private DateTime _lastRefillUtc = nowUtc;

        public bool TryTake(DateTime utcNow)
        {
            lock (this._gate)
            {
                if (utcNow > this._lastRefillUtc)
                {
                    var elapsed = (utcNow - this._lastRefillUtc).TotalSeconds;
                    this._tokens = Math.Min(burst, this._tokens + (elapsed * ratePerSecond));
                    this._lastRefillUtc = utcNow;
                }

                if (this._tokens < 1.0)
                {
                    return false;
                }

                this._tokens -= 1.0;
                return true;
            }
        }
    }
}
