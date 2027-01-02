// <copyright file="Player.Storages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;

/// <content>The storages of the player, and the dialogs in which they are used.</content>
public partial class Player
{
    private readonly WorkQueue _appearanceNotices = new();
    private volatile Account? _unlockedVault;

    /// <summary>Gets the NPC with whom the player is talking.</summary>
    public NonPlayerCharacter? OpenedNpc { get; private set; }

    /// <summary>Gets a value indicating whether the vault needs its number first.</summary>
    /// <remarks>Unconfirmed: it's asked for once after the login.</remarks>
    public bool IsVaultLocked => this.Account is { VaultPassword.Length: > 0 } account && this._unlockedVault != account;

    /// <summary>Gets a value indicating whether the player is in a trade in which it can still change the offer.</summary>
    internal bool IsOffering => this.TradeSession is not null
        && this.BackupInventory is not null
        && (this.PlayerState.CurrentState == GameLogic.PlayerState.TradeOpened || this.PlayerState.CurrentState == GameLogic.PlayerState.TradeButtonPressed);

    /// <summary>Gets or sets a value indicating whether the player is disconnecting solely to hand off to an offline session.</summary>
    internal bool IsHandingOffToOffline { get; set; }

    /// <summary>Gets a value indicating whether the player currently has items detached in a trade or crafting window.</summary>
    internal bool HasOfferedItems => this.BackupInventory is not null || this.TradeSession is not null || this._loaded?.Temporary.Items.Count > 0;

    /// <summary>Gets the merchant with whom the player is dealing.</summary>
    internal NonPlayerCharacter? Merchant => this.IsAlive && this.IsTalkingAt(NpcWindows.IsStore) ? this.OpenedNpc : null;

    /// <summary>Opens the vault of the account. The caller checks whether that's allowed.</summary>
    /// <returns>The vault; <c>null</c> without a character in the world.</returns>
    public IStorage? OpenVault()
    {
        lock (this._lock)
        {
            if (this._loaded is null || this.Account is not { } account)
            {
                return null;
            }

            account.Vault ??= this.PersistenceContext.CreateNew<ItemStorage>();
            return this.Vault = new Storage(account.IsVaultExtended ? StorageLayout.ExtendedVault : StorageLayout.Vault, account.Vault);
        }
    }

    /// <summary>Closes the vault.</summary>
    public void CloseVault()
    {
        lock (this._lock)
        {
            this.Vault = null;
        }
    }

    /// <summary>Puts money from the bag into the vault.</summary>
    /// <param name="amount">The amount.</param>
    /// <returns><c>false</c> if the player doesn't have it, if it's too much for the vault, or if the vault isn't open; then nothing changes.</returns>
    /// <remarks>It has to be called by whoever has the turn to change stored data. Unconfirmed: a locked vault takes money too.</remarks>
    public bool TryDepositVaultMoney(int amount)
    {
        var moved = !this.IsLeaving
            && this.GetStorage(GameLogic.Storages.Vault) is { } vault
            && this._loaded is { } loaded
            && Storage.TryMoveMoney(loaded.Inventory.ItemStorage, vault.ItemStorage, amount, this.GameContext.Configuration.MaximumVaultMoney is > 0 and var maximum ? maximum : int.MaxValue);
        if (moved && amount > 0)
        {
            ActivityLog.ActivityLogEmitter.EmitVaultZenTransfer(this, amount, isDeposit: true);
        }

        return moved;
    }

    /// <summary>Takes money out of the vault.</summary>
    /// <param name="amount">The amount.</param>
    /// <returns><c>false</c> if it isn't there, if it's too much for the bag, or if the vault is locked or isn't open; then nothing changes.</returns>
    /// <remarks>It has to be called by whoever has the turn to change stored data.</remarks>
    public bool TryTakeVaultMoney(int amount)
    {
        var moved = !this.IsLeaving
            && !this.IsVaultLocked
            && this.GetStorage(GameLogic.Storages.Vault) is { } vault
            && this._loaded is { } loaded
            && Storage.TryMoveMoney(vault.ItemStorage, loaded.Inventory.ItemStorage, amount, this.MaximumMoney);
        if (moved && amount > 0)
        {
            ActivityLog.ActivityLogEmitter.EmitVaultZenTransfer(this, amount, isDeposit: false);
        }

        return moved;
    }

    /// <summary>Reverses a vault money transfer whose save failed, bypassing vault lock and leaving checks.</summary>
    /// <param name="amount">The amount that was moved.</param>
    /// <param name="wasDeposit"><c>true</c> if the failed transfer moved money from inventory into the vault; <c>false</c> for the reverse.</param>
    /// <returns><c>true</c> if the money was restored.</returns>
    public bool TryRollbackVaultMoney(int amount, bool wasDeposit)
    {
        if (this.Vault is not { } vault || this._loaded is not { } loaded)
        {
            return false;
        }

        return wasDeposit
            ? Storage.TryMoveMoney(vault.ItemStorage, loaded.Inventory.ItemStorage, amount, this.MaximumMoney)
            : Storage.TryMoveMoney(loaded.Inventory.ItemStorage, vault.ItemStorage, amount, this.GameContext.Configuration.MaximumVaultMoney is > 0 and var maximum ? maximum : int.MaxValue);
    }

