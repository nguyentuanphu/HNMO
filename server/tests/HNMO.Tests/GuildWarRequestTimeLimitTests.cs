// <copyright file="GuildWarRequestTimeLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for guild war requests which nobody answers. They end after the same time as the other guild requests.
/// </summary>
[TestFixture]
public class GuildWarRequestTimeLimitTests : GuildTestBase
{
    private const string FirstRequesterGuild = "GuildA";
    private const string SecondRequesterGuild = "GuildB";

    private GameServerContext _gameContext = null!;
    private Player _master = null!;
    private Player _firstRequester = null!;
    private Player _secondRequester = null!;

    /// <inheritdoc/>
    [SetUp]
    public override async ValueTask SetupAsync()
    {
        await base.SetupAsync().ConfigureAwait(false);
        this._gameContext = this.CreateGameServerContext();
        this._master = await this.CreateGuildMasterAsync(GuildName).ConfigureAwait(false);
        this._firstRequester = await this.CreateGuildMasterAsync(FirstRequesterGuild).ConfigureAwait(false);
        this._secondRequester = await this.CreateGuildMasterAsync(SecondRequesterGuild).ConfigureAwait(false);
    }

    /// <summary>
    /// Disposes the game context.
    /// </summary>
    [TearDown]
    public void TearDown() => this._gameContext.Dispose();

    /// <summary>
    /// An unanswered request keeps both guild masters busy for a while only.
    /// </summary>
    [Test]
    public async ValueTask UnansweredRequestEndsAfterAWhileAsync()
    {
        var action = new GuildWarRequestAction();
        await action.RequestWarAsync(this._firstRequester, GuildName).ConfigureAwait(false);
        await action.RequestWarAsync(this._secondRequester, GuildName).ConfigureAwait(false);
        Assert.That(this._master.GuildWarContext?.Requester, Is.SameAs(this._firstRequester), "still time to answer");
        this.VerifyResult(this._secondRequester, GuildWarRequestResult.AlreadyInWar);

        Expire(this._master, this._firstRequester);
        Assert.That(this._master.GuildWarContext, Is.Null);
        Assert.That(this._firstRequester.GuildWarContext, Is.Null);

        await action.RequestWarAsync(this._secondRequester, GuildName).ConfigureAwait(false);
        Assert.That(this._master.GuildWarContext?.Requester, Is.SameAs(this._secondRequester));
    }

    /// <summary>Without the function nobody is asked for a war; the player is told why.</summary>
    [Test]
    [NonParallelizable]
    public async ValueTask NoRequestWhenTheHostDoesNotHaveGuildWarAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now, hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.GuildWar] = false })));
        try
        {
            await new GuildWarRequestAction().RequestWarAsync(this._firstRequester, GuildName).ConfigureAwait(false);
        }
        finally
        {
            HostFeatureSource.Use(null);
        }

        Assert.That(this._master.GuildWarContext, Is.Null);
        await new GuildWarRequestAction().RequestWarAsync(this._firstRequester, GuildName).ConfigureAwait(false);
        Assert.That(this._master.GuildWarContext, Is.Not.Null);
    }

    /// <summary>
    /// A late answer doesn't start the war anymore.
    /// </summary>
    [Test]
    public async ValueTask LateAnswerDoesNotStartTheWarAsync()
    {
        await new GuildWarRequestAction().RequestWarAsync(this._firstRequester, GuildName).ConfigureAwait(false);
        Expire(this._master, this._firstRequester);

        await new GuildWarAnswerAction().ProcessAnswerAsync(this._master, true).ConfigureAwait(false);

        Assert.That(this._master.GuildWarContext, Is.Null);
        Assert.That(this._firstRequester.GuildWarContext, Is.Null);
    }

    /// <summary>
    /// An answer only counts for the war of its request. It doesn't change another one which the requester asked for in the meantime.
    /// </summary>
    /// <param name="accepted">The answer.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask AnswerDoesNotCountForAnotherWarOfTheRequesterAsync(bool accepted)
    {
        var action = new GuildWarRequestAction();
        await action.RequestWarAsync(this._firstRequester, GuildName).ConfigureAwait(false);
        Expire(this._firstRequester);
        await action.RequestWarAsync(this._firstRequester, SecondRequesterGuild).ConfigureAwait(false);
        var otherWar = this._firstRequester.GuildWarContext;
        Assert.That(otherWar, Is.Not.Null);

        await new GuildWarAnswerAction().ProcessAnswerAsync(this._master, accepted).ConfigureAwait(false);

        Assert.That(this._master.GuildWarContext, Is.Null);
        Assert.That(this._firstRequester.GuildWarContext, Is.SameAs(otherWar));
        Assert.That(otherWar!.State, Is.EqualTo(GuildWarState.Requested));
    }

    /// <summary>
    /// A war which was accepted in time goes on after the time limit of the request.
    /// </summary>
    [Test]
    public async ValueTask StartedWarDoesNotEndByTheTimeLimitAsync()
    {
        await new GuildWarRequestAction().RequestWarAsync(this._firstRequester, GuildName).ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this._master, true).ConfigureAwait(false);
        Expire(this._master, this._firstRequester);

        Assert.That(this._master.GuildWarContext?.State, Is.EqualTo(GuildWarState.Started));
        Assert.That(this._firstRequester.GuildWarContext?.State, Is.EqualTo(GuildWarState.Started));
    }

    private static void Expire(params Player[] players)
    {
        foreach (var player in players)
        {
            player.GuildWarContext!.RequestedAt = DateTime.UtcNow - GuildRequestAction.AnswerTimeLimit;
        }
    }

    private void VerifyResult(Player player, GuildWarRequestResult result)
        => Mock.Get(player.ViewPlugIns.GetPlugIn<IShowShowGuildWarRequestResultPlugIn>()!).Verify(view => view.ShowResultAsync(result), Times.Once);

    private async ValueTask<Player> CreateGuildMasterAsync(string guildName)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Master" + guildName;
        if (guildName != GuildName)
        {
            using var context = this.PersistenceContextProvider.CreateNewContext();
            var character = context.CreateNew<DataModel.Entities.Character>();
            character.Name = player.Name;
            await this.GuildServer.CreateGuildAsync(guildName, character.Name, character.Id, new byte[16], 0).ConfigureAwait(false);
        }
        else
        {
            await this.GuildServer.PlayerEnteredGameAsync(this.GuildMaster.Id, this.GuildMaster.Name, 0).ConfigureAwait(false);
        }

        var guildId = await this.GuildServer.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);
        player.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.GuildMaster);
        await this._gameContext.RegisterGuildMemberAsync(player).ConfigureAwait(false);
        return player;
    }

    private GameServerContext CreateGameServerContext()
    {
        var gameConfiguration = new Persistence.BasicModel.GameConfiguration();
        gameConfiguration.Maps.Add(new Persistence.BasicModel.GameMapDefinition { TerrainData = new byte[ushort.MaxValue + 3] });
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameServerContext = new GameServerContext(
            new Persistence.BasicModel.GameServerDefinition
            {
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration(),
            },
            this.GuildServer,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager(new List<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServerContext.PlugInManager;
        mapInitializer.PathFinderPool = gameServerContext.PathFinderPool;
        return gameServerContext;
    }
}
