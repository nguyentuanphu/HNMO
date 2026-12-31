// <copyright file="InventoryStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.GameLogic.Views.World;
using HNMO.PlugIns;
using static HNMO.DataModel.InventoryConstants;

/// <summary>
/// The storage of an inventory of a player, which also contains equippable slots. This class also manages the powerups which get created by equipped items.
/// </summary>
public class InventoryStorage : Storage, IInventoryStorage
{
    private readonly IGameContext _gameContext;

    private readonly Player _player;

    /// <summary>
    /// Serializes the updates of the power-ups. Several monsters which hit the player at the same time wear out the
    /// equipment on their own threads, and an update removes the old power-ups before it adds the new ones.
    /// </summary>
    private readonly Lock _powerUpLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="InventoryStorage" /> class.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="context">The game context.</param>
    public InventoryStorage(Player player, IGameContext context)
        : base(
            GetInventorySize(0),
            EquippableSlotsCount,
            0,
            new ItemStorageAdapter(player.SelectedCharacter?.Inventory ?? throw Error.NotInitializedProperty(player, "SelectedCharacter.Inventory"), FirstEquippableItemSlotIndex, player.InventorySize),
            throwOnOverflow: false)
    {
        this._player = player;
        this.EquippedItemsChanged += async eventArgs => await this.UpdateItemsOnChangeAsync(eventArgs.Item, eventArgs.IsEquipped).ConfigureAwait(false);
        this._gameContext = context;

        var combinedOverflow = new List<Item>(base.OverflowItems);
        if (player.SelectedCharacter.InventoryExtensions > 0)
        {
            var extensions = new List<Storage>(player.SelectedCharacter.InventoryExtensions);

            var sizePerExtension = RowsOfOneExtension * RowSize;
            for (int i = 0; i < player.SelectedCharacter.InventoryExtensions; i++)
            {
                var offset = FirstExtensionItemSlotIndex + (i * sizePerExtension);
                var extension = new Storage(sizePerExtension, 0, offset, this.ItemStorage, throwOnOverflow: false);
                extensions.Add(extension);
                if (extension.OverflowItems.Count > 0)
                {
                    combinedOverflow.AddRange(extension.OverflowItems);
                }
            }

            this.Extensions = extensions;
        }

        if (combinedOverflow.Count > 0)
        {
            var unresolved = new List<Item>();
            foreach (var item in combinedOverflow)
            {
                if (!this.TryPlaceExistingItemInAnyFreeSlot(item))
                {
                    unresolved.Add(item);
                }
            }

            this.OverflowItems = unresolved.AsReadOnly();
        }

        this.InitializePowerUps();
    }

    /// <summary>
    /// Gets the items that could not fit into the inventory or any of its extensions during initialization.
    /// </summary>
    public new IReadOnlyList<Item> OverflowItems { get; } = [];

    /// <inheritdoc/>
    public event AsyncEventHandler<ItemEventArgs>? EquippedItemsChanged;

    /// <inheritdoc/>
    public IEnumerable<Item> EquippedItems
    {
        get
        {
            for (int i = FirstEquippableItemSlotIndex; i <= LastEquippableItemSlotIndex; i++)
            {
                if (this.ItemArray[i] is not null)
                {
                    yield return this.ItemArray[i]!;
                }
            }
        }
    }

    /// <inheritdoc/>
    public Item? EquippedAmmunitionItem
    {
        get
        {
            if (this.ItemArray[LeftHandSlot] is { } leftItem && (leftItem.Definition?.IsAmmunition ?? false))
            {
                return leftItem;
            }

            if (this.ItemArray[RightHandSlot] is { } rightItem && (rightItem.Definition?.IsAmmunition ?? false))
            {
                return rightItem;
            }

            return null;
        }
    }

