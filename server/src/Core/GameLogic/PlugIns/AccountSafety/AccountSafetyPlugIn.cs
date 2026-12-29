// <copyright file="AccountSafetyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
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

    /// <summary>Finds the active <see cref="AccountSafetyPlugIn"/> on <paramref name="context"/>.</summary>
    public static AccountSafetyPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<AccountSafetyPlugIn>();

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

                var entry = FindMatchingEntry(rec.LockedItems, storage, slot, item);
                if (entry is null)
                {
                    return state;
                }

                found = true;
                if (cfg.UnlockWaitHours <= 0)
                {
                    rec.LockedItems.Remove(entry);
                }
                else
                {
                    entry.UnlockAtUtc = now.AddHours(cfg.UnlockWaitHours);
                }

                return state;
            });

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

        var state = this.ReadStateWithLegacyFallback(cfg);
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

        var state = this.ReadStateWithLegacyFallback(cfg);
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
        var state = this.ReadStateWithLegacyFallback(cfg);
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
                    added = true;
                    return state;
                }

                if (rec.LockedItems.Count >= Math.Max(1, cfg.MaxLockedItems))
                {
                    limitHit = true;
                    return state;
                }

                rec.LockedItems.Add(new AccountSafetyState.LockedItemEntry
                {
                    Storage = storage,
                    Slot = slot,
                    ItemId = itemId is { } validId && validId != Guid.Empty ? validId : null,
                    Serial = serial is { } validSerial && validSerial != Guid.Empty ? validSerial : null,
                    Name = itemName,
                });
                added = true;
                return state;
            });

        message = limitHit ? "Maximum locked items reached." : added ? "Item locked." : "Could not lock item.";
        return added;
    }

    private AccountSafetyState? ReadStateWithLegacyFallback(AccountSafetyConfiguration cfg)
    {
        var state = this.StateStore.Read<AccountSafetyState>(cfg.FileName, SectionKey);
        var legacyPath = string.Equals(Path.GetFileName(cfg.FileName), "account-safety.json", StringComparison.OrdinalIgnoreCase)
            ? cfg.FileName
            : Path.Combine(Path.GetDirectoryName(cfg.FileName) ?? string.Empty, "account-safety.json");
        if (!File.Exists(legacyPath))
        {
            return state;
        }

        try
        {
            var raw = File.ReadAllText(legacyPath);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return state;
            }

            var merged = state ?? new AccountSafetyState();
            AccountSafetyState? legacy = null;
            if (doc.RootElement.TryGetProperty("accounts", out _) || doc.RootElement.TryGetProperty("Accounts", out _))
            {
                legacy = JsonSerializer.Deserialize<AccountSafetyState>(raw, LegacyJsonOptions);
            }
            else
            {
                var flat = JsonSerializer.Deserialize<Dictionary<string, AccountSafetyState.AccountRecord>>(raw, LegacyJsonOptions);
                if (flat is not null)
                {
                    legacy = new AccountSafetyState { Accounts = new(flat, StringComparer.OrdinalIgnoreCase) };
                }
            }

            if (legacy is null)
            {
                return merged;
            }

            foreach (var (login, legacyRec) in legacy.Accounts)
            {
                if (!merged.Accounts.TryGetValue(login, out var target))
                {
                    merged.Accounts[login] = legacyRec;
                    continue;
                }

                foreach (var entry in legacyRec.LockedItems)
                {
                    var exists = target.LockedItems.Any(e =>
                        (entry.ItemId is { } id && id != Guid.Empty && e.ItemId == id)
                        || (entry.Serial is { } serial && serial != Guid.Empty && e.Serial == serial)
                        || (!HasIdentity(e) && !HasIdentity(entry)
                            && string.Equals(e.Storage, entry.Storage, StringComparison.OrdinalIgnoreCase)
                            && e.Slot == entry.Slot));
                    if (!exists)
                    {
                        target.LockedItems.Add(entry);
                    }
                }
            }

            return merged;
        }
        catch (IOException)
        {
            return state;
        }
        catch (JsonException)
        {
            return state;
        }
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