    /// <summary>Gets one of the storages.</summary>
    /// <param name="storage">Which one.</param>
    /// <returns>The storage; <c>null</c> if the player can't use it now.</returns>
    /// <remarks>What was left in the window of an NPC can only be taken out while such a window is open.</remarks>
    public Storage? GetStorage(Storages storage) => storage switch
    {
        Storages.Inventory => this._loaded?.Inventory,
        Storages.PersonalStore => this._loaded?.Shop,
        Storages.Vault => this.IsTalkingAt(x => x == NpcWindow.VaultStorage) ? this.Vault as Storage : null,
        Storages.Trade => this.IsOffering ? this._loaded?.Temporary : null,
        Storages.ChaosMachine => this.BackupInventory is not null && this.IsTalkingAt(NpcWindows.IsCrafting) ? this._loaded?.Temporary : null,
        _ => null,
    };

    /// <summary>Opens the vault for good, after the right number was given.</summary>
    internal void UnlockVault() => this._unlockedVault = this.Account;

    /// <summary>Re-locks the vault for this session.</summary>
    internal void LockVault() => this._unlockedVault = null;

    /// <summary>Saves this player and <paramref name="other"/> atomically inside a single transaction.</summary>
    /// <param name="other">The trade partner.</param>
    /// <returns>The atomic trade save result.</returns>
    internal ValueTask<TradeSaveResult> TrySavePairAsync(Player other) => this._persistence.TrySavePairAsync(other._persistence);

