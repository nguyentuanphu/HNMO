// <copyright file="DiscordGameDataProviderTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Discord;

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Discord;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using System.Text.Json;

/// <summary>
/// Tests for the <see cref="DiscordGameDataProvider"/>.
/// </summary>
[TestFixture]
public class DiscordGameDataProviderTest
{
    private const uint GuildRuntimeId = 7;

    private readonly Guid _guildId = Guid.NewGuid();
    private InMemoryPersistenceContextProvider _persistence = null!;
    private Mock<IFriendServer> _friendServer = null!;
    private Mock<IGuildServer> _guildServer = null!;
    private PlugInManager _plugInManager = null!;
    private DiscordGameDataProvider _provider = null!;

    /// <summary>
    /// Sets up the provider with in-memory data and mocked servers.
    /// </summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        var gameServer = new Mock<IGameServer>();
        gameServer.SetupGet(s => s.Id).Returns(3);
        gameServer.SetupGet(s => s.Description).Returns("Server 4");
        gameServer.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        gameServer.SetupGet(s => s.CurrentConnections).Returns(5);
        gameServer.SetupGet(s => s.MaximumConnections).Returns(100);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { gameServer.Object, Mock.Of<IManageableServer>() });

        this._friendServer = new Mock<IFriendServer>();
        this._friendServer.Setup(s => s.GetOnlineServerIdAsync("Hero")).ReturnsAsync((byte?)3);

        this._guildServer = new Mock<IGuildServer>();
        this._guildServer.Setup(s => s.GetPersistentGuildIdByNameAsync("Legends")).ReturnsAsync(this._guildId);
        this._guildServer.Setup(s => s.GetGuildIdAsync(this._guildId)).ReturnsAsync(GuildRuntimeId);
        this._guildServer.Setup(s => s.GetGuildAsync(GuildRuntimeId)).ReturnsAsync(new Interfaces.Guild { Name = "Legends" });
        this._guildServer.Setup(s => s.GetGuildListAsync(GuildRuntimeId)).ReturnsAsync(ImmutableList.Create(
            new GuildListEntry { PlayerName = "Hero", PlayerPosition = GuildPosition.GuildMaster, ServerId = 3 },
            new GuildListEntry { PlayerName = "Elf", PlayerPosition = GuildPosition.NormalMember, ServerId = (byte)SpecialServerId.Offline },
            new GuildListEntry { PlayerName = "Ghost", PlayerPosition = GuildPosition.NormalMember, ServerId = (byte)SpecialServerId.Invisible }) as IImmutableList<GuildListEntry>);

        this._plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);

        var persistence = this._persistence = new InMemoryPersistenceContextProvider();
        using (var context = persistence.CreateNewPlayerContext(new GameConfiguration()))
        {
            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.Name = "Blade Knight";
            var account = context.CreateNew<Account>();
            account.LoginName = "hero";
            var character = context.CreateNew<Character>();
            character.Name = "Hero";
            character.CharacterClass = characterClass;
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, 400));
            account.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        this._provider = new DiscordGameDataProvider(serverProvider.Object, persistence, this._friendServer.Object, this._guildServer.Object, this._plugInManager, () => TimeZoneInfo.Utc);
    }

    /// <summary>
    /// Tests that only the game servers are listed.
    /// </summary>
    [Test]
    public void GameServersAreListed()
    {
        Assert.That(this._provider.GetGameServers(), Is.EqualTo(new[] { new GameServerStatus(3, "Server 4", true, 5, 100) }));
    }

    /// <summary>
    /// Tests that a character is found with its online state.
    /// </summary>
    [Test]
    public async Task CharacterIsFoundWithOnlineServerAsync()
    {
        var character = await this._provider.GetCharacterAsync("Hero").ConfigureAwait(false);

        Assert.That(character, Is.EqualTo(new CharacterInfo("Hero", "Blade Knight", 400, 0, 0, "Server 4")));
        Assert.That(await this._provider.GetCharacterAsync("Nobody").ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// Tests that a guild is found with its master and the members which are visibly online.
    /// </summary>
    [Test]
    public async Task GuildIsFoundWithOnlineMembersAsync()
    {
        var guild = await this._provider.GetGuildAsync("Legends").ConfigureAwait(false);

        Assert.That(guild?.MasterName, Is.EqualTo("Hero"));
        Assert.That(guild?.MemberCount, Is.EqualTo(3));
        Assert.That(guild?.OnlineMemberNames, Is.EqualTo(new[] { "Hero" }));
        Assert.That(await this._provider.GetGuildAsync("Unknown").ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// Tests that the upcoming events come from the schedules of the active plugins.
    /// </summary>
    [Test]
    public async Task UpcomingEventsComeFromThePlugInsAsync()
    {
        var nextHour = TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(1));
        this._plugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new GoldenInvasionPlugIn { Configuration = new PeriodicInvasionConfiguration { Timetable = { nextHour } } });

        var events = await this._provider.GetUpcomingEventsAsync(CultureInfo.InvariantCulture).ConfigureAwait(false);

        Assert.That(events.Select(e => e.Name), Is.EqualTo(new[] { "Golden Invasion" }));
    }

    /// <summary>
    /// Tests that the ranking comes from the database.
    /// </summary>
    [Test]
    public async Task RankingComesFromTheDatabaseAsync()
    {
        var ranking = await this._provider.GetRankingAsync(10).ConfigureAwait(false);

        Assert.That(ranking.Select(c => c.Name), Is.EqualTo(new[] { "Hero" }));
    }

    /// <summary>
    /// Tests that the ranking is cached, because every member of the Discord server can request it.
    /// </summary>
    [Test]
    public async Task RankingIsCachedAsync()
    {
        var first = await this._provider.GetRankingAsync(10).ConfigureAwait(false);
        using (var context = this._persistence.CreateNewPlayerContext(new GameConfiguration()))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = "newcomer";
            var character = context.CreateNew<Character>();
            character.Name = "Newcomer";
            character.CharacterClass = context.CreateNew<CharacterClass>();
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, 1));
            account.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var second = await this._provider.GetRankingAsync(10).ConfigureAwait(false);

        Assert.That(second, Is.SameAs(first));
    }

    /// <summary>
    /// Nit #1: Verifies <see cref="DiscordGameDataProvider.GetGameServers"/> honors per-realm
    /// <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/> via <see cref="IGameServerContextProvider"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GetGameServers_HonorsPerRealmIncludeBotsInLoadIndicatorsAsync()
    {
        static async ValueTask<HNMO.GameServer.GameServer> CreateRealmAsync(byte id, string description, bool includeBots)
        {
            var persistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new Persistence.BasicModel.GameConfiguration();
            var mapDef = new Persistence.BasicModel.GameMapDefinition
            {
                Number = 0,
                TerrainData = new byte[ushort.MaxValue + 3],
            };
            gameConfig.Maps.Add(mapDef);
            var serverDef = new GameServerDefinition
            {
                ServerID = id,
                Description = description,
                GameConfiguration = gameConfig,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
                {
                    MaximumPlayers = 100,
                    Maps = { mapDef },
                },
            };
            var plugInManager = new PlugInManager(
                [
                    new PlugInConfiguration
                    {
                        TypeId = typeof(BotFeaturePlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { IncludeBotsInLoadIndicators = includeBots }),
                    },
                ],
                NullLoggerFactory.Instance,
                null,
                null);
            var gs = new HNMO.GameServer.GameServer(
                serverDef,
                Mock.Of<IGuildServer>(),
                Mock.Of<IEventPublisher>(),
                Mock.Of<ILoginServer>(),
                persistence,
                Mock.Of<IFriendServer>(),
                NullLoggerFactory.Instance,
                plugInManager,
                new ConfigurationChangeMediator());

            var human = new LoginTestPlayer(gs.Context)
            {
                Account = new Persistence.BasicModel.Account { LoginName = $"human_{id}", IsBot = false },
            };
            await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gs.Context.AddPlayerAsync(human).ConfigureAwait(false);

            for (var i = 0; i < 2; i++)
            {
                var bot = new OfflinePlayer(gs.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = $"bot_{id}_{i}", IsBot = true },
                };
                await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                await gs.Context.AddPlayerAsync(bot).ConfigureAwait(false);
            }

            return gs;
        }

        await using var gsOn = await CreateRealmAsync(1, "Realm S6 (ON)", includeBots: true).ConfigureAwait(false);
        await using var gsOff = await CreateRealmAsync(2, "Realm Classic (OFF)", includeBots: false).ConfigureAwait(false);

        static IGameServer WrapWithRawCount(HNMO.GameServer.GameServer inner)
        {
            var mock = new Mock<IGameServer>();
            mock.SetupGet(s => s.Id).Returns(inner.Id);
            mock.SetupGet(s => s.Description).Returns(inner.Description);
            mock.SetupGet(s => s.ServerState).Returns(ServerState.Started);
            mock.SetupGet(s => s.CurrentConnections).Returns(() => inner.Context.LoggedInPlayerCount);
            mock.SetupGet(s => s.MaximumConnections).Returns(inner.MaximumConnections);
            mock.As<IGameServerContextProvider>().SetupGet(p => p.Context).Returns(inner.Context);
            return mock.Object;
        }

        var wrappedOn = WrapWithRawCount(gsOn);
        var wrappedOff = WrapWithRawCount(gsOff);

        var providerMock = new Mock<IServerProvider>();
        providerMock.SetupGet(p => p.Servers).Returns([wrappedOn, wrappedOff]);
        var discordProvider = new DiscordGameDataProvider(
            providerMock.Object,
            this._persistence,
            this._friendServer.Object,
            this._guildServer.Object,
            this._plugInManager,
            () => TimeZoneInfo.Utc);

        var list1 = discordProvider.GetGameServers();
        Assert.Multiple(() =>
        {
            Assert.That(list1.Single(s => s.Id == 1).CurrentPlayers, Is.EqualTo(3));
            Assert.That(list1.Single(s => s.Id == 2).CurrentPlayers, Is.EqualTo(1));
        });

        BotFeaturePlugIn.GetConfiguration(gsOff.Context)!.IncludeBotsInLoadIndicators = true;
        BotFeaturePlugIn.GetConfiguration(gsOn.Context)!.IncludeBotsInLoadIndicators = false;

        var list2 = discordProvider.GetGameServers();
        Assert.Multiple(() =>
        {
            Assert.That(list2.Single(s => s.Id == 1).CurrentPlayers, Is.EqualTo(1));
            Assert.That(list2.Single(s => s.Id == 2).CurrentPlayers, Is.EqualTo(3));
        });
    }
}
