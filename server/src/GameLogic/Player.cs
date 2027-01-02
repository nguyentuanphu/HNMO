// <copyright file="Player.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;
using Nito.AsyncEx;

/// <summary>
/// The base implementation of a player.
/// </summary>
public class Player : AsyncDisposable, IBucketMapObserver, IAttackable, IAttacker, ITrader, IPartyMember, IRotatable, IHasBucketInformation, ISupportWalk, IMovable, ILoggerOwner<Player>
{
    /// <summary>
    /// The window within which an owner's latest player attack keeps that target eligible for companion attack assistance.
    /// </summary>
    internal static readonly TimeSpan ActiveAttackTargetWindow = TimeSpan.FromSeconds(15);

    private const int IceSkillNumber = 7;

    private static readonly MagicEffectDefinition GMEffect = new GameMasterMagicEffectDefinition
    {
        InformObservers = true,
        Name = "GM MARK",
        Number = 28,
        StopByDeath = false,
    };

    /// <summary>
    /// The duration until a hero state falls back one step.
    /// </summary>
    private static readonly TimeSpan HeroStateDuration = TimeSpan.FromHours(1);

    /// <summary>How long a leaving player waits for its request which is handled right now.</summary>
    private static readonly TimeSpan RunningRequestTimeout = TimeSpan.FromSeconds(10);

    private readonly MoveItemAction _moveAction = new();

    private readonly PlayerExperience _experience;

    /// <summary>
    /// Serializes context mutations done by this player's action handlers against the periodic and
    /// disconnect progress saves, which run on an independent timer flow. See
    /// <see cref="RunPersistenceExclusiveAsync{T}"/>.
    /// </summary>
    private readonly PlayerPersistence _persistence;
    private bool _inPacketExclusive;
    private Func<ValueTask>? _afterPacketExclusive;

    private readonly PlayerMovement _movement;

    /// <summary>
    /// The character whose kept timed effects (see <see cref="TimedEffectPersistence"/>) were given back to this player.
    /// Until then, a save must not write the effects of the character, or it would remove its saved ones.
    /// </summary>
    private Character? _timedEffectsLoadedFor;

    private readonly PlayerSummon _summon;

    private readonly PlayerMapTransitions _mapTransitions;

    private readonly PlayerStorages _storages;

    private readonly PlayerAppearanceData _appearanceData;

    private readonly ObserverToWorldViewAdapter _observerToWorldViewAdapter;

    private readonly Lazy<MuHelper.MuHelper> _muHelperLazy;

    private Offline.LiveCharacterSessionTracker? _liveSessionTracker;

    private readonly MapPowerUps _mapPowerUps = new();

    private readonly AccountAttributeGrantPowerUps _accountAttributeGrantPowerUps = new();

    private CancellationTokenSource? _respawnAfterDeathCts;

    private Character? _selectedCharacter;

    private GuildWarContext? _guildWarContext;

    private ICustomPlugInContainer<IViewPlugIn>? _viewPlugIns;

    private DateTime _lastRegenerate = DateTime.UtcNow;

    private DateTime _nextSwitchedOffSkillMessage;

    private long _lastAttackedAtTimestamp;

    private NonPlayerCharacter? _openedNpc;

    private int _isEndingInteractions;

    /// <summary>
    /// The fraction of a second which elapsed since the last regeneration, but wasn't subtracted from
    /// <see cref="Character.StateRemainingSeconds"/> yet, because it only counts in whole seconds.
    /// </summary>
    private double _heroStateSecondsRemainder;
    private DateTimeOffset _lastReflectRecoilUtc = DateTimeOffset.MinValue;

    private GameMap? _currentMap;

    private IDisposable? _accountLoggingScope;

    private Account? _account;

    /// <summary>
    /// The login name with which this player is registered at the login server, until it's released.
    /// </summary>
    private string? _loginServerRegistration;

    /// <summary>
    /// The UTC ticks of the last time the client reported that it's alive, or 0, if it didn't yet.
    /// </summary>
    private long _lastAliveReportTicks;

    private SkillHitValidator? _skillHitValidator;

    private IPetCommandManager? _petCommandManager;

    private Lazy<ComboStateMachine>? _comboStateLazy;

    /// <summary>
    /// The monster which hit this player last, and when. Written by the thread which applies the hit and
    /// read by the auto-play combat (long range counter attack), so it is replaced as a whole.
    /// </summary>
    private volatile MonsterHit? _lastMonsterHit;

    private volatile MonsterHit? _attackedMonster;

    /// <summary>
    /// The first hit which took the last health, until its death is handled (see <see cref="OnDeathAsync"/>).
    /// </summary>
    private FatalHit? _fatalHit;

    /// <summary>
    /// Initializes a new instance of the <see cref="Player" /> class.
    /// </summary>di
    /// <param name="gameContext">The game context.</param>
    public Player(IGameContext gameContext)
    {
        this.GameContext = gameContext;
        this.Logger = gameContext.LoggerFactory.CreateLogger<Player>();
        this.PersistenceContext = this.GameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        this._persistence = new PlayerPersistence(this);
        this.OfferedItems = new OfferedItems(this);
        this._experience = new PlayerExperience(this);
        this._movement = new PlayerMovement(this);
        this._summon = new PlayerSummon(this);
        this._storages = new PlayerStorages(this);
        this._mapTransitions = new PlayerMapTransitions(this, this._movement, this._summon);

        this.MagicEffectList = new MagicEffectsList(this);
        this._appearanceData = new PlayerAppearanceData(this);
        this.PlayerState.StateChanged += async args =>
        {
            // The game context counts its players first, so that the plugins already see the new numbers.
            this.GameContext.OnPlayerStateChanged(this, args.PreviousState, args.CurrentStateState);
            if (args.CurrentStateState == GameLogic.PlayerState.EnteredWorld
                && (args.PreviousState == GameLogic.PlayerState.TradeRequested
                    || args.PreviousState == GameLogic.PlayerState.TradeOpened
                    || args.PreviousState == GameLogic.PlayerState.TradeButtonPressed
                    || args.PreviousState == GameLogic.PlayerState.Dead)
                && !this._persistence.IsHeldByThisFlow)
            {
                // Somebody else ended the trade of this player, or it respawns by the timer. The state is
                // still locked here, and the plugins may wait for the persistence lock. A request of this player which is
                // handled right now has that one and may wait for the state, so the plugins are called afterwards.
                this.OfferedItems.RunOnceClosed("state", () => this.CallStateChangedPlugInsAsync(args));
                return;
            }

            await this.CallStateChangedPlugInsAsync(args).ConfigureAwait(false);
        };
        this.PlayerState.StateChanges += async args => await (this.GameContext.PlugInManager.GetPlugInPoint<IPlayerStateChangingPlugIn>()?.PlayerStateChangingAsync(this, args) ?? ValueTask.CompletedTask).ConfigureAwait(false);
        this._observerToWorldViewAdapter = new ObserverToWorldViewAdapter(this, this.InfoRange);
        this._muHelperLazy = new Lazy<MuHelper.MuHelper>(() => new MuHelper.MuHelper(this));
        this.Culture = CultureInfo.CurrentCulture;
    }

    /// <summary>
    /// Occurs when the player has or got disconnected from the game.
    /// </summary>
    public event AsyncEventHandler<Player>? PlayerDisconnected;

    /// <summary>
    /// Occurs when the player entered the world with his selected character.
    /// </summary>
    public event AsyncEventHandler<Player>? PlayerEnteredWorld;

    /// <summary>
    /// Occurs when the player has been logged in, so that its <see cref="Account"/> is known.
    /// </summary>
    public event AsyncEventHandler<Player>? PlayerLoggedIn;

    /// <summary>
    /// Occurs when the player left the world with his selected character.
    /// </summary>
    public event AsyncEventHandler<Player>? PlayerLeftWorld;

    /// <summary>
    /// Occurs when the player entered the map with his selected character.
    /// </summary>
    public event EventHandler<(Player, GameMap)>? PlayerEnteredMap;

    /// <summary>
    /// Occurs when the player left the map with his selected character.
    /// </summary>
    public event EventHandler<(Player, GameMap)>? PlayerLeftMap;

    /// <summary>
    /// Occurs when the player picked up an item.
    /// </summary>
    public event AsyncEventHandler<(Player, ILocateable)>? PlayerPickedUpItem;

    /// <summary>
    /// Occurs when this instance died.
    /// </summary>
    public event EventHandler<DeathInformation>? Died;

    /// <inheritdoc />
    ILogger ILoggerOwner.Logger => this.Logger;

    /// <inheritdoc />
    public ILogger<Player> Logger { get; protected set; }

    /// <inheritdoc />
    public bool CanWalkOnSafezone => true;

    /// <inheritdoc />
    public bool IsWalking => this._movement.IsWalking;

    /// <inheritdoc />
    public TimeSpan StepDelay => this._movement.StepDelay;

    /// <inheritdoc />
    public Point WalkTarget => this._movement.WalkTarget;

    /// <summary>
    /// Gets a value indicating whether this instance is invisible to other players.
    /// </summary>
    public bool IsInvisible => this.Attributes?[Stats.IsInvisible] > 0;

    /// <inheritdoc />
    public bool IsTemplatePlayer => this.Account?.IsTemplate is true;

    /// <summary>
    /// Gets the culture setting of the player.
    /// </summary>
    public CultureInfo Culture { get; internal set; }

    /// <summary>
    /// Gets the skill hit validator.
    /// </summary>
    public SkillHitValidator SkillHitValidator => this._skillHitValidator ??= new SkillHitValidator(
        this.Logger,
        this.GameContext.PlugInManager,
        configuration: this.GameContext.FeaturePlugIns.GetPlugIn<SpeedHackDetectPlugIn>()?.Configuration);