    /// <inheritdoc />
    /// <remarks>Additionally we need to make a temporary item persistent with the context of the player.</remarks>
    public override async ValueTask<bool> AddItemAsync(byte slot, Item item)
    {
        Item? convertedItem = null;
        if (item is TemporaryItem temporaryItem)
        {
            convertedItem = temporaryItem.MakePersistent(this._player.PersistenceContext);
        }

        var success = await base.AddItemAsync(slot, convertedItem ?? item).ConfigureAwait(false);
        if (!success && convertedItem != null)
        {
            this._player.PersistenceContext.Detach(convertedItem);
        }

        if (success)
        {
            var isEquippedItem = this.IsWearingSlot(slot);
            if (isEquippedItem)
            {
                await this.RaiseEquippedItemsChangedAsync(convertedItem ?? item, true).ConfigureAwait(false);
            }

            this.UpdateBagCharmPowerUps();
            await TalismanPlugIn.RefreshAsync(this._player).ConfigureAwait(false);
        }

        return success;
    }

    /// <inheritdoc />
    public override async ValueTask RemoveItemAsync(Item item)
    {
        var isEquippedItem = this.IsWearingSlot(item.ItemSlot);
        await base.RemoveItemAsync(item).ConfigureAwait(false);
        if (isEquippedItem)
        {
            await this.RaiseEquippedItemsChangedAsync(item, false).ConfigureAwait(false);
        }

        this.UpdateBagCharmPowerUps();
        await TalismanPlugIn.RefreshAsync(this._player).ConfigureAwait(false);
    }

    /// <summary>
    /// Raises the <see cref="EquippedItemsChanged"/> event.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="isEquipped">Whether <paramref name="item"/> is equipped or not.</param>
    /// <param name="hasDurabilityFactorChanged">Whether <paramref name="item"/>'s durability factor has changed or not.</param>
    /// <returns>True, if successful.</returns>
    public async ValueTask RaiseEquippedItemsChangedAsync(Item item, bool isEquipped, bool hasDurabilityFactorChanged = false)
    {
        var eventHandler = this.EquippedItemsChanged;
        if (eventHandler is null)
        {
            return;
        }

        var eventArgs = new ItemEventArgs(item, isEquipped, hasDurabilityFactorChanged);
        foreach (AsyncEventHandler<ItemEventArgs> handler in eventHandler.GetInvocationList())
        {
            await handler(eventArgs).ConfigureAwait(false);
        }
    }

    private static bool IsStoreSlot(int slot) => slot >= FirstStoreItemSlotIndex && slot < FirstStoreItemSlotIndex + StoreSize;

    private bool IsWearingSlot(int slot)
    {
        return slot >= FirstEquippableItemSlotIndex && slot <= LastEquippableItemSlotIndex;
    }

    private async ValueTask UpdateItemsOnChangeAsync(Item item, bool isEquipped)
    {
        this._player.OnAppearanceChanged();

        await this._player.ForEachWorldObserverAsync<IAppearanceChangedPlugIn>(
            p => p.AppearanceChangedAsync(this._player, item, isEquipped),
            false).ConfigureAwait(false); // in my tests it was not needed to send the appearance to the own players client.

        lock (this._powerUpLock)
        {
            if (this._player.Attributes is not { } attributes)
            {
                return;
            }

            RemoveItemPowerUps(attributes, item);
            if (this.EquippedItems.Contains(item))
            {
                attributes.ItemPowerUps[item] = this._gameContext.ItemPowerUpFactory.GetPowerUps(item, attributes).ToList();

                // reset player equipped ammunition amount
                if (this.EquippedAmmunitionItem is { } ammoItem)
                {
                    attributes[Stats.AmmunitionAmount] = (float)ammoItem.Durability;
                }
            }

            this.UpdateSetPowerUps();
            this.ActivateEquippedPowerUps();
        }
    }

    /// <summary>
    /// Refreshes the power-ups of an equipped item after passive skill attributes change.
    /// </summary>
    /// <param name="item">The equipped item.</param>
    internal void RefreshEquippedItemPowerUps(Item item)
    {
        lock (this._powerUpLock)
        {
            if (this._player.Attributes is not { } attributes || !this.EquippedItems.Contains(item))
            {
                return;
            }

            RemoveItemPowerUps(attributes, item);
            attributes.ItemPowerUps[item] = this._gameContext.ItemPowerUpFactory.GetPowerUps(item, attributes).ToList();
        }
    }

    /// <summary>
    /// Re-evaluates all equipped item and set power-ups against the player's current requirements.
    /// </summary>
    internal void RefreshEquippedPowerUps()
    {
        lock (this._powerUpLock)
        {
            if (this._player.Attributes is not { } attributes || this._gameContext?.ItemPowerUpFactory is null)
            {
                return;
            }

            foreach (var item in this.EquippedItems)
            {
                RemoveItemPowerUps(attributes, item);
            }

            this.UpdateSetPowerUps();
            this.ActivateEquippedPowerUps();
        }
    }

