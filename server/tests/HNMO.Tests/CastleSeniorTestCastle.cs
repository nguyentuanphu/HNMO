// <copyright file="CastleSeniorTestCastle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// A game server with an occupied castle of the season 6 data, for tests of the castle senior and its Lord's Mix.
/// </summary>
internal sealed class CastleSeniorTestCastle
{
    /// <summary>The number of the Lord's Mix.</summary>
    public const byte LordsMixNumber = 18;

    /// <summary>The price of the Lord's Mix.</summary>
    public const int LordsMixPrice = 1_000_000_000;

    private const uint OwnerGuildId = 10;

    private readonly ErrorLoggerFactory _loggerFactory = new();

    private CastleSeniorTestCastle(GameConfiguration configuration)
    {
        this.Configuration = configuration;
    }

    /// <summary>Gets the game configuration.</summary>
    public GameConfiguration Configuration { get; }

    /// <summary>Gets the game context.</summary>
    public GameServerContext GameContext { get; private set; } = null!;

    /// <summary>Gets the castle siege context.</summary>
    public CastleSiegeContext Context { get; private set; } = null!;

    /// <summary>Gets the logged exceptions.</summary>
    public ConcurrentQueue<Exception> LoggedExceptions => this._loggerFactory.Exceptions;

    /// <summary>
    /// Creates a game server whose castle belongs to the guild of the players of <see cref="MakeOwner"/>, before any
    /// Lord's Mix was done.
    /// </summary>
    /// <param name="provider">The persistence context provider.</param>
    /// <param name="configuration">The season 6 configuration.</param>
    /// <returns>The created castle.</returns>
    public static async Task<CastleSeniorTestCastle> CreateAsync(IPersistenceContextProvider provider, GameConfiguration configuration)
    {
        var guildId = Guid.Empty;
        using (var persistenceContext = provider.CreateNewContext())
        {
            var guild = (await persistenceContext.GetAsync<DataModel.Entities.Guild>().ConfigureAwait(false)).FirstOrDefault();
            if (guild is null)
            {
                guild = persistenceContext.CreateNew<DataModel.Entities.Guild>();
                guild.Name = "Owners";
            }

            guildId = guild.Id;
            var data = (await persistenceContext.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault()
                       ?? persistenceContext.CreateNew<CastleSiegeData>();
            data.OwnerGuildId = guildId;
            data.IsOccupied = true;
            data.TributeMoney = 5_000_000;
            data.LordsMixCount = 0;
            data.LordsMixCountDate = null;
            Assert.That(await persistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        var guildServer = new Mock<IGuildServer>();
        guildServer.Setup(server => server.GetGuildAsync(OwnerGuildId)).Returns(new ValueTask<HNMO.Interfaces.Guild?>(new HNMO.Interfaces.Guild { Name = "Owners" }));
        guildServer.Setup(server => server.GetPersistentGuildIdAsync(OwnerGuildId)).Returns(new ValueTask<Guid?>(guildId));
        guildServer.Setup(server => server.GetPersistentAllianceMasterGuildIdAsync(OwnerGuildId)).Returns(new ValueTask<Guid?>(guildId));

        var castle = new CastleSeniorTestCastle(configuration);
        var mapInitializer = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        castle.GameContext = new GameServerContext(
            new BasicModel.GameServerDefinition { GameConfiguration = configuration, ServerConfiguration = new BasicModel.GameServerConfiguration() },
            guildServer.Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            provider,
            mapInitializer,
            castle._loggerFactory,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = castle.GameContext.PlugInManager;
        mapInitializer.PathFinderPool = castle.GameContext.PathFinderPool;

        var plugIn = castle.GameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CastleSiegePlugIn>().Single();
        await plugIn.ExecuteTaskAsync(castle.GameContext).ConfigureAwait(false);
        castle.Context = plugIn.GetContext(castle.GameContext) ?? throw new AssertionException("The castle siege isn't initialized.");

        // The state depends on the current day of the week. The tests need a castle without a battle and without spawned NPCs.
        await castle.Context.NpcController.DespawnAllAsync().ConfigureAwait(false);
        castle.Context.CurrentState = CastleSiegeState.RegisterGuild;
        return castle;
    }

    /// <summary>Makes the player the guild master of the castle owner, with the money for a Lord's Mix.</summary>
    /// <param name="player">The player.</param>
    public static void MakeOwner(Player player)
    {
        player.GuildStatus = new GuildMemberStatus(OwnerGuildId, GuildPosition.GuildMaster);
        player.Money = LordsMixPrice + 100_000_000;
    }

    /// <summary>Opens the dialog of the castle senior.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task.</returns>
    public async Task TalkToSeniorAsync(Player player)
    {
        var senior = this.Configuration.Monsters.Single(m => m.Number == 223);
        await new TalkNpcAction().TalkToNpcAsync(player, new NonPlayerCharacter(null!, senior, null!)).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        Assert.That(player.BackupInventory, Is.Not.Null);
    }

    /// <summary>Adds items to the inventory of the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number.</param>
    /// <param name="level">The item level.</param>
    /// <param name="count">The number of items.</param>
    /// <returns>The items.</returns>
    public async Task<List<Item>> AddItemsAsync(Player player, byte group, short number, byte level = 0, int count = 1)
    {
        var result = new List<Item>();
        for (var i = 0; i < count; i++)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = this.Configuration.Items.Single(d => d.Group == group && d.Number == number);
            item.Level = level;
            item.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(item).ConfigureAwait(false), Is.True, "there is space in the inventory");
            result.Add(item);
        }

        return result;
    }

    /// <summary>Adds the items which the Lord's Mix requires to the inventory of the player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The items.</returns>
    public async Task<List<Item>> AddIngredientsAsync(Player player)
    {
        return
        [
            .. await this.AddItemsAsync(player, 14, 31, 0, 30).ConfigureAwait(false),
            .. await this.AddItemsAsync(player, 12, 30, 2).ConfigureAwait(false),
            .. await this.AddItemsAsync(player, 12, 31, 2).ConfigureAwait(false),
        ];
    }

    /// <summary>Moves items from the inventory into the mix box, like the game client does.</summary>
    /// <param name="player">The player.</param>
    /// <param name="items">The items.</param>
    /// <returns>A task.</returns>
    public async Task MoveIntoBoxAsync(Player player, IEnumerable<Item> items)
    {
        byte slot = 0;
        foreach (var item in items)
        {
            await new MoveItemAction().MoveItemAsync(player, item.ItemSlot, Storages.Inventory, slot, Storages.ChaosMachine).ConfigureAwait(false);
            Assert.That(player.TemporaryStorage!.GetItem(slot), Is.SameAs(item), $"slot {slot}");
            slot++;
        }
    }

    private sealed class ErrorLoggerFactory : ILoggerFactory, ILogger
    {
        public ConcurrentQueue<Exception> Exceptions { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
            // Not needed.
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
            // Nothing to dispose.
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error && exception is not null)
            {
                this.Exceptions.Enqueue(exception);
            }
        }
    }
}
