// <copyright file="Player.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Somebody who is connected to the server, with the selected character.</summary>
/// <remarks>
/// The lock protects which character is on which map. It's never held while something is awaited. Changes of the stored data
/// belong into <see cref="RunPersistenceExclusiveAsync"/>. Missing: the information about the bucket. It's only disposed asynchronously, because it's saved then.
/// </remarks>
public partial class Player : ObservableObject, IBucketMapObserver, ILocateable, ISupportIdUpdate, IRotatable, ISupportWalk, IMovable, ILoggerOwner, IAttackable, IAttacker, IOutlaw, IPartyMember, ITrader, IAsyncDisposable
{
    /// <summary>The time between the death and the return. Unconfirmed: the spec has no value.</summary>
    public static readonly TimeSpan ReturnDelay = TimeSpan.FromSeconds(5);

    private static readonly State[] TradeStates = [GameLogic.PlayerState.TradeRequested, GameLogic.PlayerState.TradeOpened, GameLogic.PlayerState.TradeButtonPressed];
    private static readonly TimeSpan LastAttackTargetMemory = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly PlayerPersistence _persistence;
    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _isGoneTold = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AsyncLocal<TaskCompletionSource?> _leavingFlow = new();
    private readonly List<string> _pendingExpiredItemNames = [];
    private readonly PlayerMovement _movement;

    private readonly IRandomizer _random;
    private readonly Lazy<ICustomPlugInContainer<IViewPlugIn>> _viewPlugIns;
    private volatile Loaded? _loaded;
    private volatile PlayerFight? _fight;
    private volatile GameMap? _currentMap;
    private volatile Party? _party;
    private Destination? _destination;
    private volatile DuelRoom? _duelRoom;

    // It has brought the player to its area. It stays until the player is on the way to another map, also after the end of the duel.
    private volatile DuelRoom? _duelPlace;
    private volatile LastAttackTarget? _lastAttackTarget;
    private volatile string _lastName = string.Empty;
    private GameMapDefinition? _place;
    private Account? _baselineAccount;
    private Task? _conflictDisconnectTask;
    private int _isDisconnected;
    private int _disconnectedWithoutSave;
    private int _lastSaveFailed;
    private int _savePendingWhileOffered;
    private long _lastSignOfLife;
    private Point _position;
    private TaskCompletionSource _left = new();

    /// <summary>Initializes a new instance of the <see cref="Player"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="viewPlugIns">The views of the client.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public Player(IGameContext gameContext, ICustomPlugInContainer<IViewPlugIn> viewPlugIns, IRandomizer? random = null)
        : this(gameContext, random) => this._viewPlugIns = new(viewPlugIns);

    /// <summary>Initializes a new instance of the <see cref="Player"/> class whose views are made by <see cref="CreateViewPlugInContainer"/>.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="random">The random source; by default the static one.</param>
    protected Player(IGameContext gameContext, IRandomizer? random = null)
    {
        this._random = random ?? Rand.GetRandomizer();
        this.GameContext = gameContext;
        this._viewPlugIns = new(this.CreateViewPlugInContainer);
        this.Logger = gameContext.LoggerFactory.CreateLogger<Player>();
        this.PersistenceContext = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        this._persistence = new(this.PersistenceContext, this.Logger)
        {
            Store = () => gameContext.SharedCoins.SaveAsync(this, () => this.PersistenceContext.SaveChangesAsync()),
            HasUnsavedSharedCoins = this.HasUnsavedSharedCoinChanges,
            PairSaveRefusedForCoins = () => this.ShowMessage(() => PlayerMessage.SharedCoinsMustSyncBeforeTrade),
            ShouldDeferSave = () => this._loaded?.Temporary.Items.Count > 0 || this.TradingMoney > 0,
            PrepareSave = this.AttachTemporaryItemsForSave,
            SaveDeferred = () => Interlocked.Exchange(ref this._savePendingWhileOffered, 1),
            UnknownSaveOutcome = () =>
            {
                if (this.Account is { LoginName.Length: > 0, IsBot: false, IsTemplate: false } account)
                {
                    Seasons.PendingCoinSaveGuard.RecordPending(account.LoginName, realmId: null, gid: null, this.GameContext.Clock.UtcNow);
                }

                this.StartConflictDisconnect(showConflictMessage: false);
            },
            RepeatedConflictOutcome = () => this.StartConflictDisconnect(showConflictMessage: true),
            SaveFailed = reason => ActivityLog.ActivityLogEmitter.WriteSaveFailure(this, reason),
        };
        this.ReportAlive();
        this._persistence.Saving += this.WritePlace;
        this._left.SetResult();
        this._movement = new(this, this._lock, gameContext.Clock);
        this.MuHelper = new(this);
        this.PlayerState.StateChanging += (_, e) => this.AskBeforeStateChange(e);
        this.PlayerState.StateChangedAfterRelease += (_, e) => _ = this.RunLoggedAsync(
            () => gameContext.PlugInManager.GetPlugInPoint<IPlayerStateChangedPlugIn>()?.PlayerStateChangedAsync(this, e.Previous, e.Current) ?? default);
    }

    /// <summary>Occurs once, when the player has left the game and the connection has to be closed.</summary>
    public event AsyncEventHandler<Player>? PlayerDisconnected;

    /// <summary>Gets the running game.</summary>
    public IGameContext GameContext { get; }

    /// <inheritdoc />
    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this._viewPlugIns.Value;

    /// <inheritdoc />
    public ILogger Logger { get; }

    /// <summary>Gets the access to the stored data of this player.</summary>
    public IPlayerContext PersistenceContext { get; private set; }

    /// <summary>Gets the state.</summary>
    public StateMachine PlayerState { get; } = new(GameLogic.PlayerState.Initial);

    /// <summary>Gets the character with which the player is in the world.</summary>
    public Character? SelectedCharacter => this._loaded?.Character;

    /// <summary>Gets the attributes of the character.</summary>
    public ItemAwareAttributeSystem? Attributes => this._loaded?.Attributes;

    /// <summary>Gets the skills of the character.</summary>
    public ISkillList? SkillList => this._loaded?.Skills;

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

    /// <summary>Gets a value indicating whether a save was deferred because trade or crafting items were detached from the bag.</summary>
    public bool HasDeferredSave => Volatile.Read(ref this._savePendingWhileOffered) != 0;

    /// <summary>Gets the money of the character.</summary>
    public int Money => this.Inventory?.ItemStorage.Money ?? 0;

    /// <summary>Gets or sets what leads the pet in the right hand; <c>null</c> if there is no such pet.</summary>
    public IPetCommandManager? PetCommandManager { get; set; }

    /// <inheritdoc />
    /// <remarks>Only the actions of the trade change it.</remarks>
    public TradeSession? TradeSession { get; internal set; }

    /// <inheritdoc />
    public ITrader? TradingPartner => this.TradeSession?.GetPartner(this);

    /// <inheritdoc />
    public int TradingMoney { get; private set; }

    /// <summary>Gets what lets the helper of the client play.</summary>
    public MuHelper.MuHelper MuHelper { get; }

    /// <summary>Gets or sets how the helper plays for the character, if its client has made settings.</summary>
    public MuHelper.IMuHelperSettings? MuHelperSettings { get; set; }

    /// <summary>Gets the room in which the player fights or watches a duel, also while it's only a question.</summary>
    public DuelRoom? DuelRoom => this._duelRoom;

    /// <summary>Gets the party.</summary>
    public Party? Party => this._party;

    /// <summary>Gets or sets who has asked last whether the player joins a party, until there is an answer.</summary>
    public Player? LastPartyRequester { get; set; }

    /// <summary>Gets or sets the UTC timestamp when <see cref="LastPartyRequester"/> sent the pending party request.</summary>
    public DateTime? LastPartyRequestUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether friends see that the player is in the game.</summary>
    public bool OnlineAsFriend { get; set; } = true;

    /// <summary>
    /// Gets the name of the character. After it has left the game it stays, because others may still be told who has left. Before the
    /// first character it's empty.
    /// </summary>
    public string Name => this.SelectedCharacter?.Name ?? this._lastName;

    /// <inheritdoc />
    bool IPartyMember.IsConnected => true;

    /// <inheritdoc />
    uint IPartyMember.CurrentHealth => this.GetWhole(Stats.CurrentHealth);

    /// <inheritdoc />
    uint IPartyMember.MaximumHealth => this.GetWhole(Stats.MaximumHealth);

    /// <inheritdoc />
    uint IPartyMember.CurrentMana => this.GetWhole(Stats.CurrentMana);

    /// <inheritdoc />
    uint IPartyMember.MaximumMana => this.GetWhole(Stats.MaximumMana);

    /// <inheritdoc cref="IIdentifiable.Id" />
    public ushort Id { get; set; }

    /// <inheritdoc />
    public GameMap? CurrentMap => this._currentMap;

    /// <inheritdoc />
    public Point Position
    {
        get => this._position;
        set
        {
            var isMoved = this._position != value;
            this._position = value;
            if (isMoved)
            {
                this.Disturb();
                this.OnMoved();
            }
        }
    }

    /// <inheritdoc />
    public Direction Rotation { get; set; }

    /// <inheritdoc />
    public int InfoRange => this.GameContext.Configuration.InfoRange;

    /// <inheritdoc />
    public IList<Bucket<ILocateable>> ObservingBuckets { get; } = [];

    /// <summary>Gets a value indicating whether the character lives.</summary>
    public bool IsAlive => this._loaded?.Fight.IsAlive is true;

    /// <inheritdoc />
    public DeathInformation? LastDeath => this._loaded?.Fight.LastDeath;

    /// <inheritdoc />
    public bool IsInSafezone => this.CurrentMap?.Terrain.IsSafe(this.Position) is true;

    /// <inheritdoc />
    public bool IsInvisible => this.Attributes is { } attributes && attributes[Stats.IsInvisible] > 0;

    /// <inheritdoc />
    public bool IsOutlaw => this.SelectedCharacter?.State >= HeroState.PlayerKiller1stStage;