    /// <inheritdoc/>
    public int Money
    {
        get => this.SelectedCharacter?.Inventory?.Money ?? 0;

        set
        {
            if (this.SelectedCharacter is null)
            {
                return;
            }

            this.SelectedCharacter.ThrowNotInitializedProperty(this.SelectedCharacter.Inventory is null, nameof(this.SelectedCharacter.Inventory));

            if (this.SelectedCharacter != null && this.SelectedCharacter.Inventory.Money != value)
            {
                this.SelectedCharacter.Inventory.Money = value;
                _ = this.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync());
            }
        }
    }

    /// <summary>
    /// Gets the persistence context.
    /// </summary>
    public IPlayerContext PersistenceContext { get; }

    /// <inheritdoc/>
    public ushort Id { get; set; }

    /// <summary>
    /// Gets or sets a custom login result to override the default when login fails.
    /// </summary>
    public Views.Login.LoginResult? LoginResultOverride { get; set; }

    /// <summary>
    /// Gets the point in time (UTC) when the client of this player reported the last time that it's alive,
    /// e.g. by its periodic ping, while the player is in the world. It's <c>null</c>, if the client didn't report
    /// it since the player entered the world, e.g. because it doesn't support it, or because this player has no
    /// client at all.
    /// </summary>
    public DateTime? LastAliveReport => Interlocked.Read(ref this._lastAliveReportTicks) is var ticks and > 0
        ? new DateTime(ticks, DateTimeKind.Utc)
        : null;

    /// <inheritdoc cref="IPartyMember" />
    public string Name => this.SelectedCharacter?.Name ?? string.Empty;

    /// <inheritdoc/>
    public int Level => (int)(this.Attributes?[Stats.Level] ?? 0);

    /// <summary>
    /// Gets the selected character.
    /// </summary>
    public Character? SelectedCharacter => this._selectedCharacter;

    /// <summary>
    /// Gets or sets the pose of the currently selected character.
    /// </summary>
    public CharacterPose Pose
    {
        get => this._selectedCharacter?.Pose ?? default;

        set
        {
            if (this._selectedCharacter is not { } character || character.Pose == value)
            {
                return;
            }

            character.Pose = value;
            this._appearanceData.RaiseAppearanceChanged();
        }
    }

    /// <summary>
    /// Gets or sets the account.
    /// </summary>
    public Account? Account
    {
        get => this._account;
        set
        {
            if (this._account != value)
            {
                this._account = value;
                this._accountLoggingScope?.Dispose();
                if (this._account is { } account)
                {
                    this._accountLoggingScope = this.Logger.BeginScope("Account: {Name}", this._account.LoginName);
                    this.IsVaultLocked = !string.IsNullOrWhiteSpace(this._account.VaultPassword);
                    this.Culture = AccountLanguagePreferences.ResolveCulture(account.LanguageIsoCode)
                        ?? CultureInfo.GetCultureInfo("en");
                    this.LogInvalidVaultItems();
                }
            }
        }
    }

    /// <summary>
    /// Gets the magic effect list.
    /// </summary>
    public MagicEffectsList MagicEffectList { get; }

    /// <summary>
    /// Gets or sets the Monster of the current opened Monster dialog.
    /// </summary>
    public NonPlayerCharacter? OpenedNpc
    {
        get => this._openedNpc;

        set
        {
            this._openedNpc = value;
            this.OpenedDialog = value is null ? null : new object();
        }
    }

    /// <summary>
    /// Gets the object which stands for the currently opened dialog. When the same NPC is opened again, it's another
    /// object, so that what is left to do for the earlier dialog can be told apart from the new one.
    /// </summary>
    internal object? OpenedDialog { get; private set; }

    /// <inheritdoc/>
    public StateMachine PlayerState { get; } = new(GameLogic.PlayerState.Initial);

    /// <summary>
    /// Gets or sets the current trade session.
    /// </summary>
    public TradeSession? TradeSession { get; set; }

    /// <inheritdoc/>
    public ITrader? TradingPartner { get; set; }

    /// <inheritdoc/>
    public int TradingMoney { get; set; }

    /// <summary>
    /// Gets or sets the duel room in which the player is currently fighting or spectating.
    /// </summary>
    public DuelRoom? DuelRoom { get; set; }

    /// <inheritdoc/>
    public GameMap? CurrentMap
    {
        get => this._currentMap;

        internal set
        {
            if (this._currentMap != value)
            {
                if (this._currentMap is { } oldMap)
                {
                    this.RaisePlayerLeftMap(oldMap);
                }

                this._currentMap = value;
                if (this.SelectedCharacter is { } selectedCharacter && value is not null)
                {
                    selectedCharacter.CurrentMap = value?.Definition;
                }

                this.GameContext.PlugInManager?.GetPlugInPoint<IAttackableMovedPlugIn>()?.AttackableMoved(this);

                if (this._currentMap is { } newMap)
                {
                    if (this.Attributes is { } attributes)
                    {
                        attributes[Stats.NearbyPartyMemberCount] = 0;
                    }

                    this.RaisePlayerEnteredMap(newMap);
                }
            }
        }
    }

    /// <inheritdoc/>
    public ISet<IWorldObserver> Observers { get; } = new HashSet<IWorldObserver>();

    /// <inheritdoc/>
    public AsyncReaderWriterLock ObserverLock { get; } = new();

    /// <inheritdoc/>
    public IPartyMember? LastPartyRequester { get; set; }

    /// <summary>
    /// Gets or sets when <see cref="LastPartyRequester"/> asked (UTC), and the id under which this player saw it. The id
    /// of a player changes with the map, but the answer still names the old one.
    /// </summary>
    public (DateTime AskedAt, ushort RequesterId) LastPartyRequestDetails { get; set; }

    /// <summary>
    /// Gets or sets the last guild requester.
    /// </summary>
    public Player? LastGuildRequester { get; set; }

    /// <summary>
    /// Gets or sets when <see cref="LastGuildRequester"/> asked (UTC), and the id under which this player saw it. The id
    /// of a player changes with the map, but the answer still names the old one.
    /// </summary>
    public (DateTime AskedAt, ushort RequesterId) LastGuildRequestDetails { get; set; }

    /// <summary>
    /// Gets or sets the player who sent a pending alliance request to this player.
    /// </summary>
    public (Player? Player, GuildRelationshipType RelationshipType, GuildRelationshipRequestType RequestType) PendingAllianceRequest { get; set; }

    /// <summary>
    /// Gets or sets when the player of <see cref="PendingAllianceRequest"/> asked (UTC), and the id under which this player saw it.
    /// </summary>
    public (DateTime AskedAt, ushort RequesterId) PendingAllianceRequestDetails { get; set; }

    /// <summary>
    /// Gets or sets the guild war context. A request which nobody answered in time is void, so it's not returned anymore
    /// and neither of both guild masters is kept busy by it.
    /// </summary>
    public GuildWarContext? GuildWarContext
    {
        get => this._guildWarContext is { IsExpiredRequest: false } context ? context : null;
        set => this._guildWarContext = value;
    }

    /// <summary>
    /// Gets the skill list.
    /// </summary>
    public ISkillList? SkillList { get; private set; }

    /// <inheritdoc />
    public ComboStateMachine? ComboState => this.Attributes?[Stats.IsSkillComboAvailable] > 0 ? this._comboStateLazy?.Value : null;

    /// <summary>
    /// Gets the player summon.
    /// </summary>
    public (Monster, INpcIntelligence)? Summon => this._summon.Current;

    /// <inheritdoc/>
    public GuildMemberStatus? GuildStatus { get; set; }

    /// <summary>
    /// Gets or sets the gens membership of the selected character.
    /// It's <c>null</c>, if the character never joined a gens.
    /// </summary>
    public GensMember? GensMember { get; set; }

    /// <inheritdoc/>
    public Direction Rotation { get; set; }

    /// <inheritdoc/>
    public Party? Party { get; set; }

    /// <inheritdoc/>
    public bool IsConnected => !this.PlayerState.CurrentState.IsDisconnectedOrFinished();

    /// <inheritdoc/>
    public bool IsAlive { get; set; }

    /// <summary>
    /// Gets or sets how long the player stays dead before coming back (e.g. the Arena's team battles); <c>null</c> for
    /// the usual three seconds.
    /// </summary>
    public TimeSpan? RespawnDelay { get; set; }

    /// <inheritdoc/>
    public bool IsTeleporting { get; internal set; }

    /// <inheritdoc/>
    public DeathInformation? LastDeath { get; private set; }

    /// <inheritdoc/>
    public Point Position
    {
        get => new(this.SelectedCharacter?.PositionX ?? 0, this.SelectedCharacter?.PositionY ?? 0);

        set
        {
            if (this.Position != value && this.SelectedCharacter is { } character)
            {
                character.PositionX = value.X;
                character.PositionY = value.Y;
                this.GameContext.PlugInManager?.GetPlugInPoint<IAttackableMovedPlugIn>()?.AttackableMoved(this);
            }
        }
    }

    /// <summary>
    /// Gets or sets Position with a randomized shim.
    /// </summary>
    public Point RandomPosition
    {
        get => this._currentMap!.Terrain.GetRandomCoordinate(this.Position, 1);

        set => this.Position = this._currentMap!.Terrain.GetRandomCoordinate(value, 1);
    }

    /// <inheritdoc/>
    public uint MaximumHealth => (uint)(this.Attributes?[Stats.MaximumHealth] ?? 0);

    /// <inheritdoc/>
    public uint CurrentHealth => (this.Attributes?[Stats.CurrentHealth] ?? 0).ToShownHealth();

    /// <summary>
    /// Gets or sets a value indicating whether this player is online as a friend and shown as online in its friends friendlists.
    /// </summary>
    public bool OnlineAsFriend { get; set; } = true;

    /// <inheritdoc cref="IWorldObserver"/>
    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this._viewPlugIns ??= this.CreateViewPlugInContainer();

    /// <inheritdoc/>
    public IInventoryStorage? Inventory => this._storages.Inventory;

    /// <inheritdoc/>
    public IStorage? TemporaryStorage => this._storages.TemporaryStorage;

    /// <summary>
    /// Gets or sets the vault.
    /// </summary>
    public IStorage? Vault
    {
        get => this._storages.Vault;

        set => this._storages.Vault = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the vault of the player is currently locked by a pin.
    /// </summary>
    public bool IsVaultLocked { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the cash shop is opened by the player.
    /// </summary>
    public bool IsCashShopOpen { get; set; }

    /// <summary>
    /// Gets the shop storage.
    /// </summary>
    public IShopStorage? ShopStorage => this._storages.ShopStorage;

    /// <summary>
    /// Gets the lock which keeps the operations at the castle senior apart from moving items into its mix box.
    /// </summary>
    internal AsyncLock CastleSeniorBoxLock { get; } = new();

    /// <summary>
    /// Gets what waits until a trade or a crafting window is closed.
    /// </summary>
    internal OfferedItems OfferedItems { get; }

    /// <inheritdoc/>
    public BackupItemStorage? BackupInventory
    {
        get => this._storages.BackupInventory;

        set => this._storages.BackupInventory = value;
    }

    /// <summary>
    /// Gets the pending <c>[Fun/Clone]</c> bonus items rolled on Chaos Mix success to deliver when the crafting dialog closes.
    /// </summary>
    internal System.Collections.Concurrent.ConcurrentQueue<Item> PendingLuckyMixBonusItems { get; } = new();

    /// <summary>
    /// Clears any undelivered Chaos Mix <c>[Fun/Clone]</c> bonus items (for example on disconnect or death).
    /// This is intentional: the pending bonus is held only in memory until the crafting window closes so a
    /// disconnect before close never risks delivering a duplicate copy on a subsequent login.
    /// </summary>
    internal void ClearPendingLuckyMixBonusItems()
    {
        while (this.PendingLuckyMixBonusItems.TryDequeue(out _))
        {
        }
    }

    /// <summary>
    /// Gets those who watch the game over the shoulder of this player (the live view): they see the same hits. Nobody
    /// else is told about the damage between this player and others.
    /// </summary>
    public System.Collections.Concurrent.ConcurrentDictionary<IWorldObserver, byte> HitWatchers { get; } = new();

    /// <summary>
    /// Gets or sets the deserialized MU Helper player settings.
    /// </summary>
    public IMuHelperSettings? MuHelperSettings { get; set; }

    /// <summary>
    /// Gets the appearance data.
    /// </summary>
    public IAppearanceData AppearanceData => this._appearanceData;

    /// <summary>
    /// Gets the game context.
    /// </summary>
    public IGameContext GameContext { get; }

    /// <inheritdoc/>
    public IList<Bucket<ILocateable>> ObservingBuckets => this._observerToWorldViewAdapter.ObservingBuckets;

    /// <inheritdoc/>
    public int InfoRange => this.GameContext.Configuration.InfoRange;

    /// <inheritdoc/>
    IAttributeSystem IAttackable.Attributes => this.Attributes!;

    /// <inheritdoc/>
    IAttributeSystem IAttacker.Attributes => this.Attributes!;

    /// <summary>
    /// Gets the attribute system.
    /// </summary>
    public ItemAwareAttributeSystem? Attributes { get; private set; }

    /// <inheritdoc/>
    public Bucket<ILocateable>? NewBucket { get; set; }

    /// <inheritdoc/>
    public Bucket<ILocateable>? OldBucket { get; set; }

    /// <inheritdoc/>
    public MapEntry? MapEntry { get; set; }

    /// <summary>
    /// Gets or sets the mini-game, which the player has currently entered.
    /// </summary>
    public MiniGameContext? CurrentMiniGame { get; set; }

    /// <summary>
    /// Gets the size of the inventory of the current player.
    /// </summary>
    public byte InventorySize
    {
        get
        {
            if (this.SelectedCharacter is not { } selectedCharacter)
            {
                return 0;
            }

            return (byte)InventoryConstants.GetInventorySize(selectedCharacter.InventoryExtensions);
        }
    }

    /// <summary>
    /// Gets the pet command manager.
    /// </summary>
    public IPetCommandManager? PetCommandManager
    {
        get
        {
            if (this._petCommandManager is null
                && this.Inventory?.GetItem(InventoryConstants.RightHandSlot) is { } pet && pet.IsTrainablePet())
            {
                // Since the Raven is currently the only pet that can attack, we directly use it.
                // However, in the future we might use a factory as a strategy plugin here which creates the command manager
                // depending on the actual pet.
                this._petCommandManager = new RavenCommandManager(this, pet);
            }

            return this._petCommandManager;
        }
    }

    /// <summary>
    /// Gets the last attacked target.
    /// </summary>
    public WeakReference<IAttackable?> LastAttackedTarget { get; } = new(null);

    /// <summary>
    /// Gets or sets a lightweight callback invoked when this player receives an attack answer
    /// (<c>true</c> when <see cref="HitInfo.TotalDamage"/> &gt; 0, <c>false</c> for a miss/zero-damage answer).
    /// Used by <see cref="Offline.CombatHandler"/> to distinguish no-answer timeouts from miss-only timeouts.
    /// </summary>
    internal Action<ushort, bool>? AttackAnswered { get; set; }

    /// <summary>
    /// Records an active attack attempt by this player against <paramref name="target"/>.
    /// </summary>
    /// <param name="target">The attacked target.</param>
    public void RecordAttackOn(IAttackable target)
    {
        this.LastAttackedTarget.SetTarget(target);
        Volatile.Write(ref this._lastAttackedAtTimestamp, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Determines whether this player is still actively attacking <paramref name="target"/>.
    /// </summary>
    /// <param name="target">The candidate target.</param>
    /// <returns><c>true</c> if the target is the active attacked target within <see cref="ActiveAttackTargetWindow"/>.</returns>
    internal bool IsActivelyAttacking(IAttackable target)
    {
        if (!this.LastAttackedTarget.TryGetTarget(out var lastTarget)
            || !ReferenceEquals(lastTarget, target))
        {
            return false;
        }

        var timestamp = Volatile.Read(ref this._lastAttackedAtTimestamp);
        return timestamp == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(timestamp) <= ActiveAttackTargetWindow;
    }

    /// <summary>
    /// Sets how long ago the last recorded attack happened (for unit tests).
    /// </summary>
    /// <param name="elapsedAgo">The elapsed age to simulate.</param>
    internal void SetLastAttackAgeForTests(TimeSpan elapsedAgo)
    {
        var deltaTicks = (long)(elapsedAgo.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
        Volatile.Write(ref this._lastAttackedAtTimestamp, Math.Max(1, System.Diagnostics.Stopwatch.GetTimestamp() - deltaTicks));
    }

    /// <summary>
    /// Gets or sets the last requested player store.
    /// </summary>
    public WeakReference<Player>? LastRequestedPlayerStore { get; set; }

    /// <summary>
    /// Gets or sets the cancellation token source for the targeted skills with channeling.
    /// </summary>
    public SkillCancellationTokenSource? SkillCancelTokenSource { get; set; }

    /// <summary>
    /// Gets the mu helper.
    /// </summary>
    public MuHelper.MuHelper MuHelper => this._muHelperLazy.Value;

    /// <summary>
    /// Gets what the live character view knows about this session of the character.
    /// </summary>
    public Offline.LiveCharacterSessionTracker LiveSessionTracker => LazyInitializer.EnsureInitialized(ref this._liveSessionTracker, static () => new Offline.LiveCharacterSessionTracker());

    /// <summary>
    /// Gets or sets the cooldown timestamp until no further potion can be consumed.
    /// </summary>
    public DateTime PotionCooldownUntil { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Gets the times when the skills with a delay (<see cref="SkillDelays"/>) were used last by the selected character,
    /// by skill number, stored in memory at the Realm level (<see cref="IGameContext"/>). They survive relog, disconnect,
    /// full logout/login, and device switches, and never pass to another character or Realm.
    /// </summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<short, DateTime> SkillLastUses
        => PlayerActions.Skills.RealmSkillCooldowns.GetLastUsesDictionary(this.GameContext, this.SelectedCharacter);

    /// <summary>
    /// Gets or sets the timestamp of when the shield hiatus was last accrued.
    /// </summary>
    public DateTime LastShieldRecoveryHiatusAccrual { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Gets the login name with which this player is currently registered at the login server, if any.
    /// </summary>
    internal string? LoginServerRegistration => Volatile.Read(ref this._loginServerRegistration);

    private SeasonLoginClaim? _sharedSeasonClaim;

    /// <summary>
    /// Gets or sets a value indicating whether Season 9 outlaw point rules apply instead of Season 6.3 / Arena timers (defaults to <see cref="HnmoSeasonInstance.IsSeasonNine"/>; settable in tests).
    /// </summary>
    internal bool IsSeasonNineOutlawRules { get; set; } = HnmoSeasonInstance.IsSeasonNine;

    /// <summary>
    /// Gets a value indicating whether opening the player store after entering the game is supported by this instance.
    /// </summary>
    protected virtual bool IsPlayerStoreOpeningAfterEnterSupported => true;

    /// <summary>
    /// Sets the account of the player after a successful login and notifies the subscribers
    /// of <see cref="PlayerLoggedIn"/>.
    /// </summary>
    /// <param name="account">The account of the player.</param>
    /// <returns>The async task.</returns>
    public async ValueTask SetAccountAsync(Account account)
    {
        // K3 SF-4 (round 9): the character is loaded fresh from the database, so an outcome lost by an earlier session
        // doesn't hold this account's asset operations any more (the receipts guard every give).
        AssetOperationCommitter.ClearUncertainAtLogin(account.GetId(), this.Logger);
        this.Account = account;
        await this.PlayerLoggedIn.SafeInvokeAsync(this).ConfigureAwait(false);
    }

    /// <summary>
    /// Remembers that the client of this player reported that it's alive, if the player is in the world.
    /// </summary>
    /// <remarks>
    /// Outside of the world, it's not remembered, because not every client reports it there. E.g. the web client
    /// only sends its ping while a character is in the world - a player which waits at the character selection
    /// would otherwise be considered as lost.
    /// </remarks>
    public void ReportAlive()
    {
        if (this.SelectedCharacter is null)
        {
            return;
        }

        Interlocked.Exchange(ref this._lastAliveReportTicks, DateTime.UtcNow.Ticks);
    }

    /// <summary>
    /// Remembers that the login server accepted the login of this player with the specified login name.
    /// </summary>
    /// <remarks>
    /// It's remembered right when the login server accepted it, before the account is assigned, so that
    /// the registration is released at the login server even when the player disconnects in between.
    /// Otherwise, the account would stay registered as connected, and every further login would be rejected.
    /// </remarks>
    /// <param name="loginName">The login name.</param>
    public void SetLoginServerRegistration(string loginName)
    {
        Volatile.Write(ref this._loginServerRegistration, loginName);
    }

    /// <summary>
    /// Releases the registration of this player at the login server. The returned login name has to be logged off there.
    /// </summary>
    /// <returns>The login name with which this player was registered at the login server, or <c>null</c>, if it isn't registered (anymore).
    /// Each registration is returned only once, so it's logged off only once.</returns>
    public string? ReleaseLoginServerRegistration()
    {
        return Interlocked.Exchange(ref this._loginServerRegistration, null);
    }

    /// <summary>Stores the shared per-season login claim held by this player.</summary>
    /// <param name="claim">The claim.</param>
    public void SetSharedSeasonClaim(SeasonLoginClaim? claim)
    {
        Volatile.Write(ref this._sharedSeasonClaim, claim);
    }

    /// <summary>Atomically takes and clears the shared per-season login claim held by this player.</summary>
    /// <returns>The claim, or <c>null</c> if none is held.</returns>
    public SeasonLoginClaim? ReleaseSharedSeasonClaim()
    {
        return Interlocked.Exchange(ref this._sharedSeasonClaim, null);
    }

    /// <summary>
    /// Sets the selected character.
    /// </summary>
    /// <param name="character">The character.</param>
    public async ValueTask SetSelectedCharacterAsync(Character? character)
    {
        if (this._selectedCharacter == character)
        {
            return;
        }

        if (character is null)
        {
            if (this._selectedCharacter is { } previousCharacter)
            {
                PlayerActions.Items.NpcBuyBackService.Shared.ClearCharacter(previousCharacter.Id);
            }

            if (this._muHelperLazy.IsValueCreated)
            {
                await this._muHelperLazy.Value.StopAsync().ConfigureAwait(false);
            }

            this.RemovePetCommandManager();
            this.LastAttackedTarget.SetTarget(null);
            Volatile.Write(ref this._lastAttackedAtTimestamp, 0);
            this._comboStateLazy = null;

            this._appearanceData.RaiseAppearanceChanged();

            await this.PlayerLeftWorld.SafeInvokeAsync(this).ConfigureAwait(false);

            this.ReleaseSkillList();

            if (this.DuelRoom is { State: DuelState.DuelStarted } duelRoom)
            {
                await duelRoom.CancelDuelAsync().ConfigureAwait(false);
                if (this.GameContext.Configuration.DuelConfiguration?.Exit is { } exit)
                {
                    await this._mapTransitions.PlaceAtGateAsync(exit).ConfigureAwait(false);
                }
            }

            this.DuelRoom = null;

            // Unanswered requests belong to the character. If they were kept, they would block the requests to the
            // next character of this connection.
            this.PendingAllianceRequest = default;
            this.LastGuildRequester = null;
            this.LastPartyRequester = null;

            this._selectedCharacter = null;
        }
        else
        {
            this._selectedCharacter = character;

            // How the last visit in the world ended says nothing about this one.
            this.LiveSessionTracker.LeftOnPurpose = false;
            this.LiveSessionTracker.StopReason = null;
            await this.OnPlayerEnteredWorldAsync().ConfigureAwait(false);
            await this.PlayerEnteredWorld.SafeInvokeAsync(this).ConfigureAwait(false);

            this._appearanceData.RaiseAppearanceChanged();
        }
    }

    /// <summary>
    /// Will be called when an item has been picked up by a player.
    /// </summary>
    /// <param name="item">The item that the player has picked up.</param>
    public async ValueTask OnPickedUpItemAsync(ILocateable item)
    {
        if (this.PlayerPickedUpItem is { } eventHandler)
        {
            await eventHandler((this, item)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask KillInstantlyAsync()
    {
        if (this.Attributes is null)
        {
            throw new InvalidOperationException("AttributeSystem not set.");
        }

        var health = this.Attributes.Update(Stats.CurrentHealth, _ => 0);
        var hitInfo = new HitInfo((uint)Math.Max(0, health.Previous), (uint)this.Attributes[Stats.CurrentShield], DamageAttributes.Undefined);

        this.RegisterFatalHit(null, new DeathInformation(0, string.Empty, hitInfo, 0));
        await this.OnDeathAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<HitInfo?> AttackByAsync(IAttacker attacker, SkillEntry? skill, bool isCombo, double damageFactor = 1.0, bool? isFinalStreakHit = null)
    {
        if (this.Attributes is null)
        {
            throw new InvalidOperationException("AttributeSystem not set.");
        }

        if (!this.IsAlive || !this.MayBeHitBy(attacker))
        {
            return null;
        }

        if (!this.Attributes[Stats.CurrentHealth].IsHealthLeft())
        {
            HNMO.Interfaces.ServerIncidentTelemetry.Default.ReportGameplayBug(
                "ALIVE_HP_LE_ZERO",
                "Alive player invariant violated: CurrentHealth <= 0 during AttackByAsync.");
        }

        if (Rand.NextRandomBool(attacker.Attributes[Stats.CrystalSwordIceChance])
            && this.GameContext.Configuration.Skills.FirstOrDefault(s => s.Number == IceSkillNumber) is { } ice)
        {
            skill = new SkillEntry { Skill = ice };
        }

        var hitInfo = await attacker.CalculateDamageAsync(this, skill, isCombo, damageFactor).ConfigureAwait(false);

        if (skill?.Skill is not { } attackSkill || attackSkill.DamageType != DamageType.Fenrir)
        {
            attacker.ApplyAmmunitionConsumption(hitInfo);
        }

        if (Rand.NextRandomBool(this.Attributes[Stats.CastInvincibilityChance]))
        {
            hitInfo = default;
        }

        if (hitInfo is { HealthDamage: 0, ShieldDamage: 0 })
        {
            await this.ShowHitToBothAsync(attacker, hitInfo).ConfigureAwait(false);

            return hitInfo;
        }

        if (this.Attributes[Stats.IsFrozen] > 0)
        {
            await this.MagicEffectList.ShortenEffectsProducingSpecificStatAsync(Stats.IsFrozen, 1).ConfigureAwait(false);
        }

        if (this.Attributes[Stats.IsAsleep] > 0)
        {
            await this.MagicEffectList.ClearAllEffectsProducingSpecificStatAsync(Stats.IsAsleep).ConfigureAwait(false);
        }

        if (Rand.NextRandomBool(this.Attributes[Stats.FullyRecoverHealthAfterHitChance]))
        {
            this.Attributes[Stats.CurrentHealth] = this.Attributes[Stats.MaximumHealth];
        }

        var manaFullyRecovered = Rand.NextRandomBool(this.Attributes[Stats.FullyRecoverManaAfterHitChance]);
        if (hitInfo.ManaToll > 0 || manaFullyRecovered)
        {
            var manaToll = hitInfo.ManaToll;
            this.Attributes.Update(Stats.CurrentMana, mana => Math.Max(0, (manaFullyRecovered ? this.Attributes[Stats.MaximumMana] : mana) - manaToll));
        }

        if (Rand.NextRandomBool(this.Attributes[Stats.FullyRecoverShieldAfterHitChance]))
        {
            this.Attributes[Stats.CurrentShield] = this.Attributes[Stats.MaximumShield];
        }

        await this.HitAsync(hitInfo, attacker, skill?.Skill, isFinalStreakHit).ConfigureAwait(false);

        bool isPvpDamage = attacker is Player or IPlayerSurrogate;
        float damage = isPvpDamage ? hitInfo.TotalDamage : attacker.Attributes[Stats.MinimumPhysBaseDmg];
        await this.DecreaseItemDurabilityAfterHitAsync(damage, isPvpDamage, skill, hitInfo.PetDamage).ConfigureAwait(false);

        if (attacker as IPlayerSurrogate is { } playerSurrogate)
        {
            await playerSurrogate.Owner.DecreaseRavenDurabilityAfterHitAsync(hitInfo.TotalDamage).ConfigureAwait(false);
        }

        if (attacker is Player attackerPlayer)
        {
            await attackerPlayer.AfterHitTargetAsync(this.Attributes[Stats.DefenseFinal], skill?.Skill?.DamageType).ConfigureAwait(false);

            if (this.IsAlive && Rand.NextRandomBool(attackerPlayer.Attributes![Stats.MaceMasteryStunChance]))
            {
                await attackerPlayer.ApplyMaceMasteryStunEffectAsync(this).ConfigureAwait(false);
            }

            if (this.IsAlive && this.Account is not { IsBot: true })
            {
                global::HNMO.GameLogic.MuHelper.HumanLoopAutoPlayService.RecordPvpAttack(attackerPlayer, this);
                var isInitiator = global::HNMO.GameLogic.MuHelper.HumanLoopAutoPlayService.DidPlayerInitiatePvp(this, attackerPlayer);
                new global::HNMO.GameLogic.MuHelper.HumanLoopAutoPlayService()
                    .ScheduleRetreatFromPk(this, attackerPlayer, isInitiator);
            }
        }

        return hitInfo;
    }

    /// <summary>
    /// Is called after the player successfully hit a target.
    /// </summary>
    /// <param name="targetDefense">The target's defense.</param>
    /// <param name="damageType">The damage type.</param>
    public async ValueTask AfterHitTargetAsync(float targetDefense, DamageType? damageType)
    {
        var healthLoss = this.Attributes![Stats.HealthLossAfterHit];
        this.Attributes.Update(Stats.CurrentHealth, health => health.IsHealthLeft() ? Math.Max(health - healthLoss, 1) : health);

        await this.DecreaseWeaponDurabilityAfterHitAsync(targetDefense, damageType ?? DamageType.Physical).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask ReflectDamageAsync(IAttacker reflector, uint damage)
    {
        if (this.IsLateDamageBlockedBySafezone(reflector))
        {
            return ValueTask.CompletedTask;
        }

        return this.HitAsync(this.GetHitInfo(damage, DamageAttributes.Reflected, reflector), reflector, null);
    }

    /// <inheritdoc/>
    public ValueTask ApplyPoisonDamageAsync(IAttacker initialAttacker, uint damage)
    {
        if (this.IsLateDamageBlockedBySafezone(initialAttacker))
        {
            return ValueTask.CompletedTask;
        }

        return this.HitAsync(new HitInfo(damage, 0, DamageAttributes.Poison), initialAttacker, null);
    }

    /// <inheritdoc/>
    public ValueTask ApplyBleedingDamageAsync(IAttacker initialAttacker, uint damage)
    {
        if (this.IsLateDamageBlockedBySafezone(initialAttacker))
        {
            return ValueTask.CompletedTask;
        }

        return this.HitAsync(this.GetHitInfo(damage, DamageAttributes.Undefined, initialAttacker), initialAttacker, null);
    }

    /// <summary>
    /// Teleports this player to the specified target with the specified skill animation.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="teleportSkill">The teleport skill.</param>
    public Task TeleportAsync(Point target, Skill teleportSkill) => this._mapTransitions.TeleportAsync(target, teleportSkill);

    /// <summary>
    /// Teleports this player to the specified target map and point.
    /// </summary>
    /// <param name="targetMap">The target map for teleportation.</param>
    /// <param name="targetPoint">The target coordinate in the target map.</param>
    public Task TeleportToMapAsync(GameMap targetMap, Point targetPoint) => this._mapTransitions.TeleportToMapAsync(targetMap, targetPoint);

    /// <summary>
    /// Is called after the player killed a <see cref="Monster"/>.
    /// Adds recovered mana and health to the player attributes.
    /// </summary>
    public async ValueTask AfterKilledMonsterAsync()
    {
        foreach (var recoverAfterMonsterKill in Stats.AfterMonsterKillRegenerationAttributes)
        {
            var additionalValue = (uint)((this.Attributes![recoverAfterMonsterKill.RegenerationMultiplier] * this.Attributes[recoverAfterMonsterKill.MaximumAttribute]) + this.Attributes[recoverAfterMonsterKill.AbsoluteAttribute]);
            this.Attributes.Update(recoverAfterMonsterKill.CurrentAttribute, value => (uint)Math.Min(this.Attributes[recoverAfterMonsterKill.MaximumAttribute], value + additionalValue));
        }
    }

    /// <summary>
    /// Resets the appearance cache.
    /// </summary>
    public void OnAppearanceChanged() => this._appearanceData.RaiseAppearanceChanged();

    /// <summary>
    /// Moves the player to the specified gate.
    /// </summary>
    /// <param name="gate">The gate to which the player should be moved.</param>
    public ValueTask WarpToAsync(ExitGate gate) => this._mapTransitions.WarpToAsync(gate);

    /// <summary>
    /// Moves the player to the safe zone.
    /// </summary>
    public ValueTask WarpToSafezoneAsync() => this._mapTransitions.WarpToSafezoneAsync();

    /// <summary>
    /// Respawns the player to the specified gate.
    /// </summary>
    /// <param name="gate">The gate at which the player should be respawned.</param>
    public virtual ValueTask RespawnAtAsync(ExitGate gate) => this._mapTransitions.RespawnAtAsync(gate);

    /// <summary>
    /// Signals that the game client of the player is ready after a map change (data has been loaded etc.).
    /// In this event, the player enters the game map on the server side and interacts with the other objects.
    /// </summary>
    /// <remarks>
    /// This method is called after the client sent us the F3 12 packet, or after
    /// the player entered the game.
    /// </remarks>
    public ValueTask ClientReadyAfterMapChangeAsync() => this._mapTransitions.ClientReadyAfterMapChangeAsync();

    /// <summary>
    /// Adds experience points after killing the target object.
    /// </summary>
    /// <param name="killedObject">The killed object.</param>
    /// <param name="damageShare">The share of damage dealt (0..1, default 1).</param>
    /// <returns>The gained experience.</returns>
    public ValueTask<int> AddExpAfterKillAsync(IAttackable killedObject, double damageShare = 1.0) => this._experience.AddAfterKillAsync(killedObject, damageShare);

    /// <summary>
    /// Calculates the amount of experience gained after a kill, without applying it to the character.
    /// </summary>
    /// <param name="killedObject">The killed monster.</param>
    /// <returns>The calculated experience amount.</returns>
    public ValueTask<int> CalculateExpAfterKillAsync(IAttackable killedObject) => this._experience.CalculateAfterKillAsync(killedObject);

    /// <summary>
    /// Determines whether the player gains master experience instead of normal experience.
    /// </summary>
    /// <param name="isMasterExperience">If set to <c>true</c>, master experience is gained.</param>
    /// <returns><c>True</c>, if the player can gain experience at all; Otherwise, <c>false</c>.</returns>
    public bool TryGetExperienceKind(out bool isMasterExperience) => this._experience.TryGetExperienceKind(out isMasterExperience);

    /// <summary>
    /// Adds the master experience to the current character.
    /// </summary>
    /// <param name="experience">The experience that should be added.</param>
    /// <param name="killedObject">The killed object that caused the experience gain.</param>
    public ValueTask AddMasterExperienceAsync(int experience, IAttackable? killedObject) => this._experience.AddMasterExperienceAsync(experience, killedObject);

    /// <summary>
    /// Adds the experience to the current character.
    /// </summary>
    /// <param name="experience">The experience that should be added.</param>
    /// <param name="killedObject">The killed object that caused the experience gain.</param>
    public ValueTask AddExperienceAsync(int experience, IAttackable? killedObject) => this._experience.AddExperienceAsync(experience, killedObject);

    /// <summary>
    /// Adds the experience of an event reward: its amount times the server's experience rate, as master experience
    /// at the maximum level of a master class.
    /// </summary>
    /// <param name="baseExperience">The reward's experience amount.</param>
    /// <returns>The experience added.</returns>
    public ValueTask<long> AddRewardExperienceAsync(long baseExperience) => this._experience.AddRewardExperienceAsync(baseExperience);

    /// <summary>
    /// Moves the player to the specified coordinate.
    /// </summary>
    /// <param name="target">The target.</param>
    public ValueTask MoveAsync(Point target) => this._movement.MoveAsync(target);

    /// <summary>
    /// Moves the player to the coordinates its client asked for (instant move request), unless it is frozen, stunned or asleep;
    /// then the client is put back to the server position.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <returns><c>true</c>, if the player was moved; <c>false</c>, if the request was rejected.</returns>
    public ValueTask<bool> MoveByClientRequestAsync(Point target) => this._movement.MoveByClientRequestAsync(target);

    /// <summary>
    /// Walks to the specified target coordinates using the specified steps.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="steps">The steps.</param>
    public ValueTask WalkToAsync(Point target, Memory<WalkingStep> steps) => this._movement.WalkToAsync(target, steps);

    /// <inheritdoc />
    public ValueTask<int> GetDirectionsAsync(Memory<Direction> directions) => this._movement.GetDirectionsAsync(directions);

    /// <inheritdoc />
    public ValueTask<int> GetStepsAsync(Memory<WalkingStep> steps) => this._movement.GetStepsAsync(steps);

    /// <inheritdoc />
    public ValueTask StopWalkingAsync() => this._movement.StopWalkingAsync();

    /// <summary>
    /// Ends a running walk early, at the position the game client reports it stopped at.
    /// </summary>
    /// <param name="stopPoint">The position the client reports it stopped the walk at.</param>
    public ValueTask StopWalkAtAsync(Point stopPoint) => this._movement.StopWalkAtAsync(stopPoint);

    /// <summary>
    /// Regenerates the attributes specified in <see cref="Stats.IntervalRegenerationAttributes"/>.
    /// </summary>
    public async Task RegenerateAsync()
    {
        try
        {
            if (this.Attributes is not { } attributes)
            {
                return;
            }

            var now = DateTime.UtcNow;
            foreach (var r in Stats.IntervalRegenerationAttributes)
            {
                if ((r.EnablerAttribute is { } enabler && attributes[enabler] < 1)
                    || (r.HiatusAttribute is { } hiatus && attributes[hiatus] < r.HiatusThreshold))
                {
                    continue;
                }

                var factor = 0f;
                var interval = r.Interval;
                if (attributes[Stats.IsResting] > 0)
                {
                    interval = r.IntervalResting;

                    if (r.CurrentAttribute == Stats.CurrentMana)
                    {
                        // Mana recovery while resting is on top of regular recovery
                        factor += (float)((now - this._lastRegenerate) / r.Interval);
                    }
                }

                factor += (float)((now - this._lastRegenerate) / interval);

                attributes.Restore(
                    r.CurrentAttribute,
                    r.MaximumAttribute,
                    ((attributes[r.MaximumAttribute] * attributes[r.RegenerationMultiplier]) + attributes[r.AbsoluteAttribute]) * factor);

                // this.Logger.LogDebug($"Regenerated {r.CurrentAttribute} with elapsed time {now - this._lastRegenerate} and factor {factor}");
            }

            await this.RegenerateHeroStateAsync().ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // May happen after a character disconnected in the meantime.
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Unexpected error when regenerating.");
        }
        finally
        {
            this._lastRegenerate = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Disconnects the player from the game. Remote connections will be closed and data will be saved.
    /// </summary>
    public async ValueTask DisconnectAsync()
    {
        try
        {
            await this.CloseTradeIfNeededAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error while closing trade during disconnect of player {Player}; continuing disconnect.", this);
        }

        var advancedToDisconnected = false;
        Exception? stateChangeException = null;
        try
        {
            advancedToDisconnected = await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.Disconnected).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // StateChanged runs after CurrentState was already set to Disconnected. If a subscriber
            // throws, we must still run teardown and PlayerDisconnected, otherwise the player leaks
            // its login-server registration and stays in the game context forever.
            stateChangeException = ex;
            advancedToDisconnected = this.PlayerState.CurrentState == GameLogic.PlayerState.Disconnected;
            this.Logger.LogError(ex, "Error in StateChanged while disconnecting player {Player}; continuing the teardown.", this);
        }

        if (advancedToDisconnected)
        {
            try
            {
                // A request which is handled right now may hold an item or Zen which already left its old place. The
                // following ones aren't handled anymore (IsDroppingPackets).
                await this._persistence.WaitForRunningOperationAsync(RunningRequestTimeout).ConfigureAwait(false);
                try
                {
                    await this.InternalDisconnectAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // The subscribers below are what take the player out of the game context's player
                    // list - and, for a remote player, dispose it. A teardown which throws half way
                    // must not skip them: the state machine has already left the state this method
                    // needs to advance from, so no later call can raise the event again. The player
                    // would stay in the list, counting towards the server's maximum player count and
                    // keeping its whole object graph alive, until the process restarts.
                    this.Logger.LogError(ex, "Error while disconnecting player {Player}; continuing the teardown.", this);

                    // Saving is the LAST step of the regular teardown (see RemoveFromGameAsync), so
                    // the throw above may well have skipped it. Without a save, continuing would turn
                    // the failure into silent data loss: the caller sees a successful logout, disposes
                    // this instance, and the next session loads the character from the database -
                    // rolled back to its last periodic save.
                    try
                    {
                        if (!await this.SaveProgressAsync().ConfigureAwait(false))
                        {
                            this.Logger.LogError("The final save after a failed teardown was refused for player {Player}.", this);
                        }
                    }
                    catch (Exception saveException)
                    {
                        this.Logger.LogError(saveException, "Couldn't save the progress of player {Player} after its teardown failed.", this);
                    }
                }

                if (this.PlayerDisconnected is { } disconnectedEventHandler)
                {
                    this.PlayerDisconnected = null;

                    // One by one instead of awaiting the multicast delegate: invoking a multicast
                    // ValueTask delegate awaits only the LAST subscriber's task, so the earlier ones
                    // (the removal from the game context's player list) would run unobserved and
                    // possibly still be in flight while the last one (which disposes a remote player)
                    // executes. Isolating each subscriber also keeps one failing handler from skipping
                    // the others - the handler list is already dropped, so nothing could re-run them.
                    foreach (var subscriber in disconnectedEventHandler.GetInvocationList())
                    {
                        try
                        {
                            await ((AsyncEventHandler<Player>)subscriber)(this).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            this.Logger.LogError(ex, "A PlayerDisconnected subscriber of player {Player} failed.", this);
                        }
                    }
                }
            }
            finally
            {
                await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.Finished).ConfigureAwait(false);
            }
        }
        else if (stateChangeException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(stateChangeException);
        }
    }

    /// <inheritdoc/>
    public async ValueTask AddObserverAsync(IWorldObserver observer)
    {
        if (this.IsInvisible && observer != this)
        {
            return;
        }

        using var l = await this.ObserverLock.WriterLockAsync().ConfigureAwait(false);
        if (this.Observers.Add(observer)
            && this.Party is not null
            && observer is Player observingPlayer
            && observingPlayer.Party == this.Party
            && observingPlayer.Attributes is { } attributes)
        {
            attributes[Stats.NearbyPartyMemberCount]++;
        }
    }

    /// <inheritdoc/>
    public async ValueTask RemoveObserverAsync(IWorldObserver observer)
    {
        using var l = await this.ObserverLock.WriterLockAsync().ConfigureAwait(false);
        if (this.Observers.Remove(observer)
            && this.Party is not null
            && observer is Player observingPlayer
            && observingPlayer.Party == this.Party
            && observingPlayer.Attributes is { } attributes)
        {
            attributes[Stats.NearbyPartyMemberCount]--;
        }
    }

    /// <inheritdoc/>
    public ValueTask LocateableAddedAsync(ILocateable item)
    {
        return this._observerToWorldViewAdapter.LocateableAddedAsync(item);
    }

    /// <inheritdoc/>
    public ValueTask LocateableRemovedAsync(ILocateable item)
    {
        return this._observerToWorldViewAdapter.LocateableRemovedAsync(item);
    }

    /// <inheritdoc/>
    public ValueTask LocateablesOutOfScopeAsync(IEnumerable<ILocateable> oldObjects)
    {
        return this._observerToWorldViewAdapter.LocateablesOutOfScopeAsync(oldObjects);
    }

    /// <inheritdoc/>
    public ValueTask NewLocateablesInScopeAsync(IEnumerable<ILocateable> newObjects)
    {
        return this._observerToWorldViewAdapter.NewLocateablesInScopeAsync(newObjects);
    }

    /// <summary>
    /// Determines whether the player complies with the <see cref="Skill.Requirements"/> of a skill, so that it can use it.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if the player complies with the requirements; Otherwise, <c>false</c>.</returns>
    public bool CompliesRequirements(Skill skill)
    {
        var skipLevelRequirement =
            this.Attributes![Stats.Resets] >= 1
            && this.SelectedCharacter?.LearnedSkills?.Any(s => s.Skill?.Number == skill.Number) is true
            && PlugIns.ResetOptions.ResetOptionsPlugIn.Get(this.GameContext)?.Configuration?.LearntSkillsNeedNoLevelAfterReset is true;

        return !skill.Requirements.Any(r =>
            !(skipLevelRequirement && r.Attribute == Stats.Level)
            && r.MinimumValue > this.Attributes![r.Attribute]);
    }

    /// <summary>
    /// Sends the current skill requirement values (C2 F5 7A) to the client, zeroing the required level for
    /// already-learnt skills when <see cref="PlugIns.ResetOptions.ResetOptionsConfiguration.LearntSkillsNeedNoLevelAfterReset"/>
    /// is enabled and the character has at least one reset.
    /// </summary>
    /// <returns>The task.</returns>
    public ValueTask SendSkillRequirementsAsync()
    {
        if (this.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return ValueTask.CompletedTask;
        }

        var liftLearntLevel =
            this.Attributes is { } attributes
            && attributes[Stats.Resets] >= 1
            && PlugIns.ResetOptions.ResetOptionsPlugIn.Get(this.GameContext)?.Configuration?.LearntSkillsNeedNoLevelAfterReset is true;
        HashSet<int>? learnedSkillNumbers = null;
        if (liftLearntLevel && this.SelectedCharacter.LearnedSkills is { Count: > 0 } learned)
        {
            learnedSkillNumbers = learned
                .Where(s => s.Skill is { Number: > 0 })
                .Select(s => (int)s.Skill!.Number)
                .ToHashSet();
        }

        var skillRequirements = SkillRequirementValues.Of(
            this.GameContext.Configuration.Skills,
            characterClass,
            liftLearntLevel && learnedSkillNumbers is { Count: > 0 },
            learnedSkillNumbers);
        return this.InvokeViewPlugInAsync<IHnmoSkillRequirementsViewPlugIn>(p => p.ShowSkillRequirementsAsync(skillRequirements));
    }

    /// <summary>
    /// Tries to consume the <see cref="Skill.ConsumeRequirements"/> of a skill.
    /// </summary>
    /// <param name="skillEntry">The skill entry of the skill which should get performed.</param>
    /// <returns>
    ///     <c>True</c>, if the <see cref="Skill.ConsumeRequirements"/> and <see cref="Skill.Requirements"/>
    ///     are being met, and the <see cref="Skill.ConsumeRequirements"/> have been consumed; Otherwise, <c>false</c>.
    /// </returns>
    public ValueTask<bool> TryConsumeForSkillAsync(SkillEntry skillEntry)
    {
        if (skillEntry.Skill is not { } skill)
        {
            return ValueTask.FromResult(false);
        }

        if (PlugIns.GameplayRules.PlayerRulesPlugIn.For(this.GameContext).IsOff(skill)
            || PlugIns.GameplayRules.PlayerRulesPlugIn.For(this.GameContext).IsRefusedCastleSiegeSkill(skill, this))
        {
            return this.RefuseSwitchedOffSkillAsync(skill);
        }

        var consumed = PlayerActions.Skills.RealmSkillCooldowns.TryReserveAndConsumeDelay(
            this,
            skillEntry,
            () => this.CompliesRequirements(skill),
            () => !skill.ConsumeRequirements.Any(r => this.GetRequiredValue(r, skillEntry) > this.Attributes![r.Attribute]),
            () =>
            {
                foreach (var requirement in skill.ConsumeRequirements)
                {
                    this.Attributes!.Update(requirement.Attribute!, value => value - this.GetRequiredValue(requirement, skillEntry));
                }
            },
            DateTime.UtcNow);

        if (!consumed && this.SkillLastUses.TryGetValue(skill.Number, out var _))
        {
            this.Logger.LogDebug("Skill {skill} used again before its delay passed by {player}", skill.Number, this);
        }

        return ValueTask.FromResult(consumed);
    }

    // Mini games and duels keep their own time.
    private TimeSpan GetRespawnDelay()
        => this.RespawnDelay
           ?? (this.CurrentMiniGame is not null || this.DuelRoom?.IsDuelist(this) is true
               ? TimeSpan.FromSeconds(PlugIns.GameplayRules.PlayerRulesConfiguration.DefaultRespawnSeconds)
               : PlugIns.GameplayRules.PlayerRulesPlugIn.For(this.GameContext).GetRespawnDelay());

    /// <summary>
    /// Tells the player that the host switched a skill off; a held attack button shows the message only now and then.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <returns>Always <c>false</c>: the skill isn't performed.</returns>
    internal async ValueTask<bool> RefuseSwitchedOffSkillAsync(Skill skill)
    {
        var now = DateTime.UtcNow;
        if (now >= this._nextSwitchedOffSkillMessage)
        {
            this._nextSwitchedOffSkillMessage = now.AddSeconds(5);
            await this.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SkillIsSwitchedOff), skill.GetBaseSkill().Name).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// Creates a summoned monster for the player.
    /// </summary>
    /// <param name="definition">The definition.</param>
    /// <exception cref="InvalidOperationException">Can't add the player summon for a player which isn't spawned yet.</exception>
    public ValueTask CreateSummonedMonsterAsync(MonsterDefinition definition) => this._summon.CreateAsync(definition);

    /// <summary>
    /// Notifies the player object that the summoned monster died.
    /// </summary>
    public void SummonDied() => this._summon.OnDied();

    /// <summary>
    /// Removes the player summon.
    /// </summary>
    public ValueTask RemoveSummonAsync() => this._summon.RemoveAsync();

    /// <summary>
    /// Removes the pet command manager.
    /// </summary>
    public void RemovePetCommandManager()
    {
        this._petCommandManager?.Dispose();
        this._petCommandManager = null;
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        string accountName = string.Empty;
        string characterName = string.Empty;
        if (this.Account != null)
        {
            accountName = this.Account.LoginName;
            if (this._selectedCharacter != null)
            {
                characterName = this._selectedCharacter.Name;
            }
        }

        return $"Account: [{accountName}], Character:[{characterName}]";
    }

    /// <summary>
    /// Resets the pet behavior.
    /// </summary>
    public async ValueTask ResetPetBehaviorAsync()
    {
        if (this.PetCommandManager is { } petCommandManager)
        {
            await petCommandManager.SetBehaviourAsync(PetBehaviour.Idle, null).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Decreases the dark raven durability after it has attacked.
    /// </summary>
    /// <remarks>
    /// A raven's durability only decreases after it attacks, or if it's the target of a fenrir skill effect.
    /// In other words, it's more like a weapon than a pet.
    /// </remarks>
    /// <param name="damage">The damage dealt.</param>
    public async ValueTask DecreaseRavenDurabilityAfterHitAsync(float damage)
    {
        var item = this.Inventory?.GetItem(InventoryConstants.RightHandSlot);
        if (item is null || !item.IsTrainablePet() || item.Durability == 0 || this.Attributes is not { } attributes)
        {
            return;
        }

        double hitsPerOneItemDurability = this.GameContext.Configuration.HitsPerOneItemDurability;
        hitsPerOneItemDurability *= 800f / 564; // The original values. We keep the same relative factor.
        var decrement = damage * 0.02 / (hitsPerOneItemDurability + attributes[Stats.TrainablePetDurationIncrease]);
        await this.DecreaseItemDurabilityAsync(item, decrement).ConfigureAwait(false);

        if (item.Durability == 0.0)
        {
            item.PetExperience = item.GetPetExperienceAfterLoss();
            await this.ResetPetBehaviorAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Decreases an item's durability and raises the <see cref="InventoryStorage.EquippedItemsChanged"/> event, if justified.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="decrement">The decrement.</param>
    public async ValueTask DecreaseItemDurabilityAsync(Item item, double decrement)
    {
        if (this.Attributes?[Stats.ItemDurabilityProtection] > 0
            && item.ItemSlot != InventoryConstants.PetSlot
            && !item.IsTrainablePet())
        {
            // E.g. the Talisman of Item Protection keeps the durability of all equipped items, except pets.
            return;
        }

        var previousFactor = item.GetCurrentDurabilityFactor();
        if (item.DecreaseDurability(decrement))
        {
            await this.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
        }

        if (previousFactor != item.GetCurrentDurabilityFactor())
        {
            await this._storages.Inventory!.AsInventoryStorage!.RaiseEquippedItemsChangedAsync(item, true, true).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Removes the player from the game and saves its state.
    /// </summary>
    public async ValueTask RemoveFromGameAsync()
    {
        try
        {
            await this.CloseTradeIfNeededAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error while closing trade during removal of player {Player} from game; continuing.", this);
        }

        if (this.Party is { } party)
        {
            if (this.GameContext.PlugInManager.IsPlugInActive(typeof(PartyAutoRejoinPlugIn)))
            {
                await party.LeaveTemporarilyAsync(this).ConfigureAwait(false);
            }
            else
            {
                // Nobody would take the kept place again, so it would stay occupied as long as the party exists.
                await party.KickMySelfAsync(this).ConfigureAwait(false);
            }
        }

        await this.HandleMoveToNextSafezoneAsync().ConfigureAwait(false);

        // The summon belongs to the character, not to the connection. Leaving the map only sets it
        // aside to follow the player onto its next map, so the next character entering the world
        // with this player would bring it back, named after that character.
        await this._summon.RemoveAsync().ConfigureAwait(false);

        await this._mapTransitions.RemoveFromCurrentMapAsync().ConfigureAwait(false);

        // The player always observes itself, so leaving the map doesn't remove it from its own
        // observed objects. Without clearing them, entering the world again (e.g. after going back
        // to the character selection) wouldn't show the player to itself as a new player in scope.
        await this._observerToWorldViewAdapter.ClearObservingObjectsListAsync().ConfigureAwait(false);

        await this._persistence.RunExclusiveAsync(() => this._storages.RestoreTemporaryStorageItemsAsync()).ConfigureAwait(false);

        this.OpenedNpc = null;
        this.ClearPendingLuckyMixBonusItems();

        // The timed effects of consumed items are kept with the character, with the rest of their time, before they
        // are cleared below.
        await this._persistence.RunExclusiveAsync(async () =>
        {
            await this.CaptureTimedEffectsAsync().ConfigureAwait(false);
            this._timedEffectsLoadedFor = null;
        }).ConfigureAwait(false);

        await this.SetSelectedCharacterAsync(null).ConfigureAwait(false);

        // The client may stop to report that it's alive when it leaves the world, see ReportAlive.
        Interlocked.Exchange(ref this._lastAliveReportTicks, 0);

        await this.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);

        try
        {
            if (!await this.SaveProgressAsync().ConfigureAwait(false))
            {
                this.Logger.LogError("The final save when leaving the game was refused. Player: {player}", this);
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Couldn't save when leaving the game. Player: {player}", this);
        }
    }

    /// <summary>
    /// Writes the timed effects of consumed items which are active on the player to its character, if they were given
    /// back to the player when it entered the world with it (see <see cref="TimedEffectPersistence"/>).
    /// </summary>
    /// <returns>A task.</returns>
    internal ValueTask CaptureTimedEffectsAsync()
    {
        if (this._timedEffectsLoadedFor is not { } character || !ReferenceEquals(character, this.SelectedCharacter))
        {
            return ValueTask.CompletedTask;
        }

        return TimedEffectPersistence.CaptureAsync(this, character, DateTime.UtcNow);
    }

    /// <summary>
    /// Saves the progress of the player.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success of the save operation.</returns>
    public ValueTask<bool> SaveProgressAsync(CancellationToken cancellationToken = default)
        => this._persistence.SaveProgressAsync(cancellationToken);

    /// <summary>
    /// Saves the progress now, or right after an open trade or crafting window is closed. For changes which don't have
    /// to be stored at once: the things in the window aren't part of a save.
    /// </summary>
    /// <returns><c>true</c>, if it's saved; <c>false</c>, if it waits or couldn't be saved.</returns>
    public async ValueTask<bool> SaveProgressOnceNothingIsOfferedAsync()
        => !this.OfferedItems.TryPostpone("save", async () => await this.SaveProgressAsync().ConfigureAwait(false))
           && await this.SaveProgressAsync().ConfigureAwait(false);

    /// <summary>
    /// Saves the progress before the server restarts. An open trade is cancelled first, so that both have their things
    /// back. A player with an open crafting window gets them back when it's disconnected, and is saved then.
    /// </summary>
    /// <returns><c>true</c>, if it's saved.</returns>
    public async ValueTask<bool> SaveProgressBeforeRestartAsync()
    {
        if (this.TradeSession is { IsCommitting: true } committingSession)
        {
            if (!await committingSession.WaitForCommitCompletionAsync(PlayerActions.Trade.TradeSession.DefaultCommitWaitTimeout).ConfigureAwait(false))
            {
                this.DisconnectWithoutSave(this.Account?.GetId() ?? Guid.Empty, Guid.Empty);
                return false;
            }
        }

        if (OfferedItems.IsTrading(this))
        {
            await new PlayerActions.Trade.TradeCancelAction().CancelTradeAsync(this).ConfigureAwait(false);
        }

        return await this.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
    }

    /// <summary>Runs an action once the changes made to this player so far are saved. Without a save, it never runs.</summary>
    /// <param name="action">The action; it must be short and must not throw.</param>
    internal void RunAfterSave(Action action) => this._persistence.RunAfterSave(action);

    /// <summary>
    /// Saves the progress of the player while it plays, unless some of its items are only in memory: during a trade and
    /// at a crafting machine they are out of the inventory, so a save would take them from the database, and a crash
    /// before the end would lose them. With an open vault or shop nothing is in between, so these players are saved.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the progress was saved.</returns>
    public ValueTask<bool> SaveProgressWhilePlayingAsync(CancellationToken cancellationToken = default)
        => this.RunPersistenceExclusiveAsync(
            async () => this.IsEveryItemStored && await this.SaveProgressAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken);

    /// <summary>
    /// Gets a value indicating whether every item of the player is in a stored slot (no open trade,
    /// backup inventory, or temporary mix-window item that would be lost on an intermediate save).
    /// </summary>
    public bool IsEveryItemStored
    {
        get
        {
            var state = this.PlayerState.CurrentState;
            return state == GameLogic.PlayerState.EnteredWorld
                || ((state == GameLogic.PlayerState.NpcDialogOpened || state == GameLogic.PlayerState.PartyRequest || state == GameLogic.PlayerState.GuildRequest)
                    && this.BackupInventory is null
                    && this.TemporaryStorage?.Items.Any() is not true);
        }
    }
    /// <summary>Gets a value indicating whether this player's context is never written again (see <see cref="DisconnectWithoutSave"/>).</summary>
    internal bool SavesDisabled => this._persistence.SavesDisabled;

    /// <summary>Turns this player's saves off without disconnecting (for deterministic save-failure tests).</summary>
    /// <returns><c>true</c> if saves were enabled before.</returns>
    internal bool DisableSaves() => this._persistence.DisableSaves();

    /// <summary>
    /// Gets a value indicating whether the packets of this player are dropped (K3 round 10, SF-1): set at once, before any
    /// await, when a commit lost its answer (<see cref="DisconnectWithoutSave"/>), so no packet queued behind the running
    /// action is handled with the suspect context. Also when the player left, because its things are saved then.
    /// </summary>
    public bool IsDroppingPackets
        => this._persistence.SavesDisabled
           || this.PlayerState.CurrentState == GameLogic.PlayerState.Disconnected
           || this.PlayerState.CurrentState == GameLogic.PlayerState.Finished;

    /// <summary>
    /// Saves this player's own <see cref="PersistenceContext"/> directly (K3 round 10, MF-1): the one gate for a direct save of
    /// it outside <see cref="SaveProgressAsync"/> and <see cref="AssetOperationCommitter.CommitAsync"/>. It writes nothing
    /// once a commit lost its answer (<see cref="DisconnectWithoutSave"/>). Call it while holding the persistence lock.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if saved; <c>false</c> if refused or the save failed.</returns>
    internal async ValueTask<bool> SaveOwnContextAsync(CancellationToken cancellationToken = default)
    {
        if (this._persistence.SavesDisabled)
        {
            this.Logger.LogWarning("A direct save of {Player} is refused: an asset operation's outcome was lost, and the player is disconnected without a save.", this.Name);
            return false;
        }

        return await this.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves this player's own <see cref="PersistenceContext"/> together with feature-state row mutations in one transaction when supported.
    /// </summary>
    /// <param name="upserts">Feature rows to upsert.</param>
    /// <param name="deletes">Feature row keys to delete.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if saved; <c>false</c> if refused or failed.</returns>
    internal async ValueTask<bool> SaveOwnContextAsync(
        IReadOnlyList<HnmoFeatureRow> upserts,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        CancellationToken cancellationToken = default)
    {
        if (this._persistence.SavesDisabled)
        {
            this.Logger.LogWarning("A direct save of {Player} is refused: an asset operation's outcome was lost, and the player is disconnected without a save.", this.Name);
            return false;
        }

        return await this.PersistenceContext.SaveChangesWithFeatureStatesAsync(upserts, deletes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles a packet of this player while holding its persistence lock, unless its packets are dropped
    /// (<see cref="IsDroppingPackets"/>): checked again once the lock is held, so a packet queued behind an action whose
    /// commit lost its answer isn't handled (K3 round 10, SF-1).
    /// </summary>
    /// <param name="handle">Handles the packet.</param>
    /// <returns><c>true</c> if the packet was handled.</returns>
    public async ValueTask<bool> HandlePacketExclusiveAsync(Func<ValueTask> handle)
    {
        if (this.IsDroppingPackets)
        {
            return false;
        }

        Func<ValueTask>? afterExclusive = null;
        var handled = await this.RunPersistenceExclusiveAsync(async () =>
        {
            if (this.IsDroppingPackets)
            {
                return false;
            }

            this._inPacketExclusive = true;
            this._afterPacketExclusive = null;
            try
            {
                await handle().ConfigureAwait(false);
                afterExclusive = this._afterPacketExclusive;
            }
            finally
            {
                this._inPacketExclusive = false;
                this._afterPacketExclusive = null;
            }

            return true;
        }).ConfigureAwait(false);

        if (handled && afterExclusive is not null)
        {
            await afterExclusive().ConfigureAwait(false);
        }

        return handled;
    }

    /// <summary>
    /// Schedules <paramref name="action"/> to run after <see cref="HandlePacketExclusiveAsync"/>
    /// releases this player's persistence lock, so multi-player operations can acquire locks in deterministic order.
    /// </summary>
    /// <param name="action">The action to run after releasing this player's persistence lock.</param>
    /// <returns><c>true</c> if deferred; <c>false</c> if not currently inside <see cref="HandlePacketExclusiveAsync"/>.</returns>
    internal bool TryDeferAfterPacketExclusive(Func<ValueTask> action)
    {
        if (!this._inPacketExclusive)
        {
            return false;
        }

        var existing = this._afterPacketExclusive;
        this._afterPacketExclusive = existing is null
            ? action
            : async () =>
            {
                await existing().ConfigureAwait(false);
                await action().ConfigureAwait(false);
            };
        return true;
    }

    /// <summary>Turns this player's saves and packets off without disconnecting it (tests of the gates).</summary>
    internal void DisableSavesForTests() => this._persistence.DisableSaves();

    /// <summary>Gets the disconnect started by <see cref="DisconnectWithoutSave"/> (tests await it).</summary>
    internal Task? DisconnectWithoutSaveTask { get; private set; }

    /// <summary>
    /// K3 SF-4 (round 9): a commit of this player lost its answer, so its context may hold goods which aren't in the
    /// database. Nothing of the context is written again; the player gets a short message and is disconnected, and the
    /// next login loads the character from the database: with the goods when the commit went through, without them (and
    /// the delivery still owed, guarded by its receipt) when it didn't. Once only.
    /// </summary>
    /// <param name="accountId">The account whose operation's outcome was lost.</param>
    /// <param name="operationId">The operation.</param>
    internal void DisconnectWithoutSave(Guid accountId, Guid operationId)
    {
        // Set before any await: from here on no save writes this context (the context itself is blocked too) and no packet
        // is handled (SF-1).
        if (!this._persistence.DisableSaves())
        {
            return;
        }

        this.Logger.LogError("Asset operation {Operation} of {Player}: its outcome was lost; the player is disconnected without a save and loads from the database at the next login.", operationId, this.Name);

        // A flow of its own (without this one's persistence lock flag), so the teardown waits for the running action.
        using (ExecutionContext.SuppressFlow())
        {
            this.DisconnectWithoutSaveTask = Task.Run(async () =>
            {
                try
                {
                    await this.ShowLocalizedBlueMessageAsync(nameof(Properties.PlayerMessage.DatabaseInterruptedLogInAgain)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this.Logger.LogWarning(ex, "Couldn't tell {Player} about the disconnect.", this.Name);
                }

                try
                {
                    await this.DisconnectAsync().ConfigureAwait(false);
                    AssetOperationCommitter.ClearUncertain(accountId, operationId);
                }
                catch (Exception ex)
                {
                    this.Logger.LogError(ex, "Error while disconnecting {Player} without a save.", this.Name);
                }
            });
        }
    }

    /// <summary>
    /// Gets or sets the settlement of an asset operation whose outcome is unknown (see <see cref="PlayerPersistence.SuspectReconciler"/>);
    /// while it is set, no save of this player writes.
    /// </summary>
    internal Func<ValueTask<bool>>? SuspectReconciler
    {
        get => this._persistence.SuspectReconciler;
        set => this._persistence.SuspectReconciler = value;
    }

    /// <summary>
    /// Runs the given operation while holding this player's persistence lock, so that context
    /// mutations and progress saves for the player never run concurrently.
    /// See <see cref="PlayerPersistence"/> for the rationale and the lock ordering invariant.
    /// </summary>
    /// <typeparam name="T">The result type of the operation.</typeparam>
    /// <param name="operation">The operation to run exclusively.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the operation.</returns>
    public ValueTask<T> RunPersistenceExclusiveAsync<T>(Func<ValueTask<T>> operation, CancellationToken cancellationToken = default)
        => this._persistence.RunExclusiveAsync(operation, cancellationToken);

    /// <summary>
    /// Runs the given operation while holding this player's persistence lock.
    /// See <see cref="PlayerPersistence"/> for the rationale.
    /// </summary>
    /// <param name="operation">The operation to run exclusively.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A value task which completes when the operation completed.</returns>
    public ValueTask RunPersistenceExclusiveAsync(Func<ValueTask> operation, CancellationToken cancellationToken = default)
        => this._persistence.RunExclusiveAsync(operation, cancellationToken);

    /// <summary>Refreshes timed account bonuses after a confirmed account mutation while holding the persistence lock.</summary>
    public void RefreshAccountAttributeGrants()
    {
        if (this.Account is { } account && this.Attributes is { } attributes)
        {
            this._accountAttributeGrantPowerUps.Apply(account, attributes);
        }
    }

    /// <summary>
    /// Is called after the player killed a <see cref="Player"/>.
    /// Increment PK Level.
    /// </summary>
    /// <param name="killedPlayer">The player killed.</param>
    internal async ValueTask AfterKilledPlayerAsync(Player killedPlayer)
    {
        if (this.DuelRoom is { State: DuelState.DuelStarted } duelRoom
            && duelRoom.IsDuelist(this)
            && duelRoom.IsDuelist(killedPlayer)
            && !ReferenceEquals(killedPlayer, this))
        {
            // Only the kill of the opponent in the running duel is free; any other kill by a
            // duelist (e.g. a third player) counts like everywhere else.
            return;
        }

        var killedPlayerState = killedPlayer.SelectedCharacter?.State;
        if (killedPlayerState is null)
        {
            return;
        }

        if (killedPlayerState >= HeroState.PlayerKiller1stStage)
        {
            // Killing PKs is allowed.
            return;
        }

        if (killedPlayerState <= HeroState.PlayerKillWarning
            && this.IsSelfDefenseActive(killedPlayer))
        {
            // Self-defense is allowed.
            return;
        }

        if (this.IsExemptedFromPlayerKillPenalty(killedPlayer))
        {
            // e.g. a kill between the members of different gens in a battle zone.
            return;
        }

        // Killing a rival guild member (hostility) is allowed without PK penalty.
        if (this.GuildStatus is { } killerStatus
            && killedPlayer.GuildStatus is { } killedStatus
            && this.GameContext is IGameServerContext serverContext
            && serverContext.AreGuildsRival(killerStatus.GuildId, killedStatus.GuildId))
        {
            return;
        }

        // The kill raises the running points total, and the outlaw stage follows the total.
        var character = this._selectedCharacter!;
        character.StateRemainingSeconds = OutlawPoints.GetPointsAfterKill(character.State, character.StateRemainingSeconds, this.IsSeasonNineOutlawRules);
        character.State = OutlawPoints.GetState(character.StateRemainingSeconds, this.IsSeasonNineOutlawRules);
        character.PlayerKillCount += 1;
        await this.ForEachWorldObserverAsync<IUpdateCharacterHeroStatePlugIn>(o => o.UpdateCharacterHeroStateAsync(this), true).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes outlaw points, e.g. for a killed monster, and lets the outlaw state follow the new total.
    /// </summary>
    /// <param name="points">The points to remove.</param>
    internal async ValueTask RemoveOutlawPointsAsync(int points)
    {
        if (this._selectedCharacter is not { State: > HeroState.Normal } character || points <= 0)
        {
            return;
        }

        character.StateRemainingSeconds -= points;
        await this.UpdateOutlawStateAsync(character).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the monster which hit this player within the specified time, if it is still alive.
    /// Used by the MU helper's long range counter attack, which fights back against such a monster
    /// even outside of the hunting range.
    /// </summary>
    /// <param name="maximumAge">How long ago the hit may have been.</param>
    /// <returns>The monster, or <c>null</c> if no living monster hit this player recently.</returns>
    internal Monster? GetRecentMonsterAttacker(TimeSpan maximumAge)
    {
        return this._lastMonsterHit is { } hit
               && DateTime.UtcNow - hit.AtUtc <= maximumAge
               && hit.Monster.IsAlive
            ? hit.Monster
            : null;
    }

    /// <summary>
    /// Gets the monster this player fights, if it was attacked within the specified time and is still alive.
    /// The bots in the party of the player fight it, too.
    /// </summary>
    /// <param name="maximumAge">How long ago the attack may have been.</param>
    /// <returns>The monster, or <c>null</c>.</returns>
    internal Monster? GetRecentlyAttackedMonster(TimeSpan maximumAge)
    {
        return this._attackedMonster is { } attack
               && DateTime.UtcNow - attack.AtUtc <= maximumAge
               && attack.Monster.IsAlive
            ? attack.Monster
            : null;
    }

    /// <summary>
    /// Remembers an attack on a monster. An area skill hits many monsters at once, so the first one stays the one this
    /// player fights as long as it's attacked again within a short time.
    /// </summary>
    /// <param name="monster">The attacked monster.</param>
    internal void RememberAttackedMonster(Monster monster)
    {
        var now = DateTime.UtcNow;
        if (this._attackedMonster is { } last
            && !ReferenceEquals(last.Monster, monster)
            && last.Monster.IsAlive
            && ReferenceEquals(last.Monster.CurrentMap, monster.CurrentMap)
            && now - last.AtUtc < TimeSpan.FromSeconds(1.5))
        {
            return;
        }

        this._attackedMonster = new MonsterHit(monster, now);
    }

    /// <summary>
    /// Determines whether damage which arrives after the attack itself (poison and bleeding ticks, the
    /// delayed reflected hit) is void because this player is standing in a safe zone by now. Classic
    /// MU: no damage in the safe zone - the same rule as the target check of
    /// <see cref="AttackableExtensions.IsAttackBlockedBySafezone"/>, which only applies when an attack starts.
    /// Damage this player deals to itself (e.g. the shrinking zone of an arena match) is not affected.
    /// </summary>
    /// <param name="attacker">The attacker which caused the damage.</param>
    /// <returns><c>true</c>, if the damage is blocked; otherwise, <c>false</c>.</returns>
    internal bool IsLateDamageBlockedBySafezone(IAttacker attacker)
    {
        return !ReferenceEquals(attacker, this) && this.IsAtSafezone();
    }

    /// <summary>
    /// Sets the current values of the regeneration attributes to their maximum values.
    /// </summary>
    internal void SetReclaimableAttributesToMaximum()
    {
        foreach (var regeneration in Stats.IntervalRegenerationAttributes)
        {
            this.Attributes![regeneration.CurrentAttribute] = this.Attributes[regeneration.MaximumAttribute];
        }
    }

    /// <summary>
    /// Gives a character without any health its full health back when it enters a map, like the respawn does it.
    /// Otherwise, it would walk around there with 0 health, because only a hit makes a character die.
    /// That's the case when it left the game while it was dead, or when it was moved to another map (e.g. at the end of
    /// an event) before its respawn.
    /// </summary>
    internal void RestoreHealthIfNoneIsLeft()
    {
        if (this.Attributes is { } attributes && !attributes[Stats.CurrentHealth].IsHealthLeft())
        {
            attributes[Stats.CurrentHealth] = attributes[Stats.MaximumHealth];
        }
    }

    /// <summary>
    /// Sets the current map without raising the enter/leave map events, when the player is
    /// removed from the game.
    /// </summary>
    /// <param name="map">The map.</param>
    internal void SetCurrentMapSilently(GameMap? map)
    {
        this._currentMap = map;
    }

    /// <summary>
    /// Disposes the cancellation token source of a pending respawn after a death, because the
    /// player is respawning now.
    /// </summary>
    internal void ClearRespawnAfterDeathToken()
    {
        this._respawnAfterDeathCts?.Dispose();
        this._respawnAfterDeathCts = null;
    }

    /// <summary>
    /// Clears the list of the objects which are observed by this player.
    /// </summary>
    internal ValueTask ClearObservingObjectsListAsync()
    {
        return this._observerToWorldViewAdapter.ClearObservingObjectsListAsync();
    }

    /// <summary>
    /// Gets the gate at which the player is spawned, e.g. after its death.
    /// </summary>
    /// <returns>The spawn gate.</returns>
    internal ValueTask<ExitGate> GetSpawnGateOfCurrentMapAsync()
    {
        return this._mapTransitions.GetSpawnGateOfCurrentMapAsync();
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        // A disposed player must never stay reachable from the game context: it would keep counting
        // towards the server's maximum player count (which turns real clients away) and keep its whole
        // object graph alive. The regular teardown removes it through the PlayerDisconnected event, but
        // a player which is disposed WITHOUT having been disconnected - a login or spawn which failed
        // after the player was already added to the game - never raises that event, and the fields
        // below drop the handler which could still do it. Removing here is the last line of defense,
        // and it is idempotent, so it does nothing on the regular path.
        try
        {
            await this.GameContext.RemovePlayerAsync(this).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Must not abort the rest of the disposal - the remaining resources have to be released.
            this.Logger.LogError(ex, "Error while removing player {Player} from the game context during disposal.", this);
        }

        // Last line of defense: if the player is disposed without PlayerDisconnected having released
        // its login-server registration, release it once here so the account cannot stay stuck.
        if (this.ReleaseLoginServerRegistration() is { } loginName
            && this.GameContext is IGameServerContext gameServerContext)
        {
            try
            {
                await gameServerContext.LoginServer.LogOffAsync(loginName, gameServerContext.Id).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Error while logging off [{Username}] during disposal of player {Player}.", loginName, this);
            }
        }

        SeasonLoginTracker.Current.Release(this.ReleaseSharedSeasonClaim(), this.Logger);

        await this._muHelperLazy.DisposeIfCreatedAsync().ConfigureAwait(false);

        this._petCommandManager?.Dispose();
        this._petCommandManager = null;
        this.LastAttackedTarget.SetTarget(null);
        Volatile.Write(ref this._lastAttackedAtTimestamp, 0);

        this.PersistenceContext.Dispose();
        await this._mapTransitions.RemoveFromCurrentMapAsync().ConfigureAwait(false);
        await this._observerToWorldViewAdapter.ClearObservingObjectsListAsync().ConfigureAwait(false);
        this._observerToWorldViewAdapter.Dispose();
        this._movement.Dispose();
        await this.MagicEffectList.DisposeAsync().ConfigureAwait(false);
        this.ReleaseSkillList();
        this.ReleaseAttributeSystem();
        this._respawnAfterDeathCts?.Dispose();
        (this._viewPlugIns as IDisposable)?.Dispose();

        this.PlayerDisconnected = null;
        this.PlayerEnteredWorld = null;
        this.PlayerLeftWorld = null;
        this.PlayerPickedUpItem = null;

        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    /// <summary>
    /// Is called, when <see cref="DisconnectAsync"/> is called.
    /// </summary>
    protected virtual async ValueTask InternalDisconnectAsync()
    {
        await this.RemoveFromGameAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the view plugin container.
    /// </summary>
    /// <returns>The created view plugin container.</returns>
    protected virtual ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
    {
        throw new NotImplementedException("CreateViewPlugInContainer must be overwritten in derived classes.");
    }

    /// <summary>
    /// Handles the move to next safezone logic after death or disconnect.
    /// </summary>
    private async ValueTask HandleMoveToNextSafezoneAsync()
    {
        bool moveToNextSafezone = false;

        if (this._respawnAfterDeathCts is { IsCancellationRequested: false })
        {
            await this._respawnAfterDeathCts.CancelAsync().ConfigureAwait(false);
            moveToNextSafezone = true;
        }

        if (this.CurrentMiniGame is { } miniGame)
        {
            if (this.PlayerState.CurrentState.IsDisconnectedOrFinished())
            {
                // The connection got lost, so the player may come back while the game is still running.
                miniGame.RememberDisconnectedPlayer(this);
            }

            moveToNextSafezone = true;
        }

        if (this.DuelRoom is { })
        {
            moveToNextSafezone = true;
        }

        if (moveToNextSafezone)
        {
            await this.WarpToSafezoneAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask RegenerateHeroStateAsync()
    {
        // A newly created character has no hero state yet, so there is nothing to count down.
        if (this._selectedCharacter is not { } currentCharacter
            || currentCharacter.State is HeroState.Normal or HeroState.New)
        {
            this._heroStateSecondsRemainder = 0;
            return;
        }

        // Only whole seconds are subtracted and the fraction is kept for the next tick. Rounding each tick
        // made the countdown depend on the recovery interval, e.g. at 500 ms it never counted down at all.
        var elapsedSeconds = DateTime.UtcNow.Subtract(this._lastRegenerate).TotalSeconds + this._heroStateSecondsRemainder;
        var elapsedWholeSeconds = Math.Floor(elapsedSeconds);
        this._heroStateSecondsRemainder = elapsedSeconds - elapsedWholeSeconds;

        if (currentCharacter.State > HeroState.Normal)
        {
            if (this.IsSeasonNineOutlawRules)
            {
                // Season 9 PK points decay only via monster kills (floor(level / 2)) or /pkclear, never per-second online.
                this._heroStateSecondsRemainder = 0;
                return;
            }

            currentCharacter.StateRemainingSeconds -= (int)elapsedWholeSeconds;
            await this.UpdateOutlawStateAsync(currentCharacter).ConfigureAwait(false);
            return;
        }

        currentCharacter.StateRemainingSeconds -= (int)elapsedWholeSeconds;

        if (currentCharacter.StateRemainingSeconds > 0)
        {
            return;
        }

        // The time of the hero state is up, so it falls back one step towards the normal state.
        var surplusSeconds = -currentCharacter.StateRemainingSeconds;
        currentCharacter.State++;
        currentCharacter.StateRemainingSeconds = currentCharacter.State == HeroState.Normal
            ? 0
            : (int)HeroStateDuration.TotalSeconds - surplusSeconds;

        await this.ForEachWorldObserverAsync<IUpdateCharacterHeroStatePlugIn>(p => p.UpdateCharacterHeroStateAsync(this), true).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets the outlaw state which the points total of the character gives, and clears the
    /// kill count when the total is used up.
    /// </summary>
    /// <param name="character">The outlaw character.</param>
    private async ValueTask UpdateOutlawStateAsync(Character character)
    {
        var newState = OutlawPoints.GetState(character.StateRemainingSeconds, this.IsSeasonNineOutlawRules);
        if (newState == HeroState.Normal)
        {
            character.StateRemainingSeconds = 0;
            character.PlayerKillCount = 0;
        }

        if (newState == character.State)
        {
            return;
        }

        character.State = newState;
        await this.ForEachWorldObserverAsync<IUpdateCharacterHeroStatePlugIn>(p => p.UpdateCharacterHeroStateAsync(this), true).ConfigureAwait(false);
    }

    /// <summary>
    /// Converts saved outlaw points/timers to the current season's scale on login so no character jumps stages
    /// or drops prematurely when switching rules or migrating from earlier saves.
    /// </summary>
    private async ValueTask LimitHeroStateRemainingTimeAsync()
    {
        if (this._selectedCharacter is not { } character
            || character.State is HeroState.Normal or HeroState.New)
        {
            return;
        }

        var savedState = character.State;
        if (character.State > HeroState.Normal)
        {
            var converted = OutlawPoints.ConvertFormerRemainingTime(
                character.State,
                character.StateRemainingSeconds,
                character.PlayerKillCount,
                this.IsSeasonNineOutlawRules);
            if (converted != character.StateRemainingSeconds)
            {
                this.Logger.LogInformation(
                    "Converted the remaining outlaw time of character {CharacterName} ({HeroState}) from {RemainingSeconds} to {Points} points.",
                    character.Name,
                    character.State,
                    character.StateRemainingSeconds,
                    converted);
                character.StateRemainingSeconds = converted;
            }

            character.State = OutlawPoints.GetState(character.StateRemainingSeconds, this.IsSeasonNineOutlawRules);
            if (character.State == HeroState.Normal)
            {
                character.StateRemainingSeconds = 0;
                character.PlayerKillCount = 0;
            }

            if (character.State != savedState)
            {
                await this.ForEachWorldObserverAsync<IUpdateCharacterHeroStatePlugIn>(p => p.UpdateCharacterHeroStateAsync(this), true).ConfigureAwait(false);
            }

            return;
        }

        var maximumSeconds = (int)HeroStateDuration.TotalSeconds;
        if (character.StateRemainingSeconds > maximumSeconds)
        {
            this.Logger.LogInformation(
                "Limited the remaining hero state time of character {CharacterName} ({HeroState}) from {RemainingSeconds} to {MaximumSeconds} seconds.",
                character.Name,
                character.State,
                character.StateRemainingSeconds,
                maximumSeconds);
            character.StateRemainingSeconds = maximumSeconds;
        }
    }

    private async ValueTask HitAsync(HitInfo hitInfo, IAttacker attacker, Skill? skill, bool? isFinalStreakHit = null)
    {
        this._summon.RegisterHit(attacker);
        if (attacker is Monster { SummonedBy: null } monsterAttacker
            && !hitInfo.Attributes.HasFlag(DamageAttributes.Reflected))
        {
            this._lastMonsterHit = new MonsterHit(monsterAttacker, DateTime.UtcNow);
        }

        // Other hits, potions and the recovery change the same values at the same time. So this hit only goes by the
        // values it found and left itself, and what it does to them is done before anything is awaited.
        var attributes = this.Attributes!;
        var shieldDamage = (float)hitInfo.ShieldDamage;
        var shield = attributes.Update(Stats.CurrentShield, value => (int)Math.Max(0, value - shieldDamage));
        var excessDamage = (uint)Math.Max(0, shieldDamage - shield.Previous);
        var healthDamage = hitInfo.HealthDamage + excessDamage;
        var health = attributes.Update(Stats.CurrentHealth, value => value - healthDamage);
        var isFatal = !health.Current.IsHealthLeft();

        if (isFinalStreakHit.HasValue)
        {
            hitInfo.Attributes |= DamageAttributes.RageFighterStreakHit;

            if (isFinalStreakHit.Value || isFatal)
            {
                hitInfo.Attributes |= DamageAttributes.RageFighterStreakFinalHit;
            }
        }

        if (isFatal)
        {
            this.RegisterFatalHit(attacker, new DeathInformation(attacker.Id, attacker.GetName(), hitInfo, skill?.Number ?? 0));
        }

        if (excessDamage > 0
            && shield.Previous > 0
            && this.CurrentMiniGame?.Definition.Type != MiniGameType.ChaosCastle
            && healthDamage > attributes[Stats.MaximumHealth] * attributes[Stats.OverShieldBurstDamageRatio])
        {
            await this.ForEachWorldObserverAsync<IShowEffectPlugIn>(p => p.ShowEffectAsync(this, IShowEffectPlugIn.EffectType.ShieldBurst), true).ConfigureAwait(false);
        }

        await this.ShowHitToBothAsync(attacker, hitInfo).ConfigureAwait(false);

        this.GameContext.PlugInManager.GetPlugInPoint<IAttackableGotHitPlugIn>()?.AttackableGotHit(this, attacker, hitInfo);

        if (isFatal)
        {
            await this.OnDeathAsync().ConfigureAwait(false);
        }

        if (hitInfo.Attributes.HasFlag(DamageAttributes.Poison))
        {
            // Poison Damage does not reflect to the attacker.
            return;
        }

        if (hitInfo.Attributes.HasFlag(DamageAttributes.Reflected))
        {
            // Classic MU: returned damage only lowers the attacker's life, it is not reflected again.
            return;
        }

        if (attacker is IAttackable or AttackerSurrogate)
        {
            var attackableAttacker = attacker is AttackerSurrogate surrogate ? surrogate.Owner : (IAttackable)attacker;

            var reflectPercentage = attributes[Stats.DamageReflection];
            if (reflectPercentage > 0)
            {
                var reflectedDamage = hitInfo.TotalDamage * reflectPercentage;
                ReflectDamage((int)reflectedDamage, attackableAttacker);
            }

            if (attacker is not AttackerSurrogate)
            {
                // Raven does not cause full reflect.
                var fullReflectPercentage = attributes[Stats.FullyReflectDamageAfterHitChance];
                if (fullReflectPercentage > 0 && Rand.NextRandomBool(fullReflectPercentage))
                {
                    var reflectedDamage = attackableAttacker is Player
                        ? hitInfo.TotalDamage
                        : attackableAttacker.Attributes[Stats.MaximumPhysBaseDmg];
                    ReflectDamage((int)reflectedDamage, attackableAttacker);
                }
            }
        }

        void ReflectDamage(int reflectedDamage, IAttackable attackable)
        {
            if (reflectedDamage <= 0)
            {
                return;
            }

            var initialMap = this.CurrentMap;
            var initialDuelRoom = this.DuelRoom;
            var nowUtc = DateTimeOffset.UtcNow;
            var policy = DeveloperHub.EvaluateFeaturePolicy();
            var s6S9Cfg = LiveReload.QuirksAndFunSettingsStore.Load().S6S9Quirks;
            var immediateRecoil = SeasonRules.S6S9QuirksEvaluator.ShouldTriggerReflectRecoil(
                SeasonRules.S6S9QuirksEvaluator.CurrentSeasonKey,
                policy,
                s6S9Cfg,
                this._lastReflectRecoilUtc,
                nowUtc);
            if (immediateRecoil)
            {
                this._lastReflectRecoilUtc = nowUtc;
            }

            _ = DetachedTask.Run(async () =>
            {
                if (!immediateRecoil)
                {
                    await Task.Delay(500).ConfigureAwait(false);
                }

                if (!attackable.IsAlive)
                {
                    return;
                }

                if (initialMap is null || this.CurrentMap != initialMap || attackable.CurrentMap != initialMap)
                {
                    return;
                }

                if (initialDuelRoom is not null
                    && (this.DuelRoom != initialDuelRoom
                        || initialDuelRoom.State != DuelState.DuelStarted
                        || (attackable is Player attackerPlayer && attackerPlayer.DuelRoom != initialDuelRoom)))
                {
                    return;
                }

                await attackable.ReflectDamageAsync(this, (uint)reflectedDamage).ConfigureAwait(false);
            });
        }
    }

    /// <summary>
    /// Opens the dialog of the NPC, if the player is alive and free for it.
    /// </summary>
    /// <param name="npc">The NPC.</param>
    /// <param name="advanceState">If set to <c>true</c>, the state changes to <see cref="PlayerState.NpcDialogOpened"/>; otherwise, the player stays in <see cref="PlayerState.EnteredWorld"/>.</param>
    /// <returns>The value of <see cref="OpenedDialog"/>; <see langword="null"/>, if the dialog can't be opened.</returns>
    internal async ValueTask<object?> TryOpenDialogAsync(NonPlayerCharacter npc, bool advanceState)
    {
        await using var context = await this.PlayerState.TryBeginAdvanceToAsync(GameLogic.PlayerState.NpcDialogOpened).ConfigureAwait(false);
        if (!context.Allowed || !this.IsAlive)
        {
            context.Allowed = false;
            return null;
        }

        context.Allowed = advanceState;
        this.OpenedNpc = npc;
        return this.OpenedDialog;
    }

    /// <summary>
    /// Determines whether the dialog is still the opened one of the living player.
    /// </summary>
    /// <param name="dialog">The value of <see cref="OpenedDialog"/> when it was opened.</param>
    /// <returns><c>true</c>, if it's still open.</returns>
    internal bool IsDialogOpen(object dialog)
        => ReferenceEquals(this.OpenedDialog, dialog)
           && this.IsAlive
           && (this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened || this.PlayerState.CurrentState == GameLogic.PlayerState.EnteredWorld);

    /// <summary>
    /// Ends the dialog, if it's still the opened one. A dead player, a map change and a newer dialog are left alone.
    /// </summary>
    /// <param name="dialog">The value of <see cref="OpenedDialog"/> when it was opened.</param>
    /// <param name="keepNpc">If set to <c>true</c>, <see cref="OpenedNpc"/> stays, although the player is free again.</param>
    internal async ValueTask EndDialogAsync(object dialog, bool keepNpc = false)
    {
        await using var context = await this.PlayerState.TryBeginAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        if (this.OpenedDialog is { } openedDialog && !ReferenceEquals(openedDialog, dialog))
        {
            context.Allowed = false;
            return;
        }

        context.Allowed &= this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened;
        if (!keepNpc)
        {
            this.OpenedNpc = null;
        }
    }

    /// <summary>
    /// Takes the backup of the inventory for the crafting dialog, if it's still open.
    /// </summary>
    /// <param name="dialog">The value of <see cref="OpenedDialog"/> when it was opened.</param>
    internal async ValueTask PrepareCraftingAsync(object dialog)
    {
        // What an earlier dialog left behind isn't part of the backup, and would be lost when it is restored.
        var isStorageEmpty = await this.ReturnItemsOfCraftingAsync().ConfigureAwait(false);

        await using var context = await this.PlayerState.TryBeginAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        context.Allowed = false; // Only the lock is needed: a death or a close must not come in between.
        if (isStorageEmpty && this.IsDialogOpen(dialog))
        {
            this.BackupInventory = new BackupItemStorage(this.Inventory!.ItemStorage);
        }
    }

    /// <summary>
    /// Puts the items which were left in a crafting dialog back into the inventory.
    /// </summary>
    /// <returns><c>true</c>, if nothing is left; otherwise, the items stay where they are and are returned later.</returns>
    internal async ValueTask<bool> ReturnItemsOfCraftingAsync()
    {
        if (this.TemporaryStorage is not { } storage
            || !storage.Items.Any()
            || this.Inventory is not { } inventory)
        {
            return true;
        }

        if (!await inventory.TryTakeAllAsync(storage).ConfigureAwait(false))
        {
            // They are returned with the next dialog, trade or when the player leaves.
            this.Logger.LogWarning("Could not return the items of the closed crafting dialog to the inventory of {Player}.", this);
            return false;
        }

        await this.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Starts the party request, if the player is alive and free for it.
    /// </summary>
    /// <param name="requester">The player who asks.</param>
    /// <returns><c>true</c>, if the player can be asked.</returns>
    internal async ValueTask<bool> TryBeginPartyRequestAsync(IPartyMember requester)
    {
        await using var context = await this.PlayerState.TryBeginAdvanceToAsync(GameLogic.PlayerState.PartyRequest).ConfigureAwait(false);
        context.Allowed &= this.IsAlive && this.Party is null && this.LastPartyRequester is null;
        if (context.Allowed)
        {
            this.LastPartyRequester = requester;
            this.LastPartyRequestDetails = (DateTime.UtcNow, requester.Id);
        }

        return context.Allowed;
    }

    /// <summary>
    /// Ends the party request, if it's still open.
    /// </summary>
    /// <param name="requester">The player whose request ends; <see langword="null"/> for the request of anyone.</param>
    /// <returns>The player who asked; <see langword="null"/>, if there is no such request anymore.</returns>
    internal async ValueTask<IPartyMember?> TryEndPartyRequestAsync(IPartyMember? requester = null)
    {
        await using var context = await this.PlayerState.TryBeginAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        context.Allowed &= this.PlayerState.CurrentState == GameLogic.PlayerState.PartyRequest
                           && (requester is null || ReferenceEquals(this.LastPartyRequester, requester));
        if (!context.Allowed)
        {
            return null;
        }

        var result = this.LastPartyRequester;
        this.LastPartyRequester = null;
        return result;
    }

    /// <summary>
    /// Forgets the dialog which was opened in the moment before the map change. While the map changes, no other one opens.
    /// </summary>
    /// <remarks>
    /// The backup of the inventory must not stay: it would undo everything since the dialog opened when the player leaves.
    /// The items which are still in the crafting dialog are returned when the client is ready on the new map.
    /// </remarks>
    internal void ForgetDialogOfPreviousMap()
    {
        this.OpenedNpc = null;
        this.Vault = null;
        this.LastPartyRequester = null;
        if (this.TradingPartner is null)
        {
            // Otherwise, it belongs to the trade.
            this.BackupInventory = null;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the player stands on a map, but still has the state of the map change. It couldn't
    /// die in this state.
    /// </summary>
    private bool IsOnMapInStateOfMapChange
        => this.IsAlive && this.CurrentMap is not null && this.PlayerState.CurrentState == GameLogic.PlayerState.ChangingMap;

    /// <summary>
    /// Ends the state of the map change, if the player stands on a map already.
    /// </summary>
    internal async ValueTask EndStateOfMapChangeAsync()
    {
        if (this.IsOnMapInStateOfMapChange)
        {
            this.Logger.LogWarning("Player {Player} is on map {Map} in the state of a map change; continuing.", this, this.CurrentMap);
            await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ends the open NPC dialog, party request or trade of the player.
    /// </summary>
    internal async ValueTask EndInteractionsAsync()
    {
        if (Interlocked.Exchange(ref this._isEndingInteractions, 1) == 1)
        {
            // Another hit does it already.
            return;
        }

        try
        {
            await this.EndInteractionsCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref this._isEndingInteractions, 0);
        }
    }

    private async ValueTask EndInteractionsCoreAsync()
    {
        try
        {
            if (this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened)
            {
                await new CloseNpcDialogAction().CloseNpcDialogAsync(this, false).ConfigureAwait(false);
            }

            await this.CloseTradeIfNeededAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error while closing the open windows of player {Player}; continuing.", this);
        }

        await this.TryEndPartyRequestAsync().ConfigureAwait(false);
        if (this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened)
        {
            await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Remembers the hit which took the last health of this player, unless an earlier hit did it already or its death
    /// is handled.
    /// </summary>
    /// <param name="attacker">The attacker, if there is one.</param>
    /// <param name="deathInformation">The information about the death.</param>
    private void RegisterFatalHit(IAttacker? attacker, DeathInformation deathInformation)
    {
        if (this.PlayerState.CurrentState != GameLogic.PlayerState.Dead)
        {
            Interlocked.CompareExchange(ref this._fatalHit, new FatalHit(attacker, deathInformation), null);
        }
    }

    /// <summary>
    /// Handles the death by the registered fatal hit. Every hit at the dying player calls it, and the change to
    /// <see cref="GameLogic.PlayerState.Dead"/> lets one of them through. It always counts as the kill of the first fatal hit.
    /// </summary>
    private async ValueTask OnDeathAsync()
    {
        if (Volatile.Read(ref this._fatalHit) is not { } fatalHit)
        {
            return;
        }

        await this.EndInteractionsAsync().ConfigureAwait(false);
        bool isDead;
        for (var retries = 3; !(isDead = await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.Dead).ConfigureAwait(false)); retries--)
        {
            var isInteracting = this.PlayerState.CurrentState == GameLogic.PlayerState.NpcDialogOpened
                                || this.PlayerState.CurrentState == GameLogic.PlayerState.PartyRequest
                                || this.PlayerState.CurrentState == GameLogic.PlayerState.TradeRequested
                                || this.PlayerState.CurrentState == GameLogic.PlayerState.TradeOpened
                                || this.PlayerState.CurrentState == GameLogic.PlayerState.TradeButtonPressed
                                || this.IsOnMapInStateOfMapChange;
            if (!isInteracting || retries == 0)
            {
                break;
            }

            // Another one was opened in the moment between.
            await this.EndInteractionsAsync().ConfigureAwait(false);
            await this.EndStateOfMapChangeAsync().ConfigureAwait(false);
        }

        Interlocked.CompareExchange(ref this._fatalHit, null, fatalHit);
        if (!isDead)
        {
            return;
        }

        var (killer, deathInformation) = fatalHit;
        this.LastDeath = deathInformation;

        // Some dialogs, e.g. those of the older clients, don't change the state, so they are still open.
        this.OpenedNpc = null;
        this.LastPartyRequester = null;
        await this._movement.StopWalkingAsync().ConfigureAwait(false);
        this.IsAlive = false;
        this._respawnAfterDeathCts = new CancellationTokenSource();
        await this.ForEachWorldObserverAsync<IObjectGotKilledPlugIn>(p => p.ObjectGotKilledAsync(this, killer), true).ConfigureAwait(false);

        // A kill by the dark raven of a dark lord counts as the kill of its owner.
        var killerPlayer = killer as Player ?? (killer as IPlayerSurrogate)?.Owner;
        if (killerPlayer is not null && killerPlayer != this)
        {
            PlugIns.ActivityLog.ActivityLogPlugIn.Get(this.GameContext)?.RecordPvpKill(killerPlayer, this);
        }

        if (killerPlayer is { } killerAfterKilled
            && killerAfterKilled != this
            && !(killerAfterKilled.GuildWarContext?.Score is { } score && score == this.GuildWarContext?.Score)
            && this.CurrentMiniGame?.AllowPlayerKilling is not true)
        {
            await killerAfterKilled.AfterKilledPlayerAsync(this).ConfigureAwait(false);
        }

        // PK Red (Murderer) bag-item drop on death when PkRedDropItemsOnDeath is active.
        // Never drop while a trade or crafting/mixing window is open (BackupInventory is active),
        // exclude personal store & PentagramSlot, capture slot before RemoveItemAsync, and run inside the save turn.
        if (this.SelectedCharacter?.State == HeroState.PlayerKiller2ndStage
            && this.BackupInventory is null
            && this.PlayerState.CurrentState == GameLogic.PlayerState.EnteredWorld
            && this.CurrentMap is not null
            && this.Inventory is not null)
        {
            var policy = DeveloperHub.EvaluateFeaturePolicy();
            var s6S9Cfg = LiveReload.QuirksAndFunSettingsStore.Load().S6S9Quirks;
            if (SeasonRules.S6S9QuirksEvaluator.IsToggleActive(SeasonRules.S6S9QuirksEvaluator.CurrentSeasonKey, policy, s6S9Cfg, static c => c.PkRedDropItemsOnDeath))
            {
                await this._persistence.RunExclusiveAsync(async () =>
                {
                    if (this.BackupInventory is not null
                        || this.PlayerState.CurrentState != GameLogic.PlayerState.EnteredWorld
                        || this.CurrentMap is not { } deathMap
                        || this.Inventory is not { } inv)
                    {
                        return;
                    }

                    var candidates = inv.ItemStorage.Items
                        .Where(i => i is not null
                            && i.Definition is { IsDroppable: true }
                            && i.ItemSlot >= InventoryConstants.EquippableSlotsCount
                            && i.ItemSlot < InventoryConstants.FirstStoreItemSlotIndex
                            && i.ItemSlot != InventoryConstants.PentagramSlot
                            && !i.IsBoundToOwner()
                            && !FunMode.FunCloneTag.IsFunClone(i))
                        .ToList();
                    foreach (var candidate in candidates)
                    {
                        var roll = Rand.NextInt(0, 100);
                        if (!SeasonRules.S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath(
                            SeasonRules.S6S9QuirksEvaluator.CurrentSeasonKey,
                            policy,
                            s6S9Cfg,
                            isMurderer: true,
                            candidate,
                            roll))
                        {
                            continue;
                        }

                        await this.TryDropPkRedItemOnDeathAsync(inv, deathMap, candidate).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
            }
        }

        async Task RespawnAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(Bots.TestRuns.BotTestClock.Shorten(this.GetRespawnDelay(), Bots.TestRuns.BotTestWorld.GetSpeed(this)), cancellationToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested || this.CurrentMap is null)
                {
                    return;
                }

                await this._summon.RemoveAsync().ConfigureAwait(false);

                await this.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);
                Volatile.Write(ref this._fatalHit, null);
                this.SetReclaimableAttributesToMaximum();
                if (this.PlayerState.CurrentState == GameLogic.PlayerState.Dead)
                {
                    // Not directly at the death, because a running crafting could still use them.
                    // Until the respawn, no other dialog or trade can use the storage.
                    // A save or the end of the connection must not see an item which is just being moved.
                    await this._persistence.RunExclusiveAsync(async () => { await this.ReturnItemsOfCraftingAsync().ConfigureAwait(false); }).ConfigureAwait(false);
                }

                await this.RespawnAtAsync(await this._mapTransitions.GetSpawnGateOfCurrentMapAsync().ConfigureAwait(false)).ConfigureAwait(false);
                await this.RespawnOfDuelPartnerIfInDuelAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Intended exception, so no need to handle that.
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Unexpected error during respawning the character {this}: {ex}", this, ex);
            }
        }

        // Detached: a player who dies inside of its own request (e.g. by reflected damage) would otherwise go on as if the
        // respawn still held the lock of that request.
        var respawnToken = this._respawnAfterDeathCts.Token;
        _ = DetachedTask.Run(() => RespawnAsync(respawnToken));

        if (this.GameContext.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>() is { } plugInPoint)
        {
            await plugInPoint.AttackableGotKilledAsync(this, killer).ConfigureAwait(false);
        }

        this.Died?.Invoke(this, deathInformation);
    }

    private async ValueTask TryDropPkRedItemOnDeathAsync(
        IStorage inv,
        GameMap deathMap,
        Item candidate,
        Func<ValueTask<bool>>? saveOverride = null,
        Func<DroppedItem, ValueTask>? addToMapOverride = null)
    {
        var removedSlot = candidate.ItemSlot;
        var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(this.GameContext);
        if (activity?.ShouldRecordFloorItem(candidate) == true)
        {
            candidate.EnsureSerial();
        }

        if (ItemTraceHelper.IsValuable(candidate))
        {
            candidate.EnsureSerial();
        }

        await inv.RemoveItemAsync(candidate).ConfigureAwait(false);

        var isSaved = false;
        var conflict = false;
        try
        {
            isSaved = saveOverride is not null
                ? await saveOverride().ConfigureAwait(false)
                : await this.SaveOwnContextAsync().ConfigureAwait(false);
        }
        catch (PersistenceConflictException ex)
        {
            this.Logger.LogWarning(ex, "Persistence conflict saving before PK-red death drop of {Item} for {Player}; drop cancelled.", candidate, this);
            conflict = true;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Uncertain failure saving before PK-red death drop of {Item} for {Player}; disconnecting without save.", candidate, this);
            this.DisconnectWithoutSave(this.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
            if (ex is OperationCanceledException)
            {
                throw;
            }

            return;
        }

        if (!isSaved)
        {
            if (!conflict)
            {
                this.Logger.LogError("Saving before PK-red death drop of {Item} returned false for {Player}; disconnecting without save.", candidate, this);
                this.DisconnectWithoutSave(this.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                return;
            }

            if (!await inv.AddItemAsync(removedSlot, candidate).ConfigureAwait(false))
            {
                await inv.AddItemAsync(candidate).ConfigureAwait(false);
            }

            await this.InvokeViewPlugInAsync<Views.Inventory.IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
            return;
        }

        await this.InvokeViewPlugInAsync<Views.Inventory.IItemRemovedPlugIn>(p => p.RemoveItemAsync(removedSlot)).ConfigureAwait(false);
        var wasItemPersisted = this.PersistenceContext.Detach(candidate);
        var dropPoint = deathMap.Terrain.GetRandomCoordinate(this.Position, 1);
        DroppedItem? dropped = null;
        try
        {
            dropped = new DroppedItem(candidate, dropPoint, deathMap, this, Enumerable.Empty<Player>(), wasItemPersisted);
            if (addToMapOverride is not null)
            {
                await addToMapOverride(dropped).ConfigureAwait(false);
            }
            else
            {
                await deathMap.AddAsync(dropped).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Adding PK-red dropped {Item} to map failed for {Player}; checking ground claim before restoring.", candidate, this);
            if (dropped is not null && !await dropped.TryClaimForRollbackAsync().ConfigureAwait(false))
            {
                this.Logger.LogWarning("PK-red dropped {Item} was already claimed on the ground; skipping bag restore for {Player}.", candidate, this);
                return;
            }

            if (wasItemPersisted)
            {
                this.PersistenceContext.Attach(candidate);
            }

            if (!await inv.AddItemAsync(removedSlot, candidate).ConfigureAwait(false))
            {
                await inv.AddItemAsync(candidate).ConfigureAwait(false);
            }

            var restoredSaved = false;
            try
            {
                restoredSaved = await this.SaveOwnContextAsync().ConfigureAwait(false);
            }
            catch (Exception saveEx)
            {
                this.Logger.LogError(saveEx, "Restoring {Item} to bag after failed map add failed to save for {Player}; disconnecting without save.", candidate, this);
                this.DisconnectWithoutSave(this.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                return;
            }

            if (!restoredSaved)
            {
                this.Logger.LogError("Restoring {Item} to bag after failed map add returned false for {Player}; disconnecting without save.", candidate, this);
                this.DisconnectWithoutSave(this.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                return;
            }

            await this.InvokeViewPlugInAsync<Views.Inventory.IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
            return;
        }

        var mapName = deathMap.Definition?.Name.ValueInNeutralLanguage ?? string.Empty;
        ItemTraceHelper.RecordMove(candidate, ItemMoveKinds.Drop, this, details: mapName);
        activity?.RecordDrop(this, candidate, mapName);
        ItemTrail.PublicItemTrailWriter.RecordEvent(this, candidate, "drop", mapName);
    }

    /// <summary>
    /// Claims a throttled position resync notification for an out-of-range skill hit.
    /// </summary>
    /// <param name="timeProvider">The time provider.</param>
    /// <returns><c>true</c> if the notification should be sent.</returns>
    internal bool TryClaimOutOfRangeResync(TimeProvider? timeProvider = null)
        => this._movement.TryClaimOutOfRangeResync(timeProvider);

    /// <summary>
    /// Called when this player is in a duel and was killed.
    /// Sets the player back to its starting position and reclaims the attributes
    /// so that they're ready for the next round.
    /// </summary>
    private async ValueTask RespawnOfDuelPartnerIfInDuelAsync()
    {
        if (this.DuelRoom is { State: DuelState.DuelStarted } duelRoom
            && duelRoom.IsDuelist(this)
            && (duelRoom.Requester == this ? duelRoom.Opponent : duelRoom.Requester) is { IsAlive: true, CurrentMap: not null } duelPartner
            && duelRoom.GetSpawnGate(duelPartner) is { } partnerSpawnGate)
        {
            duelPartner.IsAlive = false; // Avoid ending the duel...
            Volatile.Write(ref duelPartner._fatalHit, null);
            duelPartner.SetReclaimableAttributesToMaximum();
            await duelPartner.RespawnAtAsync(partnerSpawnGate).ConfigureAwait(false);
        }
    }

    private SkillComboDefinition? DetermineComboDefinition()
    {
        var characterClass = this.SelectedCharacter!.CharacterClass;

        while (characterClass is { })
        {
            if (characterClass.ComboDefinition is { } comboDefinition)
            {
                return comboDefinition;
            }

            // Check previous class.
            characterClass = this.GameContext.Configuration.CharacterClasses.FirstOrDefault(c => c.NextGenerationClass == characterClass);
        }

        return null;
    }

    private void RaisePlayerEnteredMap(GameMap map)
    {
        this.PlayerEnteredMap?.Invoke(this, (this, map));
        if (this.Attributes is { } attributes)
        {
            this._mapPowerUps.Apply(map.Definition, attributes);
        }
    }

    private void RaisePlayerLeftMap(GameMap map)
    {
        this._mapPowerUps.Remove();
        this.PlayerLeftMap?.Invoke(this, (this, map));
    }

    /// <summary>
    /// Moves the character to an active map, if its current map is inactive, so that
    /// it doesn't enter a map which is not available in the game anymore.
    /// The target is the safezone map of the inactive map, or the home map of the character class,
    /// or any other active map, see <see cref="GameMapDefinitionExtensions.GetActiveSpawnMap"/>.
    /// </summary>
    /// <param name="character">The character.</param>
    private void MoveOutOfInactiveMap(Character character)
    {
        if (character.CurrentMap is not { IsActive: false } inactiveMap)
        {
            return;
        }

        var targetMap = this.GameContext.Configuration.GetActiveSpawnMap(inactiveMap.SafezoneMap, character.CharacterClass?.HomeMap);
        if (targetMap?.GetSafezoneGate() is not { } spawnGate)
        {
            this.Logger.LogWarning("Character {character} is on the inactive map {map}, but there is no active map to move it to.", character, inactiveMap);
            return;
        }

        this.Logger.LogInformation("Character {character} is on the inactive map {map}, moving it to {targetMap}.", character, inactiveMap, targetMap);
        character.CurrentMap = targetMap;
        var spawnPoint = spawnGate.GetRandomWalkablePoint();
        character.PositionX = spawnPoint.X;
        character.PositionY = spawnPoint.Y;
    }

    /// <summary>
    /// Moves the character to the safezone of a mini game map, if it was saved on one and doesn't
    /// rejoin a running game. E.g. the winners of the Illusion Temple stay on its map until they close the
    /// result dialog; a character which left the game there would otherwise log in on the empty event map.
    /// </summary>
    /// <param name="character">The character.</param>
    private void MoveOutOfMiniGameMap(Character character)
    {
        if (character.CurrentMap is not { } map
            || this.GameContext.Configuration.MiniGameDefinitions?.Any(definition => Equals(definition.Entrance?.Map, map)) is not true)
        {
            return;
        }

        var targetMap = this.GameContext.Configuration.GetActiveSpawnMap(map.SafezoneMap, character.CharacterClass?.HomeMap);
        if (targetMap?.GetSafezoneGate() is not { } spawnGate)
        {
            this.Logger.LogWarning("Character {character} is on the mini game map {map}, but there is no safezone to move it to.", character, map);
            return;
        }

        this.Logger.LogInformation("Character {character} is on the mini game map {map} without a running game, moving it to {targetMap}.", character, map, targetMap);
        character.CurrentMap = targetMap;
        var spawnPoint = spawnGate.GetRandomWalkablePoint();
        character.PositionX = spawnPoint.X;
        character.PositionY = spawnPoint.Y;
    }

    /// <summary>
    /// Releases the attribute system of the character which was in the game.
    /// </summary>
    /// <remarks>
    /// Its power-ups wrap elements of the game configuration (item options, item base values, map
    /// power-ups), which live as long as the server. Until they are disposed, the configuration keeps
    /// the attribute system and, through its event handlers, this whole player alive.
    /// </remarks>
    private void ReleaseAttributeSystem()
    {
        this._mapPowerUps.Remove();
        this._accountAttributeGrantPowerUps.Remove();
        if (this.Attributes is { } attributes)
        {
            // The ammunition amount of some classes is a stat attribute, which belongs to the character.
            attributes.GetOrCreateAttribute(Stats.AmmunitionAmount).ValueChanged -= this.OnAmmunitionAmountChanged;
            attributes.Dispose();
        }
    }

    /// <summary>
    /// Releases the skill list of the character which was in the game, including the power-ups of its passive skills.
    /// </summary>
    private void ReleaseSkillList()
    {
        (this.SkillList as IDisposable)?.Dispose();
        this.SkillList = null;
    }

    /// <summary>
    /// Adds the missing stat attributes, e.g., after the character class has been changed outside the game.
    /// </summary>
    private void AddMissingStatAttributes()
    {
        if (this.SelectedCharacter is not { CharacterClass: { } characterClass } character)
        {
            throw new InvalidOperationException($"The character {this.SelectedCharacter} has no assigned character class.");
        }

        this.RemoveStatAttributesWithoutDefinition(character);
        this.RemoveDuplicateStatAttributes(character);

        // A class stat without an attribute would be saved as a stat without a definition. This happens
        // when a running server applies a data update whose attribute isn't in its cached configuration yet.
        if (characterClass.StatAttributes.Any(a => a.Attribute is null))
        {
            this.Logger.LogWarning(
                "The character class '{CharacterClass}' has stat attributes without an attribute definition; they're not added to character '{Character}'. Restart the server after installing data updates.",
                characterClass,
                character.Name);
        }

        // The character class itself may define a stat attribute more than once (a data update which
        // added an attribute the class already had), so the missing ones are taken distinctly - otherwise
        // we would create the duplicates we just removed all over again.
        var missingStats = characterClass.StatAttributes
            .Where(a => a.Attribute is not null)
            .DistinctBy(a => a.Attribute)
            .Where(a => character.Attributes.All(c => c.Definition != a.Attribute));

        var attributes = missingStats.Select(a => this.PersistenceContext.CreateNew<StatAttribute>(a.Attribute!, a.BaseValue)).ToList();
        attributes.ForEach(character.Attributes.Add);
    }

    /// <summary>
    /// Removes stat attributes without a definition. They have no meaning, and an attribute system
    /// can't hold them, so the character would be unable to enter the game at all.
    /// </summary>
    /// <param name="character">The character.</param>
    private void RemoveStatAttributesWithoutDefinition(Character character)
    {
        var invalid = character.Attributes.Where(a => a.Definition is null).ToList();
        if (invalid.Count == 0)
        {
            return;
        }

        invalid.ForEach(attribute => character.Attributes.Remove(attribute));
        this.Logger.LogWarning(
            "Removed {Count} stat attribute(s) without a definition of character '{Character}'.",
            invalid.Count,
            character.Name);
    }

    /// <summary>
    /// Removes stat attributes which are assigned to the character more than once, keeping the one with
    /// the highest value. An attribute system holds exactly one attribute per definition, so a duplicate
    /// would make the character unable to enter the game at all.
    /// </summary>
    /// <param name="character">The character.</param>
    private void RemoveDuplicateStatAttributes(Character character)
    {
        var duplicateGroups = character.Attributes
            .GroupBy(a => a.Definition)
            .Where(group => group.Count() > 1)
            .ToList();

        foreach (var duplicates in duplicateGroups)
        {
            // The highest value is kept, so a character never loses points that were invested into a stat.
            var obsolete = duplicates.OrderByDescending(a => a.Value).Skip(1).ToList();
            obsolete.ForEach(attribute => character.Attributes.Remove(attribute));

            this.Logger.LogWarning(
                "Removed {Count} duplicate stat attribute(s) '{Attribute}' of character '{Character}'.",
                obsolete.Count,
                duplicates.Key,
                character.Name);
        }
    }

    private async ValueTask OnPlayerEnteredWorldAsync()
    {
        if (this.SelectedCharacter is not { } selectedCharacter)
        {
            throw new InvalidOperationException($"The player has no selected character.");
        }

        if (selectedCharacter.CharacterClass is null)
        {
            throw new InvalidOperationException($"The character '{selectedCharacter}' has no assigned character class.");
        }

        // For characters which got created on the database, it's possible that they're
        // missing the inventory. In this case, we create it here and initialize it with
        // default items, like for a newly created character.
        if (selectedCharacter!.Inventory is null)
        {
            selectedCharacter.Inventory = this.PersistenceContext.CreateNew<ItemStorage>();
            this.GameContext.PlugInManager.GetPlugInPoint<ICharacterCreatedPlugIn>()?.CharacterCreated(this.Account!, selectedCharacter, this.PersistenceContext, this.GameContext.Configuration, this.Logger);
        }

        selectedCharacter.CurrentMap ??= selectedCharacter.CharacterClass?.HomeMap;
        this.MoveOutOfInactiveMap(selectedCharacter);
        if (!await this.GameContext.MiniGames.TryRejoinAsync(this).ConfigureAwait(false))
        {
            this.MoveOutOfMiniGameMap(selectedCharacter);
        }

        this.AddMissingStatAttributes();

        // The previous character of this connection may still hold its attribute system.
        this.ReleaseAttributeSystem();
        this.Attributes = new ItemAwareAttributeSystem(this.Account!, selectedCharacter, this.GameContext.Configuration);
        this._accountAttributeGrantPowerUps.Apply(this.Account!, this.Attributes);
        this.Attributes[Stats.NearbyPartyMemberCount] = 0;
        this.Attributes[Stats.IsResting] = 0;
        this.LogInvalidInventoryItems();

        this._storages.CreateForCharacter(selectedCharacter);
        await StorageOverflowHandler.HandleCharacterStorageOverflowAsync(this, this.Inventory!, this.ShopStorage!).ConfigureAwait(false);

        // Time-limited items which ended while the character was offline, before the client gets the inventory. It comes after
        // the items without a place got one, so that none of them is missed or placed again after it was removed.
        var expiredItems = await this._persistence.RunExclusiveAsync(() => ItemExpiration.RemoveExpiredItemsAsync(this, DateTime.UtcNow, false)).ConfigureAwait(false);
        this.ReleaseSkillList();
        var (unlearnableSkills, refundedPoints) = await UnlearnableMasterSkills.RefundAsync(selectedCharacter, this.PersistenceContext).ConfigureAwait(false);
        if (refundedPoints > 0 || unlearnableSkills.Count > 0)
        {
            this.Logger.LogInformation("Master skills {Skills} of character {Character} are not in the master tree of its class; {Points} master points given back.", string.Join(",", unlearnableSkills), selectedCharacter.Name, refundedPoints);
        }

        this.SkillList = new SkillList(this);
        this.SetReclaimableAttributesBeforeEnterGame();
        if (this.DetermineComboDefinition() is { } comboDefinition)
        {
            this._comboStateLazy = new Lazy<ComboStateMachine>(() => ComboStateMachine.Create(comboDefinition));
        }

        await this.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(p => p.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.UpdateSkillListAsync()).ConfigureAwait(false);
        await this.SendSkillRequirementsAsync().ConfigureAwait(false);
        var activeCooldowns = PlayerActions.Skills.RealmSkillCooldowns.GetActiveCooldowns(this, DateTime.UtcNow, PlayerActions.Skills.CooldownSkillPlugInBase.UtcNow());
        await this.InvokeViewPlugInAsync<ISyncSkillCooldownsPlugIn>(p => p.SyncSkillCooldownsAsync(activeCooldowns)).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<IApplyKeyConfigurationPlugIn>(p => p.ApplyKeyConfigurationAsync()).ConfigureAwait(false);
        await this.InvokeViewPlugInAsync<IQuestStateResponsePlugIn>(p => p.ShowQuestStateAsync(null)).ConfigureAwait(false); // Legacy quest system
        await this.InvokeViewPlugInAsync<ICurrentlyActiveQuestsPlugIn>(p => p.ShowActiveQuestsAsync()).ConfigureAwait(false); // New quest system

        this.Attributes.AttributeValueChanged += this.OnAttributeValueChanged;
        this.Attributes.GetOrCreateAttribute(Stats.TransformationSkin).ValueChanged += this.OnTransformationSkinChanged;

        var ammoAttribute = this.Attributes.GetOrCreateAttribute(Stats.AmmunitionAmount);
        this.Attributes[Stats.AmmunitionAmount] = (float)(this.Inventory?.EquippedAmmunitionItem?.Durability ?? 0);
        ammoAttribute.ValueChanged += this.OnAmmunitionAmountChanged;

        if (this.Attributes[Stats.MaximumShield] > 0)
        {
            this.Attributes.GetComposableAttribute(Stats.ShieldRecoveryHiatus)?.AddElement(new SimpleElement(0, AggregateType.AddRaw));
            this.LastShieldRecoveryHiatusAccrual = DateTime.UtcNow;
        }

        await this.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await ItemExpiration.ShowExpiredMessagesAsync(this, expiredItems).ConfigureAwait(false);
        await this.LimitHeroStateRemainingTimeAsync().ConfigureAwait(false);
        this._lastRegenerate = DateTime.UtcNow;
        this._heroStateSecondsRemainder = 0;

        await this.InvokeViewPlugInAsync<IUpdateRotationPlugIn>(p => p.UpdateRotationAsync()).ConfigureAwait(false);
        await this.ResetPetBehaviorAsync().ConfigureAwait(false);

        var muHelperBlob = selectedCharacter.MuHelperConfiguration is { } existingMuHelperConfiguration
            ? existingMuHelperConfiguration
            : this.GameContext.FeaturePlugIns.GetPlugIn<global::HNMO.GameLogic.MuHelper.MuHelperFeaturePlugIn>() is not null
                ? global::HNMO.GameLogic.MuHelper.MuHelperFeaturePolicy.BuildNewCharacterBlob(this)
                : null;
        if (muHelperBlob is not null)
        {
            await this.InvokeViewPlugInAsync<IMuHelperConfigurationUpdatePlugIn>(p => p.UpdateMuHelperConfigurationAsync(muHelperBlob)).ConfigureAwait(false);
        }

        // Add GM mark (mu logo above character's head).
        if (selectedCharacter.CharacterStatus == CharacterStatus.GameMaster)
        {
            await this.MagicEffectList.AddEffectAsync(new MagicEffect(
            TimeSpan.FromMilliseconds((double)int.MaxValue),
            GMEffect)).ConfigureAwait(false);
        }

        // Give back the timed effects of consumed items (elixirs, seals, scrolls) with the rest of their time.
        // Under the persistence lock, so that a save which runs at the same time doesn't write the effects while they
        // are given back.
        await this._persistence.RunExclusiveAsync(async () =>
        {
            await TimedEffectPersistence.RestoreAsync(this, selectedCharacter, DateTime.UtcNow).ConfigureAwait(false);
            this._timedEffectsLoadedFor = selectedCharacter;
        }).ConfigureAwait(false);

        // Settle any pending/uncertain coin personal-store sales before restoring the store.
        await PlayerShopCurrencies.PlayerStorePendingSaleReconciler.ReconcileForPlayerAsync(this).ConfigureAwait(false);

        // Restore previously opened Store.
        var openStoreAction = new PlayerActions.PlayerStore.OpenStoreAction();
        await openStoreAction.RestoreAfterEnterWorldAsync(this, this.IsPlayerStoreOpeningAfterEnterSupported).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnTransformationSkinChanged(object? sender, EventArgs args)
    {
        try
        {
            await this.ForEachWorldObserverAsync<INewPlayersInScopePlugIn>(p => p.NewPlayersInScopeAsync(this.GetAsEnumerable()), true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, nameof(this.OnTransformationSkinChanged));
        }
    }

    /// <summary>
    /// Determines whether a plugin prevents the attacking player, or the owner of the attacking pet, from damaging this player.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <returns><c>true</c>, if the attack is prevented; otherwise, <c>false</c>.</returns>
    /// <summary>
    /// Burns a part of this player's shield (SD), as the Season 9 Shield-Burn skill does: the health stays as it is.
    /// The same rules as for a hit decide whether the attacker may do it (safe zones, attack restriction plug-ins, PvP).
    /// </summary>
    /// <param name="attacker">The attacking player.</param>
    /// <param name="percent">The part of the current shield which burns, in percent.</param>
    /// <returns>The burned shield, or 0 when nothing burned.</returns>
    internal async ValueTask<int> BurnShieldAsync(Player attacker, int percent)
    {
        if (attacker == this || this.Attributes is not { } attributes || !this.MayBeHitBy(attacker))
        {
            return 0;
        }

        var shield = attributes.Update(
            Stats.CurrentShield,
            value => value - PlugIns.SeasonNineSystems.SeasonNineSystemsEngine.CalculateShieldBurnReduction((int)value, percent));
        var burned = (int)MathF.Round(shield.Previous - shield.Current);
        if (burned <= 0)
        {
            return 0;
        }

        var hitInfo = new HitInfo(0, (uint)burned, DamageAttributes.Undefined);
        await this.ShowHitToBothAsync(attacker, hitInfo).ConfigureAwait(false);
        return burned;
    }

    /// <summary>
    /// Shows a hit to this player and to those who watch over the shoulder of this player.
    /// </summary>
    /// <param name="target">The target which was hit.</param>
    /// <param name="hitInfo">The hit.</param>
    internal async ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo)
    {
        this.AttackAnswered?.Invoke(target.Id, hitInfo.TotalDamage > 0);

        await this.InvokeViewPlugInAsync<IShowHitPlugIn>(p => p.ShowHitAsync(target, hitInfo)).ConfigureAwait(false);
        foreach (var (watcher, _) in this.HitWatchers)
        {
            await watcher.InvokeViewPlugInAsync<IShowHitPlugIn>(p => p.ShowHitAsync(target, hitInfo)).ConfigureAwait(false);
        }
    }

    private async ValueTask ShowHitToBothAsync(IAttacker attacker, HitInfo hitInfo)
    {
        await this.ShowHitAsync(this, hitInfo).ConfigureAwait(false);
        if (attacker is Player attackingPlayer)
        {
            await attackingPlayer.ShowHitAsync(this, hitInfo).ConfigureAwait(false);
        }
        else if (attacker is IWorldObserver observer)
        {
            await observer.InvokeViewPlugInAsync<IShowHitPlugIn>(p => p.ShowHitAsync(this, hitInfo)).ConfigureAwait(false);
        }
        else
        {
            // A monster doesn't look at anything.
        }
    }

    /// <summary>Determines whether the attacker may hit this player at all (safe zones, restriction plug-ins, PvP).</summary>
    /// <param name="attacker">The attacker.</param>
    /// <returns><c>true</c> when a hit may land.</returns>
    internal bool MayBeHitBy(IAttacker attacker)
    {
        if (!this.IsAlive || this.IsAttackBlockedBySafezone(attacker) || this.IsAttackPreventedByPlugIns(attacker))
        {
            return false;
        }

        var attackingPlayer = attacker as Player ?? (attacker as IPlayerSurrogate)?.Owner ?? (attacker as Monster)?.SummonedBy;
        return attackingPlayer is null || this.MayBeFoughtBy(attackingPlayer);
    }

    /// <summary>
    /// Determines whether the server allows a fight with the other player.
    /// When the host turned PvP off, only the fights remain which are meant for it: duels, guild wars, the two sides of a
    /// castle siege, the battle ground of the soccer game, the events between players, and the Arena.
    /// </summary>
    /// <param name="other">The other player, who attacks with a weapon, a skill, a pet or a summoned monster.</param>
    /// <returns><c>true</c> when the fight is allowed.</returns>
    internal bool MayBeFoughtBy(Player other)
    {
        return other == this
            || this.GameContext.PvpEnabled
            || PlugIns.Arena.ArenaRules.Active
            || this.CurrentMap?.Definition.BattleZone is not null
            || (this.CurrentMiniGame is { AllowPlayerKilling: true } miniGame && other.CurrentMiniGame == miniGame)
            || (this.DuelRoom is { State: DuelState.DuelStarted } duel && duel.IsDuelist(this) && duel.IsDuelist(other))
            || this.IsAtGuildWarWith(other)
            || CastleSiege.CastleSiegeContextResolver.GetContext(this)?.AreOnOpposingSides(this, other) is true;
    }

    private bool IsAtGuildWarWith(Player other)
    {
        return this.GuildWarContext is { State: GuildWarState.Started } war
            && other.GuildWarContext is { State: GuildWarState.Started } otherWar
            && war.Score == otherWar.Score
            && war.Team != otherWar.Team;
    }

    private bool IsAttackPreventedByPlugIns(IAttacker attacker)
    {
        if ((attacker as Player ?? (attacker as IPlayerSurrogate)?.Owner) is not { } attackerPlayer
            || attackerPlayer == this
            || this.GameContext.PlugInManager.GetPlugInPoint<IPlayerAttackRestrictionPlugIn>() is not { } plugInPoint)
        {
            return false;
        }

        var eventArgs = new CancelEventArgs();
        plugInPoint.CheckAttack(attackerPlayer, this, eventArgs);
        return eventArgs.Cancel;
    }

    /// <summary>
    /// Sets the reclaimable attributes before a character enters the game.
    /// Current shield and mana are set to their maximum values.
    /// Current ability starts at the half of the maximum (as at the original server).
    /// The current health value was restored from the previous session and is not set to the maximum value - it's just limited by the maximum value.
    /// </summary>
    private void SetReclaimableAttributesBeforeEnterGame()
    {
        this.Attributes![Stats.CurrentShield] = this.Attributes[Stats.MaximumShield];
        this.Attributes[Stats.CurrentMana] = this.Attributes[Stats.MaximumMana];
        this.Attributes[Stats.CurrentAbility] = this.Attributes[Stats.MaximumAbility] / 2;
        this.Attributes[Stats.CurrentHealth] = Math.Min(this.Attributes[Stats.CurrentHealth], this.Attributes[Stats.MaximumHealth]);
        this.RestoreHealthIfNoneIsLeft();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnAttributeValueChanged(object? sender, IAttribute attribute)
    {
        try
        {
            _ = LimitCurrentAttribute(Stats.MaximumHealth, Stats.CurrentHealth)
                || LimitCurrentAttribute(Stats.MaximumMana, Stats.CurrentMana)
                || LimitCurrentAttribute(Stats.MaximumShield, Stats.CurrentShield)
                || LimitCurrentAttribute(Stats.MaximumAbility, Stats.CurrentAbility);

            await this.InvokeViewPlugInAsync<IUpdateStatsPlugIn>(p => p.UpdateStatsAsync(attribute.Definition, attribute.Value)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, $"{nameof(this.OnAttributeValueChanged)} failed for attribute {attribute.Definition}.");
        }

        bool LimitCurrentAttribute(AttributeDefinition maximumDefinition, AttributeDefinition currentDefinition)
        {
            if (attribute.Definition == maximumDefinition && attribute.Value < this.Attributes![currentDefinition])
            {
                this.Attributes.Update(currentDefinition, value => Math.Min(value, attribute.Value));
                return true;
            }

            return false;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnAmmunitionAmountChanged(object? sender, EventArgs args)
    {
        try
        {
            var value = Math.Max((byte)this.Attributes![Stats.AmmunitionAmount], (byte)0);
            if (this.Inventory?.EquippedAmmunitionItem is { } ammoItem
                && (int)ammoItem.Durability != value)
            {
                ammoItem.Durability = value;
                if (ammoItem.Durability == 0)
                {
                    await this.DestroyInventoryItemAsync(ammoItem).ConfigureAwait(false);
                }
                else
                {
                    await this.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(ammoItem, false)).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, nameof(this.OnAmmunitionAmountChanged));
        }
    }

    private async ValueTask DecreaseItemDurabilityAfterHitAsync(float damage, bool isPvpDamage, SkillEntry? skill, float petDamage)
    {
        if (!isPvpDamage)
        {
            var randomDefensiveItem = this.Inventory?.EquippedItems.Where(ItemExtensions.IsDefensiveItem).SelectRandom();
            if (randomDefensiveItem is { Durability: > 0.0 })
            {
                await this.DecreaseDefenseItemDurabilityAsync(randomDefensiveItem, damage).ConfigureAwait(false);
            }
        }

        if (skill?.Skill?.DamageType == DamageType.Fenrir)
        {
            var randomItem = this.Inventory?.EquippedItems.Where(i => i.ItemSlot <= InventoryConstants.BootsSlot).SelectRandom();
            if (randomItem is { Durability: > 0.0 })
            {
                await this.DecreaseItemDurabilityAsync(randomItem, randomItem.Durability * 0.5).ConfigureAwait(false);
            }
        }

        if (Rand.NextRandomBool(skill?.Attributes?[Stats.RagefulBlowMasteryDurabilityDecChance] ?? 0))
        {
            var randomArmorItem = this.Inventory?.EquippedItems.Where(ItemExtensions.IsArmorItem).SelectRandom();
            if (randomArmorItem is { Durability: > 0.0 })
            {
                await this.DecreaseItemDurabilityAsync(
                    randomArmorItem,
                    randomArmorItem.GetMaximumDurabilityOfOnePiece() * this.Attributes![Stats.DurabilityReductionFactor])
                .ConfigureAwait(false);
            }
        }

        if (this.Inventory?.GetItem(InventoryConstants.PetSlot) is { Durability: > 0.0 } pet)
        {
            await this.DecreasePetDurabilityAsync(pet, petDamage).ConfigureAwait(false);
        }
    }

    private async ValueTask DecreaseDefenseItemDurabilityAsync(Item targetItem, float damage)
    {
        if (targetItem.Durability == 0 || this.Attributes is not { } attributes)
        {
            return;
        }

        // Durability Reduction (1): as in the server suites, the master skill adds its value (12 to 90) to the damage which
        // takes one durability point.
        var extraDamagePerDurability = Math.Max(0, attributes[Stats.WeaponAndArmorDurationIncrease]);

        float itemDefense;
        int itemDefenseFactor;
        if (targetItem.IsShield())
        {
            itemDefense = attributes[Stats.DefenseShield];
            itemDefenseFactor = 5;
        }
        else
        {
            if (!attributes.ItemPowerUps.TryGetValue(targetItem, out var itemPowerUps))
            {
                return;
            }

            itemDefense = attributes.GetComposableAttribute(Stats.DefenseBase)?.Elements
                .Where(e => e.AggregateType == AggregateType.AddRaw && itemPowerUps.Contains(e))
                .Sum(e => e.Value) ?? 0;

            if (attributes[Stats.ArcheryMinDmg] > 0)
            {
                itemDefenseFactor = 2;
            }
            else if (attributes[Stats.TotalLeadership] > 0)
            {
                itemDefenseFactor = 6;
            }
            else if (attributes[Stats.SkillMultiplier] > 1 && attributes[Stats.WizardryAttackDamageIncrease] > 0)
            {
                itemDefenseFactor = 7; // MG classes
            }
            else
            {
                itemDefenseFactor = 3;
            }
        }

        if (itemDefense == 0)
        {
            return;
        }

        var damageToDefenseRatio = damage / (itemDefense * itemDefenseFactor);
        var decrement = damageToDefenseRatio / (this.GameContext.Configuration.DamagePerOneItemDurability + extraDamagePerDurability);
        await this.DecreaseItemDurabilityAsync(targetItem, decrement).ConfigureAwait(false);
    }

    private async ValueTask DecreasePetDurabilityAsync(Item pet, float damage)
    {
        if (pet.Durability == 0 || pet.Definition is null || this.Attributes is not { } attributes)
        {
            return;
        }

        float itemDurationIncrease;
        var identifier = new ItemIdentifier(pet.Definition.Number, pet.Definition.Group);
        if (identifier == ItemConstants.DarkHorse)
        {
            itemDurationIncrease = attributes[Stats.TrainablePetDurationIncrease];
        }
        else
        {
            itemDurationIncrease = attributes[Stats.PetDurationIncrease];
            if (itemDurationIncrease == 0 || identifier.Number >= ItemConstants.Demon.Number)
            {
                // Excludes cash shop pets: demon, spirit of guardian, rudolf, panda, unicorn, skeleton
                itemDurationIncrease = 1;
            }
        }

        double damageFactor = identifier switch
        {
            var item when item == ItemConstants.Angel
                       || item == ItemConstants.Rudolf => 3,
            var item when item == ItemConstants.Imp
                       || item == ItemConstants.DarkHorse
                       || item == ItemConstants.Fenrir => 2,
            var item when item == ItemConstants.Dinorant => 10,
            var item when item == ItemConstants.Demon => 1.5,
            _ => 1,
        };

        double decrement;
        double damagePerOnePetDurability = this.GameContext.Configuration.DamagePerOnePetDurability;
        if (identifier == ItemConstants.DarkHorse)
        {
            decrement = 1 + (damage * damageFactor / damagePerOnePetDurability);
            decrement /= 1500 + itemDurationIncrease;
        }
        else if (identifier == ItemConstants.Fenrir)
        {
            decrement = 1 + (damage * damageFactor / (damagePerOnePetDurability * itemDurationIncrease));
            decrement /= attributes[Stats.ArcheryMaxDmg] > 0 ? 160 : 200;
        }
        else
        {
            decrement = damage * damageFactor / (damagePerOnePetDurability * itemDurationIncrease);
        }

        await this.DecreaseItemDurabilityAsync(pet, decrement).ConfigureAwait(false);

        if (pet.Durability == 0.0)
        {
            if (identifier == ItemConstants.DarkHorse)
            {
                pet.PetExperience = pet.GetPetExperienceAfterLoss();
            }
            else
            {
                await this.DestroyInventoryItemAsync(pet).ConfigureAwait(false);
            }

            if ((identifier == ItemConstants.Dinorant || identifier == ItemConstants.DarkHorse || identifier == ItemConstants.Fenrir)
                && (this.CurrentMap?.Definition.MapRequirements.Any(req => req.Attribute == Stats.CanFly) ?? false)
                && attributes[Stats.CanFly] < 1)
            {
                if (this.Inventory?.GetItem(InventoryConstants.PetSlot) is null
                    && this.GameContext.Configuration.Items.FirstOrDefault(i =>
                        i.Group == ItemConstants.Dinorant.Group && i.Number == ItemConstants.Dinorant.Number) is { } dinorantDef
                    && this.Inventory?.FindItemsByDefinition(dinorantDef).FirstOrDefault() is { } dinorantItem)
                {
                    await this._moveAction.MoveItemAsync(this, dinorantItem.ItemSlot, Storages.Inventory, InventoryConstants.PetSlot, Storages.Inventory).ConfigureAwait(false);
                    if (this.Inventory.GetItem(InventoryConstants.PetSlot) == dinorantItem)
                    {
                        await this.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
                        await this.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.EquipmentHasChangedMessage)).ConfigureAwait(false);
                        return;
                    }
                }

                await this._movement.StopWalkingAsync().ConfigureAwait(false);
                await this.WarpToSafezoneAsync().ConfigureAwait(false);
            }
        }
    }

    private async ValueTask DecreaseWeaponDurabilityAfterHitAsync(float targetDefense, DamageType damageType)
    {
        var weapon = this.Inventory?.GetRandomWeapon(damageType);
        if (weapon is null || weapon.Durability == 0 || this.Attributes is not { } attributes)
        {
            return;
        }

        // Durability Reduction (1): as in the server suites, the master skill adds its value (12 to 90) to the hits which
        // take one durability point.
        var extraHitsPerDurability = Math.Max(0, attributes[Stats.WeaponAndArmorDurationIncrease]);

        bool isMagicWeapon = false;
        AttributeDefinition weaponAttribute;
        if (weapon.IsWizardryWeapon(out _) && !weapon.CanHaveSkill())
        {
            isMagicWeapon = true;
            weaponAttribute = Stats.StaffRise;
        }
        else if (weapon.IsBook(out _))
        {
            isMagicWeapon = true;
            weaponAttribute = Stats.BookRise;
        }
        else if (attributes[Stats.HasDoubleWield] > 0 && weapon.ItemSlot == InventoryConstants.RightHandSlot)
        {
            weaponAttribute = Stats.MinPhysBaseDmgByRightWeapon;
        }
        else
        {
            weaponAttribute = Stats.MinimumPhysBaseDmgByWeapon;
        }

        if (!attributes.ItemPowerUps.TryGetValue(weapon, out var itemPowerUps))
        {
            return;
        }

        var weaponAttributeValue = attributes.GetComposableAttribute(weaponAttribute)?.Elements
            .Where(e => e.AggregateType == AggregateType.AddRaw && itemPowerUps.Contains(e))
            .Sum(e => e.Value) ?? 0;

        int defenseFactor = 1;
        double weaponDamageFactor;
        double hitsPerOneItemDurability = this.GameContext.Configuration.HitsPerOneItemDurability;
        if (isMagicWeapon)
        {
            weaponDamageFactor = 1.33 * weaponAttributeValue;
            hitsPerOneItemDurability *= 1056f / 564;
        }
        else
        {
            defenseFactor = 2;
            weaponDamageFactor = 1.5 * weaponAttributeValue;

            if (attributes[Stats.ArcheryAttackMode] > 0)
            {
                hitsPerOneItemDurability *= 780f / 564;
            }
        }

        if (weaponDamageFactor == 0)
        {
            return;
        }

        var defenseToDamageRatio = targetDefense * defenseFactor / weaponDamageFactor;
        if (weapon.ItemOptions.FirstOrDefault(o => o.ItemOption?.PowerUpDefinition?.TargetAttribute == Stats.WeaponDurationIncrease) is { } opt
            && opt.ItemOption?.LevelDependentOptions.FirstOrDefault(o => o.Level == opt.Level)?.PowerUpDefinition is { } pu
            && pu.Boost?.ConstantValue is { } socketInc)
        {
            defenseToDamageRatio -= defenseToDamageRatio * socketInc.Value;
        }

        var decrement = defenseToDamageRatio / (hitsPerOneItemDurability + extraHitsPerDurability);
        await this.DecreaseItemDurabilityAsync(weapon, decrement).ConfigureAwait(false);
    }

    /// <summary>
    /// Cancels the trade of this player, if there is one.
    /// </summary>
    /// <returns>A task.</returns>
    internal async ValueTask CloseTradeIfNeededAsync()
    {
        if (this.PlayerState.CurrentState == GameLogic.PlayerState.TradeButtonPressed
            || this.PlayerState.CurrentState == GameLogic.PlayerState.TradeOpened
            || this.PlayerState.CurrentState == GameLogic.PlayerState.TradeRequested)
        {
            var cancelAction = new TradeCancelAction();
            await cancelAction.CancelTradeAsync(this).ConfigureAwait(false);
        }
        else if (this.TradeSession is { } session)
        {
            session.TryClose();
            if (ReferenceEquals(this.TradeSession, session))
            {
                this.TradeSession = null;
                this.TradingPartner = null;
            }
        }
    }

    private ValueTask CallStateChangedPlugInsAsync(StateMachine.StateChangedEventArgs args)
        => this.GameContext.PlugInManager.GetPlugInPoint<IPlayerStateChangedPlugIn>()?.PlayerStateChangedAsync(this, args.PreviousState, args.CurrentStateState) ?? ValueTask.CompletedTask;

    private sealed record MonsterHit(Monster Monster, DateTime AtUtc);

    private sealed record FatalHit(IAttacker? Attacker, DeathInformation DeathInformation);
}
