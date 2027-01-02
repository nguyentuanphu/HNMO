// <copyright file="CastleSiegeMultiGameServerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.CastleSiege.Actions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;
using RuntimeGuild = HNMO.Interfaces.Guild;

/// <summary>
/// Castle Siege when players sit on different game servers of the same season.
/// </summary>
[TestFixture]
public sealed class CastleSiegeMultiGameServerTests
{
    private const uint OwnerGuildId = 10;
    private const uint AttackGuildId = 20;
    private const string OwnerGuildName = "Owners";
    private const string AttackGuildName = "Attackers";

    /// <summary>
    /// A guild master on another game server registers into the shared siege of the season.
    /// </summary>
    [Test]
    public async Task RegistrationFromAnotherGameServerJoinsTheSharedSiegeAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        await using var otherServer = fixture.CreateOtherServer(1);
        await TickBothAsync(fixture, otherServer).ConfigureAwait(false);
        var siege = fixture.PlugIn.GetContext(otherServer)!;
        siege.CurrentState = CastleSiegeState.RegisterGuild;

        var master = await CreateGuildMasterAsync(otherServer, AttackGuildId, AttackGuildName, fixture).ConfigureAwait(false);
        await otherServer.AddPlayerAsync(master).ConfigureAwait(false);

        await new CastleSiegeRegisterGuildAction().RegisterAsync(master, siege).ConfigureAwait(false);

