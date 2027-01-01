// <copyright file="GameContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CharacterCreated;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>A running game: its maps, its players, and what happens again and again.</summary>
/// <remarks>
/// Unconfirmed: nothing happens again and again before the first <see cref="ResumePeriodicTasks"/>; a map which is switched off isn't there; a login name counts exactly as it's written.
/// </remarks>
public class GameContext : IGameContext, IAsyncDisposable
{
    /// <summary>The time between two calls of the periodic tasks.</summary>
    public static readonly TimeSpan TaskInterval = TimeSpan.FromSeconds(1);

    /// <summary>The name of the meter for numbers about the running game.</summary>
    internal const string MeterName = "HNMO.GameLogic.GameContext";

    private const int DefaultRecoveryInterval = 3000;

    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);
    private static readonly Meter Meter = new(MeterName);
    private static readonly UpDownCounter<int> PlayerCounter = Meter.CreateUpDownCounter<int>("PlayerCount");
    private static readonly UpDownCounter<int> MapCounter = Meter.CreateUpDownCounter<int>("MapCount");

    private readonly Lock _lock = new();
    private readonly Dictionary<(short Number, int Discriminator), TaskCompletionSource<GameMap?>> _maps = [];
    private readonly HashSet<Player> _players = [];
    private readonly ConditionalWeakTable<StateMachine, StrongBox<int>> _waitingFlags = [];
    private readonly ILogger _logger;
    private readonly PeriodicWork _tasks;
    private readonly PeriodicWork _recovery;
    private readonly PeriodicWork _eachSecond;
    private readonly PeriodicWork _marketRecovery;
    private readonly PeriodicWork _guildWarRetry;
    private readonly PeriodicWork _sharedBanCheck;
    private readonly PeriodicWork _duplicateItemScan;
    private readonly PeriodicWork _auctionSettlement;
    private readonly PeriodicWork _activityLog;
    private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AsyncLocal<MapInMaking?> _mapInMaking = new();
    private int _waitingForLoginCount;
    private int _duplicateScanStarted;
    private IMapInitializer? _mapInitializer;
    private IMiniGameManager? _miniGames;
    private ExperienceAward? _leveling;
    private DropCatalog? _dropCatalog;
    private RunningHappyHour? _happyHour;
    private volatile bool _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="GameContext"/> class.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="persistenceContextProvider">The access to the stored data.</param>
    /// <param name="plugInManager">The plug-ins.</param>
    /// <param name="loggerFactory">The factory of the loggers.</param>
    /// <param name="realm">The realm, whose rules can differ.</param>
    /// <param name="clock">The clock; by default the one of the system.</param>
    public GameContext(
        GameConfiguration configuration,
        IPersistenceContextProvider persistenceContextProvider,
        PlugInManager plugInManager,
        ILoggerFactory loggerFactory,
        RealmKind realm = RealmKind.SeasonSix,
        IClock? clock = null)
    {
        this.Configuration = configuration;
        this.PersistenceContextProvider = persistenceContextProvider;
        this.PlugInManager = plugInManager;
        this.LoggerFactory = loggerFactory;
        this.Realm = realm;
        this.Clock = clock ?? SystemClock.Instance;
        this._logger = loggerFactory.CreateLogger<GameContext>();
        this.ItemStatSettings = new ResolvedItemStatProfile(configuration);
        this.ItemPrices = new(new ItemPriceCalculator(new ItemPriceFormulas()), this.ItemStatSettings, loggerFactory.CreateLogger<ItemPrices>());
        this.ItemPowerUpFactory = new ItemPowerUpFactory(configuration, this.ItemStatSettings);
        this.OutlawRules = GameLogic.OutlawRules.For(realm);
        this.SelfDefense = new(this.Clock);
        this.PartyManager = new PartyManager(configuration);
        this.DuelRoomManager = new(configuration);
        this.FeaturePlugIns = new(plugInManager);
        this.DropRates = new CurrentDropRates(this);
        this.RateTuning = new CurrentRateTuning(this);
        this.ChatRules = new CurrentChatRules(this);
        this.CharacterRules = new CurrentCharacterRules(this);
        this.GuildRules = new CurrentGuildRules(this);
        this.ResetRules = new CurrentResetRules(this);
        this.DuelRules = new CurrentDuelRules(this);
        this.ClearMasterRules = GameLogic.ClearMasterRules.Instance;
        this.EventRules = HnmoEventRules.Instance;
        this.ActivityLog = new(clock: this.Clock, logger: loggerFactory.CreateLogger<ActivityLog.ActivityLogService>());
        this.ActivityLogAdmin = new(this.ActivityLog, this.Clock, logger: loggerFactory.CreateLogger<ActivityLog.ActivityLogAdminService>());
        this.CustomModules = new(realm, clock: this.Clock);
        this._tasks = new(this.Clock, this._logger, () => TaskInterval, () => this.PlugInManager.GetPlugInPoint<IPeriodicTaskPlugIn>()?.ExecuteTaskAsync(this) ?? default);
        this._recovery = new(this.Clock, this._logger, this.GetRecoveryInterval, this.RecoverAsync);
        this._eachSecond = new(this.Clock, this._logger, () => TaskInterval, this.PartyManager.UpdateAsync);
        this._marketRecovery = new(this.Clock, this._logger, () => PlugIns.ItemMarket.MarketPlugIn.PendingPurchaseRecheckInterval, this.RunMarketMaintenanceAsync);
        this._guildWarRetry = new(this.Clock, this._logger, this.GetGuildWarVictoryRetryInterval, this.FlushPendingGuildWarVictoriesAsync);
        this._sharedBanCheck = new(this.Clock, this._logger, () => GameLogic.AccountBlocks.SharedAccountBanCheckInterval, () => this.AccountBlocks.CheckSharedAccountBansAsync(this.Clock.UtcNow));
        this._duplicateItemScan = new(this.Clock, this._logger, this.GetNextDuplicateScanDelay, this.RunDuplicateItemScanAsync);
        this._auctionSettlement = new(this.Clock, this._logger, () => PlugIns.ItemAuction.ItemAuctionService.SettlementInterval, this.RunAuctionSettlementAsync);
        this._activityLog = new(this.Clock, this._logger, () => TimeSpan.FromSeconds(5), this.RunActivityLogTickAsync);
        this.WarnAboutMissingKinds();
    }

    /// <summary>Is raised after somebody logged in, or after somebody who was logged in has left.</summary>
    public event EventHandler? LoggedInPlayerCountChanged;

    /// <inheritdoc />
    public GameConfiguration Configuration { get; }

    /// <inheritdoc />
    public IPersistenceContextProvider PersistenceContextProvider { get; }

    /// <inheritdoc />
    public IItemPowerUpFactory ItemPowerUpFactory { get; }

    /// <inheritdoc />
    public PlugInManager PlugInManager { get; }

    /// <summary>Gets the features which can be switched on and off.</summary>
    public FeaturePlugInContainer FeaturePlugIns { get; }

    /// <summary>Gets the activity log service for this game context.</summary>
    public ActivityLog.ActivityLogService ActivityLog { get; }

    /// <summary>Gets the administrator-only activity log facade for this game context.</summary>
    public ActivityLog.ActivityLogAdminService ActivityLogAdmin { get; }

    /// <summary>Gets or sets the optional signed custom cosmetic and PvM module bundle manager (all five modules off by default).</summary>
    public CustomModules.CustomModuleBundleManager CustomModules { get; set; }

    /// <inheritdoc />
    public ILoggerFactory LoggerFactory { get; }

    /// <inheritdoc />
    public IClock Clock { get; }

    /// <inheritdoc />
    public RealmKind Realm { get; }

    /// <summary>Gets what everybody gets more at this moment.</summary>
    /// <remarks>It ends by itself, also if its plug-in is switched off in between.</remarks>
    public HappyHourRates HappyHour => Volatile.Read(ref this._happyHour) is { } running && this.Clock.UtcNow < running.EndUtc ? running.Rates : HappyHourRates.None;

    /// <summary>Gets the rate of normal experience.</summary>
    public virtual float ExperienceRate => this.Configuration.ExperienceRate * this.HappyHour.Experience;

    /// <summary>Gets the rate of master experience.</summary>
    public virtual float MasterExperienceRate => this.Configuration.MasterExperienceRate * this.HappyHour.Experience;

    /// <inheritdoc />
    public ServerExperienceRates ExperienceRates => new(this.ExperienceRate, this.MasterExperienceRate);

    /// <inheritdoc />
    /// <remarks>It follows the level limits of the configuration.</remarks>
    public ExperienceAward Leveling
    {
        get
        {
            var configuration = this.Configuration;
            var effectiveMax = PlugIns.CatchupLevelCapPlugIn.GetEffectiveMaxLevel(this) ?? this.EffectiveMaximumLevel;
            var maximum = effectiveMax is { } level && level < configuration.MaximumLevel ? level : (int?)null;
            var rules = new LevelingRules(
                configuration.MaximumLevel,
                configuration.MaximumMasterLevel,
                configuration.MinimumMonsterLevelForMasterExperience,
                maximum,
                configuration.PreventExperienceOverflow);
            var leveling = Volatile.Read(ref this._leveling);
            if (leveling?.Rules != rules)
            {
                leveling = new(rules);
                Volatile.Write(ref this._leveling, leveling);
            }

            return leveling;
        }
    }

    /// <inheritdoc />
    public IOutlawRules OutlawRules { get; }

    /// <inheritdoc />
    public DropCatalog DropCatalog
    {
        get
        {
            if (Volatile.Read(ref this._dropCatalog) is { } catalog)
            {
                return catalog;
            }

            var created = new DropCatalog(this.Configuration);
            return Interlocked.CompareExchange(ref this._dropCatalog, created, null) ?? created;
        }
    }

    /// <inheritdoc />
    public IDropRateSource DropRates { get; init; }

    /// <inheritdoc />
    public IKillMoney KillMoney { get; init; } = GameLogic.KillMoney.Instance;

    /// <inheritdoc />
    public IMoneyDistribution MoneyDistribution { get; init; } = GameLogic.MoneyDistribution.Instance;

    /// <inheritdoc />
    public IQuestItemMatcher QuestItemMatcher { get; init; } = GameLogic.QuestItemMatcher.Instance;

    /// <inheritdoc />
    public SelfDefenseRegister<Player> SelfDefense { get; }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the health of the members is looked at once per second.</remarks>
    public IPartyManager PartyManager { get; }

    /// <inheritdoc />
    public DuelRoomManager DuelRoomManager { get; }

    /// <inheritdoc />
    public ITradeSaver TradeSaver { get; init; } = new TradeSaver();

    /// <inheritdoc />
    public IPlayerRestrictions Restrictions { get; init; } = PlayerRestrictions.Instance;

    /// <summary>Gets or sets the optional GM permission and gift-command gate.</summary>
    public Administration.GmGiftCommandGate? GmGiftGate { get; set; }

    /// <inheritdoc />
    public IItemStatSettings ItemStatSettings { get; }

    /// <inheritdoc />
    public ItemPrices ItemPrices { get; }

    /// <inheritdoc />
    public ICastleSiegeTaxProvider CastleSiegeTaxes { get; init; } = new CastleSiegeTaxProvider();

    /// <inheritdoc />
    public IRateTuning RateTuning { get; init; } = GameLogic.RateTuning.Instance;

    /// <inheritdoc />
    public ICharacterRules CharacterRules { get; init; } = GameLogic.CharacterRules.Instance;

    /// <inheritdoc />
    public IWarpRules WarpRules { get; init; } = GameLogic.WarpRules.Instance;

    /// <inheritdoc />
    public ILoginRules LoginRules { get; init; } = GameLogic.LoginRules.Instance;

    /// <inheritdoc />
    public IBossRules BossRules { get; init; } = GameLogic.BossRules.Instance;

    /// <inheritdoc />
    public IBossContributionTracker? BossContributionTracker { get; init; }

    /// <summary>Gets the runtime rate store scoped to this game context / sub-server.</summary>
    public GameServerRateStore RateStore { get; } = new();

    /// <inheritdoc />
    public ISkillCooldownGuard? SkillCooldownGuard { get; init; }

    /// <inheritdoc />
    public ICapabilityLeaseVerifier? CapabilityLeaseVerifier { get; init; }

    /// <inheritdoc />
    public IResetRules ResetRules { get; init; } = GameLogic.ResetRules.Instance;

    /// <inheritdoc />
    public IDiscordSettings DiscordSettings { get; init; } = GameLogic.DiscordSettings.Instance;

    /// <inheritdoc />
    public OfflinePlayerManager OfflinePlayerManager { get; } = new();

    /// <inheritdoc />
    public ILicensedPlaces LicensedPlaces { get; init; } = GameLogic.LicensedPlaces.Instance;

    /// <inheritdoc />
    public IHubFeatureGate? HubFeatureGate { get; init; }

    /// <inheritdoc />
    public IAccountBlocks AccountBlocks { get; init; } = GameLogic.AccountBlocks.Instance;

    /// <inheritdoc />
    public ISharedCoins SharedCoins { get; init; } = Seasons.SharedCoins.Instance;

    /// <inheritdoc />
    public ISkillRules SkillRules { get; init; } = GameLogic.SkillRules.Instance;

    /// <inheritdoc />
    public IGuildRules GuildRules { get; init; } = GameLogic.GuildRules.Instance;

    /// <inheritdoc />
    public IQuestRules QuestRules { get; init; } = GameLogic.QuestRules.Instance;

    /// <inheritdoc />
    public IMiniGameRules MiniGameRules { get; init; } = GameLogic.MiniGameRules.Instance;

    /// <summary>Gets the random source of the mini games; by default the static one.</summary>
    public IRandomizer? MiniGameRandomizer { get; init; }

    /// <inheritdoc />
    public IMiniGameManager MiniGames
    {
        get => LazyInitializer.EnsureInitialized(ref this._miniGames, () => new MiniGameManager(this, this.MiniGameRandomizer));
        init => this._miniGames = value;
    }

    /// <inheritdoc />
    public IChatRules ChatRules { get; init; } = GameLogic.ChatRules.Instance;

    /// <inheritdoc />
    public IDuelRules DuelRules { get; init; } = GameLogic.DuelRules.Instance;

    /// <summary>Gets the rules for clearing master skills.</summary>
    public IClearMasterRules ClearMasterRules { get; init; } = GameLogic.ClearMasterRules.Instance;

    /// <summary>Gets the hook for HNMO Season 9 and Arena events.</summary>
    public IHnmoEventRules EventRules { get; init; } = HnmoEventRules.Instance;

    /// <summary>Gets or sets the time zone of all timetables.</summary>
    public TimeZoneInfo ServerTimeZone { get; set; } = TimeZoneInfo.Local;

    /// <summary>Gets or sets the level at which normal experience stops, if it's below the highest one.</summary>
    public int? EffectiveMaximumLevel { get; set; }

    /// <summary>Gets what makes the maps.</summary>
    public IMapInitializer MapInitializer
    {
        get => LazyInitializer.EnsureInitialized(ref this._mapInitializer, () => new MapInitializer(this));
        init => this._mapInitializer = value;
    }

    /// <summary>Gets what tells about changes of the configuration; <c>null</c> if nothing does.</summary>
    public IConfigurationChangeMediator? ConfigurationChangeMediator { get; protected init; }

    /// <summary>Gets the maps which somebody has needed so far.</summary>
    public IReadOnlyList<GameMap> Maps
    {
        get
        {
            lock (this._lock)
            {
#pragma warning disable VSTHRD002, VSTHRD103 // They are completed.
                return [.. this._maps.Values.Where(x => x.Task.IsCompletedSuccessfully).Select(x => x.Task.Result).OfType<GameMap>()];
#pragma warning restore VSTHRD002, VSTHRD103
            }
        }
    }

    /// <summary>Gets the number of players.</summary>
    public int PlayerCount
    {
        get
        {
            lock (this._lock)
            {
                return this._players.Count;
            }
        }
    }

    /// <summary>Gets the number of players who are connected but not logged in yet.</summary>
    public int WaitingForLoginCount => Math.Max(0, Volatile.Read(ref this._waitingForLoginCount));

    /// <summary>Gets the number of players who are logged in.</summary>
    public int LoggedInPlayerCount => this.Players.Count(x => x.PlayerState.CurrentState.IsLoggedIn());

    /// <summary>Gets the number of players who are logged in and belong to a human.</summary>
    public int HumanLoggedInPlayerCount => this.Players.Count(x => x.PlayerState.CurrentState.IsLoggedIn() && x.Account?.IsBot is not true);

    /// <summary>Gets the number of players which the server list shows.</summary>
    /// <remarks>The settings of the bots can leave out the bots.</remarks>
    public int LoadIndicatorPlayerCount => BotFairnessRules.ShouldIncludeBotsInLoadIndicators(this) ? this.LoggedInPlayerCount : this.HumanLoggedInPlayerCount;

    /// <summary>Gets a value indicating whether the game ends or has ended.</summary>
    internal bool IsEnded => this._isDisposed;

    private IReadOnlyList<Player> Players
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._players];
            }
        }
    }

    /// <summary>Adds a player. It's removed when it leaves the game.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if it's in already, if it has left, or if the game has ended.</returns>
    public bool TryAddPlayer(Player player)
    {
        lock (this._lock)
        {
            if (this._isDisposed || !this._players.Add(player))
            {
                return false;
            }

            PlayerCounter.Add(1);
        }

        player.PlayerDisconnected += this.OnPlayerDisconnectedAsync;
        player.PlayerState.StateChanged += this.OnPlayerStateChanged;
        this.SetWaitingForLogin(player.PlayerState, player.PlayerState.CurrentState.IsWaitingForLogin());
        if (!player.IsDisconnected && !player.PlayerState.CurrentState.IsDisconnectedOrFinished())
        {
            return true;
        }

        this.Remove(player);
        return false;
    }

    /// <summary>Gets all players of this moment.</summary>
    /// <returns>The players.</returns>
    public ValueTask<IReadOnlyList<Player>> GetPlayersAsync() => ValueTask.FromResult(this.Players);

    /// <summary>Finds a player by the name of its character. Upper and lower case are the same.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The player; <c>null</c> if the character isn't in the game.</returns>
    public Player? GetPlayerByCharacterName(string name)
        => this.Players.FirstOrDefault(x => string.Equals(x.SelectedCharacter?.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Finds a player by the login name.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The player; <c>null</c> if nobody is logged in with it.</returns>
    public Player? GetPlayerByLoginName(string loginName)
        => this.Players.FirstOrDefault(x => string.Equals(x.Account?.LoginName, loginName, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    /// <remarks>
    /// Whoever needs a map for the first time waits until its monsters are there. If it can't be made, the next one tries again.
    /// A plug-in which hears of these monsters and asks for the same map gets it before it's ready.
    /// </remarks>
    public async ValueTask<GameMap?> GetMapAsync(GameMapDefinition definition)
    {
        if (!this.HasMap(definition))
        {
            return null;
        }

        var key = (definition.Number, definition.Discriminator);
        TaskCompletionSource<GameMap?>? source;
        var isFirst = false;
        lock (this._lock)
        {
            if (this._isDisposed)
            {
                return null;
            }

            if (!this._maps.TryGetValue(key, out source))
            {
                source = new(TaskCreationOptions.RunContinuationsAsynchronously);
                this._maps.Add(key, source);
                isFirst = true;
            }
        }

        for (var making = this._mapInMaking.Value; making is not null; making = making.Outer)
        {
            if (making.Source == source && !source.Task.IsCompleted)
            {
                return making.Map;
            }
        }

        if (isFirst)
        {
            await this.MakeMapAsync(definition, key, source).ConfigureAwait(false);
        }

#pragma warning disable VSTHRD003 // Whoever makes the map doesn't need the thread of the others.
        return await source.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
    }

    /// <inheritdoc />
    /// <remarks>While the game ends, no map is made with its monsters any more. An empty one is enough for this.</remarks>
    public async ValueTask<GameMap?> GetMapForPlaceAsync(GameMapDefinition definition)
        => await this.GetMapAsync(definition).ConfigureAwait(false) is { } map ? map
            : !this._isDisposed || !this.HasMap(definition) ? null
            : this.Maps.FirstOrDefault(x => x.Definition == definition) ?? this.MapInitializer.CreateMap(definition);

    /// <summary>Uses the changed configuration for what monsters drop from now on.</summary>
    public void RefreshDrops() => Volatile.Write(ref this._dropCatalog, null);

    /// <summary>Stops everything which happens again and again. What has begun already isn't interrupted.</summary>
    public void StopPeriodicTasks()
    {
        lock (this._lock)
        {
            this._tasks.Stop();
            this._recovery.Stop();
            this._eachSecond.Stop();
            this._marketRecovery.Stop();
            this._guildWarRetry.Stop();
            this._sharedBanCheck.Stop();
            this._duplicateItemScan.Stop();
            this._auctionSettlement.Stop();
            this._activityLog.Stop();
        }
    }

    /// <summary>Lets it happen again. Nothing happens if it does already, or if the game has ended.</summary>
    public void ResumePeriodicTasks()
    {
        lock (this._lock)
        {
            if (!this._isDisposed)
            {
                this._tasks.Start();
                this._recovery.Start();
                this._eachSecond.Start();
                this._marketRecovery.Start();
                this._guildWarRetry.Start();
                this._sharedBanCheck.Start();
                this._duplicateItemScan.Start();
                this._auctionSettlement.Start();
                this._activityLog.Start();
            }
        }
    }

    /// <summary>Ends the game: all players leave and are saved, and all monsters end.</summary>
    /// <returns>A task which ends after all that, also for a second caller.</returns>
    /// <remarks>
    /// It waits for every save. For a periodic task and for a map which is just made it only waits a while, because they can hang, or can
    /// be the caller.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        bool isFirst;
        lock (this._lock)
        {
            isFirst = !this._isDisposed;
            if (isFirst)
            {
                this._isDisposed = true;
                this._tasks.Stop();
                this._recovery.Stop();
                this._eachSecond.Stop();
                this._marketRecovery.Stop();
                this._guildWarRetry.Stop();
                this._sharedBanCheck.Stop();
                this._duplicateItemScan.Stop();
                this._auctionSettlement.Stop();
                this._activityLog.Stop();
            }
        }

        if (!isFirst)
        {
            await this.WaitForAsync(this._end.Task).ConfigureAwait(false);
            return;
        }

        try
        {
            await Task.WhenAll(this.Players.Select(this.DisconnectAsync)).ConfigureAwait(false);
            if (this.MiniGames is IAsyncDisposable miniGames)
            {
                await this.WaitForAsync(miniGames.DisposeAsync().AsTask()).ConfigureAwait(false);
            }

            await this.WaitForAsync(Task.WhenAll(this._tasks.End, this._recovery.End, this._eachSecond.End, this._marketRecovery.End, this._guildWarRetry.End, this._sharedBanCheck.End, this._duplicateItemScan.End, this._auctionSettlement.End, this._activityLog.End)).ConfigureAwait(false);
            List<Task> maps;
            lock (this._lock)
            {
                maps = [.. this._maps.Values.Select(x => x.Task)];
            }

            await this.WaitForAsync(Task.WhenAll(maps)).ConfigureAwait(false);
            foreach (var map in this.Maps)
            {
                map.Clear();
                MapCounter.Add(-1);
            }
        }
        finally
        {
            this._end.SetResult();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Changes what everybody gets more.</summary>
    /// <param name="rates">The rates.</param>
    /// <param name="endUtc">When they end.</param>
    internal void StartHappyHour(HappyHourRates rates, DateTime endUtc) => Volatile.Write(ref this._happyHour, new(rates, endUtc));

    /// <summary>Is called after a player came into the world with a character.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character.</param>
    /// <returns>The task.</returns>
    protected internal virtual ValueTask OnPlayerEnteredGameAsync(Player player, Character character) => default;

    /// <summary>Is called after a player left the world with a character, and after the save.</summary>
    /// <param name="player">The player. It doesn't know the character any more.</param>
    /// <param name="character">The character.</param>
    /// <param name="guildId">The number of its guild, or 0 without one.</param>
    /// <returns>The task.</returns>
    protected internal virtual ValueTask OnPlayerLeftGameAsync(Player player, Character character, uint guildId) => default;

    /// <summary>Determines whether this game has a map.</summary>
    /// <param name="definition">The stored map.</param>
    /// <returns><c>true</c> if it does.</returns>
    protected virtual bool HasMap(GameMapDefinition definition) => definition.IsActive;

    /// <summary>Gets the interval between periodic retries of pending guild war and battle soccer victories.</summary>
    /// <returns>The retry interval.</returns>
    protected virtual TimeSpan GetGuildWarVictoryRetryInterval() => GuildWar.GuildWarPendingVictoryStore.DefaultRetryInterval;

    /// <summary>Retries any pending guild war or battle soccer victories awaiting durable guild score confirmation.</summary>
    /// <returns>The task.</returns>
    protected virtual ValueTask FlushPendingGuildWarVictoriesAsync() => default;

    /// <summary>Gets the interval between periodic duplicate item scans (clamped to at least 5 minutes).</summary>
    /// <returns>The scan interval.</returns>
    protected virtual TimeSpan GetDuplicateItemScanInterval()
        => AntiDupe.DuplicateItemDetector.ForContext(this)?.Options.EffectiveScanInterval
            ?? TimeSpan.FromMinutes(AntiDupe.DuplicateItemDetectorOptions.DefaultScanIntervalMinutes);

    /// <summary>Runs one periodic duplicate item scan when a detector is configured and enabled.</summary>
    /// <returns>The task.</returns>
    protected virtual async ValueTask RunDuplicateItemScanAsync()
    {
        if (AntiDupe.DuplicateItemDetector.ForContext(this) is { Options.Enabled: true } detector)
        {
            _ = await detector.ScanAsync(this).ConfigureAwait(false);
        }
    }

    /// <summary>Settles any ended item auctions when an auction service is bound to this context.</summary>
    /// <returns>The task.</returns>
    protected virtual ValueTask RunAuctionSettlementAsync()
    {
        if (PlugIns.ItemAuction.ItemAuctionService.ForContext(this) is { } auctions)
        {
            _ = auctions.SettleEndedAuctions(this.Clock.UtcNow, this._logger);
        }

        return default;
    }

    private TimeSpan GetNextDuplicateScanDelay()
    {
        if (Interlocked.Exchange(ref this._duplicateScanStarted, 1) == 0)
        {
            return AntiDupe.DuplicateItemDetector.ForContext(this)?.Options.EffectiveInitialDelay
                ?? TimeSpan.FromMinutes(AntiDupe.DuplicateItemDetectorOptions.DefaultInitialDelayMinutes);
        }

        return this.GetDuplicateItemScanInterval();
    }

    private async ValueTask WaitForAsync(Task task)
    {
        using var isDone = new CancellationTokenSource();
        var limit = this.Clock.Delay(EndLimit, isDone.Token);
#pragma warning disable VSTHRD003 // If it needs the caller, the limit ends it.
        if (await Task.WhenAny(task, limit).ConfigureAwait(false) == limit)
#pragma warning restore VSTHRD003
        {
            this._logger.LogError("The game ends although something still runs.");
        }

        await isDone.CancelAsync().ConfigureAwait(false);
    }

    private async ValueTask MakeMapAsync(GameMapDefinition definition, (short Number, int Discriminator) key, TaskCompletionSource<GameMap?> source)
    {
        GameMap? map = null;
        try
        {
            map = this.MapInitializer.CreateMap(definition);
            this._mapInMaking.Value = new(map, source, this._mapInMaking.Value);
            await this.MapInitializer.InitializeAsync(map).ConfigureAwait(false);
            lock (this._lock)
            {
                if (!this._isDisposed)
                {
                    source.SetResult(map);
                    MapCounter.Add(1);
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            lock (this._lock)
            {
                this._maps.Remove(key);
            }

            this._logger.LogError(exception, "Map {Number} can't be made.", definition.Number);
        }

        // Nobody gets this map, so nothing may go on there.
        if (map is not null)
        {
            map.Clear();
        }

        source.SetResult(null);
    }

    private void Remove(Player player)
    {
        player.PlayerDisconnected -= this.OnPlayerDisconnectedAsync;
        player.PlayerState.StateChanged -= this.OnPlayerStateChanged;
        this.SetWaitingForLogin(player.PlayerState, false);
        lock (this._lock)
        {
            if (this._players.Remove(player))
            {
                PlayerCounter.Add(-1);
            }
        }
    }

    private void SetWaitingForLogin(StateMachine stateMachine, bool isWaiting)
    {
        var flag = this._waitingFlags.GetValue(stateMachine, static _ => new(0));
        var next = isWaiting ? 1 : 0;
        var prev = Interlocked.Exchange(ref flag.Value, next);
        if (prev != next)
        {
            Interlocked.Add(ref this._waitingForLoginCount, next - prev);
        }
    }

    private ValueTask OnPlayerDisconnectedAsync(Player player)
    {
        this.Remove(player);
        return default;
    }

    private void OnPlayerStateChanged(object? sender, StateChangedEventArgs args)
    {
        if (sender is StateMachine stateMachine)
        {
            this.SetWaitingForLogin(stateMachine, args.Current.IsWaitingForLogin());
        }

        if (args.Previous.IsLoggedIn() == args.Current.IsLoggedIn())
        {
            return;
        }

        try
        {
            this.LoggedInPlayerCountChanged?.Invoke(this, EventArgs.Empty);
        }
#pragma warning disable CA1031 // The player must come in or leave anyway.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "The number of players couldn't be told.");
        }
    }

    private async Task DisconnectAsync(Player player)
    {
        try
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            await player.WaitForSaveAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._logger.LogError(exception, "A player couldn't leave the game.");
        }
    }

    private void WarnAboutMissingKinds()
    {
        foreach (var plugIn in this.PlugInManager.GetActivePlugInsOf<ICharacterCreatedPlugIn>())
        {
            if ((plugIn as IUsesConfiguredKind)?.GetMissingKind(this.Configuration) is { } missing)
            {
                this._logger.LogWarning("{PlugIn}: the configuration has no {Missing}, new characters don't get it.", plugIn.GetType().Name, missing);
            }
        }
    }

    private TimeSpan GetRecoveryInterval()
        => TimeSpan.FromMilliseconds(this.Configuration.RecoveryInterval > 0 ? this.Configuration.RecoveryInterval : DefaultRecoveryInterval);

    private async ValueTask RecoverAsync()
    {
        foreach (var player in this.Players)
        {
            try
            {
                await player.RegenerateAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                this._logger.LogError(exception, "A player couldn't recover.");
            }
        }
    }

    private async ValueTask RunMarketMaintenanceAsync()
    {
        try
        {
            if (PlugIns.ItemMarket.MarketPlugIn.Find(this) is { } market)
            {
                await market.RunMaintenanceAsync(this, this.Clock.UtcNow, this._logger).ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // Periodic maintenance loop must keep running after a transient failure.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "Market maintenance tick failed.");
        }

        try
        {
            if (PlugIns.JewelBank.JewelBankPlugIn.Find(this) is { } bank)
            {
                bank.RetryPendingFreezes(this._logger);
            }
        }
#pragma warning disable CA1031 // Periodic maintenance loop must keep running after a transient failure.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "Jewel Bank pending freeze retry failed.");
        }
    }

    private ValueTask RunActivityLogTickAsync()
    {
        this.ActivityLog.Tick(this.Clock.UtcNow);
        return default;
    }

    private sealed record MapInMaking(GameMap Map, TaskCompletionSource<GameMap?> Source, MapInMaking? Outer);

    private sealed record RunningHappyHour(HappyHourRates Rates, DateTime EndUtc);

    private sealed class CurrentDropRates(GameContext context) : IDropRateSource
    {
        public DropRates GetRates(GameMap map)
        {
            var happyHour = context.HappyHour;
            var rates = happyHour == HappyHourRates.None
                ? GameLogic.DropRates.Default
                : new() { HappyHourItems = happyHour.Items, ExcellentBonus = happyHour.ExcellentBonus };
            var serverRates = context.RateStore.Current;
            rates = rates with
            {
                RateZen = RateBalanceTuningPlugIn.GetZenMultiplier(context),
                ServerItems = serverRates.ItemDropRate,
                ServerZen = serverRates.ZenDropRate,
                BonusItemDropRate = serverRates.BonusItemDropRate,
            };
            var (bonusItem, bonusZen) = PlugIns.GameplayRules.BonusEventsPlugIn.GetDropMultipliers(context, map);
            if (MapRulesPlugIn.Find(context, map) is { } rule)
            {
                return rates with
                {
                    MapItems = MapRule.GetFactor(rule.ItemDropBonusPercent) * bonusItem,
                    MapZen = MapRule.GetFactor(rule.ZenDropBonusPercent) * bonusZen,
                };
            }

            return bonusItem != 1.0 || bonusZen != 1.0
                ? rates with { MapItems = bonusItem, MapZen = bonusZen }
                : rates;
        }

        public ZenTableEntry? GetZenTable(GameMap map) => RateBalanceTuningPlugIn.GetZenTable(context, map);
    }

    private sealed class CurrentRateTuning(GameContext context) : IRateTuning
    {
        public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus)
            => this.Current().GetEffectiveSoulRates(player, defaultSuccess, defaultLuckBonus);

        public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance)
            => this.Current().GetEffectiveLifeOptionSettings(player, defaultChance);

        public int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate)
            => this.Current().GetEffectiveCraftingRate(player, craftingNumber, successRate);

        public int GetEventTicketBonus(Player player)
            => GameLogic.RateTuning.Instance.GetEventTicketBonus(player);

        public ValueTask AnnounceCraftingAsync(Player player, Item item)
            => this.Current().AnnounceCraftingAsync(player, item);

        private IRateTuning Current()
            => context.FeaturePlugIns.GetPlugIn<RateBalanceTuningPlugIn>() is { Configuration.Enabled: true } plugin
                ? plugin
                : GameLogic.RateTuning.Instance;
    }

    private sealed class CurrentChatRules(GameContext context) : IChatRules
    {
        public ValueTask<bool> IsAllowedAsync(Player sender, string message)
        {
            if (context.FeaturePlugIns.GetPlugIn<ChatSpamGuardPlugIn>() is { } spamGuard && !spamGuard.TryAllow(sender, message))
            {
                return new(false);
            }

            if (context.FeaturePlugIns.GetPlugIn<HnmoBannedWordsFilterPlugIn>() is { Configuration.ChatAction: BannedWordChatAction.Block } filter
                && !filter.TryFilterChatMessage(sender, message, out _))
            {
                return new(false);
            }

            return GameLogic.ChatRules.Instance.IsAllowedAsync(sender, message);
        }

        public ValueTask<bool> TryWhisperElsewhereAsync(Player sender, string receiverName, string message)
            => context.FeaturePlugIns.GetPlugIn<OfflineWhispersPlugIn>() is { } whispers && whispers.TryStore(sender, receiverName, message)
                ? new(true)
                : GameLogic.ChatRules.Instance.TryWhisperElsewhereAsync(sender, receiverName, message);

        public ValueTask<bool> MayUseAsync(Player player, PlugIns.ChatCommands.IChatCommandPlugIn command, string message)
            => context.GmGiftGate is { } gate
                ? gate.MayUseAsync(player, command, message)
                : GameLogic.ChatRules.Instance.MayUseAsync(player, command, message);

        public ValueTask<bool> MayCreateItemAsync(Player player, Item item, string? reason)
            => context.GmGiftGate is { } gate
                ? gate.MayCreateItemAsync(player, reason)
                : GameLogic.ChatRules.Instance.MayCreateItemAsync(player, item, reason);

        public ValueTask NoteCreatedItemAsync(Player player, Item item, string? reason)
            => context.GmGiftGate is { } gate
                ? gate.NoteCreatedItemAsync(player, item, reason)
                : GameLogic.ChatRules.Instance.NoteCreatedItemAsync(player, item, reason);

        public ValueTask NoteGrantedItemAsync(Player player, Item item, HNMO.Interfaces.ItemSpecification specification)
            => context.GmGiftGate is { } gate
                ? gate.NoteGrantedItemAsync(player, item, specification)
                : GameLogic.ChatRules.Instance.NoteGrantedItemAsync(player, item, specification);

        public void NoteRefusal(Player player, PlugIns.ChatCommands.IChatCommandPlugIn command, string message)
        {
            if (context.GmGiftGate is { } gate)
            {
                gate.NoteRefusal(player, command, message);
            }
            else
            {
                GameLogic.ChatRules.Instance.NoteRefusal(player, command, message);
            }
        }
    }

    private sealed class CurrentCharacterRules(GameContext context) : ICharacterRules
    {
        public bool IsClassAllowed(RealmKind realm, CharacterClass characterClass)
            => GameLogic.CharacterRules.Instance.IsClassAllowed(realm, characterClass);

        public bool IsMapAllowed(RealmKind realm, GameMapDefinition map)
            => GameLogic.CharacterRules.Instance.IsMapAllowed(realm, map);

        public ValueTask<bool> IsNameAllowedAsync(string name)
            => context.FeaturePlugIns.GetPlugIn<HnmoBannedWordsFilterPlugIn>() is { } filter
                ? new(filter.IsCharacterNameAllowed(name))
                : GameLogic.CharacterRules.Instance.IsNameAllowedAsync(name);

        public ValueTask RefundMasterSkillsAsync(Player player, Character character)
            => GameLogic.CharacterRules.Instance.RefundMasterSkillsAsync(player, character);

        public ValueTask<Character> GetPlayedCharacterAsync(Player player, Character character)
            => GameLogic.CharacterRules.Instance.GetPlayedCharacterAsync(player, character);
    }

    private sealed class CurrentGuildRules(GameContext context) : IGuildRules
    {
        public int MinimumLevelToCreate => GameLogic.GuildRules.Instance.MinimumLevelToCreate;

        public ValueTask<bool> IsNameAllowedAsync(string name)
            => context.FeaturePlugIns.GetPlugIn<HnmoBannedWordsFilterPlugIn>() is { } filter
                ? new(filter.IsGuildNameAllowed(name))
                : GameLogic.GuildRules.Instance.IsNameAllowedAsync(name);

        public ValueTask<bool> OwnsCastleAsync(uint guildId)
            => GameLogic.GuildRules.Instance.OwnsCastleAsync(guildId);
    }

    private sealed class CurrentResetRules(GameContext context) : IResetRules
    {
        public ValueTask<bool> TryResetAsync(Player player, NPC.NonPlayerCharacter? npc)
            => context.FeaturePlugIns.GetPlugIn<PlugIns.ResetOptionsPlugIn>() is { } options
                ? options.TryResetAsync(player, npc)
                : GameLogic.ResetRules.Instance.TryResetAsync(player, npc);
    }

    private sealed class CurrentDuelRules(GameContext context) : IDuelRules
    {
        public bool IsUnattended(Player player) => GameLogic.DuelRules.Instance.IsUnattended(player);

        public bool IsInMiniGame(Player player) => GameLogic.DuelRules.Instance.IsInMiniGame(player);

        public string? GetRequestRefusal(Player player, Player target)
        {
            if (context.FeaturePlugIns.GetPlugIn<PlugIns.QolPlugIn>() is { } qol && qol.IsBlockingRequests(target))
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, Properties.PlayerMessage.PlayerNotAcceptingRequestsFormat, target.Name);
            }

            return GameLogic.DuelRules.Instance.GetRequestRefusal(player, target);
        }

        public string? GetBattleRefusal(Player player, Player target)
            => GameLogic.DuelRules.Instance.GetBattleRefusal(player, target);
    }
}