    /// <summary>Gives an item its whole durability back.</summary>
    /// <param name="item">The item, which is in the inventory.</param>
    internal void Repair(Item item)
    {
        if (this._loaded is not { } loaded)
        {
            return;
        }

        lock (loaded.Inventory.ItemStorage)
        {
            item.Durability = this.GameContext.ItemPrices.GetMaximumDurability(item);
        }

        // Otherwise it would be broken again, but paid, if the player leaves without closing the dialog.
        this.BackupInventory?.Keep(item);
        loaded.Attributes.Refresh(item);
        this.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, false));
    }

    /// <summary>Calculates again what a worn item gives, after a change of the item.</summary>
    /// <param name="item">The item.</param>
    internal void RefreshPowerUps(Item item) => this._loaded?.Attributes.Refresh(item);

    /// <summary>Begins a dialog. The state is already the right one.</summary>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>false</c> if the player has left the world meanwhile.</returns>
    internal bool TryOpenDialog(NonPlayerCharacter npc)
    {
        lock (this._lock)
        {
            if (this._loaded is not { IsLeaving: false } || this._currentMap != npc.CurrentMap)
            {
                return false;
            }

            this.OpenedNpc = npc;
            return true;
        }
    }

    /// <summary>Remembers what the player has, before an NPC works with it.</summary>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>false</c> if the dialog has ended meanwhile.</returns>
    internal bool TryBackUp(NonPlayerCharacter npc)
    {
        lock (this._lock)
        {
            if (this._loaded is not { } loaded || this.OpenedNpc != npc)
            {
                return false;
            }

            this.BackupInventory = new(loaded.Inventory, loaded.Temporary);
            return true;
        }
    }

    /// <summary>Updates the crafting backup after a mix, or clears a stale non-trade backup if the dialog closed mid-mix.</summary>
    /// <param name="npc">The crafting NPC.</param>
    /// <returns><c>true</c> if the backup was refreshed for the still-open dialog; <c>false</c> if the dialog had closed.</returns>
    internal bool TrySyncMixBackup(NonPlayerCharacter npc)
    {
        lock (this._lock)
        {
            if (this._loaded is not { } loaded || this.OpenedNpc != npc)
            {
                if (this.TradeSession is null)
                {
                    this.BackupInventory = null;
                }

                return false;
            }

            this.BackupInventory = new(loaded.Inventory, loaded.Temporary);
            return true;
        }
    }

    /// <summary>Ends a dialog.</summary>
    /// <returns>The NPC; <c>null</c> if there was no dialog.</returns>
    /// <remarks>
    /// What was put into the window of the NPC stays there. It comes back to the bag when the character leaves. Missing: a save before that
    /// doesn't know these items, so they are lost if the server fails until then. The same goes for the offer of an open trade.
    /// </remarks>
    internal NonPlayerCharacter? CloseDialog()
    {
        lock (this._lock)
        {
            var npc = this.OpenedNpc;
            if (npc is not null)
            {
                (this.OpenedNpc, this.Vault, this.BackupInventory) = (null, null, null);
            }

            return npc;
        }
    }

    /// <summary>Checks whether the character can wear an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if its class and its values are enough.</returns>
    /// <remarks>Unconfirmed: an item without any class can't be worn, and the leadership for a dark raven is only asked if its definition does.</remarks>
    internal bool CanWear(Item item)
    {
        if (this._loaded is not { } loaded || item.Definition is not { } definition || !definition.QualifiedCharacters.Contains(loaded.Character.CharacterClass!))
        {
            return false;
        }

        var settings = this.GameContext.ItemStatSettings;
        var facts = new ItemFacts(item, settings);
        var profile = settings.Get(definition).Requirements;
        return definition.Requirements.Zip(facts.Requirements).All(x => x.First.Attribute is not { } attribute
            || loaded.Attributes[ItemKinds.GetComparedAttribute(attribute)] >= ItemRequirements.GetValue(facts, x.Second, profile));
    }

    /// <summary>Takes durability from a worn item. The client is told when the whole number changes.</summary>
    /// <param name="item">The item.</param>
    /// <param name="loss">The loss.</param>
    internal void WearOff(Item item, double loss) => this._loaded?.Fight.WearOff(item.ItemSlot, loss);

    /// <summary>
    /// Takes an item, or a part of its amount, out of the bag for good, and saves that at once. So nothing exists twice when it's given
    /// to somebody else afterwards, even if the server stops in between.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="amount">The amount; <c>null</c> for the whole item.</param>
    /// <returns><c>false</c> if that wasn't possible. Then the bag has the same content as before.</returns>
    /// <remarks>Only the one who has the turn of the persistence may call it.</remarks>
    internal async ValueTask<bool> TryUseUpAsync(Item item, int? amount = null)
    {
        if (this._loaded is not { Inventory: { } inventory })
        {
            return false;
        }

        if (amount is not null)
        {
            item.Durability -= amount.Value;
            if (await this.SaveProgressAsync().ConfigureAwait(false))
            {
                this.BackupInventory?.Keep(item);
                return true;
            }

            item.Durability += amount.Value;
            return false;
        }

        var slot = item.ItemSlot;
        if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            return false;
        }

        // The values are read before, because a deleted item may lose its options.
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        await this.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        if (await this.SaveProgressAsync().ConfigureAwait(false))
        {
            this.BackupInventory?.Remove(item);
            return true;
        }

        await inventory.AddItemAsync(slot, this.CreateStoredItem(copy)).ConfigureAwait(false);
        return false;
    }

    /// <summary>Takes an item, or a part of its amount, out of the bag and gives it to somebody else, or something else for it.</summary>
    /// <param name="item">The item.</param>
    /// <param name="amount">The amount; <c>null</c> for the whole item.</param>
    /// <param name="give">Gives it. If that isn't possible, the result is <c>false</c>, or it fails.</param>
    /// <returns><c>false</c> if nothing was given. Then the bag has the same content as before.</returns>
    /// <remarks>Only the one who has the turn of the persistence may call it.</remarks>
    internal async ValueTask<bool> TryGiveAwayAsync(Item item, int? amount, Func<ValueTask<bool>> give)
    {
        var (slot, copy) = (item.ItemSlot, new TemporaryItem());
        copy.AssignValues(item);
        if (!await this.TryUseUpAsync(item, amount).ConfigureAwait(false))
        {
            return false;
        }

        var isGiven = false;
        try
        {
            isGiven = await give().ConfigureAwait(false);
        }
        finally
        {
            if (!isGiven)
            {
                await TakeBackAsync().ConfigureAwait(false);
            }
        }

        return isGiven;

        async ValueTask TakeBackAsync()
        {
            if (amount is not null)
            {
                item.Durability += amount.Value;
            }
            else if (this.Inventory is { } inventory)
            {
                await inventory.AddItemAsync(slot, this.CreateStoredItem(copy)).ConfigureAwait(false);
            }

            await this.SaveProgressAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Makes an item which is saved with the character.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The item, which isn't in any storage yet.</returns>
    internal Item CreateStoredItem(Item values)
    {
        var result = this.PersistenceContext.CreateNew<Item>();
        result.AssignValues(values);
        result.EnsureSerial();
        return result;
    }

    private bool IsTalkingAt(Func<NpcWindow, bool> condition)
        => this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened && this.OpenedNpc is { } npc && condition(npc.Definition.NpcWindow);

    /// <summary>Shows it to everybody nearby, in the order of the changes.</summary>
    /// <remarks>Unconfirmed: the player itself isn't told, and it's also shown when a change is taken back.</remarks>
    private void OnEquippedItemsChanged(object? sender, EquippedItemsChangedEventArgs e)
    {
        this._appearanceNotices.Add(() => this.ForEachWorldObserverAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(this, e.Item, e.Slot, e.IsEquipped), false));
        this._appearanceNotices.Start();
    }
}