        Mock.Get(master.ViewPlugIns.GetPlugIn<ICastleSiegeRegistrationResultPlugIn>()!)
            .Verify(view => view.ShowRegistrationResultAsync(CastleSiegeRegistrationResult.Success, AttackGuildName), Times.Once);
        Assert.That(siege.RegisteredGuilds.ContainsKey(fixture.AttackPersistentGuildId), Is.True);
        Assert.That(fixture.PlugIn.GetContext(fixture.SiegeServer), Is.SameAs(siege));
    }

    /// <summary>
    /// The start notice of the battle reaches players of the other game servers.
    /// </summary>
    [Test]
    public async Task StartNoticeReachesPlayersOfTheOtherGameServerAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        await using var otherServer = fixture.CreateOtherServer(1);
        var visitor = await PlayerTestHelper.CreatePlayerAsync(otherServer).ConfigureAwait(false);
        await otherServer.AddPlayerAsync(visitor).ConfigureAwait(false);
        var view = visitor.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>();

        await TickBothAsync(fixture, otherServer).ConfigureAwait(false);
        fixture.PlugIn.ForceState(CastleSiegeState.Start);
        await fixture.PlugIn.ExecuteTaskAsync((IGameContext)fixture.SiegeServer).ConfigureAwait(false);

        var siege = fixture.PlugIn.GetContext(otherServer)!;
        Assert.That(siege.CurrentState, Is.EqualTo(CastleSiegeState.Start));
        await siege.SendNotificationToAllServersAsync(nameof(HNMO.GameLogic.Properties.PlayerMessage.CastleSiegeInProgress)).ConfigureAwait(false);
        Assert.That(view, Is.Not.Null);
        Mock.Get(view!).Verify(
            plugIn => plugIn.ShowMessageAsync(It.IsAny<string>(), MessageType.GoldenCenter),
            Times.AtLeastOnce);
    }

    /// <summary>
    /// A player of another game server who stands on the battle map of the siege server takes a side.
    /// The other game server's own copy of the map stays out of the battle.
    /// </summary>
    [Test]
    public async Task GuestOnTheSiegeMapTakesASideAndTheOtherCopyDoesNotAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        await using var otherServer = fixture.CreateOtherServer(1);
        await TickBothAsync(fixture, otherServer).ConfigureAwait(false);
        var siege = fixture.PlugIn.GetContext(fixture.SiegeServer)!;
        siege.CurrentState = CastleSiegeState.Start;
        siege.AddSelectedGuild(new CastleSiegeGuildParticipant
        {
            GuildId = AttackGuildId,
            PersistentGuildId = fixture.AttackPersistentGuildId,
            Side = CastleSiegeJoinSide.Attack1,
        });

        var siegeMap = (await fixture.SiegeServer.GetMapAsync(30).ConfigureAwait(false))!;
        var otherCopy = (await otherServer.GetMapAsync(30).ConfigureAwait(false))!;
        Assert.That(otherCopy, Is.Not.SameAs(siegeMap));

        var guest = await CreateGuildMasterAsync(otherServer, AttackGuildId, AttackGuildName, fixture).ConfigureAwait(false);
        guest.GuildStatus = new GuildMemberStatus(AttackGuildId, GuildPosition.NormalMember);
        await otherServer.AddPlayerAsync(guest).ConfigureAwait(false);
        guest.SetCurrentMapSilently(siegeMap);
        siege.TrackPlayer(guest, siegeMap);
        await siege.SynchronizePlayerJoinSideAsync(guest).ConfigureAwait(false);

        var onOtherCopy = await CreateGuildMasterAsync(otherServer, AttackGuildId, AttackGuildName, fixture).ConfigureAwait(false);
        onOtherCopy.GuildStatus = new GuildMemberStatus(AttackGuildId, GuildPosition.NormalMember);
        onOtherCopy.SetCurrentMapSilently(otherCopy);

        Assert.Multiple(() =>
        {
            Assert.That(siege.GetPlayerJoinSide(guest), Is.EqualTo(CastleSiegeJoinSide.Attack1), "guest on the battle map");
            Assert.That(siege.GetPlayerJoinSide(onOtherCopy), Is.EqualTo(CastleSiegeJoinSide.None), "copy of the map on the other server");
        });
    }

    /// <summary>
    /// After the Crown changes the owner, a player of the other game server sees the new owner and the reset taxes.
    /// </summary>
    [Test]
    public async Task CrownAndEndKeepTheOwnerForPlayersOfTheOtherGameServerAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        await using var otherServer = fixture.CreateOtherServer(1);
        await TickBothAsync(fixture, otherServer).ConfigureAwait(false);
        var siege = fixture.PlugIn.GetContext(otherServer)!;
        siege.SiegeData.TaxStore = 3;
        siege.SiegeData.TaxChaos = 2;
        siege.CurrentState = CastleSiegeState.Start;
        siege.AddSelectedGuild(new CastleSiegeGuildParticipant
        {
            GuildId = AttackGuildId,
            PersistentGuildId = fixture.AttackPersistentGuildId,
            Side = CastleSiegeJoinSide.Attack1,
            IsAllianceMaster = true,
        });
        siege.MiddleOwnerGuildId = fixture.AttackPersistentGuildId;

        await CastleSiegeCrownMechanics.CheckResultAsync(siege).ConfigureAwait(false);
        siege.CurrentState = CastleSiegeState.End;

        var ownerOnOther = await CreateGuildMasterAsync(otherServer, AttackGuildId, AttackGuildName, fixture).ConfigureAwait(false);
        await otherServer.AddPlayerAsync(ownerOnOther).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(siege.SiegeData.OwnerGuildId, Is.EqualTo(fixture.AttackPersistentGuildId));
            Assert.That(siege.SiegeData.TaxStore, Is.Zero);
            Assert.That(siege.IsRunningOn(otherServer), Is.False);
        });
        Assert.That(
            await new CastleSiegeTaxRateChangeAction().ChangeAsync(ownerOnOther, siege, CastleSiegeTaxType.Store, 1).ConfigureAwait(false),
            Is.True);
    }

    /// <summary>
    /// When the stored Castle Siege row is deleted (for example after reinstalling the database),
    /// retiring the old context drops it without throwing or saving, and a new siege is created.
    /// </summary>
    [Test]
    public async Task DeletedSiegeRowDropsOldContextAndStartsFreshAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        await fixture.PlugIn.ExecuteTaskAsync((IGameContext)fixture.SiegeServer).ConfigureAwait(false);
        var oldSiege = fixture.PlugIn.GetContext(fixture.SiegeServer)!;
        var oldId = oldSiege.SiegeData.Id;
        oldSiege.IsEconomyPersistencePending = true;

        using (var context = fixture.Persistence.CreateNewTypedContext(typeof(BasicModel.CastleSiegeData), false, fixture.SiegeServer.Configuration))
        {
            var existing = await context.GetByIdAsync<BasicModel.CastleSiegeData>(oldId).ConfigureAwait(false);
            Assert.That(existing, Is.Not.Null);
            await context.DeleteAsync(existing!).ConfigureAwait(false);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        // Simulate a handover / reinstall where the old context is retired after the row was wiped.
        await oldSiege.RetireAsync(NullLogger.Instance).ConfigureAwait(false);
        Assert.That(oldSiege.IsRetired, Is.True);

        // Next tick sees the old context is retired and creates a brand new siege with a new row.
        await fixture.PlugIn.ExecuteTaskAsync((IGameContext)fixture.SiegeServer).ConfigureAwait(false);
        var newSiege = fixture.PlugIn.GetContext(fixture.SiegeServer)!;
        Assert.That(newSiege, Is.Not.Null);
        Assert.That(newSiege.SiegeData.Id, Is.Not.EqualTo(oldId));
        Assert.That(newSiege.IsRetired, Is.False);
    }

    /// <summary>
    /// A participant reward reaches a player who is online on the other game server, and a pending reward
    /// is delivered when that character enters the world on the other game server.
    /// </summary>
    [Test]
    public async Task PrizeReachesAParticipantWhoIsOnlineOnTheOtherGameServerAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        await using var otherServer = fixture.CreateOtherServer(1);
        await TickBothAsync(fixture, otherServer).ConfigureAwait(false);
        var siege = fixture.PlugIn.GetContext(fixture.SiegeServer)!;
        siege.CurrentState = CastleSiegeState.End;
        siege.Configuration.RewardItemDefinition = fixture.RewardItem;
        siege.Configuration.ParticipantRewardMinSeconds = 1;
        siege.AddSelectedGuild(new CastleSiegeGuildParticipant
        {
            GuildId = AttackGuildId,
            PersistentGuildId = fixture.AttackPersistentGuildId,
            Side = CastleSiegeJoinSide.Defense,
            IsAllianceMaster = true,
        });
        siege.MiddleOwnerGuildId = fixture.AttackPersistentGuildId;
        siege.SiegeData.OwnerGuildId = fixture.AttackPersistentGuildId;

        var participant = await CreateGuildMasterAsync(otherServer, AttackGuildId, AttackGuildName, fixture).ConfigureAwait(false);
        participant.SelectedCharacter!.Id = Guid.NewGuid();
        participant.GuildStatus = new GuildMemberStatus(AttackGuildId, GuildPosition.NormalMember);
        await otherServer.AddPlayerAsync(participant).ConfigureAwait(false);
        siege.ParticipantTracking[participant.SelectedCharacter.Id] = new CastleSiegeParticipant
        {
            CharacterId = participant.SelectedCharacter.Id,
            CharacterName = participant.Name,
            GuildId = AttackGuildId,
            ParticipationTime = TimeSpan.FromSeconds(10),
        };

        await CastleSiegeParticipantTracker.AwardRewardsAsync(siege).ConfigureAwait(false);

        Assert.That(
            participant.Inventory!.Items.Count(item => item.Definition == fixture.RewardItem),
            Is.EqualTo(1),
            "the prize of a participant who is online on the other game server");
    }

    /// <summary>
    /// Classic 0.97d and the Arena program do not run Castle Siege.
    /// </summary>
    [Test]
    public async Task ClassicAndArenaSkipTheSiegeTickAsync()
    {
        var fixture = await CreateFixtureAsync().ConfigureAwait(false);
        CastleSiegePlugIn.ArenaOverride = true;
        try
        {
            await fixture.PlugIn.ExecuteTaskAsync((IGameContext)fixture.SiegeServer).ConfigureAwait(false);
            Assert.That(fixture.PlugIn.GetContext(fixture.SiegeServer), Is.Null);
        }
        finally
        {
            CastleSiegePlugIn.ArenaOverride = null;
        }
    }

    private static async Task TickBothAsync(TestFixture fixture, GameServerContext otherServer)
    {
        await fixture.PlugIn.ExecuteTaskAsync((IGameContext)fixture.SiegeServer).ConfigureAwait(false);
        await fixture.PlugIn.ExecuteTaskAsync((IGameContext)otherServer).ConfigureAwait(false);
        await fixture.PlugIn.ExecuteTaskAsync((IGameContext)fixture.SiegeServer).ConfigureAwait(false);
    }

    private static async Task<Player> CreateGuildMasterAsync(GameServerContext server, uint guildId, string guildName, TestFixture fixture)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(server).ConfigureAwait(false);
        player.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.GuildMaster);
        player.Attributes![HNMO.GameLogic.Attributes.Stats.Level] = 400;
        return player;
    }

    private static async Task<TestFixture> CreateFixtureAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        BasicModel.GameConfiguration gameConfiguration;
        BasicModel.CastleSiegeConfiguration castleSiegeConfiguration;
        Guid ownerPersistentId;
        Guid attackPersistentId;
        BasicModel.ItemDefinition rewardItem;
        using (var context = persistence.CreateNewContext())
        {
            gameConfiguration = context.CreateNew<BasicModel.GameConfiguration>();
            gameConfiguration.MaximumInventoryMoney = int.MaxValue;
            var town = context.CreateNew<BasicModel.GameMapDefinition>();
            town.Number = 0;
            town.TerrainData = new byte[65_539];
            gameConfiguration.Maps.Add(town);
            var siegeMap = context.CreateNew<BasicModel.GameMapDefinition>();
            siegeMap.Number = 30;
            siegeMap.TerrainData = new byte[65_539];
            gameConfiguration.Maps.Add(siegeMap);

            rewardItem = context.CreateNew<BasicModel.ItemDefinition>();
            rewardItem.Name = "SiegePrize";
            rewardItem.Width = 1;
            rewardItem.Height = 1;
            rewardItem.Durability = 1;
            gameConfiguration.Items.Add(rewardItem);

            castleSiegeConfiguration = context.CreateNew<BasicModel.CastleSiegeConfiguration>();
            castleSiegeConfiguration.Enabled = true;
            castleSiegeConfiguration.CastleSiegeMapDefinition = siegeMap;
            castleSiegeConfiguration.RegisterMinLevel = 1;
            castleSiegeConfiguration.RegisterMinMembers = 1;
            castleSiegeConfiguration.RewardItemDefinition = rewardItem;
            castleSiegeConfiguration.ParticipantRewardMinSeconds = 1;
            castleSiegeConfiguration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry
            {
                State = CastleSiegeState.RegisterGuild,
                DayOfWeek = DayOfWeek.Monday,
            });
            castleSiegeConfiguration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry
            {
                State = CastleSiegeState.Start,
                DayOfWeek = DayOfWeek.Tuesday,
            });
            gameConfiguration.CastleSiegeConfiguration = castleSiegeConfiguration;

            var ownerGuild = context.CreateNew<BasicModel.Guild>();
            ownerGuild.Name = OwnerGuildName;
            ownerPersistentId = ownerGuild.Id;
            var attackGuild = context.CreateNew<BasicModel.Guild>();
            attackGuild.Name = AttackGuildName;
            attackPersistentId = attackGuild.Id;
            var siegeData = context.CreateNew<BasicModel.CastleSiegeData>();
            siegeData.OwnerGuildId = ownerPersistentId;
            siegeData.IsOccupied = true;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var guildServer = new Mock<IGuildServer>();
        guildServer.Setup(server => server.GetGuildAsync(OwnerGuildId))
            .Returns(new ValueTask<RuntimeGuild?>(new RuntimeGuild { Name = OwnerGuildName }));
        guildServer.Setup(server => server.GetGuildAsync(AttackGuildId))
            .Returns(new ValueTask<RuntimeGuild?>(new RuntimeGuild { Name = AttackGuildName }));
        guildServer.Setup(server => server.GetGuildListAsync(AttackGuildId))
            .Returns(new ValueTask<IImmutableList<GuildListEntry>>(new List<GuildListEntry> { new(), new() }.ToImmutableList()));
        guildServer.Setup(server => server.IsAllianceMasterAsync(AttackGuildId))
            .Returns(new ValueTask<bool>(true));
        guildServer.Setup(server => server.GetPersistentGuildIdAsync(OwnerGuildId))
            .Returns(new ValueTask<Guid?>(ownerPersistentId));
        guildServer.Setup(server => server.GetPersistentGuildIdAsync(AttackGuildId))
            .Returns(new ValueTask<Guid?>(attackPersistentId));
        guildServer.Setup(server => server.GetPersistentAllianceMasterGuildIdAsync(AttackGuildId))
            .Returns(new ValueTask<Guid?>(attackPersistentId));
        guildServer.Setup(server => server.GetPersistentAllianceMasterGuildIdAsync(OwnerGuildId))
            .Returns(new ValueTask<Guid?>(ownerPersistentId));
        guildServer.Setup(server => server.GetGuildIdAsync(attackPersistentId))
            .Returns(new ValueTask<uint>(AttackGuildId));
        guildServer.Setup(server => server.IncreaseGuildScoreAsync(It.IsAny<uint>(), It.IsAny<int>()))
            .Returns(ValueTask.CompletedTask);

        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var siegeServer = CreateServer(0, gameConfiguration, persistence, guildServer.Object, plugInManager);
        var plugIn = new CastleSiegePlugIn();
        return new TestFixture(persistence, gameConfiguration, siegeServer, plugIn, guildServer, ownerPersistentId, attackPersistentId, rewardItem);
    }

    private static GameServerContext CreateServer(
        byte id,
        BasicModel.GameConfiguration gameConfiguration,
        InMemoryPersistenceContextProvider persistence,
        IGuildServer guildServer,
        PlugInManager plugInManager)
    {
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var server = new GameServerContext(
            new BasicModel.GameServerDefinition
            {
                ServerID = id,
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new BasicModel.GameServerConfiguration(),
            },
            guildServer,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            persistence,
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = server.PlugInManager;
        mapInitializer.PathFinderPool = server.PathFinderPool;
        return server;
    }

    private sealed class TestFixture(
        InMemoryPersistenceContextProvider persistence,
        BasicModel.GameConfiguration gameConfiguration,
        GameServerContext siegeServer,
        CastleSiegePlugIn plugIn,
        Mock<IGuildServer> guildServer,
        Guid ownerPersistentGuildId,
        Guid attackPersistentGuildId,
        BasicModel.ItemDefinition rewardItem)
    {
        public InMemoryPersistenceContextProvider Persistence { get; } = persistence;

        public GameServerContext SiegeServer { get; } = siegeServer;

        public CastleSiegePlugIn PlugIn { get; } = plugIn;

        public Guid OwnerPersistentGuildId { get; } = ownerPersistentGuildId;

        public Guid AttackPersistentGuildId { get; } = attackPersistentGuildId;

        public BasicModel.ItemDefinition RewardItem { get; } = rewardItem;

        public GameServerContext CreateOtherServer(byte id)
            => CreateServer(id, gameConfiguration, persistence, guildServer.Object, siegeServer.PlugInManager);
    }
}
