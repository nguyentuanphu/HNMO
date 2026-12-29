// <copyright file="AccountSafetyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>Second-password (4-digit vault PIN) and item-lock protection for player accounts.</summary>
[Guid("8E4C1B27-6A3D-4F95-B0D2-73C9E15A4F68")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AccountSafetyPlugIn_Name), Description = nameof(PlugInResources.AccountSafetyPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AccountSafetyPlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
    IItemDropPlugIn,
    IItemMovedPlugIn,
    ISupportCustomConfiguration<AccountSafetyConfiguration>,
    ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "accountSafety";

    /// <summary>The feature key used by 1.0.9 in <c>hnmo.player_feature_state</c> for per-account item locks.</summary>
    public const string FeatureStateAccountKey = "accountSafety.account";

    /// <summary>Parameterized SQL query loading a 1.0.9 account safety payload from <c>hnmo.player_feature_state</c>.</summary>
    public const string SelectAccountLocksSql =
        "SELECT scope_id, payload_json::text FROM hnmo.player_feature_state WHERE feature = @feature AND LOWER(scope_id) = LOWER(@scopeId)";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly JsonSerializerOptions LegacyJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ConditionalWeakTable<Player, SessionUnlock> _unlocks = [];

    /// <inheritdoc />
    public AccountSafetyConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Gets or sets an optional loader returning the raw JSON payload for <see cref="FeatureStateAccountKey"/> for a given login name.</summary>
    public Func<string, string?>? FeatureStatePayloadLoader { get; set; }

    /// <summary>Finds the active <see cref="AccountSafetyPlugIn"/> on <paramref name="context"/>.</summary>
    public static AccountSafetyPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<AccountSafetyPlugIn>();

    /// <summary>Parses locked-item entries from a 1.0.9 <c>accountSafety.account</c> feature-state payload or legacy account record JSON (accepting both <c>Locks</c> and <c>LockedItems</c>).</summary>
    /// <param name="payloadJson">The raw JSON object text.</param>
    /// <returns>The parsed lock entries.</returns>
    public static IReadOnlyList<AccountSafetyState.LockedItemEntry> ParseFeatureStateLocks(string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            var parsed = ParseLocksFromRecordElement(doc.RootElement);
            if (parsed.Count > 0)
            {
                return parsed;
            }

            foreach (var wrapperName in new[] { "payload", "data", "account" })
            {
                if (TryGetPropertyIgnoreCase(doc.RootElement, wrapperName, out var nested) && nested.ValueKind == JsonValueKind.Object)
                {
                    parsed = ParseLocksFromRecordElement(nested);
                    if (parsed.Count > 0)
                    {
                        return parsed;
                    }
                }
            }

            return parsed;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new AccountSafetyConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection
            || currentState == PlayerState.Disconnected
            || currentState == PlayerState.Finished)
        {
            var session = this._unlocks.GetValue(player, _ => new());
            session.UnlockedUntilUtc = null;
            return;
        }

        if (currentState == PlayerState.EnteredWorld && player.SelectedCharacter is not null)
        {
            await this.SendStateAsync(player, requested: false, eventNotice: null).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask HandleItemDropAsync(Player player, Item item, Point target, IItemDropPlugIn.ItemDropArguments cancelArgs)
    {
        if (this.IsItemLocked(player, item))
        {
            cancelArgs.Cancel = true;
            player.ShowMessage(() => player.GetText("This item is locked. Unlock it first.", "Vật phẩm này đang bị khóa. Hãy mở khóa trước."), Interfaces.MessageType.BlueNormal);
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask ItemMovedAsync(Player player, Item item)
    {
        if (player.SelectedCharacter is null)
        {
            return;
        }

        this.UpdateLockedItemLocation(player, item);
        await this.SendStateAsync(player, requested: false, eventNotice: null).ConfigureAwait(false);
    }

    /// <summary>Returns whether <paramref name="player"/> currently has an unlocked PIN session.</summary>
    public bool IsSessionUnlocked(Player player)
    {
        if (player.Account is null || string.IsNullOrEmpty(player.Account.VaultPassword))
        {
            return true;
        }

        var session = this._unlocks.GetValue(player, _ => new());
        if (session.UnlockedUntilUtc is not { } until)
        {
            return false;
        }

        return until == DateTime.MaxValue || player.GameContext.Clock.UtcNow < until;
    }

    /// <summary>Re-locks the player's PIN session and vault.</summary>
    /// <param name="player">The player.</param>
    public void LockSession(Player player)
    {
        var session = this._unlocks.GetValue(player, _ => new());
        session.UnlockedUntilUtc = null;
        player.LockVault();
    }

    /// <summary>Sets the initial 4-digit vault PIN on <paramref name="player"/>'s account. Refuses to overwrite an existing PIN.</summary>
    public bool SetPin(Player player, string pin, out string message)
    {
        if (player.Account is not { } account)
        {
            message = "No account.";
            return false;
        }

        if (!string.IsNullOrEmpty(account.VaultPassword))
        {
            message = "A PIN is already set. Use /lock to re-lock your session.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(pin) || pin.Length != 4 || !pin.All(char.IsAsciiDigit))
        {
            message = "PIN must be exactly 4 digits.";
            return false;
        }

        account.VaultPassword = VaultPinSecurity.HashPin(pin);
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var session = this._unlocks.GetValue(player, _ => new());
        session.UnlockedUntilUtc = cfg.UnlockedMinutes > 0
            ? player.GameContext.Clock.UtcNow.AddMinutes(cfg.UnlockedMinutes)
            : DateTime.MaxValue;
        message = "Vault PIN set.";
        return true;
    }

    /// <summary>Changes an existing 4-digit PIN after verifying the current PIN with lockout tracking.</summary>
    public bool TryChangePin(Player player, string currentPin, string newPin, out string message)
    {
        if (player.Account is not { } account)
        {
            message = "No account.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(newPin) || newPin.Length != 4 || !newPin.All(char.IsAsciiDigit))
        {
            message = "PIN must be exactly 4 digits.";
            return false;
        }

        if (!this.TryVerifyPinWithLockout(player, currentPin, out var lockedOut, out _))
        {
            message = lockedOut ? "Too many wrong PIN attempts. Try again later." : "Incorrect PIN.";
            return false;
        }

        account.VaultPassword = VaultPinSecurity.HashPin(newPin);
        message = "Vault PIN updated.";
        return true;
    }

    /// <summary>Verifies <paramref name="pin"/> using unified BCrypt/legacy checking and shared lockout counters.</summary>
    public bool TryVerifyPinWithLockout(Player player, string pin, out bool lockedOut, out bool hasPin)
    {
        lockedOut = false;
        hasPin = false;
        if (player.Account is not { } account)
        {
            return false;
        }

        if (string.IsNullOrEmpty(account.VaultPassword))
        {
            return true;
        }

        hasPin = true;
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var ok = false;
        var isLockedOut = false;

        this.StateStore.Update<AccountSafetyState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new AccountSafetyState();
                if (!state.Accounts.TryGetValue(account.LoginName, out var rec))
                {
                    rec = new AccountSafetyState.AccountRecord();
                    state.Accounts[account.LoginName] = rec;
                }

                if (rec.LockedOutUntilUtc is { } until && now < until)
                {
                    isLockedOut = true;
                    return state;
                }

                if (VaultPinSecurity.VerifyPin(pin, account.VaultPassword))
                {
                    rec.WrongTries = 0;
                    rec.LockedOutUntilUtc = null;
                    ok = true;
                }
                else
                {
                    rec.WrongTries++;
                    if (cfg.MaxWrongTries > 0 && rec.WrongTries >= cfg.MaxWrongTries)
                    {
                        rec.LockedOutUntilUtc = now.AddMinutes(Math.Max(1, cfg.LockoutMinutes));
                    }
                }

                return state;
            });

        lockedOut = isLockedOut;
        return ok;
    }

    /// <summary>Verifies <paramref name="pin"/> and unlocks both the session and the vault if valid.</summary>
    public bool TryUnlockSession(Player player, string pin, out string message)
    {
        if (player.Account is null)
        {
            message = "No account.";
            return false;
        }

        if (!this.TryVerifyPinWithLockout(player, pin, out var lockedOut, out var hasPin))
        {
            message = lockedOut ? "Too many wrong PIN attempts. Try again later." : "Incorrect PIN.";
            return false;
        }

        if (!hasPin)
        {
            player.UnlockVault();
            message = "No PIN is configured.";
            return true;
        }

        this.GrantSessionUnlock(player);
        message = "Account unlocked.";
        return true;
    }

    /// <summary>Locks <paramref name="item"/> by its item identity/serial (and current location).</summary>
    public bool TryLockItem(Player player, string storage, Item item, out string message)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.EnsureSerial();
        return this.TryLockItemCore(
            player,
            storage,
            item.ItemSlot,
            item.GetId(),
            item.Serial,
            item.Definition?.Name.ToString() ?? "Item",
            out message);
    }

    /// <summary>Locks the item at <paramref name="slot"/> in <paramref name="storage"/>, binding to item identity/serial when present.</summary>
    public bool TryLockItem(Player player, string storage, byte slot, string itemName, out string message)
    {
        if (player.HasOfferedItems)
        {
            message = player.GetText("Close trade or Chaos Machine before locking items.", "Hãy đóng giao dịch hoặc máy Chaos trước khi khóa vật phẩm.");
            return false;
        }

        var item = string.Equals(storage, "inventory", StringComparison.OrdinalIgnoreCase)
            ? player.Inventory?.GetItem(slot)
            : null;
        if (item is not null)
        {
            item.EnsureSerial();
        }

        return this.TryLockItemCore(
            player,
            storage,
            slot,
            item?.GetId(),
            item?.Serial,
            itemName,
            out message);
    }

    /// <summary>Starts or completes unlocking an item after verifying <paramref name="pin"/>.</summary>
    public bool TryUnlockItem(Player player, string storage, byte slot, string pin, out string message)
    {
        if (player.HasOfferedItems)
        {
            message = player.GetText("Close trade or Chaos Machine before unlocking items.", "Hãy đóng giao dịch hoặc máy Chaos trước khi mở khóa vật phẩm.");
            return false;
        }

        if (!this.TryUnlockSession(player, pin, out message))
        {
            return false;
        }

        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var account = player.Account!;
        var now = player.GameContext.Clock.UtcNow;
        var item = string.Equals(storage, "inventory", StringComparison.OrdinalIgnoreCase)
            ? player.Inventory?.GetItem(slot)
            : null;
        var found = false;
        AccountSafetyState.LockedItemEntry? removedEntry = null;
        var mergedSnapshot = this.ReadStateWithLegacyFallback(cfg, account.LoginName);
        AccountSafetyState.LockedItemEntry? mergedCandidate = null;
        if (mergedSnapshot is not null && mergedSnapshot.Accounts.TryGetValue(account.LoginName, out var mergedRec))
        {
            mergedCandidate = FindMatchingEntry(mergedRec.LockedItems, storage, slot, item);
        }

        this.StateStore.Update<AccountSafetyState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new AccountSafetyState();
                if (!state.Accounts.TryGetValue(account.LoginName, out var rec))
                {
                    if (mergedCandidate is null)
                    {
                        return state;
                    }

                    rec = new AccountSafetyState.AccountRecord();
                    state.Accounts[account.LoginName] = rec;
                }

                var entry = FindMatchingEntry(rec.LockedItems, storage, slot, item);
                if (entry is null && mergedCandidate is not null)
                {
                    entry = CloneEntry(mergedCandidate);
                    rec.LockedItems.Add(entry);
                }

                if (entry is null)
                {
                    return state;
                }

                found = true;
                if (cfg.UnlockWaitHours <= 0)
                {
                    rec.LockedItems.Remove(entry);
                    RecordClearedKeys(rec, entry);
                    removedEntry = entry;
                }
                else
                {
                    entry.UnlockAtUtc = now.AddHours(cfg.UnlockWaitHours);
                }

                return state;
            });

        if (found && cfg.UnlockWaitHours <= 0 && removedEntry is not null)
        {
            TryRemoveFromLegacyFile(cfg, account.LoginName, removedEntry, item);
        }

        message = found
            ? (cfg.UnlockWaitHours <= 0 ? "Item unlocked." : $"Item scheduled to unlock in {cfg.UnlockWaitHours}h.")
            : "Item is not locked.";
        return found;
    }

    /// <summary>Checks whether <paramref name="item"/> is currently locked by identity/serial (falling back to slot only for legacy entries).</summary>
    public bool IsItemLocked(Player player, Item item)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        if (!cfg.ItemLockEnabled || player.Account is not { } account)
        {
            return false;
        }

        var state = this.ReadStateWithLegacyFallback(cfg, account.LoginName);
        if (state is null || !state.Accounts.TryGetValue(account.LoginName, out var rec))
        {
            return false;
        }

        var entry = FindMatchingEntry(rec.LockedItems, "inventory", item.ItemSlot, item);
        return entry is not null && (entry.UnlockAtUtc is null || player.GameContext.Clock.UtcNow < entry.UnlockAtUtc.Value);
    }

    /// <summary>Checks whether the item at <paramref name="slot"/> in <paramref name="storage"/> is currently locked.</summary>
    public bool IsItemLocked(Player player, string storage, byte slot)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        if (!cfg.ItemLockEnabled || player.Account is not { } account)
        {
            return false;
        }

        var state = this.ReadStateWithLegacyFallback(cfg, account.LoginName);
        if (state is null || !state.Accounts.TryGetValue(account.LoginName, out var rec))
        {
            return false;
        }

        var item = string.Equals(storage, "inventory", StringComparison.OrdinalIgnoreCase)
            ? player.Inventory?.GetItem(slot)
            : null;
        var entry = FindMatchingEntry(rec.LockedItems, storage, slot, item);
        return entry is not null && (entry.UnlockAtUtc is null || player.GameContext.Clock.UtcNow < entry.UnlockAtUtc.Value);
    }

    /// <summary>Sends the <c>HnmoAccountSafetyState</c> camelCase JSON snapshot to <paramref name="player"/>.</summary>
    public async ValueTask SendStateAsync(Player player, bool requested, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.ReadStateWithLegacyFallback(cfg, login);
        AccountSafetyState.AccountRecord? rec = null;
        if (state is not null && !string.IsNullOrEmpty(login))
        {
            state.Accounts.TryGetValue(login, out rec);
        }

        var now = player.GameContext.Clock.UtcNow;
        var lockedOutUntil = rec?.LockedOutUntilUtc is { } u && u > now ? u.ToUniversalTime().ToString("O") : null;

        var payload = new
        {
            v = 1,
            enabled = true,
            hasPin = !string.IsNullOrEmpty(player.Account?.VaultPassword),
            entered = this.IsSessionUnlocked(player),
            lockedOutUntil,
            required = new
            {
                vault = cfg.RequireForVault,
                trade = cfg.RequireForTrade,
                store = cfg.RequireForPersonalStore,
                valuable = cfg.RequireForValuableItems,
            },
            valuableLevel = cfg.ValuableMinimumLevel,
            itemLock = new
            {
                enabled = cfg.ItemLockEnabled,
                waitHours = cfg.UnlockWaitHours,
            },
            locks = (rec?.LockedItems ?? []).Select(l => new
            {
                storage = l.Storage,
                slot = l.Slot,
                name = l.Name,
                unlockAt = l.UnlockAtUtc?.ToUniversalTime().ToString("O"),
            }),
            gifts = Array.Empty<object>(),
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoAccountSafetyViewPlugIn>(v => v.ShowAccountSafetyAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Marks <paramref name="player"/>'s safety session as unlocked and unlocks the vault.</summary>
    /// <param name="player">The player.</param>
    internal void GrantSessionUnlock(Player player)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var session = this._unlocks.GetValue(player, _ => new());
        session.UnlockedUntilUtc = cfg.UnlockedMinutes > 0
            ? player.GameContext.Clock.UtcNow.AddMinutes(cfg.UnlockedMinutes)
            : DateTime.MaxValue;
        player.UnlockVault();
    }

    private static bool HasIdentity(AccountSafetyState.LockedItemEntry entry)
        => (entry.ItemId is { } id && id != Guid.Empty) || (entry.Serial is { } serial && serial != Guid.Empty);

    private static bool MatchesItemIdentity(AccountSafetyState.LockedItemEntry entry, Item item)
    {
        if (entry.ItemId is { } id && id != Guid.Empty && item.GetId() == id)
        {
            return true;
        }

        return entry.Serial is { } serial && serial != Guid.Empty && item.Serial == serial;
    }

    private static AccountSafetyState.LockedItemEntry? FindMatchingEntry(
        IReadOnlyList<AccountSafetyState.LockedItemEntry> entries,
        string storage,
        byte slot,
        Item? item)
    {
        if (item is not null)
        {
            var byIdentity = entries.FirstOrDefault(e => MatchesItemIdentity(e, item));
            if (byIdentity is not null)
            {
                return byIdentity;
            }
        }

        return entries.FirstOrDefault(e =>
            !HasIdentity(e)
            && string.Equals(e.Storage, storage, StringComparison.OrdinalIgnoreCase)
            && e.Slot == slot);
    }

    private static string ResolveLegacyPath(AccountSafetyConfiguration cfg)
        => string.Equals(Path.GetFileName(cfg.FileName), "account-safety.json", StringComparison.OrdinalIgnoreCase)
            ? cfg.FileName
            : Path.Combine(Path.GetDirectoryName(cfg.FileName) ?? string.Empty, "account-safety.json");

    private static AccountSafetyState.LockedItemEntry CloneEntry(AccountSafetyState.LockedItemEntry source)
        => new()
        {
            Storage = source.Storage,
            Slot = source.Slot,
            ItemId = source.ItemId,
            Serial = source.Serial,
            Name = source.Name,
            UnlockAtUtc = source.UnlockAtUtc,
            ExtensionData = source.ExtensionData is null ? null : new Dictionary<string, JsonElement>(source.ExtensionData, StringComparer.Ordinal),
        };

    private static IEnumerable<string> GetCanonicalKeys(AccountSafetyState.LockedItemEntry entry)
    {
        if (entry.ItemId is { } id && id != Guid.Empty)
        {
            yield return $"id:{id:N}";
        }

        if (entry.Serial is { } serial && serial != Guid.Empty)
        {
            yield return $"serial:{serial:N}";
        }

        if (!HasIdentity(entry))
        {
            yield return $"slot:{entry.Storage.ToUpperInvariant()}:{entry.Slot}";
        }
    }

    private static void RecordClearedKeys(AccountSafetyState.AccountRecord rec, AccountSafetyState.LockedItemEntry entry)
    {
        foreach (var key in GetCanonicalKeys(entry))
        {
            if (!rec.ClearedLegacyLocks.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                rec.ClearedLegacyLocks.Add(key);
            }
        }
    }

    private static void RemoveClearedKeys(AccountSafetyState.AccountRecord rec, AccountSafetyState.LockedItemEntry entry)
    {
        if (rec.ClearedLegacyLocks.Count == 0)
        {
            return;
        }

        var keys = GetCanonicalKeys(entry).ToHashSet(StringComparer.OrdinalIgnoreCase);
        rec.ClearedLegacyLocks.RemoveAll(k => keys.Contains(k));
    }

    private static bool IsClearedLegacyLock(AccountSafetyState.AccountRecord rec, AccountSafetyState.LockedItemEntry entry)
        => rec.ClearedLegacyLocks.Count > 0
            && GetCanonicalKeys(entry).Any(k => rec.ClearedLegacyLocks.Contains(k, StringComparer.OrdinalIgnoreCase));

    private static bool EntriesMatch(AccountSafetyState.LockedItemEntry a, AccountSafetyState.LockedItemEntry b)
        => (a.ItemId is { } id && id != Guid.Empty && b.ItemId == id)
            || (a.Serial is { } serial && serial != Guid.Empty && b.Serial == serial)
            || (!HasIdentity(a) && !HasIdentity(b)
                && string.Equals(a.Storage, b.Storage, StringComparison.OrdinalIgnoreCase)
                && a.Slot == b.Slot);

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static Guid? TryReadGuid(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            && Guid.TryParse(prop.GetString(), out var guid)
            && guid != Guid.Empty
            ? guid
            : null;

    private static DateTime? TryReadDateTime(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryGetPropertyIgnoreCase(obj, name, out var prop)
                && prop.ValueKind == JsonValueKind.String
                && DateTime.TryParse(prop.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
            {
                return dt;
            }
        }

        return null;
    }

    private static List<AccountSafetyState.LockedItemEntry> ParseLocksFromRecordElement(JsonElement recordElement)
    {
        var entries = new List<AccountSafetyState.LockedItemEntry>();
        foreach (var arrayName in new[] { "LockedItems", "Locks", "AccountLocks" })
        {
            if (!TryGetPropertyIgnoreCase(recordElement, arrayName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var elem in arr.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var entry = new AccountSafetyState.LockedItemEntry
                {
                    ItemId = TryReadGuid(elem, "ItemId"),
                    Serial = TryReadGuid(elem, "Serial"),
                    Storage = TryGetPropertyIgnoreCase(elem, "Storage", out var st) && st.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(st.GetString())
                        ? st.GetString()!
                        : "inventory",
                    Slot = TryGetPropertyIgnoreCase(elem, "Slot", out var sl)
                        && ((sl.ValueKind == JsonValueKind.Number && sl.TryGetByte(out var b))
                            || (sl.ValueKind == JsonValueKind.String && byte.TryParse(sl.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out b)))
                        ? b
                        : (byte)0,
                    Name = TryGetPropertyIgnoreCase(elem, "Description", out var desc) && desc.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(desc.GetString())
                        ? desc.GetString()!
                        : TryGetPropertyIgnoreCase(elem, "Name", out var nm) && nm.ValueKind == JsonValueKind.String
                            ? nm.GetString() ?? string.Empty
                            : string.Empty,
                    UnlockAtUtc = TryReadDateTime(elem, "UnlockAtUtc", "UnlockAt"),
                };

                Dictionary<string, JsonElement>? extra = null;
                foreach (var prop in elem.EnumerateObject())
                {
                    if (prop.Name.Equals("ItemId", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("Serial", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("Storage", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("Slot", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("Description", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("Name", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("UnlockAtUtc", StringComparison.OrdinalIgnoreCase)
                        || prop.Name.Equals("UnlockAt", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    extra ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    extra[prop.Name] = prop.Value.Clone();
                }

                entry.ExtensionData = extra;
                if (!entries.Any(e => EntriesMatch(e, entry)))
                {
                    entries.Add(entry);
                }
            }
        }

        return entries;
    }

    private static void MergeRecordLocks(AccountSafetyState.AccountRecord target, IReadOnlyList<AccountSafetyState.LockedItemEntry> incoming)
    {
        foreach (var entry in incoming)
        {
            if (IsClearedLegacyLock(target, entry))
            {
                continue;
            }

            if (!target.LockedItems.Any(e => EntriesMatch(e, entry)))
            {
                target.LockedItems.Add(entry);
            }
        }
    }

    private static AccountSafetyState? ParseLegacyAccountSafetyJson(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var result = new AccountSafetyState();
        var accountsRoot = TryGetPropertyIgnoreCase(doc.RootElement, "Accounts", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested
            : doc.RootElement;

        foreach (var prop in accountsRoot.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var rec = JsonSerializer.Deserialize<AccountSafetyState.AccountRecord>(prop.Value.GetRawText(), LegacyJsonOptions)
                ?? new AccountSafetyState.AccountRecord();
            var parsedLocks = ParseLocksFromRecordElement(prop.Value);
            MergeRecordLocks(rec, parsedLocks);
            result.Accounts[prop.Name] = rec;
        }

        return result;
    }

    private static void TryRemoveFromLegacyFile(
        AccountSafetyConfiguration cfg,
        string loginName,
        AccountSafetyState.LockedItemEntry removedEntry,
        Item? item)
    {
        var legacyPath = ResolveLegacyPath(cfg);
        if (!File.Exists(legacyPath))
        {
            return;
        }

        try
        {
            var raw = File.ReadAllText(legacyPath);
            if (JsonNode.Parse(raw) is not JsonObject root)
            {
                return;
            }

            var accountsNode = root.FirstOrDefault(kv => kv.Key.Equals("Accounts", StringComparison.OrdinalIgnoreCase)).Value as JsonObject
                ?? root;
            var accountPair = accountsNode.FirstOrDefault(kv => kv.Key.Equals(loginName, StringComparison.OrdinalIgnoreCase));
            if (accountPair.Value is not JsonObject accountObj)
            {
                return;
            }

            var changed = false;
            foreach (var arrayName in new[] { "LockedItems", "Locks", "AccountLocks" })
            {
                var arrayPair = accountObj.FirstOrDefault(kv => kv.Key.Equals(arrayName, StringComparison.OrdinalIgnoreCase));
                if (arrayPair.Value is not JsonArray arr)
                {
                    continue;
                }

                for (var i = arr.Count - 1; i >= 0; i--)
                {
                    if (arr[i] is not JsonObject elemObj)
                    {
                        continue;
                    }

                    using var wrappedDoc = JsonDocument.Parse($"{{\"Locks\":[{elemObj.ToJsonString()}]}}");
                    var parsed = ParseLocksFromRecordElement(wrappedDoc.RootElement).FirstOrDefault();
                    if (parsed is not null
                        && (EntriesMatch(parsed, removedEntry) || (item is not null && MatchesItemIdentity(parsed, item))))
                    {
                        arr.RemoveAt(i);
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                HnmoStateStore.WriteObjectAtomic(legacyPath, root);
            }
        }
        catch (IOException)
        {
            // ClearedLegacyLocks tombstone in the primary StateStore already prevents resurrection.
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (JsonException)
        {
        }
    }

    private bool TryLockItemCore(
        Player player,
        string storage,
        byte slot,
        Guid? itemId,
        Guid? serial,
        string itemName,
        out string message)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        if (!cfg.ItemLockEnabled || player.Account is not { } account)
        {
            message = "Item lock is disabled.";
            return false;
        }

        var added = false;
        var limitHit = false;
        this.StateStore.Update<AccountSafetyState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new AccountSafetyState();
                if (!state.Accounts.TryGetValue(account.LoginName, out var rec))
                {
                    rec = new AccountSafetyState.AccountRecord();
                    state.Accounts[account.LoginName] = rec;
                }

                var existingEntry = rec.LockedItems.FirstOrDefault(l =>
                    (itemId is { } id && id != Guid.Empty && l.ItemId == id)
                    || (serial is { } s && s != Guid.Empty && l.Serial == s)
                    || (!HasIdentity(l) && string.Equals(l.Storage, storage, StringComparison.OrdinalIgnoreCase) && l.Slot == slot));
                if (existingEntry is not null)
                {
                    existingEntry.Slot = slot;
                    existingEntry.Storage = storage;
                    existingEntry.ItemId ??= itemId;
                    existingEntry.Serial ??= serial;
                    existingEntry.UnlockAtUtc = null;
                    RemoveClearedKeys(rec, existingEntry);
                    added = true;
                    return state;
                }

                if (rec.LockedItems.Count >= Math.Max(1, cfg.MaxLockedItems))
                {
                    limitHit = true;
                    return state;
                }

                var newEntry = new AccountSafetyState.LockedItemEntry
                {
                    Storage = storage,
                    Slot = slot,
                    ItemId = itemId is { } validId && validId != Guid.Empty ? validId : null,
                    Serial = serial is { } validSerial && validSerial != Guid.Empty ? validSerial : null,
                    Name = itemName,
                };
                RemoveClearedKeys(rec, newEntry);
                rec.LockedItems.Add(newEntry);
                added = true;
                return state;
            });

        message = limitHit ? "Maximum locked items reached." : added ? "Item locked." : "Could not lock item.";
        return added;
    }

    private AccountSafetyState? ReadStateWithLegacyFallback(AccountSafetyConfiguration cfg, string? loginName = null)
    {
        var state = this.StateStore.Read<AccountSafetyState>(cfg.FileName, SectionKey);
        AccountSafetyState? merged = state;

        var legacyPath = ResolveLegacyPath(cfg);
        if (File.Exists(legacyPath))
        {
            try
            {
                var raw = File.ReadAllText(legacyPath);
                if (ParseLegacyAccountSafetyJson(raw) is { } legacy)
                {
                    merged ??= new AccountSafetyState();
                    foreach (var (login, legacyRec) in legacy.Accounts)
                    {
                        if (!merged.Accounts.TryGetValue(login, out var target))
                        {
                            target = new AccountSafetyState.AccountRecord
                            {
                                WrongTries = legacyRec.WrongTries,
                                LockedOutUntilUtc = legacyRec.LockedOutUntilUtc,
                                ClearedLegacyLocks = [.. legacyRec.ClearedLegacyLocks],
                                ExtensionData = legacyRec.ExtensionData,
                            };
                            merged.Accounts[login] = target;
                        }

                        MergeRecordLocks(target, legacyRec.LockedItems);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (JsonException)
            {
            }
        }

        if (this.FeatureStatePayloadLoader is { } loader && !string.IsNullOrWhiteSpace(loginName))
        {
            var payloadJson = loader(loginName);
            if (!string.IsNullOrWhiteSpace(payloadJson))
            {
                var featureLocks = ParseFeatureStateLocks(payloadJson);
                if (featureLocks.Count > 0)
                {
                    merged ??= new AccountSafetyState();
                    if (!merged.Accounts.TryGetValue(loginName, out var target))
                    {
                        target = new AccountSafetyState.AccountRecord();
                        merged.Accounts[loginName] = target;
                    }

                    MergeRecordLocks(target, featureLocks);
                }
            }
        }

        return merged;
    }

    private void UpdateLockedItemLocation(Player player, Item item)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        if (!cfg.ItemLockEnabled || player.Account is not { } account)
        {
            return;
        }

        var snapshot = this.StateStore.Read<AccountSafetyState>(cfg.FileName, SectionKey);
        if (snapshot is null
            || !snapshot.Accounts.TryGetValue(account.LoginName, out var existingRec)
            || !existingRec.LockedItems.Any(e => MatchesItemIdentity(e, item)))
        {
            return;
        }

        this.StateStore.Update<AccountSafetyState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new AccountSafetyState();
                if (!state.Accounts.TryGetValue(account.LoginName, out var rec))
                {
                    return state;
                }

                var entry = rec.LockedItems.FirstOrDefault(e => MatchesItemIdentity(e, item));
                if (entry is not null)
                {
                    entry.Slot = item.ItemSlot;
                }

                return state;
            });
    }

    private sealed class SessionUnlock
    {
        public DateTime? UnlockedUntilUtc { get; set; }
    }
}
