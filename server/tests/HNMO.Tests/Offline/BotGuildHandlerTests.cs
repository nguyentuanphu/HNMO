// <copyright file="BotGuildHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for <see cref="BotGuildHandler"/>, with the real guild server.
/// </summary>
[TestFixture]
public class BotGuildHandlerTests : GuildTestBase
{
    private readonly List<Player> _players = [];
    private GameServerContext _context = null!;

    /// <inheritdoc/>
    [SetUp]
    public override async ValueTask SetupAsync()
    {
        this._players.Clear();
        await base.SetupAsync().ConfigureAwait(false);
        var serverConfiguration = new GameServerConfiguration();
        serverConfiguration.Maps.Add(new GameMapDefinition { Number = 0, TerrainData = new byte[ushort.MaxValue + 3] });
        var gameConfiguration = new GameConfiguration();
        gameConfiguration.Maps.Add(serverConfiguration.Maps.First());
        var definition = new GameServerDefinition { ServerConfiguration = serverConfiguration, GameConfiguration = gameConfiguration };
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        this._context = new GameServerContext(definition, this.GuildServer, new Mock<IEventPublisher>().Object, new Mock<ILoginServer>().Object, new Mock<IFriendServer>().Object, new InMemoryPersistenceContextProvider(), mapInitializer, new NullLoggerFactory(), new PlugInManager([], new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = this._context.PlugInManager;
        mapInitializer.PathFinderPool = this._context.PathFinderPool;
    }

    /// <summary>
    /// Bots get their guilds one after the other: at most one guild for each 15 bots and 10 members in each, and the
    /// other bots stay without one.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotsFoundAndJoinSmallGuildsAsync()
    {
        var bots = new List<Player>();
        for (var i = 0; i < 30; i++)
        {
            bots.Add(await this.CreateAsync($"Bot{i}", 200).ConfigureAwait(false));
        }

        for (var i = 0; i < 100; i++)
        {
            var before = bots.Count(b => b.GuildStatus is not null);
            var guildsNow = bots.Count(b => b.GuildStatus?.Position == GuildPosition.GuildMaster);
            var changed = await BotGuildHandler.LetOneBotAsync(this._context, bots, 30, () => ValueTask.FromResult(guildsNow)).ConfigureAwait(false);
            Assert.That(bots.Count(b => b.GuildStatus is not null) - before, Is.EqualTo(changed is null ? 0 : 1), "one bot at a time");
        }

        var guilds = bots.Where(b => b.GuildStatus is not null).GroupBy(b => b.GuildStatus!.GuildId).ToList();
        Assert.That(guilds.Select(g => g.Count()), Is.EquivalentTo(new[] { 10, 10 }));
        Assert.That(guilds.Select(g => g.Count(b => b.GuildStatus!.Position == GuildPosition.GuildMaster)), Is.All.EqualTo(1));
        foreach (var guild in guilds)
        {
            var saved = (await this.GuildServer.GetGuildAsync(guild.Key).ConfigureAwait(false))!;
            Assert.That(saved.Name, Has.Length.InRange(4, 8).And.Not.EqualTo(GuildName));
            Assert.That(saved.Logo, Has.Length.EqualTo(32).And.Some.Not.Zero);
        }
    }

    /// <summary>Too few bots, bots below the level for a guild, or enough guilds whose members are away: none is founded.</summary>
    /// <param name="count">The number of bots.</param>
    /// <param name="level">Their level.</param>
    /// <param name="guilds">The number of guilds of bots which exist.</param>
    /// <returns>The task.</returns>
    [TestCase(14, 200, 0)]
    [TestCase(15, 100, 0)]
    [TestCase(15, 200, 1)]
    public async Task NoGuildIsFoundedAsync(int count, int level, int guilds)
    {
        var bots = new List<Player>();
        for (var i = 0; i < count; i++)
        {
            bots.Add(await this.CreateAsync($"Bot{i}", level).ConfigureAwait(false));
        }

        for (var i = 0; i < 10; i++)
        {
            Assert.That(await BotGuildHandler.LetOneBotAsync(this._context, bots, count, () => ValueTask.FromResult(guilds)).ConfigureAwait(false), Is.Null);
        }
    }

    /// <summary>The guilds of bots are counted in the stored data, so the ones whose members are away count too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsOfAbsentBotsAreCountedAsync()
    {
        using (var context = this._context.PersistenceContextProvider.CreateNewPlayerContext(this._context.Configuration))
        using (var guilds = this._context.PersistenceContextProvider.CreateNewGuildContext())
        {
            foreach (var isBot in new[] { true, false })
            {
                var account = context.CreateNew<HNMO.DataModel.Entities.Account>();
                account.LoginName = $"account{isBot}";
                account.IsBot = isBot;
                var character = context.CreateNew<HNMO.DataModel.Entities.Character>();
                character.Name = $"Master{isBot}";
                account.Characters.Add(character);
                var guild = guilds.CreateNew<HNMO.DataModel.Entities.Guild>();
                guild.Name = $"Of{isBot}";
                var master = guilds.CreateNew<HNMO.DataModel.Entities.GuildMember>();
                master.Id = character.Id;
                master.GuildId = guild.Id;
                master.Status = GuildPosition.GuildMaster;
                guild.Members.Add(master);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
            await guilds.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(await BotGuildHandler.CountGuildsAsync(this._context).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>A member leaves its guild before its character is deleted; the guild goes with its master.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeletedBotsLeaveNoGuildBehindAsync()
    {
        var context = new Mock<IGameServerContext>();
        context.SetupGet(c => c.GuildServer).Returns(this.GuildServer);
        var guildContext = new Mock<HNMO.Persistence.IGuildServerContext>();
        var provider = new Mock<HNMO.Persistence.IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewGuildContext()).Returns(guildContext.Object);
        var playerContext = new Mock<HNMO.Persistence.IPlayerContext>();
        playerContext.Setup(c => c.ReadBotAccountKeysAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Master", "Member" });
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>())).Returns(playerContext.Object);
        context.SetupGet(c => c.PersistenceContextProvider).Returns(provider.Object);

        var masterId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        await this.GuildServer.CreateGuildAsync("Ravens", "Master", masterId, new byte[32], 0).ConfigureAwait(false);
        var guildId = await this.GuildServer.GetGuildIdByNameAsync("Ravens").ConfigureAwait(false);
        await this.GuildServer.CreateGuildMemberAsync(guildId, memberId, "Member", GuildPosition.NormalMember, 0).ConfigureAwait(false);
        var persistentId = (await this.GuildServer.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false))!.Value;
        guildContext.Setup(c => c.GetGuildMembershipAsync("Member")).ReturnsAsync(new HNMO.Persistence.GuildMembership(memberId, persistentId, GuildPosition.NormalMember, null));
        guildContext.Setup(c => c.GetGuildMembershipAsync("Master")).ReturnsAsync(new HNMO.Persistence.GuildMembership(masterId, persistentId, GuildPosition.GuildMaster, null));

        await BotGuildHandler.LeaveAsync(context.Object, "Nobody").ConfigureAwait(false);
        Assert.That((await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).Count, Is.EqualTo(2));
        await BotGuildHandler.LeaveAsync(context.Object, "Member").ConfigureAwait(false);
        Assert.That((await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).Select(m => m.PlayerName), Is.EqualTo(new[] { "Master" }));
        await BotGuildHandler.LeaveAsync(context.Object, "Master").ConfigureAwait(false);
        Assert.That(await this.GuildServer.GuildExistsAsync("Ravens").ConfigureAwait(false), Is.False);
    }

    /// <summary>A player who asks a bot for a place in its guild is refused at once, and the bot stays free.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayersAreRefusedAsync()
    {
        var bot = await this.CreateAsync("Boss", 200).ConfigureAwait(false);
        bot.GuildStatus = new GuildMemberStatus(5, GuildPosition.GuildMaster);
        var player = await PlayerTestHelper.CreatePlayerAsync(this._context).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 50;
        await player.CurrentMap!.AddAsync(bot).ConfigureAwait(false);

        await new GuildRequestAction().RequestGuildAsync(player, bot.Id).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IGuildJoinResponsePlugIn>()!).Verify(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.Refused), Times.Once);
        Assert.That(bot.LastGuildRequester, Is.Null);
    }

    /// <summary>A guild war, a soccer match, an alliance or a hostility asked of a bot is refused at once; nobody waits.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WarsAndAlliancesAreRefusedAsync()
    {
        var bot = await this.CreateAsync("Boss", 200).ConfigureAwait(false);
        await this.GuildServer.CreateGuildAsync("Ravens", "Boss", bot.SelectedCharacter!.Id, new byte[32], 0).ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(this._context).ConfigureAwait(false);
        this._players.Add(player);
        player.SelectedCharacter!.Name = "Leader";
        player.SelectedCharacter.Id = Guid.NewGuid();
        await this.GuildServer.CreateGuildAsync("Humans", "Leader", player.SelectedCharacter.Id, new byte[32], 0).ConfigureAwait(false);
        await this._context.RegisterGuildMemberAsync(bot).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(bot).ConfigureAwait(false);

        await new GuildWarRequestAction().RequestWarAsync(player, "Ravens").ConfigureAwait(false);
        await new GuildWarRequestAction().RequestBattleSoccerAsync(player, "Ravens").ConfigureAwait(false);
        var relationships = new GuildRelationshipChangeAction();
        await relationships.RequestAsync(player, bot.Id, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join).ConfigureAwait(false);
        await relationships.RequestAsync(player, bot.Id, GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowShowGuildWarRequestResultPlugIn>()!).Verify(p => p.ShowResultAsync(GuildWarRequestResult.Failed), Times.Exactly(2));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!).Verify(p => p.ShowResultAsync(It.IsAny<GuildRelationshipType>(), GuildRelationshipRequestType.Join, GuildRelationshipChangeResultType.RequestCancelled, bot.Id), Times.Exactly(2));
        Assert.That(player.GuildWarContext, Is.Null);
        Assert.That(bot.GuildWarContext, Is.Null);
        Assert.That(bot.PendingAllianceRequest.Player, Is.Null);
    }

    /// <inheritdoc />
    protected override void SetupGameServer(Mock<IGameServer> gameServer)
    {
        base.SetupGameServer(gameServer);
        gameServer.Setup(gs => gs.AssignGuildToPlayerAsync(It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Callback((string name, GuildMemberStatus status) =>
            {
                if (this._players.FirstOrDefault(p => p.Name == name) is { } player)
                {
                    player.GuildStatus = status;
                }
            });
    }

    private async ValueTask<Player> CreateAsync(string name, int level)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(this._context).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.SelectedCharacter!.Name = name;
        bot.SelectedCharacter.Id = Guid.NewGuid();
        bot.Attributes![Stats.Level] = level;
        this._players.Add(bot);
        return bot;
    }
}
