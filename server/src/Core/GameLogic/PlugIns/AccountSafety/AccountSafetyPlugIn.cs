// <copyright file="AccountSafetyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;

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
        if (this.IsItemLocked(player, "inventory", item.ItemSlot))
        {
            cancelArgs.Cancel = true;
            player.ShowMessage(() => player.GetText("This item is locked. Unlock it first.", "Vật phẩm này đang bị khóa. Hãy mở khóa trước."), Interfaces.MessageType.BlueNormal);
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask ItemMovedAsync(Player player, Item item)
    {
        if (player.SelectedCharacter is not null)
        {
            await this.SendStateAsync(player, requested: false, eventNotice: null).ConfigureAwait(false);
        }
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

    /// <summary>Sets or updates the 4-digit vault PIN on <paramref name="player"/>'s account.</summary>
    public bool SetPin(Player player, string pin, out string message)
    {
        if (player.Account is not { } account)
        {
            message = "No account.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(pin) || pin.Length != 4 || !pin.All(char.IsAsciiDigit))
        {
            message = "PIN must be exactly 4 digits.";
            return false;
        }

        account.VaultPassword = HashPin(pin);
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var session = this._unlocks.GetValue(player, _ => new());
        session.UnlockedUntilUtc = cfg.UnlockedMinutes > 0
            ? player.GameContext.Clock.UtcNow.AddMinutes(cfg.UnlockedMinutes)
            : DateTime.MaxValue;
        message = "Vault PIN set.";
        return true;
    }

    /// <summary>Verifies <paramref name="pin"/> and unlocks the session if valid.</summary>
    public bool TryUnlockSession(Player player, string pin, out string message)
    {
        if (player.Account is not { } account)
        {
            message = "No account.";
            return false;
        }

        if (string.IsNullOrEmpty(account.VaultPassword))
        {
            message = "No PIN is configured.";
            return true;
        }

        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var ok = false;
        var lockedOut = false;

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
                    lockedOut = true;
                    return state;
                }

                if (VerifyPinHash(pin, account.VaultPassword))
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

        if (lockedOut)
        {
            message = "Too many wrong PIN attempts. Try again later.";
            return false;
        }

        if (!ok)
        {
            message = "Incorrect PIN.";
            return false;
        }

        var session = this._unlocks.GetValue(player, _ => new());
        session.UnlockedUntilUtc = cfg.UnlockedMinutes > 0
            ? now.AddMinutes(cfg.UnlockedMinutes)
            : DateTime.MaxValue;
        message = "Account unlocked.";
        return true;
    }

    /// <summary>Locks the item at <paramref name="slot"/> in <paramref name="storage"/>.</summary>
    public bool TryLockItem(Player player, string storage, byte slot, string itemName, out string message)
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

                var existingEntry = rec.LockedItems.FirstOrDefault(l => string.Equals(l.Storage, storage, StringComparison.OrdinalIgnoreCase) && l.Slot == slot);
                if (existingEntry is not null)
                {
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
                    Name = itemName,
                });
                added = true;
                return state;
            });

        message = limitHit ? "Maximum locked items reached." : added ? "Item locked." : "Could not lock item.";
        return added;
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

                var entry = rec.LockedItems.FirstOrDefault(l => string.Equals(l.Storage, storage, StringComparison.OrdinalIgnoreCase) && l.Slot == slot);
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

    /// <summary>Checks whether the item at <paramref name="slot"/> in <paramref name="storage"/> is currently locked.</summary>
    public bool IsItemLocked(Player player, string storage, byte slot)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        if (!cfg.ItemLockEnabled || player.Account is not { } account)
        {
            return false;
        }

        var state = this.StateStore.Read<AccountSafetyState>(cfg.FileName, SectionKey);
        if (state is null || !state.Accounts.TryGetValue(account.LoginName, out var rec))
        {
            return false;
        }

        var entry = rec.LockedItems.FirstOrDefault(l => string.Equals(l.Storage, storage, StringComparison.OrdinalIgnoreCase) && l.Slot == slot);
        if (entry is null)
        {
            return false;
        }

        return entry.UnlockAtUtc is null || player.GameContext.Clock.UtcNow < entry.UnlockAtUtc.Value;
    }

    /// <summary>Sends the <c>HnmoAccountSafetyState</c> camelCase JSON snapshot to <paramref name="player"/>.</summary>
    public async ValueTask SendStateAsync(Player player, bool requested, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new AccountSafetyConfiguration();
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<AccountSafetyState>(cfg.FileName, SectionKey);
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

    private static string HashPin(string pin)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("hnmo-pin:" + pin));
        return Convert.ToHexStringLower(hash);
    }

    private static bool VerifyPinHash(string pin, string storedHash)
        => string.Equals(HashPin(pin), storedHash, StringComparison.OrdinalIgnoreCase);

    private sealed class SessionUnlock
    {
        public DateTime? UnlockedUntilUtc { get; set; }
    }
}
