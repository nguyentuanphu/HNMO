// <copyright file="Player.Storages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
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

    /// <summary>Opens the vault for good, after the right number was given.</summary>
    internal void UnlockVault() => this._unlockedVault = this.Account;

    /// <summary>Gets one of the storages.</summary>
    /// <param name="storage">Which one.</param>
    /// <returns>The storage; <c>null</c> if the player can't use it now.</returns>
    /// <remarks>What was left in the window of an NPC can only be taken out while such a window is open.</remarks>
    internal Storage? GetStorage(Storages storage) => storage switch
    {
        Storages.Inventory => this._loaded?.Inventory,
        Storages.PersonalStore => this._loaded?.Shop,
        Storages.Vault => this.IsTalkingAt(x => x == NpcWindow.VaultStorage) ? this.Vault as Storage : null,
        Storages.Trade => this.IsOffering ? this._loaded?.Temporary : null,
        Storages.ChaosMachine => this.BackupInventory is not null && this.IsTalkingAt(NpcWindows.IsCrafting) ? this._loaded?.Temporary : null,
        _ => null,
    };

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

    /// <summary>Ends a dialog.</summary>
    /// <returns>The NPC; <c>null</c> if there was no dialog.</returns>
    /// <remarks>What was put into the window of the NPC stays there. It comes back to the bag when the character leaves.</remarks>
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
            || loaded.Attributes[attribute] >= ItemRequirements.GetValue(facts, x.Second, profile));
    }

    private bool IsTalkingAt(Func<NpcWindow, bool> condition)
        => this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened && this.OpenedNpc is { } npc && condition(npc.Definition.NpcWindow);

    /// <summary>Shows it to everybody nearby, in the order of the changes.</summary>
    /// <remarks>Unconfirmed: the player itself isn't told, and it's also shown when a change is taken back.</remarks>
    private void OnEquippedItemsChanged(object? sender, EquippedItemsChangedEventArgs e)
    {
        this._appearanceNotices.Add(() => this.ForEachWorldObserverAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(this, e.Item, e.IsEquipped), false));
        this._appearanceNotices.Start();
    }
}