    /// <inheritdoc />
    /// <remarks>It's the list of the last character when the player has none in the world.</remarks>
    /// <exception cref="InvalidOperationException">No character was in the world yet.</exception>
    public MagicEffectsList MagicEffectList => this.Fight.MagicEffects;

    /// <inheritdoc />
    CombatantKind ICombatant.Kind => CombatantKind.Player;

    /// <inheritdoc />
    ICombatAttributes ICombatant.Attributes => this.Fight.CombatAttributes;

    /// <inheritdoc />
    ICombatant? ICombatant.Owner => null;

    /// <summary>Gets a value indicating whether the character is between two places.</summary>
    public bool IsTeleporting { get; internal set; }

    /// <inheritdoc />
    public bool IsWalking => this._movement.IsWalking;

    /// <inheritdoc />
    public Point WalkTarget => this._movement.WalkTarget;

    /// <inheritdoc />
    public IReadOnlyList<WalkingStep> WalkingSteps => this._movement.Steps;

    /// <summary>Gets a value indicating whether saving failed.</summary>
    public bool SavesDisabled => this._persistence.SavesDisabled;

    /// <summary>Gets a value indicating whether this player's last disconnect save failed.</summary>
    public bool LastSaveFailed => Volatile.Read(ref this._lastSaveFailed) != 0;

    /// <summary>Gets a value indicating whether this player was disconnected without saving.</summary>
    public bool DisconnectedWithoutSave => Volatile.Read(ref this._disconnectedWithoutSave) != 0;

    /// <summary>Gets the tracked in-flight disconnect/notification task started after repeated conflicts or an unknown save outcome.</summary>
    public Task PendingConflictDisconnectTask => Volatile.Read(ref this._conflictDisconnectTask) ?? Task.CompletedTask;

    /// <summary>Gets a value indicating whether the player has a copy of a template account, which is never saved.</summary>
    public bool IsTemplatePlayer
    {
        get => this._persistence.IsTemporary;
        internal set => this._persistence.IsTemporary = value;
    }

    /// <summary>Gets when the client was last heard of.</summary>
    public DateTime LastSignOfLife => new(Volatile.Read(ref this._lastSignOfLife), DateTimeKind.Utc);

    /// <summary>Gets a value indicating whether the packets of the client are ignored.</summary>
    public bool IsDroppingPackets => this.SavesDisabled;

    /// <summary>Gets a value indicating whether the client can show that the store opens again after the character has entered the world.</summary>
    public virtual bool IsPlayerStoreOpeningAfterEnterSupported => false;

    /// <summary>Gets a value indicating whether the character gains master experience; <c>null</c> without a character in the world.</summary>
    internal bool? IsGainingMasterExperience => this._loaded?.Progress.IsGainingMasterExperience;

    /// <summary>Gets the most money which the character can have.</summary>
    internal int MaximumMoney => this.GameContext.Configuration.MaximumInventoryMoney is > 0 and var maximum ? maximum : int.MaxValue;

    /// <summary>Gets a value indicating whether the caller is a part of what is just changing the stored data of this player.</summary>
    internal bool IsChangingStoredData => this._persistence.IsInside;

    /// <summary>Gets a value indicating whether the player has left for good, or is about to.</summary>
    internal bool IsDisconnected => Volatile.Read(ref this._isDisconnected) != 0;

    /// <summary>Gets the target most recently attacked by this player while it remains alive on the same map.</summary>
    internal IAttackable? RecentAttackTarget
        => this._lastAttackTarget is { } last
            && this.GameContext.Clock.UtcNow < last.End
            && last.Target.IsAlive
            && last.Target.CurrentMap is { } map
            && map == this._currentMap ? last.Target : null;

    /// <summary>Gets a value indicating whether the character isn't in the world any more, or is just leaving it.</summary>
    internal bool IsLeaving => Volatile.Read(ref this._isDisconnected) != 0 || this._loaded is not { IsLeaving: false };

    /// <summary>Gets a value indicating whether the player fights in a duel which was accepted, or watches one.</summary>
    internal bool IsInDuel => this._duelRoom is { State: not DuelState.DuelRequested };

    /// <summary>Gets a value indicating whether the player is currently watching a duel as a spectator.</summary>
    internal bool IsDuelSpectator => this._duelRoom is { } room && room.GetOpponent(this) is null;

    /// <summary>Gets a value indicating whether the current account has a load-time coin baseline reference.</summary>
    internal bool HasKnownCoinBaseline => this.Account is { } account && ReferenceEquals(this._baselineAccount, account);

    /// <summary>Gets a value indicating whether the caller is a part of something which has to end before the player can leave.</summary>
    private bool IsInsideOfOwnWork => this._persistence.IsInside || WorkQueue.IsInside || this._leavingFlow.Value is { Task.IsCompleted: false };

    /// <summary>Gets a value indicating whether a trade or a question for a trade or a party is open.</summary>
    private bool IsAsked => this.PlayerState.CurrentState is var state && (state == GameLogic.PlayerState.PartyRequest || state == GameLogic.PlayerState.GuildRequest || TradeStates.Contains(state));

    // Late damage can arrive when the player has already left the world.
    private PlayerFight Fight => this._fight ?? throw new InvalidOperationException("No character was in the world yet.");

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

    /// <summary>Returns any offered trade or crafting items to the inventory and then saves progress before a restart or shutdown.</summary>
    /// <returns><c>false</c> if the progress wasn't saved.</returns>
    public async ValueTask<bool> SaveProgressBeforeRestartAsync()
    {
        if (this.TradeSession is { } session)
        {
            await this.RunLoggedAsync(() => BaseTradeAction.CancelTradeAsync(this, session)).ConfigureAwait(false);
        }

        return await this.RunPersistenceExclusiveAsync(async () =>
        {
            var returnedItems = false;
            if (this._loaded is { } loaded)
            {
                if (this.OpenedNpc is not null)
                {
                    await this.PlayerState.TryAdvanceFromAsync([GameLogic.PlayerState.NpcDialogOpened], GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
                    var backup = this.BackupInventory;
                    var npc = this.CloseDialog();
                    if (this.BackupInventory is null && backup is not null)
                    {
                        this.BackupInventory = backup;
                    }

                    if (npc is not null)
                    {
                        this.Show<Views.NPC.INpcDialogClosedPlugIn>(x => x.DialogClosedAsync(npc.Definition));
                    }
                }

                if (this.BackupInventory is not null || loaded.Temporary.Items.Count > 0)
                {
                    await this.PutBackItemsAsync(loaded).ConfigureAwait(false);
                    returnedItems = true;
                }
            }

            if (returnedItems)
            {
                this.Show<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync());
                await ItemExpirySender.SendInventoryExpiriesAsync(this).ConfigureAwait(false);
                this.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
            }

            Interlocked.Exchange(ref this._savePendingWhileOffered, 0);
            return await this.SaveProgressAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves progress immediately when no trade or crafting items are detached from the bag;
    /// otherwise defers the save until the offer or crafting window closes.
    /// </summary>
    /// <returns><c>true</c> if saved immediately; <c>false</c> if deferred or if saving failed.</returns>
    public ValueTask<bool> SaveProgressOnceNothingIsOfferedAsync()
    {
        if (this.HasOfferedItems)
        {
            Interlocked.Exchange(ref this._savePendingWhileOffered, 1);
            return new(false);
        }

        Interlocked.Exchange(ref this._savePendingWhileOffered, 0);
        return this.SaveProgressAsync();
    }

    /// <summary>Comes into the world with a character.</summary>
    /// <param name="character">The character.</param>
    /// <returns><c>false</c> if that's not possible now, or if the map isn't available.</returns>
    public async ValueTask<bool> EnterWorldAsync(Character character)
    {
        if (await this.SelectEntryPlaceAsync(character).ConfigureAwait(false) is not var (map, position))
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
            this._place = map.Definition;
            this._movement.ForgetEarlyWalk();
            this.Position = position;
        }

        if (!await this.TryAdvanceAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            this.Unload(loaded);
            return false;
        }

        RavenCommandManager.Update(this);
        await CastleSiege.CastleSiegeSkillSwitch.NotifyPlayerAsync(this).ConfigureAwait(false);

        // The client is told only one map, so it's decided before the first view.
        await this.RunLoggedAsync(async () => await this.GameContext.MiniGames.TryRejoinAsync(this).ConfigureAwait(false)).ConfigureAwait(false);

        var removedOnLogin = await this.RunPersistenceExclusiveAsync(
            () => ItemExpiration.RemoveExpiredItemsAsync(this, this.GameContext.Clock.UtcNow, updateClient: false)).ConfigureAwait(false);
        await this.RunPersistenceExclusiveAsync(
            () => TemporaryStorageReturner.PlacePendingItemsOnLoginAsync(this)).ConfigureAwait(false);
        await this.RunPersistenceExclusiveAsync(
            () => MiniGames.MiniGameRefundStore.DeliverPendingOnLoginAsync(this)).ConfigureAwait(false);
        await PlugIns.ExtraEventPrizes.ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this).ConfigureAwait(false);
        if (EventBag.EventBagService.ForContext(this.GameContext) is { } eventBagService)
        {
            await this.RunPersistenceExclusiveAsync(() => eventBagService.RecoverPendingOnLoginAsync(this)).ConfigureAwait(false);
        }

        _ = PlugIns.Arena.ArenaTeamRulesPlugIn.RefundPendingOnLogin(this);
        await PlugIns.ItemMarket.MarketPlugIn.RecoverForPlayerAsync(this).ConfigureAwait(false);
        await PlugIns.ItemAuction.ItemAuctionService.ClaimOnLoginAsync(this).ConfigureAwait(false);
        PlugIns.JewelBank.JewelBankPlugIn.Find(this.GameContext)?.RetryPendingFreezes(this.Logger);
        if (removedOnLogin.Count > 0)
        {
            lock (this._lock)
            {
                this._pendingExpiredItemNames.AddRange(removedOnLogin);
            }
        }

        await CharacterTimedEffectRestore.RestoreOnLoginAsync(this, this.GameContext.Clock.UtcNow).ConfigureAwait(false);

        // Unconfirmed: which views are shown in which order.
        await this.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false);
        await ItemExpirySender.SendInventoryExpiriesAsync(this).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<ISkillListViewPlugIn>(x => x.UpdateSkillListAsync()).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<IApplyKeyConfigurationPlugIn>(x => x.ApplyKeyConfigurationAsync()).ConfigureAwait(false);
        Func<ValueTask>? coming;
        lock (this._lock)
        {
            if (this._loaded != loaded || loaded.IsLeaving)
            {
                return false;
            }

            // Something can have sent the player elsewhere already.
            coming = this._destination is null && this._currentMap is null ? this.ComeTo(this._miniGame?.Map ?? map) : null;
        }

        if (coming is not null)
        {
            await this.RunLoggedAsync(coming).ConfigureAwait(false);
            await this._movement.ResynchronizeAfterMapChangeAsync().ConfigureAwait(false);
        }

        await this.RunLoggedAsync(() => this.TellServerAboutEntryAsync(loaded)).ConfigureAwait(false);
        return true;
    }

