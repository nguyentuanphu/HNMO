// <copyright file="GameServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Limits;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The running game of one server.</summary>
/// <remarks>
/// Missing: the parameter for what makes the drops, which comes before the one for changes of the configuration.
/// </remarks>
public class GameServerContext : GameContext, IGameServerContext
{
    private readonly GameServerDefinition _definition;
    private readonly GuildHostilities _hostilities = new();
    private readonly Lock _placeLock = new();
    private int _reservedPlaces;

    /// <summary>Initializes a new instance of the <see cref="GameServerContext"/> class.</summary>
    /// <param name="definition">The settings of the server.</param>
    /// <param name="guildServer">What knows the guilds.</param>
    /// <param name="eventPublisher">What tells the other servers about events.</param>
    /// <param name="loginServer">What knows who is connected.</param>
    /// <param name="friendServer">What knows the friends.</param>
    /// <param name="persistenceContextProvider">The access to the stored data.</param>
    /// <param name="mapInitializer">What makes the maps; <c>null</c> for the usual one.</param>
    /// <param name="loggerFactory">The factory of the loggers.</param>
    /// <param name="plugInManager">The plug-ins.</param>
    /// <param name="changeMediator">What tells about changes of the configuration.</param>
    /// <param name="mapHostLocator">What finds maps on other servers.</param>
    /// <param name="realm">The realm, whose rules can differ.</param>
    /// <param name="clock">The clock; by default the one of the system.</param>
    /// <param name="restrictions">What players may not do; <c>null</c> for the usual rules, without any test accounts.</param>
    /// <param name="loginRules">The login lockout rules; <c>null</c> for the default instance.</param>
    /// <param name="accountBlocks">The account/character/address/device block list; <c>null</c> for the default instance.</param>
    public GameServerContext(
        GameServerDefinition definition,
        IGuildServer guildServer,
        IEventPublisher eventPublisher,
        ILoginServer loginServer,
        IFriendServer friendServer,
        IPersistenceContextProvider persistenceContextProvider,
        IMapInitializer? mapInitializer,
        ILoggerFactory loggerFactory,
        PlugInManager plugInManager,
        IConfigurationChangeMediator? changeMediator = null,
        IMapHostLocator? mapHostLocator = null,
        RealmKind realm = RealmKind.SeasonSix,
        IClock? clock = null,
        IPlayerRestrictions? restrictions = null,
        ILoginRules? loginRules = null,
        IAccountBlocks? accountBlocks = null)
        : base(
            definition.GameConfiguration ?? throw new InvalidOperationException("The server has no game configuration."),
            persistenceContextProvider,
            plugInManager,
            loggerFactory,
            realm,
            clock)
    {
        this._definition = definition;
        this.Restrictions = restrictions ?? PlayerRestrictions.Instance;
        if (loginRules is not null)
        {
            this.LoginRules = loginRules;
        }

        if (accountBlocks is not null)
        {
            this.AccountBlocks = accountBlocks;
        }

        this.ServerConfiguration = definition.ServerConfiguration ?? throw new InvalidOperationException("The server has no server configuration.");
        this.GuildServer = guildServer;
        this.EventPublisher = eventPublisher;
        this.LoginServer = loginServer;
        this.FriendServer = friendServer;
        this.MapHostLocator = mapHostLocator;
        this.ConfigurationChangeMediator = changeMediator;
        if (mapInitializer is not null)
        {
            this.MapInitializer = mapInitializer;
        }
    }

    /// <summary>Is called after a guild has ended.</summary>
    public event EventHandler<GuildEventArgs>? GuildDeleted;

    /// <summary>Is called after a guild has changed, for example its alliance.</summary>
    public event EventHandler<GuildEventArgs>? GuildChanged;

    /// <inheritdoc />
    public byte Id => this._definition.ServerID;

    /// <inheritdoc />
    public IGuildServer GuildServer { get; }

    /// <inheritdoc />
    public IEventPublisher EventPublisher { get; }

    /// <inheritdoc />
    public ILoginServer LoginServer { get; }

    /// <inheritdoc />
    public IFriendServer FriendServer { get; }

    /// <inheritdoc />
    public GameServerConfiguration ServerConfiguration { get; }

    /// <inheritdoc />
    public IMapHostLocator? MapHostLocator { get; }

    /// <inheritdoc />
    public IEnumerable<AttributeRequirement> JoinRequirements => this._definition.JoinRequirements;

    /// <inheritdoc />
    public bool PvpEnabled => this._definition.PvpEnabled;

    /// <inheritdoc />
    public override float ExperienceRate => base.ExperienceRate * this._definition.ExperienceRate;

