// <copyright file="DroppedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Pathfinding;
using Nito.AsyncEx;

/// <summary>
/// An item that got dropped on the ground of a map.
/// </summary>
public sealed class DroppedItem : AsyncDisposable, ILocateable
{
    private static readonly TimeSpan TimeUntilDropIsFree = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the pickup lock. Used to synchronize pickup requests from the players.
    /// </summary>
    private readonly AsyncLock _pickupLock = new();

    private readonly DateTime _dropTimestamp = DateTime.UtcNow;

    /// <summary>
    /// Indicates if the item was persistent (exists on the database) when it was dropped.
    /// If it wasn't and we clean it up, then we don't need to delete it.
    /// </summary>
    private readonly bool _wasItemPersisted;

    /// <summary>
    /// The durability of the item when it was dropped, which is the one stored in the database.
    /// </summary>
    private readonly double _droppedDurability;

    // K3: the owners named at the drop, kept even after the drop is disposed (which clears _owners), so a bound item is
    // never free for anyone because of the timing.
    private readonly IReadOnlyList<object>? _namedOwners;

    private Player? _dropper;

    private IEnumerable<object>? _owners;

    private Timer? _removeTimer;

    private bool _availableToPick = true;

    private bool _isExpired;

    /// <summary>
    /// Initializes a new instance of the <see cref="DroppedItem" /> class.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="position">The position where the item was dropped on the map.</param>
    /// <param name="map">The map.</param>
    /// <param name="dropper">The dropper.</param>
    public DroppedItem(Item item, Point position, GameMap map, Player dropper)
        : this(item, position, map, dropper, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DroppedItem" /> class.
    /// </summary>
    /// <param name="item">The item, which should be detached from any player persistence context.</param>
    /// <param name="position">The position where the item was dropped on the map.</param>
    /// <param name="map">The map.</param>
    /// <param name="dropper">The dropper.</param>
    /// <param name="owners">The owners.</param>
    /// <param name="wasItemPersisted">If set to <c>true</c>, the item was persisted before and exists on the database.</param>
    public DroppedItem(Item item, Point position, GameMap map, Player? dropper, IEnumerable<object>? owners, bool wasItemPersisted = false)
    {
        this.Item = item;
        this.Position = position;
        this.CurrentMap = map;
        this._dropper = dropper;
        var ownerSnapshot = owners?.ToArray();
        this._owners = ownerSnapshot;
        this._namedOwners = ownerSnapshot;
        this._wasItemPersisted = wasItemPersisted;
        this.IsFromTestSpeedUp = dropper is null
            ? TestModeGameSpeed.IsEarnedAtSpeed(this._namedOwners, map)
            : TestModeGameSpeed.IsFromSpeedUp([dropper]);
        this._droppedDurability = item.Durability;
        this._removeTimer = new Timer(this.OnRemoveTimerElapsed, null, (int)map.ItemDropDuration.TotalMilliseconds, Timeout.Infinite);
    }

    /// <summary>
    /// Gets a value indicating whether nobody has picked up the item yet. It stays <c>true</c> when the item disappears by itself.
    /// </summary>
    public bool IsAvailableToPick => this._availableToPick || this._isExpired;

    /// <summary>
    /// Gets a value indicating whether a monster dropped the item when it died.
    /// </summary>
    public bool IsMonsterDrop { get; init; }

    /// <summary>
    /// Gets the item.
    /// </summary>
    public Item Item { get; }

    /// <summary>
    /// Gets a value indicating whether a test account which used the test speed-up dropped it, or it was earned while the
    /// speed-up was running (i230): real accounts can't pick it up.
    /// </summary>
    public bool IsFromTestSpeedUp { get; }

    /// <inheritdoc />
    public Point Position { get; set; }

    /// <summary>
    /// Gets or sets the identifier.
    /// </summary>
    public ushort Id { get; set; }

    /// <inheritdoc/>
    public GameMap CurrentMap { get; }

    /// <summary>
    /// Gets a value indicating whether only the owners may ever pick the item up, also after the
    /// owner-pickup priority period.
    /// </summary>
    public bool OwnersOnly { get; init; }

    /// <summary>
    /// Gets a value indicating whether the owner-pickup priority period is still active.
    /// </summary>
    public bool IsOwnerPickupPriorityActive => DateTime.UtcNow < this._dropTimestamp.Add(TimeUntilDropIsFree);

    /// <summary>
    /// Makes the drop of an item a player loses (e.g. a mini-game's quest item at death). K3: a bound item never lies on
    /// the ground for anyone: its dropper is its only owner.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="position">The position.</param>
    /// <param name="map">The map.</param>
    /// <param name="dropper">The player who lost it.</param>
    /// <param name="participants">
    /// The only players who may pick the item up, during its whole lifetime on the ground;
    /// <c>null</c>, if anyone may.
    /// </param>
    /// <param name="wasItemPersisted">If set to <c>true</c>, the item exists on the database (see <see cref="PlayerItemExtensions.ReleaseItemForDrop"/>).</param>
    /// <returns>The dropped item.</returns>
    public static DroppedItem LostBy(Item item, Point position, GameMap map, Player dropper, IEnumerable<Player>? participants = null, bool wasItemPersisted = false)
        => item.IsBoundToOwner()
            ? new(item, position, map, dropper, dropper.GetAsEnumerable(), wasItemPersisted)
            : new(item, position, map, dropper, participants, wasItemPersisted) { OwnersOnly = participants is not null };

    /// <summary>
    /// Tries to pick the item up by the specified player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>
    /// The success.
    /// StackTarget: If the success is <c>true</c>, and this is not <c>null</c>, this dropped item was stacked on an existing item of the player inventory.
    /// </returns>
    /// <remarks>
    /// Can be overwritten, for example, for quest items which dropped only for a specific player.
    /// </remarks>
    public async ValueTask<(bool Success, Item? StackTarget)> TryPickUpByAsync(Player player)
    {
        Item? stackTarget = null;
        if (!this._availableToPick)
        {
            return (false, stackTarget);
        }

        if (this.IsFromTestSpeedUp && !TestModeGameSpeed.MayTake(player))
        {
            return (false, stackTarget);
        }

        if (this.Item.Definition!.IsBoundToCharacter && !this.IsPlayerAnOwner(player))
        {
            return (false, stackTarget);
        }

        if (this.OwnersOnly && this._namedOwners?.Contains(player) is not true)
        {
            return (false, stackTarget);
        }

        // K3: a bound item on the ground (a quest or registration reward that didn't fit the bag) is never free for
        // anyone after the owner time: only a named owner may pick it up.
        if (this._namedOwners is not null && !this._namedOwners.Contains(player) && this.Item.IsBoundToOwner())
        {
            return (false, stackTarget);
        }

        if (!this.IsPlayerAnOwner(player)
            && DateTime.UtcNow < this._dropTimestamp.Add(TimeUntilDropIsFree))
        {
            return (false, stackTarget);
        }

        if (this.Item.IsStackable())
        {
            stackTarget = player.Inventory?.Items.FirstOrDefault(i => i.CanCompletelyStackOn(this.Item));
        }

        if (stackTarget != null)
        {
            if (await this.TryStackOnItemAsync(player, stackTarget).ConfigureAwait(false))
            {
                return (true, stackTarget);
            }

            if (!this._availableToPick)
            {
                return (false, stackTarget);
            }

            stackTarget = null;
        }

        if (this.Item.IsStackable())
        {
            // The whole drop doesn't fit on any stack: fill the incomplete stack first, the rest is picked up as usual.
            await this.TryFillPartialStackAsync(player).ConfigureAwait(false);
        }

        return (await this.TryPickUpAsync(player).ConfigureAwait(false), stackTarget);
    }

    /// <summary>
    /// Determines whether the specified player is an owner of this dropped item.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if the player is an owner; otherwise, <c>false</c>.</returns>
    public bool IsPlayerAnOwner(Player player)
    {
        return this._owners?.Contains(player) ?? true;
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"{this.Id}: {this.Item} at {this.CurrentMap.Definition.Name} ({this.Position})";
    }

    /// <summary>
    /// Removes the item from the ground and deletes it, unless a player picked it up before.
    /// It's called when the item lay on the ground long enough.
    /// </summary>
    /// <returns>The task.</returns>
    internal async ValueTask ExpireAsync()
    {
        using (await this._pickupLock.LockAsync().ConfigureAwait(false))
        {
            if (!this._availableToPick)
            {
                // A player picked it up in the meantime, so the item belongs to that player and must not be deleted.
                // The pickup disposes this instance on its own.
                return;
            }

            this._isExpired = true;
            this._availableToPick = false;
        }

        await this.DisposeAndDeleteAsync(true).ConfigureAwait(false);
    }

    /// <summary>
    /// Atomically claims this ground item for rollback to the dropper's bag if neither a player
    /// nor expiry has claimed it yet, and disposes it without deleting from persistence.
    /// </summary>
    /// <returns><c>true</c> if claimed for rollback; <c>false</c> if already picked up or expired.</returns>
    internal async ValueTask<bool> TryClaimForRollbackAsync()
    {
        using (await this._pickupLock.LockAsync().ConfigureAwait(false))
        {
            if (!this._availableToPick)
            {
                return false;
            }

            this._availableToPick = false;
        }

        await this.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc/>
    protected override async ValueTask DisposeAsyncCore()
    {
        var timer = this._removeTimer;
        if (timer != null)
        {
            this._removeTimer = null;
            await timer.DisposeAsync().ConfigureAwait(false);
            await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
            this._dropper = null;
            this._owners = null;
        }

        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnRemoveTimerElapsed(object? state)
    {
        var dropper = this._dropper;
        try
        {
            await this.ExpireAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // we have to catch all errors, because it runs under a pooled thread without an additional safety net ;-)
            dropper?.Logger.LogError(ex, "Error when the dropped item expired.");
        }
    }

    private async ValueTask DisposeAndDeleteAsync(bool expired)
    {
        var player = this._dropper;
        try
        {
            await this.DisposeAsync().ConfigureAwait(false);
            if (player != null)
            {
                await this.DeleteItemAsync(player, expired).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // A failed deletion must fail neither the expiry nor the pickup, so it's only logged.
            player?.Logger.LogError(ex, "Error during DroppedItem.DisposeAndDeleteAsync");
        }
    }

    private async ValueTask<bool> TryPickUpAsync(Player player)
    {
        player.Logger.LogDebug("Player {0} tries to pick up {1}", player, this);
        var slot = player.Inventory?.CheckInvSpace(this.Item);
        if (!slot.HasValue || slot < InventoryConstants.LastEquippableItemSlotIndex)
        {
            player.Logger.LogDebug("Inventory full, Player {0}, Item {1}", player, this);
            return false;
        }

        var itemWasTemporary = this.Item is TemporaryItem;
        using (await this._pickupLock.LockAsync().ConfigureAwait(false))
        {
            if (!this._availableToPick)
            {
                player.Logger.LogDebug("Picked up by another player in the mean time, Player {0}, Item {1}", player, this);
                return false;
            }

            if (!itemWasTemporary)
            {
                // We already attach it here so that the next changes are in the context.
                this.AttachTo(player);
            }

            // After attaching, so that the context saves a serial which is assigned here.
            this.Item.EnsureSerial();

            if (!await player.Inventory!.AddItemAsync((byte)slot, this.Item).ConfigureAwait(false))
            {
                player.Logger.LogDebug("Item could not be added to the inventory, Player {0}, Item {1}", player, this);

                if (!itemWasTemporary)
                {
                    player.PersistenceContext.Detach(this.Item);
                }

                return false;
            }

            if (itemWasTemporary)
            {
                // We set the item slot in a temporary item manually, so the further logic can report to the client where the item has been added.
                // If it's temporary, it has been converted into a persistent item before it was added to the inventory. So it's different instance.
                // If it's not temporary, this step is not required because the inventory already set the ItemSlot in the same instance we're holding here.
                this.Item.ItemSlot = (byte)slot;
            }

            this._availableToPick = false;
        }

        player.Logger.LogDebug("Item '{0}' was picked up by player '{1}' and added to his inventory.", this, player);
        var dropper = this._dropper;
        await this.DisposeAsync().ConfigureAwait(false);

        if (!itemWasTemporary)
        {
            // The row of this item has no storage since it was dropped. We save right away, so it
            // doesn't stay like that until the next periodic save (or forever, if that one fails).
            player.Logger.LogInformation("Item picked up: {Player} picked up '{DroppedItem}', dropped by {Dropper}.", player, this, dropper);
            try
            {
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Couldn't save after {Player} picked up '{DroppedItem}'.", player, this);
            }
        }

        return true;
    }

    /// <summary>
    /// Attaches the item to the persistence context of the player who picks it up.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <remarks>
    /// A partial stack lowers the durability of the item while it lies on the ground, where no context tracks it.
    /// An attached item is unchanged for the context, so it's attached with the durability stored in the database and
    /// gets its current durability afterwards. This way, the context saves the lowered durability.
    /// </remarks>
    private void AttachTo(Player player)
    {
        var durability = this.Item.Durability;
        this.Item.Durability = this._droppedDurability;
        try
        {
            player.PersistenceContext.Attach(this.Item);
        }
        finally
        {
            this.Item.Durability = durability;
        }
    }

    private async ValueTask TryFillPartialStackAsync(Player player)
    {
        var partialTarget = player.Inventory?.Items.FirstOrDefault(i => this.Item.CanPartiallyStackOn(i));
        if (partialTarget is null)
        {
            return;
        }

        using (await this._pickupLock.LockAsync().ConfigureAwait(false))
        {
            if (!this._availableToPick)
            {
                return;
            }

            byte partialAmount;
            PlugIns.ActivityLog.ActivityLogPlugIn? activity;
            PlugIns.ActivityLog.ActivityItemState? before;
            lock (partialTarget)
            {
                var remainingCapacity = partialTarget.MaximumStackSize() - partialTarget.Durability;
                if (remainingCapacity <= 0 || !this.Item.CanPartiallyStackOn(partialTarget))
                {
                    return;
                }

                partialAmount = (byte)Math.Min(remainingCapacity, this.Item.Durability);
                if (partialAmount <= 0)
                {
                    return;
                }

                activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
                before = activity?.ShouldRecordFloorItem(this.Item) == true
                    ? PlugIns.ActivityLog.ActivityItemState.Capture(this.Item)
                    : null;
                partialTarget.Durability += partialAmount;
                this.Item.Durability -= partialAmount;
            }

            if (before is not null)
            {
                activity?.RecordPartialPickup(player, before, partialTarget, partialAmount);
            }
        }

        // K3: part of a bound stack went into this stack, so this stack is bound too.
        PlayerActions.Items.BoundItemInheritance.BindResults(PlayerActions.Items.BoundItemInheritance.FindBound([this.Item]), [partialTarget], "PickupStack");

        player.Logger.LogInformation("Item '{0}' partially stacked on '{1}' of player '{2}', durability of the stack is now {3}.", this, partialTarget, player, partialTarget.Durability);
        await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(partialTarget, false)).ConfigureAwait(false);

        // Like on the other stacking paths, the stack could be complete now (e.g. symbols of kundun which turn into a lost map).
        if (player.GameContext.PlugInManager.GetPlugInPoint<PlugIns.IItemStackedPlugIn>() is { } itemStackedPlugIn)
        {
            await itemStackedPlugIn.ItemStackedAsync(player, this.Item, partialTarget).ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> TryStackOnItemAsync(Player player, Item stackTarget)
    {
        player.Logger.LogDebug("Player {0} tries to pick up {1}, trying to add to an existing item at slot {2}", player, this, stackTarget.ItemSlot);
        using (await this._pickupLock.LockAsync().ConfigureAwait(false))
        {
            lock (stackTarget)
            {
                if (!this._availableToPick)
                {
                    player.Logger.LogDebug("Picked up by another player in the mean time, Player {0}, Item {1}", player, this);
                    return false;
                }

                if (!stackTarget.CanCompletelyStackOn(this.Item))
                {
                    player.Logger.LogDebug("Target stack at slot {0} no longer has capacity for {1}", stackTarget.ItemSlot, this);
                    return false;
                }

                stackTarget.Durability += this.Item.Durability;
                this._availableToPick = false;
            }
        }

        player.Logger.LogInformation("Item '{0}' got picked up by player '{1}'. Durability of available stack {2} increased to {3}", this, player, stackTarget, stackTarget.Durability);

        // K3: a bound stack picked up into another stack makes that stack bound (it doesn't lose the binding).
        PlayerActions.Items.BoundItemInheritance.BindResults(PlayerActions.Items.BoundItemInheritance.FindBound([this.Item]), [stackTarget], "PickupStack");
        await this.DisposeAndDeleteAsync(false).ConfigureAwait(false);
        if (player.GameContext.PlugInManager.GetPlugInPoint<PlugIns.IItemStackedPlugIn>() is { } itemStackedPlugIn)
        {
            await itemStackedPlugIn.ItemStackedAsync(player, this.Item, stackTarget).ConfigureAwait(false);
        }

        return true;
    }

    private async ValueTask DeleteItemAsync(Player player, bool expired)
    {
        player.Logger.LogDebug("Item '{0}' which was dropped by player '{1}' is getting deleted.", this, player);
        if (!this._wasItemPersisted)
        {
            return;
        }

        try
        {
            var repositoryManager = player.GameContext.PersistenceContextProvider;

            // We could use here the persistence context of the dropper - but if it logged out and is not saving anymore, the deletion would not be saved.
            // So we use a new temporary persistence context instead.
            // We use a trade-context as it just focuses on the items. Otherwise, we would track a lot more items.
            using var context = repositoryManager.CreateNewTradeContext();
            context.Attach(this.Item);
            await context.DeleteAsync(this.Item).ConfigureAwait(false);
            await context.SaveChangesAsync().ConfigureAwait(false);
            if (expired)
            {
                player.Logger.LogInformation("Item expired: '{DroppedItem}', dropped by {Player}, wasn't picked up and got deleted.", this, player);
            }
        }
        catch (Exception e)
        {
            player.Logger.LogWarning("Exception during deleting of the item {0}: {1}\n{2}", this, e.Message, e.StackTrace);
        }

        player.GameContext.PlugInManager.GetPlugInPoint<IItemDestroyedPlugIn>()?.ItemDestroyed(this.Item);
    }
}