    /// <summary>Goes to another map. The player gets there when the client has loaded it.</summary>
    /// <param name="gate">The gate at which the player arrives.</param>
    /// <returns><c>false</c> if that's not possible now, or if there is no free tile.</returns>
    public ValueTask<bool> WarpToAsync(ExitGate gate) => this.WarpToAsync(gate, null, null);

    /// <summary>The client has loaded the map to which the player goes.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClientReadyAfterMapChangeAsync()
    {
        Destination? destination;
        bool isStaleChangingMap;
        lock (this._lock)
        {
            destination = this._destination;
            isStaleChangingMap = destination is null;
        }

        // The client can't be ready before it was told. A plug-in could still be at the leaving, and wait for the end of this packet.
        // A repeated client-ready with no active destination clears a leftover ChangingMap state back to EnteredWorld.
        if (destination is not { IsAnnounced: true })
        {
            if (isStaleChangingMap && this.PlayerState.CurrentState == GameLogic.PlayerState.ChangingMap)
            {
                await this.PlayerState.TryAdvanceFromAsync([GameLogic.PlayerState.ChangingMap], GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
            }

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
        this.SendPendingExpiredItemNotices();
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

        DuelRoom? duelPlace = null;
        GameMap? gameMap = null;
        MiniGameContext? leftGame = null;
        (GameMap Map, Point Position)? otherPlace = null;
        var origin = (Map: (GameMap?)null, this.Position);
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
                origin = (this._currentMap, this.Position);
                duelPlace = this._duelPlace;
                if (this._miniGame is { } game)
                {
                    leftGame = game;
                    gameMap = (this._destination?.Map ?? this._currentMap) == game.Map ? game.Map : null;
                    this.LeaveMiniGame(game, gameMap is null || loaded.Fight.LastDeath is not null ? null : this.Position);
                }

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

            // Unconfirmed: whoever leaves the game in the area of a duel is stored at its exit, because nobody can come back to it.
            if (duelPlace?.Exit is { } exit)
            {
                await this.RunLoggedAsync(async () => otherPlace = await this.SelectPlaceAsync(exit).ConfigureAwait(false)).ConfigureAwait(false);
            }

            // Only the running game knows who can come back to it, so whoever leaves it is stored where the dead of its map would return.
            if (gameMap is not null)
            {
                await this.RunLoggedAsync(async () => otherPlace = await this.SelectReturnPlaceAsync(gameMap, origin.Position).ConfigureAwait(false)).ConfigureAwait(false);
            }

            // Whoever leaves while dead is stored where it would have returned. Nobody dies any more outside of a map.
            await this.RunLoggedAsync(async () => otherPlace ??= loaded.Fight.LastDeath is null || origin.Map is null
                ? null
                : await this.SelectReturnPlaceAsync(origin.Map, origin.Position).ConfigureAwait(false)).ConfigureAwait(false);
            lock (this._lock)
            {
                if (otherPlace is { } place)
                {
                    this._place = place.Map.Definition;
                    this.Position = place.Position;
                }

                this.ReviveIfDead();
            }

            await this.CancelTradeAsync().ConfigureAwait(false);
            await this.RunLoggedAsync(() => leftGame?.OnLeftAsync(this, origin.Position) ?? default).ConfigureAwait(false);
            this._duelRoom?.Leave(this);
            this._guildWarContext?.Match.Leave(this);
            this.GameContext.PartyManager.OnMemberLeft(this, loaded.Character.Id, Volatile.Read(ref this._isDisconnected) != 0);
            var guildId = this._guildStatus?.GuildId ?? 0;
            await this.RunLoggedAsync(() => this.RunPersistenceExclusiveAsync(() => this.CloseCharacterAsync(loaded))).ConfigureAwait(false);
            await this.RunLoggedAsync(() => this.TellServerAboutLeavingAsync(loaded, guildId)).ConfigureAwait(false);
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

    /// <summary>Notes that the client is still there.</summary>
    public void ReportAlive() => Volatile.Write(ref this._lastSignOfLife, this.GameContext.Clock.UtcNow.Ticks);

    /// <summary>Leaves the game without saving, because it's unknown what the database has kept.</summary>
    /// <returns>The task.</returns>
    public async ValueTask DisconnectWithoutSaveAsync()
    {
        Volatile.Write(ref this._disconnectedWithoutSave, 1);
        Volatile.Write(ref this._lastSaveFailed, 1);
        this.BlockSaves();
        await this.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>Kills the player at once, whatever protects it.</summary>
    /// <returns>A task which ends when the death was shown.</returns>
    public ValueTask KillInstantlyAsync() => this._loaded?.Fight.KillInstantlyAsync() ?? default;

    /// <summary>Gives money to the character.</summary>
    /// <param name="value">The amount. A negative one is taken away.</param>
    /// <returns><c>false</c> if it would be more than the maximum, or less than nothing.</returns>
    public bool TryAddMoney(int value)
        => this.TryChangeMoney(value, this.MaximumMoney);

    /// <summary>Takes money from the character.</summary>
    /// <param name="value">The amount. A negative one is added; unconfirmed: without looking at the maximum.</param>
    /// <returns><c>false</c> if the character doesn't have it.</returns>
    public bool TryRemoveMoney(int value) => this.TryChangeMoney(-(long)value, int.MaxValue);

    /// <summary>Gets the player with whom this one is just fighting a duel.</summary>
    /// <returns>The other player, or <c>null</c>.</returns>
    public Player? GetDuelOpponent() => this._duelRoom is { State: DuelState.DuelStarted } room ? room.GetOpponent(this) : null;

    /// <summary>Gets a player who sees this one at this moment.</summary>
    /// <param name="objectId">The number of the player.</param>
    /// <returns>The player, or <c>null</c>.</returns>
    public async ValueTask<Player?> GetObservingPlayerWithIdAsync(ushort objectId)
        => (await this.GetObserversAsync().ConfigureAwait(false)).OfType<Player>().FirstOrDefault(x => x.Id == objectId);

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
    public bool HasEffect(short number) => this._loaded?.Fight.MagicEffects.HasEffect(number) is true;

    /// <inheritdoc />
    public ValueTask TakeHitAsync(HitResult hit, ICombatant attacker) => this._loaded?.Fight.TakeHitAsync(hit, attacker) ?? default;

    /// <inheritdoc />
    public void Heal(uint amount) => this._loaded?.Fight.Heal(amount);

    /// <summary>Takes a part of the shield, by the shield burn of Season 9.</summary>
    /// <param name="percent">The percentage.</param>
    public void BurnShield(int percent) => this._loaded?.Fight.BurnShield(percent);

    /// <summary>Attacks a target. The caller checks before whether the player is allowed to attack it from its place.</summary>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill, if there is one.</param>
    /// <param name="isCombo">Whether the skill completed a combo.</param>
    /// <param name="damageFactor">The damage factor of the skill.</param>
    /// <returns>The hit, which can be a miss; <c>null</c> if there was no attack, because one of both is dead or on another map.</returns>
    public ValueTask<HitResult?> AttackAsync(IAttackable target, AttackSkill? skill = null, bool isCombo = false, double damageFactor = 1)
        => this._loaded?.Attack.ExecuteAsync(target, skill, isCombo, damageFactor) ?? default;

    /// <summary>Adds experience of the kind which the character currently gains.</summary>
    /// <param name="experience">The experience.</param>
    /// <param name="killed">What was killed for it, if anything.</param>
    /// <returns>The task.</returns>
    public ValueTask AddExperienceAsync(int experience, IAttackable? killed = null) => this._loaded?.Progress.AddExperienceAsync(experience, killed) ?? default;

    /// <summary>Lets mana, health, ability and shield recover, and a hero or an outlaw fade, for the time since the last call. Don't call it twice at the same time.</summary>
    /// <returns>The task.</returns>
    public ValueTask RegenerateAsync() => this._loaded is { } loaded ? loaded.Fight.RegenerateAsync(loaded.Progress.Elapse) : default;

    /// <summary>Counts the time without a disturbance of the shield. Call it once per second.</summary>
    public void UpdateShieldRecovery() => this._loaded?.Fight.UpdateShieldRecovery();

    /// <summary>Notes whether the place of the player is safe.</summary>
    public void UpdateIsInSafezone() => this._loaded?.Fight.SetIsInSafezone(this.IsInSafezone);

    /// <inheritdoc />
    public virtual async ValueTask DisposeAsync()
    {
        await this.DisconnectAsync().ConfigureAwait(false);
        if (this._gone.Task.IsCompleted || !this.IsInsideOfOwnWork)
        {
            await EndAsync().ConfigureAwait(false);
        }
        else
        {
            // Somebody else is taking the player out, and has to wait for the caller. The rest follows after the save.
            ThreadPool.UnsafeQueueUserWorkItem(_ => _ = this.RunLoggedAsync(EndAsync), null);
        }

        GC.SuppressFinalize(this);

        async ValueTask EndAsync()
        {
#pragma warning disable VSTHRD003 // It ends without the caller.
            await this._gone.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
            this._movement.Dispose();

            // The turns aren't disposed: a late save has nothing to do, but it must not fail.
            this._persistence.TryBlockSaves();
            this.PersistenceContext.Dispose();
            this.OnDisposed();
        }
    }

    /// <summary>Saves the progress, and tells more about the result.</summary>
    /// <returns><c>false</c> if it wasn't saved; <c>null</c> if nobody knows it.</returns>
    public ValueTask<bool?> TrySaveProgressAsync() => this._persistence.TrySaveAsync();

    /// <summary>Records the most recent attack target so party bots can prioritize assisting it.</summary>
    /// <param name="target">The attacked target.</param>
    internal void RecordLastAttackTarget(IAttackable target)
        => this._lastAttackTarget = new(target, this.GameContext.Clock.UtcNow + LastAttackTargetMemory);

    /// <summary>Resynchronizes the client's view of the player's position after an out-of-range skill attempt (throttled to 1/s per move).</summary>
    /// <returns>The task.</returns>
    internal ValueTask ResynchronizeOutOfRangeAsync() => this._movement.ResynchronizeOutOfRangeAsync();

    /// <summary>Forgets everything which was loaded, because somebody else has changed the stored data meanwhile. Only possible before the login, within the turn for the stored data.</summary>
    internal void RenewPersistenceContext()
    {
        var old = this.PersistenceContext;
        this.PersistenceContext = this.GameContext.PersistenceContextProvider.CreateNewPlayerContext(this.GameContext.Configuration);
        this._persistence.Context = this.PersistenceContext;
        old.Dispose();
    }

    /// <summary>Waits until the player has left and is saved, also if somebody else has begun with it. Inside of what has to end before, it doesn't wait.</summary>
    /// <returns>The task.</returns>
    internal async ValueTask WaitForSaveAsync()
    {
        if (!this.IsInsideOfOwnWork)
        {
#pragma warning disable VSTHRD003 // Another caller does it, and it doesn't need this one.
            await this._gone.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    /// <summary>Waits like <see cref="WaitForSaveAsync"/>, and also until everybody knows that the player has left, so that the account is free again.</summary>
    /// <returns>The task.</returns>
    /// <remarks>Whoever is told by <see cref="PlayerDisconnected"/> must not call it.</remarks>
    internal async ValueTask WaitForLogOffAsync()
    {
        if (!this.IsInsideOfOwnWork)
        {
#pragma warning disable VSTHRD003 // Another caller does it, and it doesn't need this one.
            await this._isGoneTold.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    /// <summary>Takes experience of the kind which the character currently gains. The client isn't told.</summary>
    /// <param name="getPercentage">Gets the percentage for the kind (<c>true</c> for master), the level of this kind and the status.</param>
    /// <returns>The task.</returns>
    internal ValueTask LoseExperienceAsync(Func<bool, int, HeroState, double> getPercentage) => this._loaded?.Progress.LoseExperienceAsync(getPercentage) ?? default;

    /// <summary>Gives the character another level.</summary>
    /// <param name="level">The level, which must exist.</param>
    /// <param name="isMaster">If set to <c>true</c>, it's the master level.</param>
    /// <returns>The task.</returns>
    internal ValueTask SetLevelAsync(int level, bool isMaster) => this._loaded?.Progress.SetLevelAsync(level, isMaster) ?? default;

    /// <summary>Fills up health and the like.</summary>
    internal void FillUp() => this._loaded?.Fight.FillUp();

    /// <summary>Takes shares of the money.</summary>
    /// <param name="carriedPercentage">The percentage of the money which the character carries.</param>
    /// <param name="vaultPercentage">The percentage of the money in the vault.</param>
    internal void LoseMoney(double carriedPercentage, double vaultPercentage)
    {
        if (GetLoss(this.Money, carriedPercentage) is > 0 and var lost)
        {
            this.TryRemoveMoney(lost);
        }

        if (vaultPercentage <= 0 || this.Account?.Vault is not { } vault)
        {
            return;
        }

        lock (vault)
        {
            vault.Money -= GetLoss(vault.Money, vaultPercentage);
        }

        if (this.Vault is not null)
        {
            this.Show<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(true));
        }

        static int GetLoss(int money, double percentage) => (int)Math.Clamp(money * percentage / 100, 0, Math.Max(money, 0));
    }

    /// <summary>Gives the player what a killed monster brings besides experience.</summary>
    /// <param name="striker">What struck the blow.</param>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <param name="isSummoned">Whether a player has summoned it.</param>
    internal void OnKilledMonster(CombatantKind striker, int monsterLevel, bool isSummoned)
    {
        this._loaded?.Fight.RecoverAfterKill(striker);
        this.ChangeHeroStatus(x => this.GameContext.OutlawRules.AddMonsterKill(x, monsterLevel, isSummoned));
    }

    /// <summary>Shows something, without waiting for the client.</summary>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="action">Uses the view.</param>
    internal void Show<TView>(Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        var queue = MapPresence.Of(this).Views;
        queue.Add(() => this.ShowAsync(action));
        queue.Start();
    }

    /// <summary>Changes the offered money. The caller shows it.</summary>
    /// <param name="amount">The whole offer.</param>
    /// <returns><c>false</c> if that's not possible.</returns>
    internal bool TryChangeOffer(uint amount)
    {
        if (this.Inventory?.ItemStorage is not { } storage)
        {
            return false;
        }

        lock (storage)
        {
            // After the exchange there is no backup any more, and nothing would give the money back.
            if (this.BackupInventory is null || this.Inventory?.ItemStorage != storage || new TradeOffer(storage.Money, this.TradingMoney).Change(amount, this.MaximumMoney) is not { } offer)
            {
                return false;
            }

            (storage.Money, this.TradingMoney) = (offer.Money, offer.TradingMoney);
            return true;
        }
    }

    /// <summary>The offer belongs to the other one now.</summary>
    internal void ForgetOffer()
    {
        this.TradingMoney = 0;
        this.BackupInventory = null;
        Interlocked.Exchange(ref this._savePendingWhileOffered, 0);
    }

    /// <summary>Gets ready for the offers of a trade.</summary>
    /// <param name="session">The trade.</param>
    /// <returns><c>false</c> if the player is gone, or if the trade has ended meanwhile.</returns>
    /// <remarks>Unconfirmed: items which are left from an earlier craft go back to the bag, so that nothing is lost.</remarks>
    internal ValueTask<bool> PrepareTradeAsync(TradeSession session) => this.RunPersistenceExclusiveAsync(async () =>
    {
        if (this.TradeSession != session || this._loaded is not { IsLeaving: false } loaded)
        {
            return false;
        }

        await this.PutBackItemsAsync(loaded).ConfigureAwait(false);
        await this.SaveProgressAsync().ConfigureAwait(false);
        this.TradingMoney = 0;
        this.BackupInventory = new(loaded.Inventory, loaded.Temporary) { IsTradeBackup = true };
        return true;
    });

    /// <summary>Ends a trade for this player. What is still offered comes back.</summary>
    /// <param name="session">The trade. If there is another one meanwhile, nothing happens.</param>
    /// <param name="result">The result to show, if any.</param>
    /// <returns>The task.</returns>
    internal Task EndTradeAsync(TradeSession session, TradeResult? result) => this.RunLoggedAsync(async () =>
    {
        var isEnded = await this.RunPersistenceExclusiveAsync(async () =>
        {
            if (this.TradeSession != session)
            {
                return false;
            }

            if (this._loaded is { } loaded)
            {
                await this.PutBackItemsAsync(loaded).ConfigureAwait(false);
            }

            this.TradeSession = null;
            await this.FlushDeferredSaveIfReadyAsync().ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        if (!isEnded)
        {
            return;
        }

        if (result is { } shown)
        {
            this.Show<ITradeFinishedPlugIn>(x => x.TradeFinishedAsync(shown));
            this.Show<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync());
            await ItemExpirySender.SendInventoryExpiriesAsync(this).ConfigureAwait(false);
            this.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        await this.PlayerState.TryAdvanceFromAsync(TradeStates, GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
    });

    /// <summary>Gives a part of the money which lay on the ground. The rate of the player still counts.</summary>
    /// <param name="part">The part.</param>
    /// <returns><c>false</c> if the player couldn't take anything of it.</returns>
    internal void SendPendingExpiredItemNotices()
    {
        string[] names;
        lock (this._lock)
        {
            if (this._pendingExpiredItemNames.Count == 0)
            {
                return;
            }

            names = [.. this._pendingExpiredItemNames];
            this._pendingExpiredItemNames.Clear();
        }

        foreach (var name in names)
        {
            this.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.TimeLimitedItemEnded, name));
        }
    }

    internal bool TryReceiveMoney(uint part)
    {
        var amount = this.GetMoneyOfDrop(part);
        return amount > 0 && this.TryChangeMoney(amount, this.MaximumMoney, this.GameContext.Configuration.ClampMoneyOnPickup);
    }

    /// <summary>Gives a part of the money which somebody else of the party has picked up.</summary>
    /// <param name="part">The part.</param>
    /// <returns><c>false</c> if the player can't take anything of it.</returns>
    /// <remarks>While others work with the stored data of this player, it gets the money after them. Then the answer is a forecast.</remarks>
    internal bool TryReceivePartyMoney(uint part)
    {
        var isReceived = false;
        var made = this._persistence.PostAsync(() => isReceived = this.TryReceiveMoney(part));
        return made.IsCompleted ? isReceived : this.CanReceiveMoney(this.GetMoneyOfDrop(part));
    }

    /// <summary>
    /// Saves progress immediately after a Chaos/NPC mix, persisting both the updated bag/fee and every result or leftover
    /// item currently in <see cref="TemporaryStorage"/> together inside the same save using <see cref="StorageLayout.NoSlot"/>.
    /// </summary>
    /// <returns><c>false</c> if it wasn't saved.</returns>
    internal ValueTask<bool> SaveProgressAfterMixAsync() => this._persistence.SaveAsync(ignoreDefer: true);

    /// <summary>Temporarily attaches items in <see cref="TemporaryStorage"/> to the inventory with <see cref="StorageLayout.NoSlot"/> for the duration of a direct context save.</summary>
    /// <returns>A scope that restores the temporary items when disposed, or <c>null</c> when nothing had to be attached.</returns>
    internal IDisposable? PrepareSaveScope() => this.AttachTemporaryItemsForSave();

    /// <summary>Records that the coin baseline for <paramref name="account"/> was established explicitly during login or load.</summary>
    /// <param name="account">The account whose baseline is known.</param>
    internal void MarkCoinBaselineKnown(Account account) => this._baselineAccount = account;

    /// <summary>Flushes a previously deferred save once no trade or crafting items remain detached from the bag.</summary>
    /// <returns>The task.</returns>
    internal async ValueTask FlushDeferredSaveIfReadyAsync()
    {
        if (!this.HasOfferedItems && Interlocked.Exchange(ref this._savePendingWhileOffered, 0) != 0)
        {
            await this.SaveProgressAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Makes sure that nothing is saved any more, and tells it to the player. The caller lets the player leave.</summary>
    internal void BlockSaves()
    {
        if (!this._persistence.TryBlockSaves())
        {
            return;
        }

        // It doesn't wait for the client, which may never answer.
        var queue = MapPresence.Of(this).Views;
        var text = this.GetText(() => PlayerMessage.DatabaseInterruptedLogInAgain);
        queue.Add(() => this.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)));
        queue.Start();
    }

    /// <summary>
    /// Goes to the area of a duel, or away from it, also if somebody has just asked the player for a trade or a party. The question, and
    /// a trade, end then.
    /// </summary>
    /// <param name="room">The room.</param>
    /// <param name="gate">The gate.</param>
    /// <param name="isLeaving">Whether the player goes away from the area.</param>
    /// <param name="limit">How long it waits for the end of a trade for which somebody else is just caring; <c>null</c> for any time.</param>
    /// <returns>
    /// <c>false</c> if it isn't possible, or not necessary any more; <c>null</c> if it would have to wait while the player has its turn to
    /// change stored data. The end of the trade can need the same turn, so the caller has to try it again without it.
    /// </returns>
    internal async ValueTask<bool?> WarpForDuelAsync(DuelRoom room, ExitGate gate, bool isLeaving, TimeSpan? limit)
    {
        // Whoever has come back to the same room meanwhile isn't sent away.
        bool IsWanted() => isLeaving ? this._duelPlace == room && this._duelRoom != room : this._duelRoom == room;
        var isAsked = this.IsAsked;
        while (!await this.WarpToAsync(gate, isLeaving ? null : room, IsWanted).ConfigureAwait(false))
        {
            var wasAsked = isAsked;
            isAsked = this.IsAsked;
            if (!IsWanted() || (!isAsked && !wasAsked))
            {
                return false;
            }

            if (await this.PlayerState.TryAdvanceFromAsync([GameLogic.PlayerState.PartyRequest, GameLogic.PlayerState.GuildRequest], GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false))
            {
                this.LastPartyRequester = null;
                this.LastPartyRequestUtc = null;
                this.LastGuildRequester = null;
            }

            await this.CancelTradeAsync().ConfigureAwait(false);
            if (!this.IsAsked)
            {
                continue;
            }

            if (this.IsChangingStoredData)
            {
                return null;
            }

            if (limit <= TimeSpan.Zero)
            {
                return false;
            }

            var wait = TimeSpan.FromSeconds(1);
            limit -= wait;
            await this.GameContext.Clock.Delay(wait).ConfigureAwait(false);
        }

        lock (this._lock)
        {
            if (isLeaving && IsWanted())
            {
                // The exit is on the map of the area.
                this._duelPlace = null;
            }
        }

        return true;
    }

    /// <summary>Enters the room of a duel. Only the room calls it.</summary>
    /// <param name="room">The room.</param>
    /// <returns><c>false</c> without a character in the world, or if there is a room already.</returns>
    internal bool TryEnterDuel(DuelRoom room)
    {
        lock (this._lock)
        {
            if (this._duelRoom is not null || this._loaded is not { IsLeaving: false })
            {
                return false;
            }

            this._duelRoom = room;
            return true;
        }
    }

    /// <summary>Leaves the room of a duel. Only the room calls it.</summary>
    /// <param name="room">The room.</param>
    /// <returns><c>false</c> if the player isn't in it.</returns>
    internal bool LeaveDuel(DuelRoom room)
    {
        lock (this._lock)
        {
            if (this._duelRoom != room)
            {
                return false;
            }

            this._duelRoom = null;
            return true;
        }
    }

    /// <summary>Determines whether the player is on a map or goes there.</summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c> if so.</returns>
    internal bool IsOnTheWayTo(GameMapDefinition map)
    {
        lock (this._lock)
        {
            return (this._destination?.Map ?? this._currentMap)?.Definition == map;
        }
    }

    /// <summary>Joins a party. Only the party calls it.</summary>
    /// <param name="party">The party.</param>
    /// <returns><c>false</c> without a character in the world, or if there is a party already.</returns>
    internal bool TryJoin(Party party)
    {
        lock (this._lock)
        {
            if (this._party is not null || this._loaded is not { IsLeaving: false })
            {
                return false;
            }

            this._party = party;
            return true;
        }
    }

    /// <summary>Leaves a party. Only the party calls it.</summary>
    internal void LeaveParty()
    {
        lock (this._lock)
        {
            this._party = null;
            this._loaded?.Fight.SetNearbyMembers(0);
        }
    }

    /// <summary>Sets how many members of the party are nearby.</summary>
    /// <param name="party">The party for which they were counted.</param>
    /// <param name="count">Their number.</param>
    internal void SetNearbyMembers(Party party, int count)
    {
        lock (this._lock)
        {
            if (this._party == party)
            {
                this._loaded?.Fight.SetNearbyMembers(count);
            }
        }
    }

    /// <summary>Does something which the dead can't do. No death comes in between.</summary>
    /// <param name="action">What has to be done. It must not use the map or the walker.</param>
    /// <returns><c>false</c> if no character is loaded, or if it's dead.</returns>
    internal bool TryWhileAlive(Action action) => this._loaded?.Fight.TryWhileAlive(action) is true;

    /// <summary>Changes whether the character is a hero or an outlaw.</summary>
    /// <param name="change">Gets the new status.</param>
    internal void ChangeHeroStatus(Func<HeroStatus, HeroStatus> change) => this._loaded?.Progress.ChangeStatus(change);

    /// <summary>
    /// Makes a short change as one step for everybody who works with the stored data of this player or saves it, without waiting
    /// for them: what they do can need the caller.
    /// </summary>
    /// <param name="change">The change. It must not wait for anything.</param>
    /// <param name="then">What follows, for example the views. It's only awaited if the change could be made at once.</param>
    /// <returns>The task.</returns>
    internal ValueTask ChangeStoredDataAsync(Action change, Func<ValueTask> then)
    {
        var made = this._persistence.PostAsync(change);
        if (made.IsCompleted)
        {
            return FinishAsync();
        }

        // What the caller holds, such as its turn to change stored data, isn't passed on.
        ThreadPool.UnsafeQueueUserWorkItem(_ => _ = this.RunLoggedAsync(FinishAsync), null);
        return default;

        async ValueTask FinishAsync()
        {
#pragma warning disable VSTHRD003 // It ends without the caller.
            await made.ConfigureAwait(false);
#pragma warning restore VSTHRD003
            await then().ConfigureAwait(false);
        }
    }

    /// <summary>Selects a free place of a gate.</summary>
    /// <param name="gate">The gate.</param>
    /// <returns>The place; <c>null</c> if there is none.</returns>
    internal async ValueTask<(GameMap Map, Point Position)?> SelectPlaceAsync(ExitGate gate)
    {
        GameMap? map = null;
        if (gate.Map is { } definition)
        {
            await this.RunLoggedAsync(async () => map = this._miniGame?.Map is { } own && own.Definition == definition ? own : await this.GameContext.GetMapForPlayerPlaceAsync(definition).ConfigureAwait(false)).ConfigureAwait(false);
        }

        return map?.Terrain.RandomWalkableCoordinate(new TileArea(gate.X1, gate.Y1, gate.X2, gate.Y2), this._random) is { } position ? (map, position) : null;
    }

    /// <summary>Does something whose failure is only logged.</summary>
    /// <param name="action">What has to be done.</param>
    /// <returns>The task.</returns>
    internal async Task RunLoggedAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // What fails, such as a plug-in, must not cost the progress of the player.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogError(ex, "Something failed for a player.");
        }
    }

    /// <summary>Does something whose failure is only logged.</summary>
    /// <param name="action">What has to be done.</param>
    internal void RunLogged(Action action)
    {
        try
        {
            action();
        }
#pragma warning disable CA1031 // What fails, such as a plug-in, must not cost the progress of the player.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogError(ex, "Something failed for a player.");
        }
    }

    /// <summary>Does what follows a death, without letting the attacker wait.</summary>
    /// <param name="death">The death.</param>
    /// <param name="hitNotice">Tells the plug-ins of the deadly hit. They hear of the death afterwards.</param>
    internal void BeginDeath(DeathInformation death, Task hitNotice)
    {
        if (this._loaded is not { } loaded)
        {
            return;
        }

        this._movement.Die();
        if (this.MuHelper.End())
        {
            this.MuHelper.ShowEnd();
        }

        // The time counts from the death. What the attacker holds, such as its turn to change stored data, isn't passed on:
        // two players who kill each other would otherwise wait for each other.
        var time = this.GameContext.Clock.Delay(ReturnDelay);
        ThreadPool.UnsafeQueueUserWorkItem(_ => _ = this.RunLoggedAsync(() => this.DieAsync(loaded, death, hitNotice, time)), null);
    }

    /// <summary>Is called when somebody has hit the player, or tried to.</summary>
    /// <param name="attacker">Who it was.</param>
    internal virtual void OnHitBy(ICombatant attacker)
    {
    }

    /// <summary>Is called when somebody has hit the player, or tried to, with full hit metadata.</summary>
    /// <param name="attacker">Who it was.</param>
    /// <param name="hit">The hit details.</param>
    internal virtual void OnHitBy(ICombatant attacker, HitInfo hit) => this.OnHitBy(attacker);

    /// <summary>Makes the views of the client. It's called once, when the views are needed for the first time.</summary>
    /// <returns>The views.</returns>
    protected virtual ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => throw new NotSupportedException("This player has no views.");

    /// <summary>Is called after the player has left, is saved, and nothing of it is needed any more.</summary>
    protected virtual void OnDisposed()
    {
    }

    /// <summary>Changes the state. A plug-in which fails is only logged.</summary>
    private async ValueTask<bool> TryAdvanceAsync(State state)
    {
        var isAdvanced = false;
        await this.RunLoggedAsync(async () => isAdvanced = await this.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false)).ConfigureAwait(false);
        return isAdvanced || this.PlayerState.CurrentState == state;
    }

    /// <summary>Ends a trade or the question for it, unless it's just being finished.</summary>
    private Task CancelTradeAsync()
        => this.TradeSession is { } session ? this.RunLoggedAsync(() => BaseTradeAction.CancelTradeAsync(this, session)) : Task.CompletedTask;

    private void StartConflictDisconnect(bool showConflictMessage)
    {
        Volatile.Write(ref this._disconnectedWithoutSave, 1);
        Volatile.Write(ref this._lastSaveFailed, 1);
        var task = Task.Run(() => this.RunLoggedAsync(async () =>
        {
            if (showConflictMessage)
            {
                var text = this.GetText(() => PlayerMessage.SaveConflictsDisconnected);
                try
                {
                    await this.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal))
                        .AsTask()
                        .WaitAsync(TimeSpan.FromSeconds(2))
                        .ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    this.Logger.LogWarning("Timed out sending repeated-conflict disconnect notice to player.");
                }
            }

            await this.DisconnectWithoutSaveAsync().ConfigureAwait(false);
        }));
        var previous = Interlocked.Exchange(ref this._conflictDisconnectTask, task);
        if (previous is { IsCompleted: false })
        {
            Volatile.Write(ref this._conflictDisconnectTask, Task.WhenAll(previous, task));
        }
    }

    /// <summary>Determines whether this player currently has unsaved or unbaselined shared coin changes.</summary>
    /// <returns><c>true</c> if shared coins are active and either no baseline was recorded on load or local balances differ from the baseline.</returns>
    private bool HasUnsavedSharedCoinChanges()
    {
        if (SharedAccountStore.Current is null
            || this.Account is not { IsBot: false, IsTemplate: false, LoginName.Length: > 0 } account
            || this.IsTemplatePlayer)
        {
            return false;
        }

        if (!ReferenceEquals(this._baselineAccount, account)
            || !SharedCoinCoordinator.TryGetBaseline(account, out var baseline))
        {
            return true;
        }

        return !(CoinBalances.Of(account) - baseline).IsZero;
    }

    /// <summary>Tells that the player has left, as soon as it's saved.</summary>
    private async Task FinishAsync(Task left)
    {
#pragma warning disable VSTHRD003 // It ends without this one.
        await left.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        this._gone.SetResult();
        await this.RunLoggedAsync(() => this.PlayerDisconnected.SafeInvokeAsync(this)).ConfigureAwait(false);
        this._isGoneTold.SetResult();
        await this.TryAdvanceAsync(GameLogic.PlayerState.Finished).ConfigureAwait(false);
    }

    /// <summary>Waits until the player has left, but not inside of what has to end before.</summary>
    private async ValueTask WaitUnlessInsideAsync(TaskCompletionSource left)
    {
        if (!this.IsInsideOfOwnWork)
        {
#pragma warning disable VSTHRD003 // Another caller does it, and it doesn't need this one.
            await left.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    private uint GetWhole(AttributeSystem.AttributeDefinition attribute)
    {
        var value = this.Attributes?[attribute] ?? 0f;
        if (float.IsNaN(value) || value <= 0f)
        {
            return 0u;
        }

        if (float.IsPositiveInfinity(value))
        {
            return uint.MaxValue;
        }

        return attribute == Stats.CurrentHealth && value < 1f ? 1u : (uint)Math.Clamp((double)value, uint.MinValue, uint.MaxValue);
    }

    private Loaded Load(Character character)
    {
        character.Inventory ??= this.PersistenceContext.CreateNew<ItemStorage>();
        var inventory = new InventoryStorage(character.Inventory, character.InventoryExtensions);
        if (this.Account is { IsBot: false, IsTemplate: false } account && !this.IsTemplatePlayer)
        {
            if (SharedAccountStore.Current is null || account.LoginName.Length == 0 || ReferenceEquals(this._baselineAccount, account))
            {
                SharedCoinCoordinator.EnsureBaseline(account);
                this._baselineAccount = account;
            }
        }
        else
        {
            this._baselineAccount = null;
        }

        var attributes = new ItemAwareAttributeSystem(this.Account, character, this.GameContext.Configuration, inventory, this.GameContext.ItemPowerUpFactory, this.Logger);
        var fight = new PlayerFight(this, attributes, inventory, this._random);
        this._fight = fight;
        var attack = new PlayerAttack(this, attributes, inventory, fight, this._random);
        var progress = new PlayerProgress(this, character, attributes, fight);
        var shop = new ShopStorage(character.Inventory);
        inventory.OtherPart = shop;
        inventory.EquippedItemsChanged += this.OnEquippedItemsChanged;
        var skills = new SkillList(this, character, attributes, inventory);
        return new(character, attributes, inventory, shop, new(StorageLayout.Temporary, new TemporaryItemStorage()), fight, attack, progress, skills);
    }

    /// <summary>Lets the state follow whether the player lives.</summary>
    private async ValueTask UpdateStateOfLifeAsync()
    {
        // The player can come back to life, leave or die again meanwhile. Whoever changes the state last sees it here.
        while (true)
        {
            var state = this.PlayerState.CurrentState;
            bool isDead;
            bool isChangingMapInFlight;
            lock (this._lock)
            {
                isDead = this._loaded is { IsLeaving: false } loaded && loaded.Fight.LastDeath is not null;
                isChangingMapInFlight = state == GameLogic.PlayerState.ChangingMap && (!isDead || this._destination is not null);
            }

            if (isDead == (state == GameLogic.PlayerState.Dead) || isChangingMapInFlight || state == GameLogic.PlayerState.CharacterSelection)
            {
                return;
            }

            // Only from two states somebody can die, so everything else ends before.
            var isChanged = isDead && await this.TryAdvanceAsync(GameLogic.PlayerState.Dead).ConfigureAwait(false);
            if (!isChanged && state != GameLogic.PlayerState.EnteredWorld)
            {
                await this.RunLoggedAsync(async () => isChanged = await this.PlayerState.TryAdvanceFromAsync([state], GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false)).ConfigureAwait(false);
            }

            if (!isChanged)
            {
                return;
            }
        }
    }

#pragma warning disable VSTHRD003 // The notice is already running, and the time of the clock doesn't need any thread.
    private async ValueTask DieAsync(Loaded loaded, DeathInformation death, Task hitNotice, Task time)
    {
        // Something else, such as a warp, can bring the player back to life at any time. Then nothing of this may touch it any more.
        bool IsDead() => this._loaded == loaded && loaded.Fight.LastDeath == death;
        if (IsDead())
        {
            await this.CancelTradeAsync().ConfigureAwait(false);
        }

        await this.UpdateStateOfLifeAsync().ConfigureAwait(false);
        lock (this._lock)
        {
            if (IsDead())
            {
                this.LastPartyRequester = null;
                this.LastPartyRequestUtc = null;
                this.LastGuildRequester = null;
                this.Vault = null;
                this.OpenedNpc = null;
            }
        }

        await this.RunLoggedAsync(() => this.RunPersistenceExclusiveAsync(() => IsDead() ? this.PutBackItemsAsync(loaded) : default)).ConfigureAwait(false);
        if (IsDead())
        {
            await this.RunLoggedAsync(loaded.Fight.MagicEffects.ClearEffectsAfterDeathAsync).ConfigureAwait(false);
        }

        await hitNotice.ConfigureAwait(false);
        if (IsDead() && this._miniGame is IDeathObserver observer)
        {
            await this.RunLoggedAsync(() => observer.OnDeathAsync(this, death)).ConfigureAwait(false);
        }

        if (IsDead())
        {
            ActivityLog.ActivityLogEmitter.EmitPlayerDefeat(this, death.Killer);
        }

        if (this.GameContext.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>() is { } plugIn)
        {
            await this.RunLoggedAsync(() => plugIn.AttackableGotKilledAsync(this, death.Killer)).ConfigureAwait(false);
        }

        await time.ConfigureAwait(false);
        await this.ReturnAsync(loaded, death).ConfigureAwait(false);
    }
#pragma warning restore VSTHRD003

    /// <summary>Goes to another map.</summary>
    /// <param name="gate">The gate at which the player arrives.</param>
    /// <param name="duelRoom">The room, if it brings the player to its area.</param>
    /// <param name="isWanted">Says whether the player still has to go there. It's called more than once, also under the lock.</param>
    private async ValueTask<bool> WarpToAsync(ExitGate gate, DuelRoom? duelRoom, Func<bool>? isWanted)
    {
        // Unconfirmed: a random free tile of the gate. One draw selects it.
        if (gate.Map is not { } definition
            || await this.GetMapAsync(definition).ConfigureAwait(false) is not { } map
            || map.Terrain.RandomWalkableCoordinate(new TileArea(gate.X1, gate.Y1, gate.X2, gate.Y2)) is not { } target
            || isWanted?.Invoke() is false)
        {
            return false;
        }

        // If a living player is in an open trade, cancel it cleanly and finish saving both sides before moving
        // so event and GM warps do not silently fail while leaving items and Zen offered.
        // Dead-player respawns skip this so they cannot deadlock against an in-flight trade save.
        if (!this.IsChangingStoredData && this.IsAlive && this.TradeSession is { } activeTrade)
        {
            var partner = activeTrade.GetPartner(this) as Player;
            await this.CancelTradeAsync().ConfigureAwait(false);
            if (this.TradeSession is not null)
            {
                return false;
            }

            if (!await this.SaveProgressAsync().ConfigureAwait(false))
            {
                return false;
            }

            if (partner is { IsLeaving: false, IsChangingStoredData: false })
            {
                await partner.SaveProgressAsync().ConfigureAwait(false);
            }
        }

        // Another warp can already have changed the state. Then only that one, or the arrival, changes it back.
        var hasChanged = false;
        var before = this._destination;
        await this.RunLoggedAsync(async () => hasChanged = await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.ChangingMap).ConfigureAwait(false)).ConfigureAwait(false);
        if (!hasChanged && this.PlayerState.CurrentState != GameLogic.PlayerState.ChangingMap)
        {
            return false;
        }

        Func<ValueTask>? leaving = null;
        var destination = new Destination(map);
        MiniGameContext? leftGame = null;
        var origin = default(Point);
        NPC.NonPlayerCharacter? closedNpc = null;

        bool isLeaving;
        bool isTrading;
        lock (this._lock)
        {
            isLeaving = this._loaded is not { IsLeaving: false };
            isTrading = this.TradeSession is not null;
        }

        if (isLeaving)
        {
            if (hasChanged)
            {
                await this.TryAdvanceAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
                await this.UpdateStateOfLifeAsync().ConfigureAwait(false);
            }

            return false;
        }

        ValueTask PerformWarpAsync()
        {
            BackupItemStorage? backupToReturn = null;
            var shouldReturnTemp = false;
            lock (this._lock)
            {
                if (this._loaded is not { IsLeaving: false })
                {
                    return default;
                }

                // Another warp can have been faster. The earlier one doesn't count: its arrival has already changed the state.
                hasChanged &= this._destination is null || this._destination == before;
                if (isWanted?.Invoke() is not false)
                {
                    origin = this.Position;
                    leaving = this.LeaveMap();
                    leftGame = this._miniGame;
                    this.GoTo(destination, duelRoom);
                    leftGame = leftGame == this._miniGame ? null : leftGame;

                    // A warp closes any open NPC dialog and returns crafting temporary items within the same persistence turn.
                    this.Vault = null;
                    closedNpc = this.OpenedNpc;
                    this.OpenedNpc = null;
                    if (this.TradeSession is null)
                    {
                        // Otherwise the end of the trade still needs it. A dead player can be brought away while the exchange is saved.
                        backupToReturn = this.BackupInventory;
                        shouldReturnTemp = this._loaded is not null && (backupToReturn is not null || this._loaded.Temporary.Items.Count > 0);
                        this.BackupInventory = null;
                    }

                    this._place = map.Definition;
                    this.Position = target;
                    this.ReviveIfDead();
                    if (gate.Direction != Direction.Undefined)
                    {
                        this.Rotation = gate.Direction;
                    }
                }
            }

            if (leaving is not null && shouldReturnTemp)
            {
                return new ValueTask(this.RunLoggedAsync(async () =>
                {
                    var returned = await TemporaryStorageReturner.ReturnAsync(this, this.TemporaryStorage, backupToReturn).ConfigureAwait(false);
                    if (returned > 0)
                    {
                        await this.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        await this.FlushDeferredSaveIfReadyAsync().ConfigureAwait(false);
                    }
                }));
            }

            return default;
        }

        if (isTrading)
        {
            // Leave saving to the trade's persistence turn so WarpToAsync cannot deadlock against an in-flight trade save.
            // Position, map, and dialog fields are mutated together under this._lock, and WritePlace reads (place, PositionX, PositionY)
            // under the same lock, so the trade save observes either the full pre-warp or full post-warp location (never a split state).
            await PerformWarpAsync().ConfigureAwait(false);
        }
        else
        {
            await this.RunPersistenceExclusiveAsync(PerformWarpAsync).ConfigureAwait(false);
        }

        if (leaving is null)
        {
            if (hasChanged)
            {
                await this.TryAdvanceAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
                await this.UpdateStateOfLifeAsync().ConfigureAwait(false);
            }

            return false;
        }

        if (closedNpc is not null)
        {
            this.Show<Views.NPC.INpcDialogClosedPlugIn>(x => x.DialogClosedAsync(closedNpc.Definition));
        }

        await this.RunLoggedAsync(leaving).ConfigureAwait(false);
        await this.RunLoggedAsync(() => leftGame?.OnLeftAsync(this, origin) ?? default).ConfigureAwait(false);
        destination.IsAnnounced = true;
        await this.InvokeViewPlugInAsync<IMapChangePlugIn>(x => x.MapChangeAsync()).ConfigureAwait(false);
        return true;
    }

    private async ValueTask ReturnAsync(Loaded loaded, DeathInformation death)
    {
        var args = new SpawnGateSelectionArgs();
        var duelRoom = this._duelRoom is { State: not DuelState.DuelRequested } room ? room : null;
        if (this.GameContext.PlugInManager.GetPlugInPoint<IPlayerSpawnGateSelectionPlugIn>() is { } selection)
        {
            await this.RunLoggedAsync(() => selection.SelectSpawnGateAsync(this, args)).ConfigureAwait(false);
        }

        var own = args.Gate is { } gate ? await this.SelectPlaceAsync(gate).ConfigureAwait(false) : null;
        if (own is null && this.CurrentMap is null)
        {
            return;
        }

        var selected = own ?? await this.SelectReturnPlaceAsync(this.CurrentMap!, this.Position).ConfigureAwait(false);

        // Transition to ChangingMap before leaving the map so observers and concurrent ticks see it before removal.
        var hasChanged = false;
        await this.RunLoggedAsync(async () => hasChanged = await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.ChangingMap).ConfigureAwait(false)).ConfigureAwait(false);
        if (!hasChanged && this.PlayerState.CurrentState != GameLogic.PlayerState.ChangingMap)
        {
            return;
        }

        var destination = new Destination(selected.Map);
        Func<ValueTask>? leaving = null;
        lock (this._lock)
        {
            // The player can have left meanwhile, or something else has brought it back.
            if (this._loaded == loaded && !loaded.IsLeaving && loaded.Fight.LastDeath == death)
            {
                leaving = this.LeaveMap();
                this.GoTo(destination, duelRoom?.IsOn(selected.Map) is true ? duelRoom : null);
                this._place = selected.Map.Definition;
                this.Position = selected.Position;
                loaded.Fight.Revive();
            }
        }

        if (leaving is null)
        {
            if (hasChanged)
            {
                await this.TryAdvanceAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
                await this.UpdateStateOfLifeAsync().ConfigureAwait(false);
            }

            return;
        }

        await this.RunLoggedAsync(leaving).ConfigureAwait(false);
        destination.IsAnnounced = true;
        await this.InvokeViewPlugInAsync<IRespawnAfterDeathPlugIn>(x => x.RespawnAsync()).ConfigureAwait(false);
        await this.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        if (duelRoom is not null && this._duelRoom != duelRoom)
        {
            // The duel has ended meanwhile, perhaps before the player was on the way to the area.
            await duelRoom.SendAwayAsync(this).ConfigureAwait(false);
        }
    }

    /// <summary>Selects where the dead come back.</summary>
    /// <remarks>
    /// Unconfirmed: at a random spawn gate of the safe map, which is the current one if none is configured. Two draws select the
    /// gate and its tile. Without any, it's the place of the death.
    /// </remarks>
    private async ValueTask<(GameMap Map, Point Position)> SelectReturnPlaceAsync(GameMap current, Point position)
    {
        if (PlayerActions.ItemConsumeActions.TalismanOfResurrectionConsumeHandlerPlugIn.GetSavedAnchor(this) is { } anchor)
        {
            var anchorDef = this.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == anchor.MapNumber && m.IsActive);
            if (anchorDef is not null && await this.GameContext.GetMapForPlayerPlaceAsync(anchorDef).ConfigureAwait(false) is { } anchorMap)
            {
                PlayerActions.ItemConsumeActions.TalismanOfResurrectionConsumeHandlerPlugIn.ClearAnchor(this);
                return (anchorMap, anchor.Position);
            }
        }

        var map = current;
        if (current.Definition.SafezoneMap is { } safe)
        {
            await this.RunLoggedAsync(async () => map = await this.GameContext.GetMapForPlayerPlaceAsync(safe).ConfigureAwait(false) ?? current).ConfigureAwait(false);
        }

        var gate = map.Definition.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(this._random);
        return gate is not null && map.Terrain.RandomWalkableCoordinate(new TileArea(gate.X1, gate.Y1, gate.X2, gate.Y2), this._random) is { } free
            ? (map, free)
            : (current, position);
    }

    /// <summary>Selects where a character comes into the world: at its stored place, or in the safe zone of its home if no server has the map.</summary>
    private async ValueTask<(GameMap Map, Point Position)?> SelectEntryPlaceAsync(Character character)
    {
        if (character.CurrentMap is not { } stored)
        {
            return null;
        }

        if (await this.GameContext.GetMapForPlayerAsync(stored).ConfigureAwait(false) is { } map)
        {
            return (map, new(character.PositionX, character.PositionY));
        }

        return character.CharacterClass?.HomeMap is { } home
            && home != stored
            && await this.GameContext.GetMapForPlayerAsync(home).ConfigureAwait(false) is { } homeMap
            && home.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(this._random) is { } gate
            && homeMap.Terrain.RandomWalkableCoordinate(new TileArea(gate.X1, gate.Y1, gate.X2, gate.Y2), this._random) is { } position
                ? (homeMap, position)
                : null;
    }

    /// <summary>Ends the character and saves it, as one step for everybody who changes stored data.</summary>
    private async ValueTask CloseCharacterAsync(Loaded loaded)
    {
        PlayerActions.CashShop.CashShopActions.Leave(this);
        await this.RunLoggedAsync(() => this.PutBackItemsAsync(loaded)).ConfigureAwait(false);
        if (!this.SavesDisabled)
        {
            await CharacterTimedEffectRestore.SaveActiveEffectsAsync(this, this.GameContext.Clock.UtcNow).ConfigureAwait(false);
            this.WritePlace();
        }

        this.Unload(loaded);
        var saved = await this.SaveProgressAsync().ConfigureAwait(false);
        Volatile.Write(ref this._lastSaveFailed, saved ? 0 : 1);
    }

    /// <summary>Takes care that no item which was put aside gets lost.</summary>
    /// <remarks>
    /// Whoever uses up items has to make a new backup, or they come back here. Unconfirmed: items which were already left from an earlier
    /// dialog go to any free place, and stay stored without a place if there is none; money which was paid to an NPC stays paid.
    /// </remarks>
    private async ValueTask PutBackItemsAsync(Loaded loaded)
    {
        HashSet<Item>? alreadyNoSlot = null;
        if (!loaded.IsLeaving)
        {
            lock (loaded.Inventory.ItemStorage)
            {
                foreach (var existing in loaded.Inventory.ItemStorage.Items)
                {
                    if (existing.ItemSlot == StorageLayout.NoSlot)
                    {
                        alreadyNoSlot ??= [];
                        alreadyNoSlot.Add(existing);
                    }
                }
            }
        }

        // The clearing doesn't change the slots of the items.
        List<Item> items = [.. loaded.Temporary.Items];
        loaded.Temporary.Clear();
        if (this.BackupInventory is { } backup)
        {
            // The money can have changed besides the offer, for example by a killed monster or what the party has picked up.
            var offer = this.TradingMoney;
            this.BackupInventory = null;
            this.TradingMoney = 0;
            await this.RunLoggedAsync(async () => await backup.RestoreOfferedOnlyAsync(items, offer).ConfigureAwait(false)).ConfigureAwait(false);
            items.AddRange(backup.PutAsideBefore);
        }

        var hasUnplaced = false;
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

                hasUnplaced = true;
            }
        }

