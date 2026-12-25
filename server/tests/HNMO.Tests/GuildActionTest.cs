// <copyright file="GuildActionTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler.Guild;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Persistence.BasicModel;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using ViewGuildRelationshipRequestType = HNMO.GameLogic.Views.Guild.GuildRelationshipRequestType;
using ViewGuildRelationshipType = HNMO.GameLogic.Views.Guild.GuildRelationshipType;

/// <summary>
/// Tests the guild player actions.
/// </summary>
[TestFixture]
public class GuildActionTest : GuildTestBase
{
    private Player _guildMasterPlayer = null!;
    private Player _player = null!;

    /// <inheritdoc/>
    [SetUp]
    public override async ValueTask SetupAsync()
    {
        await base.SetupAsync().ConfigureAwait(false);

        var gameServerContext = this.CreateGameServer();
        this._guildMasterPlayer = await PlayerTestHelper.CreatePlayerAsync(gameServerContext).ConfigureAwait(false);
        this._guildMasterPlayer.SelectedCharacter!.Id = this.GuildMaster.Id;
        this._guildMasterPlayer.SelectedCharacter.Name = this.GuildMaster.Name;
        await this.GuildServer.PlayerEnteredGameAsync(this.GuildMaster.Id, this.GuildMaster.Name, 0).ConfigureAwait(false);
        this._guildMasterPlayer.Attributes![Stats.Level] = 100;
        this._player = await PlayerTestHelper.CreatePlayerAsync(gameServerContext).ConfigureAwait(false);
        await this._player.CurrentMap!.AddAsync(this._guildMasterPlayer).ConfigureAwait(false);
        this._player.SelectedCharacter!.Name = "Player";
        this._player.SelectedCharacter.Id = Guid.NewGuid();
        this._player.Attributes![Stats.Level] = 20;
    }