    /// <summary>
    /// Gives the worn items which had no power their power-ups, as soon as the player fulfills their requirements. Has to be
    /// called when something raised a stat or the level.
    /// </summary>
    internal void ActivateEquippedPowerUps()
    {
        lock (this._powerUpLock)
        {
            if (this._player.Attributes is not { } attributes || this._gameContext?.ItemPowerUpFactory is not { } factory)
            {
                return;
            }

            // The power-ups of an item or a set can give the strength which another item needs.
            while (this.EquippedItems.Where(item => !attributes.ItemPowerUps.ContainsKey(item) && this._player.CompliesRequirements(item)).ToList() is { Count: > 0 } items)
            {
                foreach (var item in items)
                {
                    attributes.ItemPowerUps[item] = factory.GetPowerUps(item, attributes).ToList();
                }

                this.UpdateSetPowerUps();
            }
        }
    }

    private static void RemoveItemPowerUps(ItemAwareAttributeSystem attributes, Item item)
    {
        if (!attributes.ItemPowerUps.Remove(item, out var powerUps))
        {
            return;
        }

        foreach (var powerUp in powerUps)
        {
            powerUp.Dispose();
        }
    }

    private void InitializePowerUps()
    {
        if (this._player.Attributes is null)
        {
            throw new InvalidOperationException("The player's AttributeSystem is not set yet.");
        }

        foreach (var powerUp in this._player.Attributes.ItemPowerUps.Values.SelectMany(p => p).ToList())
        {
            powerUp.Dispose();
        }

        this._player.Attributes.ItemPowerUps.Clear();
        if (this._gameContext?.ItemPowerUpFactory is not null)
        {
            this.UpdateSetPowerUps();
            this.ActivateEquippedPowerUps();
            this.UpdateBagCharmPowerUps();
        }
        else
        {
            this._player.Logger.LogError("item power up factory not available during initialization of the inventory.");
        }
    }

    /// <summary>
    /// Updates the power-ups of the charms in the bag. Of several charms of a kind, only one counts, and the ones
    /// which are offered in the personal store don't.
    /// </summary>
    private void UpdateBagCharmPowerUps()
    {
        lock (this._powerUpLock)
        {
            if (this._player.Attributes is not { } attributes || this._gameContext?.ItemPowerUpFactory is not { } factory)
            {
                return;
            }

            var charms = this.Items
                .Where(item => item.IsBagCharm() && item.Durability > 0 && !this.IsWearingSlot(item.ItemSlot) && !IsStoreSlot(item.ItemSlot))
                .GroupBy(item => item.Definition!)
                .Select(group => group.FirstOrDefault(attributes.ItemPowerUps.ContainsKey) ?? group.First())
                .ToHashSet();

            foreach (var (item, powerUps) in attributes.ItemPowerUps.Where(entry => entry.Key.IsBagCharm() && !charms.Contains(entry.Key)).ToList())
            {
                attributes.ItemPowerUps.Remove(item);
                foreach (var powerUp in powerUps)
                {
                    powerUp.Dispose();
                }
            }

            foreach (var item in charms.Where(item => !attributes.ItemPowerUps.ContainsKey(item)))
            {
                attributes.ItemPowerUps.Add(item, factory.GetPowerUps(item, attributes).ToList());
            }
        }
    }

    private void UpdateSetPowerUps()
    {
        if (this._player.Attributes is null)
        {
            throw new InvalidOperationException("The players AttributeSystem is not set yet.");
        }

        if (this._player.Attributes.ItemSetPowerUps is not null)
        {
            foreach (var powerUp in this._player.Attributes.ItemSetPowerUps)
            {
                powerUp.Dispose();
            }
        }

        var factory = this._gameContext.ItemPowerUpFactory;
        this._player.Attributes.ItemSetPowerUps = factory.GetSetPowerUps(
            this.EquippedItems.Where(this._player.Attributes.ItemPowerUps.ContainsKey),
            this._player.Attributes,
            this._player.GameContext.Configuration).ToList();
    }
}