        if (!loaded.IsLeaving)
        {
            bool anyNewlyQueued;
            lock (loaded.Inventory.ItemStorage)
            {
                anyNewlyQueued = hasUnplaced || loaded.Inventory.ItemStorage.Items.Any(
                    i => i.ItemSlot == StorageLayout.NoSlot && (alreadyNoSlot is null || !alreadyNoSlot.Contains(i)));
            }

            if (anyNewlyQueued)
            {
                TemporaryStorageReturner.NotifyFullBagSafeKeep(this);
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

            this._lastName = this.Name;
            this._loaded = null;
            this._place = null;
            this._destination = null;
            this.Vault = null;
            this.OpenedNpc = null;
            this.BackupInventory = null;
            this.LastPartyRequester = null;
            this.LastPartyRequestUtc = null;
            this.LastGuildRequester = null;
            this._guildRelationshipQuestion = null;
            this._guildStatus = null;
            this._guildWarContext = null;
            this.TradeSession = null;
            this.TradingMoney = 0;
            this._duelPlace = null;
            this._duelRoom = null;
            this._lastAttackTarget = null;
        }

        lock (loaded.Inventory.ItemStorage)
        {
            // Whoever has begun to change the money ends before the save.
        }

        this.PetCommandManager?.Stop();
        this.PetCommandManager = null;
        loaded.Skills.Dispose();
        loaded.Attack.Dispose();
        loaded.Fight.Dispose();
        loaded.Attributes.Dispose();
    }

