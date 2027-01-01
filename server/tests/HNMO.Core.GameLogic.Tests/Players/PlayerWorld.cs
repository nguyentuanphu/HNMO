// <copyright file="PlayerWorld.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Map;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A small world with two maps for tests of players.</summary>
internal sealed class PlayerWorld : IGameServerContext, IServiceProvider, ILoggerFactory, IDropRateSource
{
    private readonly Dictionary<short, GameMap> _maps = [];
    private SelfDefenseRegister<Player>? _selfDefense;
    private DropCatalog? _dropCatalog;

    /// <summary>Initializes a new instance of the <see cref="PlayerWorld"/> class.</summary>
    public PlayerWorld()
    {
        this.Configuration.InfoRange = 12;
        this.Configuration.MaximumInventoryMoney = 1000;
        this.Configuration.MaximumPartySize = 5;
        this.PartyManager = new PartyManager(this.Configuration);
        this.DuelRoomManager = new(this.Configuration);
        this.ItemStatSettings = new ResolvedItemStatProfile(this.Configuration);
        this.ItemPrices = new(new ItemPriceCalculator(), this.ItemStatSettings, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        this.ItemPowerUpFactory = new ItemPowerUpFactory(this.Configuration, this.ItemStatSettings);
        this.ActivityLog = new(clock: this.Clock, logger: this.Logger);
        this.PlugInManager = new(null, NullLoggerFactory.Instance, this, null);
        this.FeaturePlugIns = new(this.PlugInManager);
        this.PlugInManager.RegisterPlugInAtPlugInPoint<GameLogic.PlugIns.IPeriodicTaskPlugIn>(new GameLogic.PlugIns.SelfDefensePlugIn());
        this.PlugInManager.RegisterPlugInAtPlugInPoint<GameLogic.PlugIns.IPeriodicTaskPlugIn>(new GameLogic.PlugIns.ShieldRecoveryHiatusPlugIn());
        this.PlugInManager.RegisterPlugInAtPlugInPoint<GameLogic.PlugIns.IAttackableMovedPlugIn>(new GameLogic.PlugIns.UpdateIsInSafezoneAfterPlayerMoved());
        this.Class = new() { Id = Guid.NewGuid(), Number = 1 };
        this.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, Bridge.ModelBuilder.Stored(Attributes.Stats.MoneyAmountRate)) { Id = Guid.NewGuid() });
        this.FirstMap = this.AddMap(0);
        this.SecondMap = this.AddMap(1);
    }

    /// <summary>Gets the stored configuration.</summary>
    public Model.GameConfiguration Configuration { get; } = new() { Id = Guid.NewGuid() };

    /// <inheritdoc />
    GameConfiguration IGameContext.Configuration => this.Configuration;

    /// <inheritdoc />
    public IPersistenceContextProvider PersistenceContextProvider { get; set; } = new InMemoryPersistenceContextProvider();

    /// <inheritdoc />
    public IItemPowerUpFactory ItemPowerUpFactory { get; }

    /// <inheritdoc />
    public ActivityLogService ActivityLog { get; }

    /// <inheritdoc />
    public PlugInManager PlugInManager { get; }

    /// <inheritdoc />
    public FeaturePlugInContainer FeaturePlugIns { get; }

    /// <inheritdoc />
    public ILoggerFactory LoggerFactory => this;

    /// <summary>Gets or sets a value indicating whether the characters have stored values which say that they can't move. Then no effect can change these.</summary>
    public bool HasStoredStates { get; set; } = true;

    /// <summary>Gets further values which the characters have stored.</summary>
    public List<(AttributeDefinition Attribute, float Value)> StoredValues { get; } = [];

    /// <summary>Gets the clock.</summary>
    public ManualClock Clock { get; } = new();

    /// <inheritdoc />
    IClock IGameContext.Clock => this.Clock;

    /// <inheritdoc />
    public RealmKind Realm { get; set; }

    /// <inheritdoc />
    public ExperienceAward Leveling { get; set; } = new(new LevelingRules(400, 200, 95));

    /// <inheritdoc />
    public ServerExperienceRates ExperienceRates { get; set; } = new(1, 1);

    /// <inheritdoc />
    public IOutlawRules OutlawRules { get; set; } = GameLogic.OutlawRules.For(RealmKind.SeasonSix);

    /// <inheritdoc />
    public DropCatalog DropCatalog => this._dropCatalog ??= new(this.Configuration);

    /// <inheritdoc />
    public IDropRateSource DropRates => this;

    /// <inheritdoc />
    public IKillMoney KillMoney => GameLogic.KillMoney.Instance;

    /// <inheritdoc />
    public IMoneyDistribution MoneyDistribution => GameLogic.MoneyDistribution.Instance;

    /// <inheritdoc />
    public IQuestItemMatcher QuestItemMatcher => GameLogic.QuestItemMatcher.Instance;

    /// <summary>Gets or sets the multipliers of drops.</summary>
    public DropRates Rates { get; set; } = GameLogic.DropRates.Default;

    /// <summary>Gets or sets the money table.</summary>
    public ZenTableEntry? ZenTable { get; set; }

    /// <inheritdoc />
    public SelfDefenseRegister<Player> SelfDefense => this._selfDefense ??= new(this.Clock);

    /// <inheritdoc />
    public IPartyManager PartyManager { get; }

    /// <inheritdoc />
    public DuelRoomManager DuelRoomManager { get; }

    /// <inheritdoc />
    public ITradeSaver TradeSaver { get; set; } = new TradeSaver();

    /// <inheritdoc />
    public IPlayerRestrictions Restrictions { get; set; } = PlayerRestrictions.Instance;

    /// <inheritdoc />
    public IItemStatSettings ItemStatSettings { get; }

    /// <inheritdoc />
    public ItemPrices ItemPrices { get; }

    /// <inheritdoc />
    public ICastleSiegeTaxProvider CastleSiegeTaxes { get; set; } = new CastleSiegeTaxProvider();

    /// <inheritdoc />
    public IRateTuning RateTuning { get; set; } = GameLogic.RateTuning.Instance;

    /// <inheritdoc />
    public ICharacterRules CharacterRules { get; set; } = GameLogic.CharacterRules.Instance;

    /// <inheritdoc />
    public IWarpRules WarpRules { get; set; } = GameLogic.WarpRules.Instance;

    /// <inheritdoc />
    public IBossRules BossRules { get; set; } = GameLogic.BossRules.Instance;

    public IBossContributionTracker? BossContributionTracker { get; set; }

    public ISkillCooldownGuard? SkillCooldownGuard { get; set; }

    public ICapabilityLeaseVerifier? CapabilityLeaseVerifier { get; set; }

    /// <inheritdoc />
    public IResetRules ResetRules { get; set; } = GameLogic.ResetRules.Instance;

    /// <inheritdoc />
    public OfflinePlayerManager OfflinePlayerManager { get; } = new();

    /// <inheritdoc />
    public ILicensedPlaces LicensedPlaces { get; set; } = GameLogic.LicensedPlaces.Instance;

    /// <inheritdoc />
    public IHubFeatureGate? HubFeatureGate { get; set; }

    /// <inheritdoc />
    public IDiscordSettings DiscordSettings { get; set; } = GameLogic.DiscordSettings.Instance;

    /// <inheritdoc />
    public ILoginRules LoginRules { get; set; } = GameLogic.LoginRules.Instance;

    /// <inheritdoc />
    public IAccountBlocks AccountBlocks { get; set; } = new AccountBlocks();

    /// <inheritdoc />
    public bool PvpEnabled { get; set; } = true;

    /// <summary>Gets what an account needs.</summary>
    public List<AttributeRequirement> Requirements { get; } = [];

    /// <inheritdoc />
    public IEnumerable<AttributeRequirement> JoinRequirements => this.Requirements;

    /// <summary>Gets or sets the number of free places; it goes down with each login which has begun.</summary>
    public int FreePlaces { get; set; } = 1000;

    /// <inheritdoc />
    public ISharedCoins SharedCoins { get; set; } = GameLogic.Seasons.SharedCoins.Instance;

    /// <inheritdoc />
    public ISkillRules SkillRules { get; set; } = GameLogic.SkillRules.Instance;

    /// <inheritdoc />
    public IGuildRules GuildRules { get; set; } = GameLogic.GuildRules.Instance;

    /// <inheritdoc />
    public IMiniGameRules MiniGameRules { get; set; } = GameLogic.MiniGameRules.Instance;

    /// <inheritdoc />
    public IMiniGameManager MiniGames { get; set; } = NoMiniGames.Instance;

    /// <inheritdoc />
    public IChatRules ChatRules { get; set; } = GameLogic.ChatRules.Instance;

    /// <inheritdoc />
    public IDuelRules DuelRules { get; set; } = GameLogic.DuelRules.Instance;

    /// <inheritdoc />
    public IQuestRules QuestRules { get; set; } = GameLogic.QuestRules.Instance;

    /// <summary>Gets the pairs of hostile guilds.</summary>
    public HashSet<(uint Guild, uint OtherGuild)> Rivals { get; } = [];

    /// <summary>Gets the players of the server which a test names.</summary>
    public List<Player> Players { get; } = [];

    /// <inheritdoc />
    public byte Id => 3;

    /// <summary>Gets the servers which this one knows.</summary>
    public OtherServers Servers { get; } = OtherServers.Create();

    /// <summary>Gets or sets an optional replacement guild server.</summary>
    public IGuildServer? GuildServerOverride { get; set; }

    /// <inheritdoc />
    public IGuildServer GuildServer => this.GuildServerOverride ?? this.Servers.Guilds;

    /// <inheritdoc />
    public ILoginServer LoginServer => this.Servers.Logins;

    /// <inheritdoc />
    public IFriendServer FriendServer => this.Servers.Friends;

    /// <inheritdoc />
    public IEventPublisher EventPublisher => this.Servers.Events;

    /// <inheritdoc />
    public GameServerConfiguration ServerConfiguration { get; } = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 100 };

    /// <summary>Gets or sets the random source of the next players.</summary>
    public IRandomizer Random { get; set; } = new RecordingRandomSource(1);

    /// <summary>Gets the errors.</summary>
    public TestLogger Logger { get; } = new();

    /// <summary>Gets a value indicating whether somebody has ended the logging of the whole server.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Gets the class of the characters.</summary>
    public Model.CharacterClass Class { get; }

    /// <summary>Gets the map on which the characters are.</summary>
    public GameMap FirstMap { get; }

    /// <summary>Gets another map.</summary>
    public GameMap SecondMap { get; }

    /// <summary>Gets or sets what is done before a map is given out.</summary>
    public Func<ValueTask>? BeforeMap { get; set; }

    /// <inheritdoc />
    public bool TryReserveLoginPlace() => this.FreePlaces > 0 && this.FreePlaces-- > 0;

    /// <inheritdoc />
    public void ReleaseLoginPlace() => this.FreePlaces++;

    /// <inheritdoc />
    public bool AreGuildsRival(uint guildId, uint otherGuildId) => this.Rivals.Contains((guildId, otherGuildId));

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<Player>> GetPlayersAsync() => new([.. this.Players]);

    /// <inheritdoc />
    public ValueTask<GameMap?> GetMapForPlaceAsync(GameMapDefinition definition) => this.GetMapAsync(definition);

    /// <inheritdoc />
    public async ValueTask<GameMap?> GetMapAsync(GameMapDefinition definition)
    {
        await (this.BeforeMap?.Invoke() ?? default).ConfigureAwait(false);
        return this._maps.GetValueOrDefault(definition.Number);
    }

    /// <inheritdoc />
    DropRates IDropRateSource.GetRates(GameMap map) => this.Rates;

    /// <inheritdoc />
    ZenTableEntry? IDropRateSource.GetZenTable(GameMap map) => this.ZenTable;

    /// <summary>Makes a gate to a map.</summary>
    /// <param name="map">The map.</param>
    /// <param name="x1">The first column.</param>
    /// <param name="y1">The first row.</param>
    /// <param name="x2">The last column.</param>
    /// <param name="y2">The last row.</param>
    /// <returns>The gate.</returns>
    public static ExitGate Gate(GameMap map, byte x1, byte y1, byte x2, byte y2)
        => new Model.ExitGate { Map = map.Definition, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };

    /// <summary>Makes a character.</summary>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <returns>The character.</returns>
    public Model.Character Character(byte x = 100, byte y = 100)
    {
        var result = new Model.Character
        {
            Id = Guid.NewGuid(),
            Name = "Tester",
            CharacterClass = this.Class,
            CurrentMap = this.FirstMap.Definition,
            PositionX = x,
            PositionY = y,
            Inventory = new Model.ItemStorage { Id = Guid.NewGuid() },
        };
        foreach (var (attribute, value) in new[] { (Stats.CurrentHealth, 50f), (Stats.MovementSpeed, 12f), (Stats.MovementSpeedFactor, 1f), (Stats.IsFrozen, 0f), (Stats.IsStunned, 0f), (Stats.IsAsleep, 0f) })
        {
            if (value > 0 || this.HasStoredStates)
            {
                result.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
            }
        }

        foreach (var (attribute, value) in this.StoredValues)
        {
            result.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
        }

        return result;
    }

    /// <summary>Makes a player whose character isn't in the world yet.</summary>
    /// <param name="state">Its state; it sees its characters by default.</param>
    /// <returns>The player and what the client is told.</returns>
    public async Task<(Player Player, PlayerViews Views)> LogInAsync(State? state = null)
    {
        var views = new PlayerViews();
        var player = new Player(this, views, this.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        player.Account = new Model.Account { Id = Guid.NewGuid() };
        await player.PlayerState.TryAdvanceToAsync(state ?? PlayerState.CharacterSelection).ConfigureAwait(false);
        return (player, views);
    }

    /// <summary>Makes a player whose character is in the world.</summary>
    /// <param name="character">The character.</param>
    /// <returns>The player and what the client is told from now on.</returns>
    public async Task<(Player Player, PlayerViews Views)> EnterAsync(Character? character = null)
    {
        var (player, views) = await this.LogInAsync().ConfigureAwait(false);
        Assert.That(await player.EnterWorldAsync(character ?? this.Character()).ConfigureAwait(false), Is.True);
        views.TakeLog();
        return (player, views);
    }

    /// <summary>Makes the drop groups anew, after the configuration has changed.</summary>
    public void RefreshDrops() => this._dropCatalog = null;

    /// <inheritdoc />
    public object? GetService(Type serviceType) => null;

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => this.Logger;

    /// <inheritdoc />
    public void AddProvider(ILoggerProvider provider)
    {
    }

    /// <inheritdoc />
    public void Dispose() => this.IsDisposed = true;

    /// <summary>Makes a map known by its present number.</summary>
    /// <param name="map">The map.</param>
    public void AddMap(GameMap map) => this._maps[map.Definition.Number] = map;

    private GameMap AddMap(short number)
    {
        // Everything is free, except for column 50. The first ten columns are safe.
        var terrain = new byte[3 + (256 * 256)];
        for (var y = 0; y < 256; y++)
        {
            terrain.AsSpan(3 + (y * 256), 10).Fill(1);
            terrain[3 + (y * 256) + 50] = 4;
        }

        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = number, TerrainData = terrain, ExpMultiplier = 1 }, logger: this.Logger);
        this._maps.Add(number, map);
        return map;
    }
}