    /// <inheritdoc />
    protected override void SetupGameServer(Mock<IGameServer> gameServer)
    {
        base.SetupGameServer(gameServer);
        gameServer.Setup(gs => gs.AssignGuildToPlayerAsync(It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Callback((string name, GuildMemberStatus status) =>
            {
                if (this._player?.Name == name)
                {
                    this._player.GuildStatus = status;
                }

                if (this._guildMasterPlayer?.Name == name)
                {
                    this._guildMasterPlayer.GuildStatus = status;
                }
            });
    }

    /// <summary>
    /// Tests if a guild request from a player to a guild master gets forwarded to the guild masters view.
    /// </summary>
    [Test]
    public async ValueTask GuildRequestAsync()
    {
        var guildRequestAction = new GuildRequestAction();
        await guildRequestAction.RequestGuildAsync(this._player, this._guildMasterPlayer.Id).ConfigureAwait(false);
        Assert.That(this._guildMasterPlayer.LastGuildRequester, Is.SameAs(this._player));
        Mock.Get(this._guildMasterPlayer.ViewPlugIns.GetPlugIn<IShowGuildJoinRequestPlugIn>()!).Verify(g => g!.ShowGuildJoinRequestAsync(this._player), Times.Once);
    }

    /// <summary>
    /// Tests if the guild member object gets created when the guild master accepts the request.
    /// </summary>
    [Test]
    public async ValueTask GuildRequestAcceptAsync()
    {
        await this.RequestGuildAndRespondAsync(true).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus, Is.Not.Null);
        Assert.That(this._player.GuildStatus!.GuildId, Is.Not.EqualTo(0));
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildJoinResponsePlugIn>()!).Verify(g => g!.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.Accepted), Times.Once);
    }

    /// <summary>
    /// Tests if the guild member objects does not get created when the guild master refuses the request.
    /// </summary>
    [Test]
    public async ValueTask GuildRequestRefuseAsync()
    {
        await this.RequestGuildAndRespondAsync(false).ConfigureAwait(false);
        Assert.That(this._player.GuildStatus, Is.Null);
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildJoinResponsePlugIn>()!).Verify(g => g!.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.Refused), Times.Once);
    }

    /// <summary>
    /// Tests if the guild creation dialog gets displayed when a player requests it.
    /// </summary>
    [Test]
    public async ValueTask GuildCreationDialogAsync()
    {
        var action = new GuildMasterAnswerAction();
        this._player.OpenedNpc = new NonPlayerCharacter(null!, null!, null!);
        await action.ProcessAnswerAsync(this._player, GuildMasterAnswerAction.Answer.ShowDialog).ConfigureAwait(false);
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IShowGuildCreationDialogPlugIn>()!).Verify(g => g!.ShowGuildCreationDialogAsync(), Times.Once());
    }

    /// <summary>
    /// Tests if a guild does get created correctly, when a player executes the creation action.
    /// </summary>
    [Test]
    public async ValueTask GuildCreateAsync()
    {
        this._player.Attributes![Stats.Level] = 150;
        var action = new GuildCreateAction();
        await action.CreateGuildAsync(this._player, "Foobar2", []).ConfigureAwait(false);
        Assert.That(this._player.GuildStatus, Is.Not.Null);
        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.GuildMaster));
        var context = this.PersistenceContextProvider.CreateNewGuildContext();
        var newGuild = (await context.GetAsync<DataModel.Entities.Guild>().ConfigureAwait(false)).First(g => g.Name == "Foobar2");
        Assert.That(newGuild.Members.Any(m => m.Id == this._player.SelectedCharacter!.Id), Is.True);
    }

    /// <summary>
    /// A guild can't be created below the level the guild master asks for, even when the creation
    /// request is sent without asking him.
    /// </summary>
    [Test]
    public async ValueTask GuildCreateBelowMinimumLevelIsRejectedAsync()
    {
        this._player.Attributes![Stats.Level] = 149;

        await new GuildCreateAction().CreateGuildAsync(this._player, "Foobar3", []).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus, Is.Null);
        var context = this.PersistenceContextProvider.CreateNewGuildContext();
        Assert.That((await context.GetAsync<DataModel.Entities.Guild>().ConfigureAwait(false)).Any(g => g.Name == "Foobar3"), Is.False);
    }

    /// <summary>
    /// A guild member can't create another guild.
    /// </summary>
    [Test]
    public async ValueTask GuildCreateByAGuildMemberIsRejectedAsync()
    {
        Assert.That(this._guildMasterPlayer.GuildStatus, Is.Not.Null, "test setup");

        await new GuildCreateAction().CreateGuildAsync(this._guildMasterPlayer, "Foobar4", []).ConfigureAwait(false);

        var context = this.PersistenceContextProvider.CreateNewGuildContext();
        Assert.That((await context.GetAsync<DataModel.Entities.Guild>().ConfigureAwait(false)).Any(g => g.Name == "Foobar4"), Is.False);
    }

    /// <summary>
    /// When the requester is busy (e.g. in a trade) by the time the guild master accepts, the request is
    /// refused - not answered with "busy" and accepted anyway.
    /// </summary>
    [Test]
    public async ValueTask GuildRequestAcceptWhileRequesterIsBusyIsRefusedAsync()
    {
        await new GuildRequestAction().RequestGuildAsync(this._player, this._guildMasterPlayer.Id).ConfigureAwait(false);
        Assert.That(await this._player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True, "test setup");

        await new GuildRequestAnswerAction().AnswerRequestAsync(this._guildMasterPlayer, this._guildMasterPlayer.LastGuildRequestDetails.RequesterId, true).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus, Is.Null);
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildJoinResponsePlugIn>()!).Verify(g => g!.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.Accepted), Times.Never);
    }

    /// <summary>
    /// Tests that a guild with an empty or whitespace-only name isn't created.
    /// </summary>
    /// <param name="guildName">The requested guild name.</param>
    [TestCase("")]
    [TestCase("   ")]
    public async ValueTask GuildCreateWithEmptyNameIsRejectedAsync(string guildName)
    {
        var action = new GuildCreateAction();
        await action.CreateGuildAsync(this._player, guildName, []).ConfigureAwait(false);
        Assert.That(this._player.GuildStatus, Is.Null);
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IShowGuildCreateResultPlugIn>()!)
            .Verify(v => v!.ShowGuildCreateResultAsync(GuildCreateErrorDetail.GuildAlreadyExist), Times.Once());
        var context = this.PersistenceContextProvider.CreateNewGuildContext();
        Assert.That((await context.GetAsync<DataModel.Entities.Guild>().ConfigureAwait(false)).Any(g => g.Name == guildName), Is.False);
    }

    /// <summary>
    /// Tests if the guild list request gets answered correctly.
    /// </summary>
    [Test]
    public async ValueTask GetGuildListAsync()
    {
        await this.RequestGuildAndRespondAsync(true).ConfigureAwait(false);
        var action = new GuildListRequestAction();
        await action.RequestGuildListAsync(this._player).ConfigureAwait(false);
        var guildList = await this.GuildServer.GetGuildListAsync(this._player.GuildStatus!.GuildId).ConfigureAwait(false);
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IShowGuildListPlugIn>()!)
            .Verify(v => v!.ShowGuildListAsync(
                It.Is<IReadOnlyCollection<GuildListEntry>>(list => list.Any(entry => entry.PlayerName == this._player.SelectedCharacter!.Name)),
                It.Is<Interfaces.Guild>(g => g.Name == GuildName)), Times.Once());
        Assert.That(guildList.Any(entry => entry.PlayerName == this._player.SelectedCharacter!.Name), Is.True);
    }

    /// <summary>
    /// Verifies the configured limit before forwarding an alliance request and completing consent.
    /// </summary>
    /// <param name="maximumSize">The configured maximum; zero means unlimited.</param>
    /// <param name="existingAlliance">Whether the requester already leads a two-guild alliance.</param>
    /// <param name="allowed">Whether adding the target fits within the limit.</param>
    [TestCase(0, false, true)]
    [TestCase(1, false, false)]
    [TestCase(2, false, true)]
    [TestCase(0, true, true)]
    [TestCase(2, true, false)]
    [TestCase(3, true, true)]
    public async ValueTask AllianceRequestHonorsConfiguredSizeAsync(int maximumSize, bool existingAlliance, bool allowed)
    {
        var memberGuildId = await this.CreateSecondGuildForPlayerAsync().ConfigureAwait(false);
        var masterGuildId = await this.GuildServer.GetGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        this._guildMasterPlayer.GuildStatus = new GuildMemberStatus(masterGuildId, GuildPosition.GuildMaster);
        this._player.GuildStatus = new GuildMemberStatus(memberGuildId, GuildPosition.GuildMaster);
        this._player.Attributes!.AddElement(new SimpleElement(maximumSize, AggregateType.AddRaw), Stats.MaximumAllianceSize);
        var expectedGuildIds = new List<uint> { memberGuildId };
        if (existingAlliance)
        {
            using var context = this.PersistenceContextProvider.CreateNewContext();
            var existingMaster = context.CreateNew<DataModel.Entities.Character>();
            existingMaster.Name = "ExistingMaster";
            await this.GuildServer.CreateGuildAsync("Existing", existingMaster.Name, existingMaster.Id, new byte[16], 0).ConfigureAwait(false);
            var existingGuildId = await this.GuildServer.GetGuildIdByNameAsync("Existing").ConfigureAwait(false);
            Assert.That(await this.GuildServer.CreateAllianceAsync(memberGuildId, existingGuildId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
            expectedGuildIds.Add(existingGuildId);
        }

        var action = new GuildRelationshipChangeAction();

        await action.RequestAsync(this._player, this._guildMasterPlayer.Id, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join).ConfigureAwait(false);

        Mock.Get(this._guildMasterPlayer.ViewPlugIns.GetPlugIn<IShowGuildRelationshipRequestPlugIn>()!)
            .Verify(view => view.ShowRequestAsync(this._player, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join), allowed ? Times.Once() : Times.Never());
        if (!allowed)
        {
            Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!)
                .Verify(view => view.ShowResultAsync(ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join, GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached, this._guildMasterPlayer.Id), Times.Once);
            Assert.That(this._guildMasterPlayer.PendingAllianceRequest, Is.EqualTo(default((Player?, ViewGuildRelationshipType, ViewGuildRelationshipRequestType))));
            var alliance = await this.GuildServer.GetAllianceGuildsAsync(memberGuildId).ConfigureAwait(false);
            Assert.That(alliance.Select(guild => guild.Id), Is.EquivalentTo(existingAlliance ? expectedGuildIds : []));
            return;
        }

        await action.ProcessResponseAsync(this._guildMasterPlayer, this._player.Id, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join, true).ConfigureAwait(false);
        expectedGuildIds.Add(masterGuildId);
        Assert.That(
            (await this.GuildServer.GetAllianceGuildsAsync(memberGuildId).ConfigureAwait(false)).Select(guild => guild.Id),
            Is.EquivalentTo(expectedGuildIds));
    }

    /// <summary>
    /// A second relationship request doesn't replace the one which the guild master is still asked about: its
    /// requester is told that the request is cancelled, and the answer still counts for the first one.
    /// </summary>
    [Test]
    public async ValueTask SecondRelationshipRequestKeepsThePendingOneAsync()
    {
        var memberGuildId = await this.CreateSecondGuildForPlayerAsync().ConfigureAwait(false);
        var masterGuildId = await this.GuildServer.GetGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        this._guildMasterPlayer.GuildStatus = new GuildMemberStatus(masterGuildId, GuildPosition.GuildMaster);
        this._player.GuildStatus = new GuildMemberStatus(memberGuildId, GuildPosition.GuildMaster);
        var firstRequester = await PlayerTestHelper.CreatePlayerAsync(this._guildMasterPlayer.GameContext).ConfigureAwait(false);
        firstRequester.GuildStatus = new GuildMemberStatus(4711, GuildPosition.GuildMaster);
        var firstRequest = ((Player?)firstRequester, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join);
        this._guildMasterPlayer.PendingAllianceRequest = firstRequest;
        this._guildMasterPlayer.PendingAllianceRequestDetails = (DateTime.UtcNow, firstRequester.Id);

        await new GuildRelationshipChangeAction().RequestAsync(this._player, this._guildMasterPlayer.Id, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join).ConfigureAwait(false);

        Assert.That(this._guildMasterPlayer.PendingAllianceRequest, Is.EqualTo(firstRequest));
        Mock.Get(this._guildMasterPlayer.ViewPlugIns.GetPlugIn<IShowGuildRelationshipRequestPlugIn>()!)
            .Verify(view => view.ShowRequestAsync(It.IsAny<Player>(), It.IsAny<ViewGuildRelationshipType>(), It.IsAny<ViewGuildRelationshipRequestType>()), Times.Never);
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!)
            .Verify(view => view.ShowResultAsync(ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join, GuildRelationshipChangeResultType.RequestCancelled, this._guildMasterPlayer.Id), Times.Once);
    }

    /// <summary>
    /// A request whose requester left the game or its guild doesn't block the guild master for the next one.
    /// </summary>
    /// <param name="disconnected">If set to <c>true</c>, the first requester left the game; Otherwise, it left its guild.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask RelationshipRequestReplacesAVoidOneAsync(bool disconnected)
    {
        var memberGuildId = await this.CreateSecondGuildForPlayerAsync().ConfigureAwait(false);
        var masterGuildId = await this.GuildServer.GetGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        this._guildMasterPlayer.GuildStatus = new GuildMemberStatus(masterGuildId, GuildPosition.GuildMaster);
        this._player.GuildStatus = new GuildMemberStatus(memberGuildId, GuildPosition.GuildMaster);
        var firstRequester = await PlayerTestHelper.CreatePlayerAsync(this._guildMasterPlayer.GameContext).ConfigureAwait(false);
        this._guildMasterPlayer.PendingAllianceRequest = (firstRequester, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join);
        if (disconnected)
        {
            firstRequester.GuildStatus = new GuildMemberStatus(4711, GuildPosition.GuildMaster);
            Assert.That(await firstRequester.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false), Is.True);
        }

        await new GuildRelationshipChangeAction().RequestAsync(this._player, this._guildMasterPlayer.Id, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join).ConfigureAwait(false);

        Assert.That(this._guildMasterPlayer.PendingAllianceRequest, Is.EqualTo(((Player?)this._player, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join)));
    }

    /// <summary>
    /// A guild master who doesn't answer a join request is asked about the next one after a while. The late answer to
    /// the first request then doesn't count for the second one.
    /// </summary>
    [Test]
    public async ValueTask UnansweredJoinRequestIsReplacedAfterAWhileAsync()
    {
        var firstRequester = await this.CreateOtherRequesterAsync().ConfigureAwait(false);
        var requestAction = new GuildRequestAction();
        var answerAction = new GuildRequestAnswerAction();
        await requestAction.RequestGuildAsync(firstRequester, this._guildMasterPlayer.Id).ConfigureAwait(false);

        await requestAction.RequestGuildAsync(this._player, this._guildMasterPlayer.Id).ConfigureAwait(false);
        Assert.That(this._guildMasterPlayer.LastGuildRequester, Is.SameAs(firstRequester), "still time to answer");

        this._guildMasterPlayer.LastGuildRequestDetails = (DateTime.UtcNow - GuildRequestAction.AnswerTimeLimit, firstRequester.Id);
        await requestAction.RequestGuildAsync(this._player, this._guildMasterPlayer.Id).ConfigureAwait(false);
        Assert.That(this._guildMasterPlayer.LastGuildRequester, Is.SameAs(this._player));

        await answerAction.AnswerRequestAsync(this._guildMasterPlayer, firstRequester.Id, true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this._guildMasterPlayer.LastGuildRequester, Is.SameAs(this._player));
            Assert.That(this._player.GuildStatus, Is.Null);
            Assert.That(firstRequester.GuildStatus, Is.Null);
        });

        await answerAction.AnswerRequestAsync(this._guildMasterPlayer, this._player.Id, true).ConfigureAwait(false);
        Assert.That(this._player.GuildStatus, Is.Not.Null);
    }

    /// <summary>
    /// The same for requests about alliances and hostilities. The guild master can also send own requests again.
    /// </summary>
    [Test]
    public async ValueTask UnansweredRelationshipRequestIsReplacedAfterAWhileAsync()
    {
        var memberGuildId = await this.CreateSecondGuildForPlayerAsync().ConfigureAwait(false);
        var masterGuildId = await this.GuildServer.GetGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        this._guildMasterPlayer.GuildStatus = new GuildMemberStatus(masterGuildId, GuildPosition.GuildMaster);
        this._player.GuildStatus = new GuildMemberStatus(memberGuildId, GuildPosition.GuildMaster);
        var firstRequester = await this.CreateOtherRequesterAsync().ConfigureAwait(false);
        firstRequester.GuildStatus = new GuildMemberStatus(4711, GuildPosition.GuildMaster);
        this._guildMasterPlayer.PendingAllianceRequest = (firstRequester, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join);
        this._guildMasterPlayer.PendingAllianceRequestDetails = (DateTime.UtcNow - GuildRequestAction.AnswerTimeLimit, firstRequester.Id);
        var action = new GuildRelationshipChangeAction();

        await action.RequestAsync(this._guildMasterPlayer, this._player.Id, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join).ConfigureAwait(false);
        Assert.That(this._player.PendingAllianceRequest.Player, Is.SameAs(this._guildMasterPlayer));
        this._player.PendingAllianceRequest = default;

        await action.RequestAsync(this._player, this._guildMasterPlayer.Id, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join).ConfigureAwait(false);
        Assert.That(this._guildMasterPlayer.PendingAllianceRequest.Player, Is.SameAs(this._player));

        await action.ProcessResponseAsync(this._guildMasterPlayer, firstRequester.Id, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join, true).ConfigureAwait(false);
        Assert.That(this._guildMasterPlayer.PendingAllianceRequest.Player, Is.SameAs(this._player));
        Assert.That((await this.GuildServer.GetGuildAsync(masterGuildId).ConfigureAwait(false))!.Hostility, Is.Null);

        await action.ProcessResponseAsync(this._guildMasterPlayer, this._player.Id, ViewGuildRelationshipType.Hostility, ViewGuildRelationshipRequestType.Join, true).ConfigureAwait(false);
        Assert.That((await this.GuildServer.GetGuildAsync(masterGuildId).ConfigureAwait(false))!.Hostility?.Name, Is.EqualTo("SecondGuild"));
    }

    /// <summary>
    /// Requests which wait for an answer end when the asked character leaves the world. Otherwise, they would block
    /// the requests to the next character of the same connection.
    /// </summary>
    [Test]
    public async ValueTask PendingRequestsEndWhenTheAskedCharacterLeavesTheWorldAsync()
    {
        this._guildMasterPlayer.PendingAllianceRequest = (this._player, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join);
        this._guildMasterPlayer.LastGuildRequester = this._player;
        this._guildMasterPlayer.LastPartyRequester = this._player;

        await this._guildMasterPlayer.SetSelectedCharacterAsync(null).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this._guildMasterPlayer.PendingAllianceRequest, Is.EqualTo(default((Player?, ViewGuildRelationshipType, ViewGuildRelationshipRequestType))));
            Assert.That(this._guildMasterPlayer.LastGuildRequester, Is.Null);
            Assert.That(this._guildMasterPlayer.LastPartyRequester, Is.Null);
        });
    }

    /// <summary>
    /// The guild master can get further join requests after answering one whose requester left the game or joined
    /// another guild in the meantime.
    /// </summary>
    /// <param name="hasLeft">If set to <c>true</c>, the requester left the game; Otherwise, it has a guild.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask AnswerToAnOutdatedJoinRequestFreesTheGuildMasterAsync(bool hasLeft)
    {
        await new GuildRequestAction().RequestGuildAsync(this._player, this._guildMasterPlayer.Id).ConfigureAwait(false);
        if (hasLeft)
        {
            await this._player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        }
        else
        {
            this._player.GuildStatus = new GuildMemberStatus(4711, GuildPosition.NormalMember);
        }

        await new GuildRequestAnswerAction().AnswerRequestAsync(this._guildMasterPlayer, this._guildMasterPlayer.LastGuildRequestDetails.RequesterId, true).ConfigureAwait(false);

        Assert.That(this._guildMasterPlayer.LastGuildRequester, Is.Null);
    }

    /// <summary>
    /// Verifies that a member-guild master cannot remove another guild from the alliance.
    /// </summary>
    [Test]
    public async ValueTask NonAllianceMasterCannotRemoveAllianceGuildAsync()
    {
        var memberGuildId = await this.CreateSecondGuildForPlayerAsync().ConfigureAwait(false);
        var masterGuildId = await this.GuildServer.GetGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        Assert.That(await this.GuildServer.CreateAllianceAsync(masterGuildId, memberGuildId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        this._player.GuildStatus = new GuildMemberStatus(memberGuildId, GuildPosition.GuildMaster);

        await new GuildRelationshipChangeAction().RequestLeaveAllianceAsync(this._player, GuildName).ConfigureAwait(false);

        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!)
            .Verify(view => view.ShowResultAsync(ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.NoAuthorization, null), Times.Once);
        Assert.That(
            (await this.GuildServer.GetAllianceGuildsAsync(masterGuildId).ConfigureAwait(false)).Select(guild => guild.Id),
            Is.EquivalentTo(new[] { masterGuildId, memberGuildId }));
    }

    /// <summary>
    /// The master of an alliance can remove a guild of its own alliance, but no guild and no master of another one.
    /// </summary>
    /// <param name="target">The name of the guild which should be removed.</param>
    /// <param name="isRemoved">If set to <c>true</c>, the guild is expected to be removed.</param>
    [TestCase("OwnMember", true)]
    [TestCase("Foreign", false)]
    [TestCase("ForeignMember", false)]
    [TestCase("Unknown", false)]
    public async ValueTask AllianceMasterRemovesOnlyGuildsOfTheOwnAllianceAsync(string target, bool isRemoved)
    {
        var masterGuildId = await this.CreateSecondGuildForPlayerAsync().ConfigureAwait(false);
        var ownMember = await CreateGuildAsync("OwnMember").ConfigureAwait(false);
        var foreignMaster = await CreateGuildAsync("Foreign").ConfigureAwait(false);
        var foreignMember = await CreateGuildAsync("ForeignMember").ConfigureAwait(false);
        Assert.That(await this.GuildServer.CreateAllianceAsync(masterGuildId, ownMember).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await this.GuildServer.CreateAllianceAsync(foreignMaster, foreignMember).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        this._player.GuildStatus = new GuildMemberStatus(masterGuildId, GuildPosition.GuildMaster);

        await new GuildRelationshipChangeAction().RequestLeaveAllianceAsync(this._player, target).ConfigureAwait(false);

        var own = await this.GuildServer.GetAllianceGuildsAsync(masterGuildId).ConfigureAwait(false);
        var foreign = await this.GuildServer.GetAllianceGuildsAsync(foreignMaster).ConfigureAwait(false);
        Assert.That(own.Select(guild => guild.Id), Is.EquivalentTo(isRemoved ? Array.Empty<uint>() : new[] { masterGuildId, ownMember }));
        Assert.That(foreign.Select(guild => guild.Id), Is.EquivalentTo(new[] { foreignMaster, foreignMember }));
        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!)
            .Verify(view => view.ShowResultAsync(ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.NoAuthorization, null), isRemoved ? Times.Never() : Times.Once());

        async ValueTask<uint> CreateGuildAsync(string name)
        {
            using var context = this.PersistenceContextProvider.CreateNewContext();
            var master = context.CreateNew<DataModel.Entities.Character>();
            master.Name = "M" + name;
            await this.GuildServer.CreateGuildAsync(name, master.Name, master.Id, new byte[16], 0).ConfigureAwait(false);
            return await this.GuildServer.GetGuildIdByNameAsync(name).ConfigureAwait(false);
        }
    }

    private async ValueTask<Player> CreateOtherRequesterAsync()
    {
        var requester = await PlayerTestHelper.CreatePlayerAsync(this._guildMasterPlayer.GameContext).ConfigureAwait(false);
        await this._player.CurrentMap!.AddAsync(requester).ConfigureAwait(false);
        requester.SelectedCharacter!.Name = "Other";
        requester.SelectedCharacter.Id = Guid.NewGuid();
        requester.Attributes![Stats.Level] = 20;
        Assert.That(requester.Id, Is.Not.EqualTo(this._player.Id));
        return requester;
    }

    private async ValueTask<uint> CreateSecondGuildForPlayerAsync()
    {
        const string secondGuildName = "SecondGuild";
        using var context = this.PersistenceContextProvider.CreateNewContext();
        var character = context.CreateNew<DataModel.Entities.Character>();
        character.Name = this._player.Name;
        this._player.SelectedCharacter!.Id = character.Id;
        await this.GuildServer.CreateGuildAsync(secondGuildName, character.Name, character.Id, new byte[16], 0).ConfigureAwait(false);
        return await this.GuildServer.GetGuildIdByNameAsync(secondGuildName).ConfigureAwait(false);
    }

    private async ValueTask RequestGuildAndRespondAsync(bool acceptRequest)
    {
        var guildRequestAction = new GuildRequestAction();
        await guildRequestAction.RequestGuildAsync(this._player, this._guildMasterPlayer.Id).ConfigureAwait(false);
        var guildResponseAction = new GuildRequestAnswerAction();
        await guildResponseAction.AnswerRequestAsync(this._guildMasterPlayer, this._guildMasterPlayer.LastGuildRequestDetails.RequesterId, acceptRequest).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that the guild master can promote a member to battle master.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignPromoteToBattleMasterAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);

        var guildList = await this.GuildServer.GetGuildListAsync(this._player.GuildStatus!.GuildId).ConfigureAwait(false);
        var entry = guildList.First(e => e.PlayerName == this._player.SelectedCharacter!.Name);
        Assert.Multiple(() =>
        {
            Assert.That(entry.PlayerPosition, Is.EqualTo(GuildPosition.BattleMaster));
            Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.BattleMaster));
        });
    }

    /// <summary>
    /// Tests that the guild master can promote a member to assistant master and demote back to normal member.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignPromoteAndDemoteAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.AssistantMaster).ConfigureAwait(false);
        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.AssistantMaster));

        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.NormalMember).ConfigureAwait(false);
        var guildList = await this.GuildServer.GetGuildListAsync(this._player.GuildStatus!.GuildId).ConfigureAwait(false);
        var entry = guildList.First(e => e.PlayerName == this._player.SelectedCharacter!.Name);
        Assert.Multiple(() =>
        {
            Assert.That(entry.PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
        });
    }

    /// <summary>
    /// Tests that a non-master cannot assign roles.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignNonMasterRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._player, this._guildMasterPlayer.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);

        Assert.That(this._guildMasterPlayer.GuildStatus!.Position, Is.EqualTo(GuildPosition.GuildMaster));
    }

    /// <summary>
    /// Tests that promotion to guild master (leadership transfer) is rejected.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignMasterTransferRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.GuildMaster).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that an undefined position is rejected.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignInvalidPositionRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.Undefined).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that assigning a role to an offline player is rejected.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignOfflineTargetRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, "NobodyOnline", GuildPosition.BattleMaster).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that assigning a role to a player of another guild (or no guild) is rejected.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignDifferentGuildTargetRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var outsider = await PlayerTestHelper.CreatePlayerAsync(this._guildMasterPlayer.GameContext).ConfigureAwait(false);
        outsider.SelectedCharacter!.Name = "Outsider";

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, "Outsider", GuildPosition.BattleMaster).ConfigureAwait(false);

        Assert.That(outsider.GuildStatus, Is.Null);
        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that the guild master cannot change its own role.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignSelfRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._guildMasterPlayer.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);

        Assert.That(this._guildMasterPlayer.GuildStatus!.Position, Is.EqualTo(GuildPosition.GuildMaster));
    }

    /// <summary>
    /// Tests that a relationship request from a non-master fails gracefully instead of throwing.
    /// </summary>
    [Test]
    public async ValueTask GuildRelationshipRequestNonMasterReturnsNoAuthorizationAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var action = new GuildRelationshipChangeAction();
        await action.RequestAsync(this._player, this._guildMasterPlayer.Id, ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join).ConfigureAwait(false);

        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!)
            .Verify(v => v!.ShowResultAsync(ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Join, GuildRelationshipChangeResultType.NoAuthorization, this._guildMasterPlayer.Id), Times.Once());
    }

    /// <summary>
    /// Tests that leaving an alliance without being in a guild fails gracefully instead of throwing.
    /// </summary>
    [Test]
    public async ValueTask GuildRelationshipLeaveWithoutGuildReturnsGracefullyAsync()
    {
        var action = new GuildRelationshipChangeAction();
        await action.RequestLeaveAllianceAsync(this._player).ConfigureAwait(false);

        Mock.Get(this._player.ViewPlugIns.GetPlugIn<IGuildRelationshipChangeResultPlugIn>()!)
            .Verify(v => v!.ShowResultAsync(ViewGuildRelationshipType.Alliance, ViewGuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.Failed, (ushort?)0), Times.Once());
    }

    /// <summary>
    /// Tests that the guild list is ordered by rank (master, assistant, battle master, normal) and then by name.
    /// </summary>
    [Test]
    public async ValueTask GuildListIsOrderedByRankAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "ZedNormal", GuildPosition.NormalMember, 0).ConfigureAwait(false);
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "AmyAssistant", GuildPosition.AssistantMaster, 0).ConfigureAwait(false);

        var roleAssignAction = new GuildRoleAssignAction();
        await roleAssignAction.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);

        var listAction = new GuildListRequestAction();
        await listAction.RequestGuildListAsync(this._guildMasterPlayer).ConfigureAwait(false);

        Mock.Get(this._guildMasterPlayer.ViewPlugIns.GetPlugIn<IShowGuildListPlugIn>()!)
            .Verify(v => v!.ShowGuildListAsync(
                It.Is<IReadOnlyCollection<GuildListEntry>>(list => list.Select(e => e.PlayerName).SequenceEqual(new[] { "GuildMaster", "AmyAssistant", "Player", "ZedNormal" })),
                It.IsAny<Interfaces.Guild>()), Times.Once());
    }

    /// <summary>
    /// Tests that registering the same guild member twice does not duplicate guild broadcasts.
    /// </summary>
    [Test]
    public async ValueTask GuildMemberRegistrationIsIdempotentAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        var context = (GameServerContext)this._guildMasterPlayer.GameContext;
        var guildId = this._guildMasterPlayer.GuildStatus!.GuildId;
        await context.RegisterGuildMemberAsync(this._player).ConfigureAwait(false);
        await context.RegisterGuildMemberAsync(this._player).ConfigureAwait(false);

        var visits = 0;
        await context.ForEachGuildPlayerAsync(guildId, p =>
        {
            if (ReferenceEquals(p, this._player))
            {
                visits++;
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        Assert.That(visits, Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that a member which is offline (or on another game server) can be promoted.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignOfflineMemberPromotedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "RemoteMember", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, "RemoteMember", GuildPosition.BattleMaster).ConfigureAwait(false);

        var entry = (await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).First(e => e.PlayerName == "RemoteMember");
        Assert.That(entry.PlayerPosition, Is.EqualTo(GuildPosition.BattleMaster));
    }

    /// <summary>
    /// Tests that a second assistant master is rejected while one already exists.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignSecondAssistantRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "ExistingAssistant", GuildPosition.AssistantMaster, 0).ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.AssistantMaster).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that a second battle master is rejected once the limit for the master's level is reached,
    /// and that demotion is still allowed at the limit.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignBattleMasterOverLimitRejectedAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        this._guildMasterPlayer.Attributes![Stats.Level] = 100; // Limit: (100 / 200) + 1 = 1.
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "RemoteMember", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);
        await action.AssignRoleAsync(this._guildMasterPlayer, "RemoteMember", GuildPosition.BattleMaster).ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.BattleMaster));
            Assert.That(members.First(e => e.PlayerName == "RemoteMember").PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));
        });

        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.NormalMember).ConfigureAwait(false);
        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that the battle master limit scales with the guild master's level (integer division boundaries).
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignBattleMasterLimitBoundaryAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "RemoteMember", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        this._guildMasterPlayer.Attributes![Stats.Level] = 199; // Limit: (199 / 200) + 1 = 1.
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);
        await action.AssignRoleAsync(this._guildMasterPlayer, "RemoteMember", GuildPosition.BattleMaster).ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.First(e => e.PlayerName == "RemoteMember").PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));

        this._guildMasterPlayer.Attributes![Stats.Level] = 200; // Limit: (200 / 200) + 1 = 2.
        await action.AssignRoleAsync(this._guildMasterPlayer, "RemoteMember", GuildPosition.BattleMaster).ConfigureAwait(false);

        members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.First(e => e.PlayerName == "RemoteMember").PlayerPosition, Is.EqualTo(GuildPosition.BattleMaster));
    }

    /// <summary>
    /// Tests that the master's master level counts towards the battle master limit.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignBattleMasterLimitIncludesMasterLevelAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "RemoteMember", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        // Total 200 (100 level + 100 master level): limit (200 / 200) + 1 = 2.
        this._guildMasterPlayer.Attributes![Stats.Level] = 100;
        this._guildMasterPlayer.Attributes![Stats.MasterLevel] = 100;

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);
        await action.AssignRoleAsync(this._guildMasterPlayer, "RemoteMember", GuildPosition.BattleMaster).ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.First(e => e.PlayerName == "RemoteMember").PlayerPosition, Is.EqualTo(GuildPosition.BattleMaster));
    }

    /// <summary>
    /// Tests that a type 3 request enforces the role limits like any other known type.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignHandlerTypeThreeEnforcesLimitsAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        this._guildMasterPlayer.Attributes![Stats.Level] = 100; // Limit 1.
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "RemoteBM", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);

        var buffer = new byte[GuildRoleAssignRequest.Length];
        buffer[0] = 0xC1;
        buffer[1] = (byte)buffer.Length;
        buffer[2] = GuildRoleAssignRequest.Code;
        buffer[3] = (byte)GuildRoleAssignType.Direct;
        buffer[4] = (byte)GuildMemberRole.BattleMaster;
        var nameBytes = System.Text.Encoding.UTF8.GetBytes("RemoteBM");
        Array.Copy(nameBytes, 0, buffer, 5, nameBytes.Length);

        var handler = new GuildRoleAssignHandlerPlugIn();
        await handler.HandlePacketAsync(this._guildMasterPlayer, buffer).ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.First(e => e.PlayerName == "RemoteBM").PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that a type 2 request enforces the role limits like type 1.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignHandlerTypeTwoEnforcesLimitsAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        this._guildMasterPlayer.Attributes![Stats.Level] = 100; // Limit 1.
        var guildId = this._player.GuildStatus!.GuildId;
        await this.GuildServer.CreateGuildMemberAsync(guildId, Guid.NewGuid(), "RemoteBM", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        var action = new GuildRoleAssignAction();
        await action.AssignRoleAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, GuildPosition.BattleMaster).ConfigureAwait(false);

        var buffer = new byte[GuildRoleAssignRequest.Length];
        buffer[0] = 0xC1;
        buffer[1] = (byte)buffer.Length;
        buffer[2] = GuildRoleAssignRequest.Code;
        buffer[3] = (byte)GuildRoleAssignType.StandardAlternate;
        buffer[4] = (byte)GuildMemberRole.BattleMaster;
        var nameBytes = System.Text.Encoding.UTF8.GetBytes("RemoteBM");
        Array.Copy(nameBytes, 0, buffer, 5, nameBytes.Length);

        var handler = new GuildRoleAssignHandlerPlugIn();
        await handler.HandlePacketAsync(this._guildMasterPlayer, buffer).ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.First(e => e.PlayerName == "RemoteBM").PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that an unknown request type is ignored.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignHandlerUnknownTypeIgnoredAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var buffer = new byte[GuildRoleAssignRequest.Length];
        buffer[0] = 0xC1;
        buffer[1] = (byte)buffer.Length;
        buffer[2] = GuildRoleAssignRequest.Code;
        buffer[3] = 9; // Unknown type.
        buffer[4] = (byte)GuildMemberRole.BattleMaster;
        var nameBytes = System.Text.Encoding.UTF8.GetBytes(this._player.SelectedCharacter!.Name);
        Array.Copy(nameBytes, 0, buffer, 5, nameBytes.Length);

        var handler = new GuildRoleAssignHandlerPlugIn();
        await handler.HandlePacketAsync(this._guildMasterPlayer, buffer).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    private async ValueTask PrepareRoleAssignScenarioAsync()
    {
        await this.RequestGuildAndRespondAsync(true).ConfigureAwait(false);
        await this._guildMasterPlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await this._player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that a raw C1 E1 packet with role value 32 promotes the member to battle master.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignHandlerPromotesViaRawPacketAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var buffer = new byte[GuildRoleAssignRequest.Length];
        GuildRoleAssignRequest request = new(buffer);
        request.Role = GuildMemberRole.BattleMaster;
        request.PlayerName = this._player.SelectedCharacter!.Name;

        var handler = new GuildRoleAssignHandlerPlugIn();
        Assert.That(handler.Key, Is.EqualTo(0xE1));
        await handler.HandlePacketAsync(this._guildMasterPlayer, buffer).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.BattleMaster));
    }

    /// <summary>
    /// Tests that a truncated role assign packet is ignored instead of throwing.
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignHandlerShortPacketIsIgnoredAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var handler = new GuildRoleAssignHandlerPlugIn();
        await handler.HandlePacketAsync(this._guildMasterPlayer, new byte[] { 0xC1, 0x04, 0xE1, 0x01 }).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.NormalMember));
    }

    /// <summary>
    /// Tests that a space-padded name field still resolves the target (role value 64).
    /// </summary>
    [Test]
    public async ValueTask GuildRoleAssignHandlerSpacePaddedNameAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);

        var buffer = new byte[GuildRoleAssignRequest.Length];
        buffer[0] = 0xC1;
        buffer[1] = (byte)buffer.Length;
        buffer[2] = GuildRoleAssignRequest.Code;
        buffer[3] = 1; // Type byte, ignored by the handler.
        buffer[4] = (byte)GuildMemberRole.AssistantMaster;
        var nameBytes = System.Text.Encoding.UTF8.GetBytes(this._player.SelectedCharacter!.Name);
        Array.Copy(nameBytes, 0, buffer, 5, nameBytes.Length);
        for (int i = 5 + nameBytes.Length; i < buffer.Length; i++)
        {
            buffer[i] = 0x20; // space padding instead of zero padding.
        }

        var handler = new GuildRoleAssignHandlerPlugIn();
        await handler.HandlePacketAsync(this._guildMasterPlayer, buffer).ConfigureAwait(false);

        Assert.That(this._player.GuildStatus!.Position, Is.EqualTo(GuildPosition.AssistantMaster));
    }

    /// <summary>
    /// Tests that the guild master can kick a member by entering the account password,
    /// when the account has no security code.
    /// </summary>
    [Test]
    public async ValueTask GuildKickWithPasswordWhenNoSecurityCodeIsSetAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        this.SetupGuildMasterAccount(securityCode: string.Empty, password: "password");
        var guildId = this._player.GuildStatus!.GuildId;

        var action = new GuildKickPlayerAction();
        await action.KickPlayerAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, "password").ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.Select(m => m.PlayerName), Does.Not.Contain(this._player.SelectedCharacter!.Name));
    }

    /// <summary>
    /// Tests that a kick with a wrong password is rejected, when the account has no security code.
    /// </summary>
    [Test]
    public async ValueTask GuildKickWithWrongPasswordWhenNoSecurityCodeIsSetAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        this.SetupGuildMasterAccount(securityCode: string.Empty, password: "password");
        var guildId = this._player.GuildStatus!.GuildId;

        var action = new GuildKickPlayerAction();
        await action.KickPlayerAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, "wrong").ConfigureAwait(false);

        var members = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(members.Select(m => m.PlayerName), Does.Contain(this._player.SelectedCharacter!.Name));
    }

    /// <summary>
    /// Tests that the security code is required instead of the password, when the account has one.
    /// </summary>
    [Test]
    public async ValueTask GuildKickRequiresSecurityCodeWhenSetAsync()
    {
        await this.PrepareRoleAssignScenarioAsync().ConfigureAwait(false);
        this.SetupGuildMasterAccount(securityCode: "1234567", password: "password");
        var guildId = this._player.GuildStatus!.GuildId;
        var action = new GuildKickPlayerAction();

        await action.KickPlayerAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, "password").ConfigureAwait(false);
        var membersAfterPassword = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(membersAfterPassword.Select(m => m.PlayerName), Does.Contain(this._player.SelectedCharacter!.Name));

        await action.KickPlayerAsync(this._guildMasterPlayer, this._player.SelectedCharacter!.Name, "1234567").ConfigureAwait(false);
        var membersAfterSecurityCode = await this.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(membersAfterSecurityCode.Select(m => m.PlayerName), Does.Not.Contain(this._player.SelectedCharacter!.Name));
    }

    private void SetupGuildMasterAccount(string securityCode, string password)
    {
        var account = this._guildMasterPlayer.Account!;
        account.SecurityCode = securityCode;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
    }

    private IGameServerContext CreateGameServer()
    {
        var gameConfiguration = new GameConfiguration();
        gameConfiguration.Maps.Add(new GameMapDefinition());
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);

        var gameServer = new GameServerContext(
            new GameServerDefinition { GameConfiguration = gameConfiguration, ServerConfiguration = new DataModel.Configuration.GameServerConfiguration() },
            this.GuildServer,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(new List<PlugIns.PlugInConfiguration>(), new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServer.PlugInManager;
        mapInitializer.PathFinderPool = gameServer.PathFinderPool;
        return gameServer;
    }
}