    private void AskBeforeStateChange(StateChangingEventArgs e)
    {
        try
        {
            this.GameContext.PlugInManager.GetPlugInPoint<IPlayerStateChangingPlugIn>()?.PlayerStateChanging(this, e);
        }
#pragma warning disable CA1031 // A plug-in which fails must not keep the player from leaving.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogError(ex, "A plug-in failed before a change of the state.");
        }
    }

    /// <summary>The player is at another place. It's called under the lock.</summary>
    private void OnMoved()
    {
        if (this._loaded is not { } loaded)
        {
            return;
        }

        loaded.Fight.OnMoved();
        if (this.GameContext.PlugInManager.GetPlugInPoint<IAttackableMovedPlugIn>() is { } plugIn)
        {
            _ = this.RunLoggedAsync(() => plugIn.AttackableMovedAsync(this));
        }
    }

    /// <summary>Puts the player on a map. The caller holds the lock, and shows it without the lock.</summary>
    private Func<ValueTask> ComeTo(GameMap map)
    {
        var coming = map.Add(this);
        this._currentMap = map;
        this.OnMoved();
        return coming;
    }

    /// <summary>Notes where the player goes. It's called under the lock.</summary>
    /// <param name="destination">Where it goes.</param>
    /// <param name="duelRoom">The room, if it brings the player to its area.</param>
    private void GoTo(Destination destination, DuelRoom? duelRoom)
    {
        this._destination = destination;
        if (this._miniGame is { } game && game.Map != destination.Map)
        {
            this.LeaveMiniGame(game);
        }

        if (duelRoom is not null || this._duelPlace?.IsOn(destination.Map) is false)
        {
            this._duelPlace = duelRoom;
        }
    }

    /// <summary>Takes the player from the map. The caller holds the lock, and shows it without the lock.</summary>
    private Func<ValueTask> LeaveMap()
    {
        this._movement.Leave();
        this.Disturb();
        var leaving = this._currentMap?.Remove(this);
        this._currentMap = null;
        var hasHelperEnded = this.MuHelper.End();
        var summon = Interlocked.Exchange(ref this._summon, null);
        return async () =>
        {
            if (leaving is not null)
            {
                await leaving().ConfigureAwait(false);
            }

            if (hasHelperEnded)
            {
                this.MuHelper.ShowEnd();
            }

            await RemoveSummonAsync(summon).ConfigureAwait(false);
        };
    }

    /// <summary>Unconfirmed: whoever is brought away while dead (or with non-positive / non-finite health) lives again.</summary>
    private void ReviveIfDead()
    {
        if (this._loaded?.Fight is { IsAlive: false } fight)
        {
            fight.Revive();
        }
    }

    private void WritePlace()
    {
        var isLoaded = false;
        lock (this._lock)
        {
            if (this._loaded is { } loaded)
            {
                isLoaded = true;
                if (this._place is { } place)
                {
                    var position = this.Position;
                    loaded.Character.CurrentMap = place;
                    loaded.Character.PositionX = position.X;
                    loaded.Character.PositionY = position.Y;
                }
            }
        }

        if (isLoaded && !this.SavesDisabled)
        {
            CharacterTimedEffectRestore.SyncActiveEffects(this, this.GameContext.Clock.UtcNow);
        }
    }

    private long GetMoneyOfDrop(uint part)
        => this.Attributes is { } attributes ? Math.Min((long)(part * (double)attributes[Stats.MoneyAmountRate]), int.MaxValue) : 0;

    private bool CanReceiveMoney(long amount)
        => amount > 0 && (this.GameContext.Configuration.ClampMoneyOnPickup ? this.Money < this.MaximumMoney : this.Money + amount <= this.MaximumMoney);

    private bool TryChangeMoney(long change, int limit, bool isCut = false)
    {
        if (this.Inventory?.ItemStorage is not { } storage)
        {
            return false;
        }

        lock (storage)
        {
            // Money which comes after the last save would be lost.
            var result = storage.Money + change;
            if (isCut && result > limit)
            {
                result = Math.Max(storage.Money, limit);
            }

            if (this.Inventory?.ItemStorage != storage || result < 0 || (change > 0 && result > limit) || (isCut && result == storage.Money))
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

    private IDisposable? AttachTemporaryItemsForSave()
    {
        var loaded = this._loaded;
        if (loaded is null || loaded.Temporary.Items.Count == 0)
        {
            return null;
        }

        List<(Item Item, byte Slot)>? shadowAdded = null;
        var invItems = loaded.Inventory.ItemStorage.Items;
        lock (loaded.Inventory.ItemStorage)
        {
            foreach (var item in loaded.Temporary.Items)
            {
                if (!invItems.Contains(item))
                {
                    shadowAdded ??= [];
                    shadowAdded.Add((item, item.ItemSlot));
                    item.ItemSlot = StorageLayout.NoSlot;
                    invItems.Add(item);
                }
            }
        }

        return shadowAdded is null ? null : new ShadowItemScope(loaded.Inventory.ItemStorage, shadowAdded);
    }

    private sealed record LastAttackTarget(IAttackable Target, DateTime End);

    private sealed class ShadowItemScope(ItemStorage storage, List<(Item Item, byte Slot)> items) : IDisposable
    {
        public void Dispose()
        {
            lock (storage)
            {
                foreach (var (item, slot) in items)
                {
                    storage.Items.Remove(item);
                    item.ItemSlot = slot;
                }
            }
        }
    }

    private sealed record Loaded(Character Character, ItemAwareAttributeSystem Attributes, InventoryStorage Inventory, ShopStorage Shop, Storage Temporary, PlayerFight Fight, PlayerAttack Attack, PlayerProgress Progress, SkillList Skills)
    {
        /// <summary>Gets or sets how much the server knows about the character.</summary>
        public ServerKnowledge Server { get; set; }

        /// <summary>Gets or sets the guild, if the character left before the server knew that it came.</summary>
        public uint? GuildOfLeaving { get; set; }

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
