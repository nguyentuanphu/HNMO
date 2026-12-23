// <copyright file="Player.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Somebody who is connected to the server, with the selected character.</summary>
/// <remarks>
/// The lock protects which character is on which map. It's never held while something is awaited. Changes of the stored data
/// belong into <see cref="RunPersistenceExclusiveAsync"/>. Missing: the information about the bucket, and the interfaces for the
/// party and the trade, which come with these parts. It's only disposed asynchronously, because it's saved then.
/// </remarks>
public class Player : ObservableObject, IBucketMapObserver, ILocateable, ISupportIdUpdate, IRotatable, ISupportWalk, IMovable, ILoggerOwner, IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly PlayerPersistence _persistence;
    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AsyncLocal<TaskCompletionSource?> _leavingFlow = new();
    private readonly PlayerMovement _movement;
    private volatile Loaded? _loaded;
    private volatile GameMap? _currentMap;
    private Destination? _destination;
    private GameMapDefinition? _place;
    private int _isDisconnected;
    private TaskCompletionSource _left = new();

    /// <summary>Initializes a new instance of the <see cref="Player"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="viewPlugIns">The views of the client.</param>
    public Player(IGameContext gameContext, ICustomPlugInContainer<IViewPlugIn> viewPlugIns)
    {
        this.GameContext = gameContext;
        this.ViewPlugIns = viewPlugIns;
        this.Logger = gameContext.LoggerFactory.CreateLogger<Player>();
        this.PersistenceContext = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        this._persistence = new(this.PersistenceContext, this.Logger);
        this._persistence.Saving += this.WritePlace;
        this._left.SetResult();
        this._movement = new(this, this._lock, gameContext.Clock);
    }

    /// <summary>Occurs once, when the player has left the game and the connection has to be closed.</summary>
    public event AsyncEventHandler<Player>? PlayerDisconnected;

    /// <summary>Gets the running game.</summary>
    public IGameContext GameContext { get; }

    /// <inheritdoc />
    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns { get; }

    /// <inheritdoc />
    public ILogger Logger { get; }

    /// <summary>Gets the access to the stored data of this player.</summary>
    public IPlayerContext PersistenceContext { get; }

    /// <summary>Gets the state.</summary>
    public StateMachine PlayerState { get; } = new(GameLogic.PlayerState.Initial);

    /// <summary>Gets or sets the account.</summary>
    public Account? Account { get; set; }

    /// <summary>Gets the character with which the player is in the world.</summary>
    public Character? SelectedCharacter => this._loaded?.Character;

    /// <summary>Gets the attributes of the character.</summary>
    public ItemAwareAttributeSystem? Attributes => this._loaded?.Attributes;

    /// <summary>Gets the bag and the worn items.</summary>
    public IInventoryStorage? Inventory => this._loaded?.Inventory;

    /// <summary>Gets the items of the personal shop.</summary>
    public IShopStorage? ShopStorage => this._loaded?.Shop;

    /// <summary>Gets the items which are put aside, for example for a craft or a trade.</summary>
    public IStorage? TemporaryStorage => this._loaded?.Temporary;

    /// <summary>Gets the open vault of the account.</summary>
    public IStorage? Vault { get; private set; }

    /// <summary>Gets or sets what the bag was like before an open trade or craft. It's brought back if the player leaves meanwhile.</summary>
    public BackupItemStorage? BackupInventory { get; set; }

    /// <summary>Gets the money of the character.</summary>
    public int Money => this.Inventory?.ItemStorage.Money ?? 0;

    /// <inheritdoc cref="IIdentifiable.Id" />
    public ushort Id { get; set; }

    /// <inheritdoc />
    public GameMap? CurrentMap => this._currentMap;

    /// <inheritdoc />
    public Point Position { get; set; }

    /// <inheritdoc />
    public Direction Rotation { get; set; }

    /// <inheritdoc />
    public int InfoRange => this.GameContext.Configuration.InfoRange;

    /// <inheritdoc />
    public IList<Bucket<ILocateable>> ObservingBuckets { get; } = [];

    /// <summary>Gets a value indicating whether the character lives.</summary>
    public bool IsAlive => this.Attributes is { } attributes && attributes[Stats.CurrentHealth] >= 1;

    /// <summary>Gets a value indicating whether the character is between two places.</summary>
    public bool IsTeleporting { get; internal set; }

    /// <inheritdoc />
    public bool IsWalking => this._movement.IsWalking;

    /// <inheritdoc />
    public Point WalkTarget => this._movement.WalkTarget;

    /// <summary>Gets the steps of the current walk, the last one first.</summary>
    public IReadOnlyList<WalkingStep> WalkingSteps => this._movement.Steps;

    /// <summary>Gets a value indicating whether nothing is saved any more.</summary>
    public bool SavesDisabled => this._persistence.SavesDisabled;

    /// <summary>Gets a value indicating whether the packets of the client are ignored.</summary>
    public bool IsDroppingPackets => this.SavesDisabled;

    /// <summary>Changes stored data while nothing else changes or saves it.</summary>
    /// <param name="work">The change.</param>
    /// <returns>The task.</returns>
    public ValueTask RunPersistenceExclusiveAsync(Func<ValueTask> work) => this._persistence.RunExclusiveAsync(work);

    /// <summary>Changes stored data while nothing else changes or saves it.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="work">The change.</param>
    /// <returns>The result.</returns>
    public ValueTask<T> RunPersistenceExclusiveAsync<T>(Func<ValueTask<T>> work) => this._persistence.RunExclusiveAsync(work);

    /// <summary>Handles a packet of the client, unless packets are ignored.</summary>
    /// <param name="handler">Handles the packet.</param>
    /// <returns>The task.</returns>
    public async ValueTask HandlePacketExclusiveAsync(Func<ValueTask> handler)
    {
        if (!this.IsDroppingPackets)
        {
            await this.RunPersistenceExclusiveAsync(() => this.IsDroppingPackets ? default : handler()).ConfigureAwait(false);
        }
    }

    /// <summary>Saves the progress.</summary>
    /// <returns><c>false</c> if it wasn't saved.</returns>
    public ValueTask<bool> SaveProgressAsync() => this._persistence.SaveAsync();

    /// <summary>Comes into the world with a character.</summary>
    /// <param name="character">The character.</param>
    /// <returns><c>false</c> if that's not possible now, or if the map isn't available.</returns>
    public async ValueTask<bool> EnterWorldAsync(Character character)
    {
        if (character.CurrentMap is not { } definition || await this.GameContext.GetMapAsync(definition).ConfigureAwait(false) is not { } map)
        {
            this.Logger.LogError("The map of the character {Character} isn't available.", character.Id);
            return false;
        }

        Loaded loaded;
        lock (this._lock)
        {
            // Whoever has disconnected can't come back, even if a plug-in kept the state.
            if (Volatile.Read(ref this._isDisconnected) != 0 || this._loaded is not null || this.PlayerState.CurrentState != GameLogic.PlayerState.CharacterSelection)
            {
                return false;
            }

            loaded = this.Load(character);
            this._loaded = loaded;
            this._place = definition;
            this._movement.ForgetEarlyWalk();
            this.Position = new(character.PositionX, character.PositionY);
        }

        if (!await this.TryAdvanceAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            this.Unload(loaded);
            return false;
        }

        // Unconfirmed: which views are shown in which order.
        await this.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false);
        Func<ValueTask> coming;
        lock (this._lock)
        {
            if (this._loaded != loaded || loaded.IsLeaving)
            {
                return false;
            }

            if (this._destination is not null || this._currentMap is not null)
            {
                // Something has already sent the player elsewhere.
                return true;
            }

            coming = this.ComeTo(map);
        }

        await this.RunLoggedAsync(coming).ConfigureAwait(false);
        await this._movement.ResynchronizeAfterMapChangeAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Goes to another map. The player gets there when the client has loaded it.</summary>
    /// <param name="gate">The gate at which the player arrives.</param>
    /// <returns><c>false</c> if that's not possible now, or if there is no free tile.</returns>
    public async ValueTask<bool> WarpToAsync(ExitGate gate)
    {
        // Unconfirmed: a random free tile of the gate. One draw selects it.
        if (gate.Map is not { } definition
            || await this.GameContext.GetMapAsync(definition).ConfigureAwait(false) is not { } map
            || map.Terrain.RandomWalkableCoordinate(new TileArea(gate.X1, gate.Y1, gate.X2, gate.Y2)) is not { } target
            || (this.PlayerState.CurrentState != GameLogic.PlayerState.ChangingMap
                && !await this.TryAdvanceAsync(GameLogic.PlayerState.ChangingMap).ConfigureAwait(false)))
        {
            return false;
        }

        Func<ValueTask> leaving;
        var destination = new Destination(map);
        lock (this._lock)
        {
            if (this._loaded is not { IsLeaving: false })
            {
                return false;
            }

            leaving = this.LeaveMap();
            this._destination = destination;

            // Unconfirmed: a warp counts like closing the dialog. Items which are put aside go back to the bag when the player leaves.
            this.Vault = null;
            this.BackupInventory = null;
            this._place = map.Definition;
            this.Position = target;
            if (gate.Direction != Direction.Undefined)
            {
                this.Rotation = gate.Direction;
            }
        }

        await this.RunLoggedAsync(leaving).ConfigureAwait(false);
        destination.IsAnnounced = true;
        await this.InvokeViewPlugInAsync<IMapChangePlugIn>(x => x.MapChangeAsync()).ConfigureAwait(false);
        return true;
    }

    /// <summary>The client has loaded the map to which the player goes.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClientReadyAfterMapChangeAsync()
    {
        // The client can't be ready before it was told. A plug-in could still be at the leaving, and wait for the end of this packet.
        if (this._destination is not { IsAnnounced: true } destination)
        {
            return;
        }

        // The state comes first, because a plug-in can send the player away again as soon as it arrives.
        await this.TryAdvanceAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        Func<ValueTask> coming;
        lock (this._lock)
        {
            if (this._destination != destination)
            {
                return;
            }

            this._destination = null;
            coming = this.ComeTo(destination.Map);
        }

        await this.RunLoggedAsync(coming).ConfigureAwait(false);
        await this._movement.ResynchronizeAfterMapChangeAsync().ConfigureAwait(false);
    }

    /// <summary>Takes the character out of the world and saves it. The connection stays.</summary>
    /// <returns>
    /// A task which ends after the save, also if somebody else has begun with it. Only inside of something for which the save has to
    /// wait, such as the handling of a packet, it ends before.
    /// </returns>
    public async ValueTask RemoveFromGameAsync()
    {
        Loaded? loaded;
        TaskCompletionSource left;
        Func<ValueTask> leaving;
        lock (this._lock)
        {
            loaded = this._loaded is { IsLeaving: false } current ? current : null;
            if (loaded is null)
            {
                left = this._left;
                leaving = () => default;
            }
            else
            {
                loaded.IsLeaving = true;
                left = this._left = new(TaskCreationOptions.RunContinuationsAsynchronously);
                leaving = this.LeaveMap();
                this._destination = null;
            }
        }

        if (loaded is null)
        {
            await this.WaitUnlessInsideAsync(left).ConfigureAwait(false);
            return;
        }

        this._leavingFlow.Value = left;
        try
        {
            await this.RunLoggedAsync(leaving).ConfigureAwait(false);
            await this.RunLoggedAsync(() => this.RunPersistenceExclusiveAsync(() => this.CloseCharacterAsync(loaded))).ConfigureAwait(false);
        }
        finally
        {
            left.SetResult();
        }
    }

    /// <summary>Leaves the game.</summary>
    /// <returns>A task which ends after the save and after <see cref="PlayerDisconnected"/>, with the same exception as <see cref="RemoveFromGameAsync"/>.</returns>
    public async ValueTask DisconnectAsync()
    {
        if (Interlocked.Exchange(ref this._isDisconnected, 1) != 0)
        {
            return;
        }

        await this.TryAdvanceAsync(GameLogic.PlayerState.Disconnected).ConfigureAwait(false);
        await this.RemoveFromGameAsync().ConfigureAwait(false);
        Task left;
        lock (this._lock)
        {
            left = this._left.Task;
        }

        if (left.IsCompleted)
        {
            await this.FinishAsync(left).ConfigureAwait(false);
        }
        else
        {
            // Somebody else is taking the player out, and has to wait for the caller. The rest follows after the save.
            ThreadPool.UnsafeQueueUserWorkItem(_ => _ = this.FinishAsync(left), null);
        }
    }

    /// <summary>Leaves the game without saving, because it's unknown what the database has kept.</summary>
    /// <returns>The task.</returns>
    public async ValueTask DisconnectWithoutSaveAsync()
    {
        if (this._persistence.TryBlockSaves())
        {
            // It doesn't wait for the client, which may never answer.
            var queue = MapPresence.Of(this).Views;
            queue.Add(() => this.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(PlayerMessage.DatabaseInterruptedLogInAgain, MessageType.BlueNormal)));
            queue.Start();
        }

        await this.DisconnectAsync().ConfigureAwait(false);
    }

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

    /// <summary>Gives money to the character.</summary>
    /// <param name="value">The amount. A negative one is taken away.</param>
    /// <returns><c>false</c> if it would be more than the maximum, or less than nothing.</returns>
    public bool TryAddMoney(int value)
        => this.TryChangeMoney(value, this.GameContext.Configuration.MaximumInventoryMoney is > 0 and var maximum ? maximum : int.MaxValue);

    /// <summary>Takes money from the character.</summary>
    /// <param name="value">The amount. A negative one is added; unconfirmed: without looking at the maximum.</param>
    /// <returns><c>false</c> if the character doesn't have it.</returns>
    public bool TryRemoveMoney(int value) => this.TryChangeMoney(-(long)value, int.MaxValue);

    /// <inheritdoc />
    public ValueTask WalkToAsync(Point target, ReadOnlyMemory<WalkingStep> steps) => this._movement.WalkToAsync(target, steps);

    /// <summary>Stops where the client says, if that's possible.</summary>
    /// <param name="stopPoint">The position of the client.</param>
    /// <returns>The task.</returns>
    public ValueTask StopWalkAtAsync(Point stopPoint) => this._movement.StopWalkAtAsync(stopPoint);

    /// <inheritdoc />
    public ValueTask MoveAsync(Point target) => this._movement.MoveAsync(target);

    /// <summary>Goes to another place of the map, because the client asks for it.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public ValueTask MoveByClientRequestAsync(Point target) => this._movement.MoveByClientRequestAsync(target);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this.DisconnectAsync().ConfigureAwait(false);
        await this.WaitUnlessInsideAsync(this._gone).ConfigureAwait(false);
        this._movement.Dispose();

        // The turns aren't disposed: a late save has nothing to do, but it must not fail.
        this._persistence.TryBlockSaves();
        this.PersistenceContext.Dispose();
        GC.SuppressFinalize(this);
    }

    private Loaded Load(Character character)
    {
        character.Inventory ??= this.PersistenceContext.CreateNew<ItemStorage>();
        var inventory = new InventoryStorage(character.Inventory, character.InventoryExtensions);
        var attributes = new ItemAwareAttributeSystem(this.Account, character, this.GameContext.Configuration, inventory, this.GameContext.ItemPowerUpFactory, this.Logger);
        var shop = new ShopStorage(character.Inventory);
        inventory.OtherPart = shop;
        return new(character, attributes, inventory, shop, new(StorageLayout.Temporary, new TemporaryItemStorage()));
    }

    /// <summary>Changes the state. A plug-in which fails is only logged.</summary>
    private async ValueTask<bool> TryAdvanceAsync(State state)
    {
        var isAdvanced = false;
        await this.RunLoggedAsync(async () => isAdvanced = await this.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false)).ConfigureAwait(false);
        return isAdvanced || this.PlayerState.CurrentState == state;
    }

    /// <summary>Tells that the player has left, as soon as it's saved.</summary>
    private async Task FinishAsync(Task left)
    {
#pragma warning disable VSTHRD003 // It ends without this one.
        await left.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        this._gone.SetResult();
        await this.RunLoggedAsync(() => this.PlayerDisconnected.SafeInvokeAsync(this)).ConfigureAwait(false);
        await this.TryAdvanceAsync(GameLogic.PlayerState.Finished).ConfigureAwait(false);
    }

    /// <summary>Waits until the player has left, but not inside of what has to end before.</summary>
    private async ValueTask WaitUnlessInsideAsync(TaskCompletionSource left)
    {
        if (!this._persistence.IsInside && !WorkQueue.IsInside && this._leavingFlow.Value is not { Task.IsCompleted: false })
        {
#pragma warning disable VSTHRD003 // Another caller does it, and it doesn't need this one.
            await left.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    private async ValueTask RunLoggedAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // What fails, such as a plug-in, must not cost the progress of the player.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogError(ex, "Something failed while a player came to a place or left it.");
        }
    }

    /// <summary>Ends the character and saves it, as one step for everybody who changes stored data.</summary>
    private async ValueTask CloseCharacterAsync(Loaded loaded)
    {
        await this.RunLoggedAsync(() => this.PutBackItemsAsync(loaded)).ConfigureAwait(false);
        if (!this.SavesDisabled)
        {
            this.WritePlace();
        }

        this.Unload(loaded);
        await this.SaveProgressAsync().ConfigureAwait(false);
    }

    /// <summary>Takes care that no item which was put aside gets lost.</summary>
    /// <remarks>
    /// Items can be left from an earlier dialog, which the backup doesn't know. Whoever uses up items has to make a new backup, or
    /// they come back here. Unconfirmed: items without a backup go to any free place, and stay stored without a place if there is none.
    /// </remarks>
    private async ValueTask PutBackItemsAsync(Loaded loaded)
    {
        // The clearing doesn't change the slots of the items.
        List<Item> items = [.. loaded.Temporary.Items];
        loaded.Temporary.Clear();
        if (this.BackupInventory is { } backup)
        {
            this.BackupInventory = null;
            await this.RunLoggedAsync(async () => await backup.RestoreAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }

        foreach (var item in items)
        {
            lock (loaded.Inventory.ItemStorage)
            {
                if (loaded.Inventory.ItemStorage.Items.Contains(item))
                {
                    continue;
                }
            }

            if (!await loaded.Inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                this.Logger.LogError("There is no place for the item {Item} which was put aside.", item.GetId());
                lock (loaded.Inventory.ItemStorage)
                {
                    // With its old number it could be worn the next time.
                    item.ItemSlot = StorageLayout.NoSlot;
                    loaded.Inventory.ItemStorage.Items.Add(item);
                }
            }
        }
    }

    private void Unload(Loaded loaded)
    {
        lock (this._lock)
        {
            if (this._loaded != loaded)
            {
                return;
            }

            this._loaded = null;
            this._place = null;
            this._destination = null;
            this.Vault = null;
            this.BackupInventory = null;
        }

        lock (loaded.Inventory.ItemStorage)
        {
            // Whoever has begun to change the money ends before the save.
        }

        loaded.Attributes.Dispose();
    }

    /// <summary>Puts the player on a map. The caller holds the lock, and shows it without the lock.</summary>
    private Func<ValueTask> ComeTo(GameMap map)
    {
        var coming = map.Add(this);
        this._currentMap = map;
        return coming;
    }

    /// <summary>Takes the player from the map. The caller holds the lock, and shows it without the lock.</summary>
    private Func<ValueTask> LeaveMap()
    {
        this._movement.Leave();
        var leaving = this._currentMap?.Remove(this);
        this._currentMap = null;
        return leaving ?? (() => default);
    }

    private void WritePlace()
    {
        lock (this._lock)
        {
            if (this._loaded is { } loaded && this._place is { } place)
            {
                var position = this.Position;
                loaded.Character.CurrentMap = place;
                loaded.Character.PositionX = position.X;
                loaded.Character.PositionY = position.Y;
            }
        }
    }

    private bool TryChangeMoney(long change, int limit)
    {
        if (this.Inventory?.ItemStorage is not { } storage)
        {
            return false;
        }

        lock (storage)
        {
            // Money which comes after the last save would be lost.
            var result = storage.Money + change;
            if (this.Inventory?.ItemStorage != storage || result < 0 || (change > 0 && result > limit))
            {
                return false;
            }

            storage.Money = (int)result;
        }

        var queue = MapPresence.Of(this).Views;
        queue.Add(() => this.ShowAsync<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync()));
        queue.Start();
        return true;
    }

    private sealed record Loaded(Character Character, ItemAwareAttributeSystem Attributes, InventoryStorage Inventory, ShopStorage Shop, Storage Temporary)
    {
        /// <summary>Gets or sets a value indicating whether the character is just being taken out of the world.</summary>
        public bool IsLeaving { get; set; }
    }

    /// <summary>A way to a map. The same map can be the destination again later.</summary>
    private sealed class Destination(GameMap map)
    {
        private volatile bool _isAnnounced;

        public GameMap Map { get; } = map;

        /// <summary>Gets or sets a value indicating whether the player has left the former map, so that the client is told.</summary>
        public bool IsAnnounced
        {
            get => this._isAnnounced;
            set => this._isAnnounced = value;
        }
    }
}