    /// <inheritdoc />
    public override float MasterExperienceRate => base.MasterExperienceRate * this._definition.ExperienceRate;

    /// <inheritdoc />
    public bool TryReserveLoginPlace()
    {
        lock (this._placeLock)
        {
            if (this.HumanLoggedInPlayerCount + this._reservedPlaces >= this.ServerConfiguration.MaximumPlayers)
            {
                return false;
            }

            this._reservedPlaces++;
            return true;
        }
    }

    /// <inheritdoc />
    public void ReleaseLoginPlace()
    {
        lock (this._placeLock)
        {
            this._reservedPlaces--;
        }
    }

    /// <inheritdoc />
    public bool AreGuildsRival(uint guildId, uint otherGuildId) => this._hostilities.AreRivals(guildId, otherGuildId);

    /// <summary>Notes that the guilds of two alliances are hostile, or that they aren't any more.</summary>
    /// <param name="guildIds">The guilds of the first alliance.</param>
    /// <param name="otherGuildIds">The guilds of the second alliance.</param>
    /// <param name="areRivals">Whether they are hostile from now on.</param>
    public void UpdateGuildHostility(IReadOnlyCollection<uint> guildIds, IReadOnlyCollection<uint> otherGuildIds, bool areRivals)
        => this._hostilities.Update(guildIds, otherGuildIds, areRivals);

    /// <summary>Gets the members of a guild who play on this server.</summary>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns>The players.</returns>
    public async ValueTask<IReadOnlyList<Player>> GetGuildPlayersAsync(uint guildId)
        => [.. (await this.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.GuildStatus?.GuildId == guildId)];

    /// <summary>Gets the members of all guilds of an alliance who play on this server.</summary>
    /// <param name="guildId">The number of one of the guilds. It doesn't need to have an alliance.</param>
    /// <returns>The players.</returns>
    public async ValueTask<IReadOnlyList<Player>> GetAlliancePlayersAsync(uint guildId)
    {
        var guilds = (await this.GuildServer.GetAllianceGuildsAsync(guildId).ConfigureAwait(false)).Select(x => x.Id).Append(guildId).ToHashSet();
        return [.. (await this.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.GuildStatus is { } status && guilds.Contains(status.GuildId))];
    }

    /// <summary>Gets a map of this server by its number.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The map; <c>null</c> if this server doesn't have it.</returns>
    public async ValueTask<GameMap?> GetOwnMapAsync(ushort number)
        => this.Configuration.Maps.FirstOrDefault(x => x.Number == number && this.HasMap(x)) is { } definition
            ? await this.GetMapAsync(definition).ConfigureAwait(false)
            : null;

    /// <summary>Tells everybody that a guild has ended, and forgets who was hostile to it.</summary>
    /// <param name="guildId">The number of the guild.</param>
    public void NotifyGuildDeleted(uint guildId)
    {
        this._hostilities.Remove(guildId);
        this.GuildDeleted?.Invoke(this, new(guildId));
    }

    /// <summary>Tells everybody that a guild has changed.</summary>
    /// <param name="guildId">The number of the guild.</param>
    public void NotifyGuildChanged(uint guildId) => this.GuildChanged?.Invoke(this, new(guildId));

    /// <inheritdoc />
    /// <remarks>Unconfirmed: only persons are announced, no bots.</remarks>
    protected override async ValueTask OnPlayerEnteredGameAsync(Player player, Character character)
    {
        await this.EventPublisher.PlayerEnteredGameAsync(this.Id, character.Id, character.Name).ConfigureAwait(false);
        if (player.Account?.IsBot is not true)
        {
            var className = character.CharacterClass?.Name.ValueInNeutralLanguage ?? string.Empty;
            await this.EventPublisher.GameEventAsync(new PlayerEnteredGameEvent(this.Id, this.Clock.UtcNow, character.Name, className, (int)(player.Attributes?[Stats.Level] ?? 0))).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override ValueTask OnPlayerLeftGameAsync(Player player, Character character, uint guildId)
        => this.EventPublisher.PlayerLeftGameAsync(this.Id, character.Id, character.Name, guildId);

    /// <inheritdoc />
    protected override async ValueTask FlushPendingGuildWarVictoriesAsync()
        => _ = await GuildWarPendingVictoryStore.FlushPendingAsync(this.GuildServer, this.LoggerFactory.CreateLogger<GameServerContext>()).ConfigureAwait(false);

    /// <inheritdoc />
    /// <remarks>Only the maps which the settings of the server name.</remarks>
    protected override bool HasMap(GameMapDefinition definition)
        => base.HasMap(definition) && this.ServerConfiguration.Maps.Any(x => x.Number == definition.Number && x.Discriminator == definition.Discriminator);
}
