// <copyright file="GameMasterCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the commands which move and disconnect players, and which show something to all.</summary>
[TestFixture]
internal sealed class GameMasterCommandTests : ChatCommandTestBase
{
    /// <summary>A game master goes to a player, or the player comes.</summary>
    /// <param name="message">The message.</param>
    /// <param name="admin">What the game master is told.</param>
    /// <param name="bob">What the player is told.</param>
    /// <returns>The task.</returns>
    [TestCase("/trace bob", "map|BlueNormal: /trace: Admin is now on Second Land at 20, 30.", "")]
    [TestCase("/goto Bob", "map|BlueNormal: /goto: Admin is now on Second Land at 20, 30.", "")]
    [TestCase("/track Bob", "BlueNormal: /track: Bob is now on First at 100, 100.", "map|BlueNormal: A game master has moved you.")]
    [TestCase("/summon Bob", "BlueNormal: /summon: Bob is now on First at 100, 100.", "map|BlueNormal: A game master has moved you.")]
    [TestCase("/trace Nobody", "BlueNormal: There is no character Nobody.", "")]
    [TestCase("/track Admin", "", "")]
    [TestCase("/track", "BlueNormal: The number of values is wrong. Needed: 1, given: 0.", "")]
    public async Task MeetAsync(string message, string admin, string bob)
    {
        this.Add<TraceChatCommandPlugIn>();
        this.Add<GoToPlayerChatCommandPlugIn>();
        this.Add<TrackChatCommandPlugIn>();
        this.Add<SummonPlayerChatCommandPlugIn>();
        await this.Bob.WarpToAsync(new() { Map = this.World.SecondMap.Definition, X1 = 20, X2 = 20, Y1 = 30, Y2 = 30 }).ConfigureAwait(false);
        await this.Bob.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo(admin));
        Assert.That(Log(this.Bob), Is.EqualTo(bob));
    }

    /// <summary>Players use the warp list, and pay. Game masters can send a character to any map.</summary>
    /// <param name="isAdmin">If set to <c>true</c>, the game master writes.</param>
    /// <param name="message">The message.</param>
    /// <param name="expected">What the writer is told.</param>
    /// <param name="bob">What the player is told, if the game master writes.</param>
    /// <returns>The task.</returns>
    [TestCase(false, "/move secondplace", "money 400|map", "")]
    [TestCase(false, "/move Second", "BlueNormal: There is no map Second.", "")]
    [TestCase(false, "/move SecondPlace 1 5 6", "BlueNormal: There is no map SecondPlace15.", "")]
    [TestCase(false, "/move Second place", "money 400|map", "")]
    [TestCase(false, "/move SECOND land", "money 400|map", "")]
    [TestCase(false, "/move Nơi-thứ hai", "BlueNormal: There is no map Nơi-thứhai.", "")]
    [TestCase(false, "/move 1", "money 400|map", "")]
    [TestCase(false, "/move 0", "BlueNormal: There is no map 0.", "")]
    [TestCase(false, "/move ---", "BlueNormal: There is no map ---.", "")]
    [TestCase(false, "/move target=second-place", "money 400|map", "")]
    [TestCase(true, "/move Bob second-place", "BlueNormal: /move: Bob is now on Second Land at 7, 8.", "map|BlueNormal: A game master has moved you.")]
    [TestCase(true, "/move target= mapIdOrName=1", "BlueNormal: Please enter the name of a character.", "")]
    [TestCase(true, "/move SecondPlace", "money 400|map", "")]
    [TestCase(true, "/move Bob 1", "BlueNormal: /move: Bob is now on Second Land at 7, 8.", "map|BlueNormal: A game master has moved you.")]
    [TestCase(true, "/move Bob secondland 20 30", "BlueNormal: /move: Bob is now on Second Land at 20, 30.", "map|BlueNormal: A game master has moved you.")]
    [TestCase(true, "/move Bob 1 20", "BlueNormal: /move: Bob is now on Second Land at 7, 8.", "map|BlueNormal: A game master has moved you.")]
    [TestCase(true, "/move Bob 2", "BlueNormal: There is no map 2.", "")]
    [TestCase(true, "/move Bob 0", "BlueNormal: This map isn't open.", "")]
    [TestCase(true, "/move Nobody 1", "BlueNormal: There is no character Nobody.", "")]
    public async Task MoveAsync(bool isAdmin, string message, string expected, string bob)
    {
        this.Add<MoveChatCommandPlugIn>();
        this.Admin.TryAddMoney(500);
        this.Bob.TryAddMoney(500);
        Log(this.Admin);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(isAdmin ? this.Admin : this.Bob, message).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(Log(this.Bob), Is.EqualTo(bob));
    }

    /// <summary>A name counts in the language of the player, and in English.</summary>
    /// <param name="text">The name.</param>
    /// <returns>The task.</returns>
    [TestCase("nơi THỨHai")]
    [TestCase("second place")]
    public async Task LanguageOfNameAsync(string text)
    {
        this.Add<MoveChatCommandPlugIn>();
        this.Add<ChangeLanguageChatCommandPlugIn>();
        this.Bob.TryAddMoney(100);
        await this.WriteAsync(this.Bob, "/language vi").ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/move " + text).ConfigureAwait(false), Is.EqualTo("money 0|map"));
    }

    /// <summary>Players write some names in another way.</summary>
    /// <param name="name">The name in the warp list.</param>
    /// <param name="text">What the player writes.</param>
    /// <returns>The task.</returns>
    [TestCase("Aida 1", "aida")]
    [TestCase("Elveland", "Elbeland")]
    [TestCase("Elveland 2", "elbeland2")]
    [TestCase("Elveland 3", "elbeland 3")]
    [TestCase("Elveland", "elvenland")]
    [TestCase("Elveland 2", "elven land2")]
    [TestCase("Elveland 3", "elvenland3")]
    [TestCase("Kanturu Ruins 1", "KANTURU")]
    [TestCase("Peace Swamp", "swamp")]
    [TestCase("Karutan 1", "karutan")]
    [TestCase("Q", "q")]
    public async Task OtherSpellingsAsync(string name, string text)
    {
        this.Add<MoveChatCommandPlugIn>();
        this.World.Configuration.WarpList.Single().Name = name;
        this.Bob.TryAddMoney(100);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/move " + text).ConfigureAwait(false), Is.EqualTo("money 0|map"));
    }

    /// <summary>A map which the realm doesn't have can't be reached.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForeignMapAsync()
    {
        this.Add<MoveChatCommandPlugIn>();
        this.World.SecondMap.Definition.Number = 30;
        this.World.Realm = RealmKind.Classic;
        Assert.That(await this.WriteAsync(this.Admin, "/move Bob 30 5 6").ConfigureAwait(false), Is.EqualTo("BlueNormal: This map isn't open."));
        Assert.That(Log(this.Bob), Is.Empty);
    }

    /// <summary>All members of a guild who are here are moved.</summary>
    /// <param name="message">The message.</param>
    /// <param name="admin">What the game master is told.</param>
    /// <param name="bob">What the member is told.</param>
    /// <returns>The task.</returns>
    [TestCase("/guildmove Lions 1", "/guildmove: Bob is now on Second Land at 7, 8.", "map|BlueNormal: A game master has moved you.")]
    [TestCase("/guildmove Lions 0 9 9", "/guildmove: Bob is now on First at 9, 9.", "map|BlueNormal: A game master has moved you.")]
    [TestCase("/guildmove Bears 1", "There is no guild Bears.", "")]
    [TestCase("/guildmove Lions 5", "There is no map 5.", "")]
    public async Task MoveGuildAsync(string message, string admin, string bob)
    {
        this.Add<GuildMoveChatCommandPlugIn>();
        this.MakeGuild();
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {admin}"));
        Assert.That(Log(this.Bob), Is.EqualTo(bob));
    }

    /// <summary>A player, or all members of a guild, have to leave.</summary>
    /// <param name="message">The message.</param>
    /// <param name="admin">What the game master is told.</param>
    /// <param name="isGone">If set to <c>true</c>, the player is disconnected.</param>
    /// <returns>The task.</returns>
    [TestCase("/disconnect Bob", "/disconnect: Bob has been disconnected.", true)]
    [TestCase("/kick bob", "/kick: Bob has been disconnected.", true)]
    [TestCase("/guilddisconnect Lions", "/guilddisconnect: Bob has been disconnected.", true)]
    [TestCase("/disconnect Nobody", "There is no character Nobody.", false)]
    [TestCase("/guilddisconnect Bears", "There is no guild Bears.", false)]
    public async Task DisconnectAsync(string message, string admin, bool isGone)
    {
        this.Add<DisconnectChatCommandPlugIn>();
        this.Add<KickChatCommandPlugIn>();
        this.Add<GuildDisconnectChatCommandPlugIn>();
        this.MakeGuild();
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {admin}"));
        Assert.That(Log(this.Bob), isGone ? Does.StartWith("BlueNormal: A game master has disconnected you.") : Is.Empty);
        Assert.That(this.Bob.PlayerState.CurrentState, Is.EqualTo(isGone ? PlayerState.Finished : PlayerState.EnteredWorld));
        Assert.That(this.Admin.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>All players on the map see it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="expected">What everybody is told.</param>
    /// <returns>The task.</returns>
    [TestCase("/fireworks 101 102", "effect Fireworks 101/102")]
    [TestCase("/xmasfireworks 101 102", "effect ChristmasFireworks 101/102")]
    [TestCase("/goldnotice  Hello, all  of you! ", "GoldenCenter: Hello, all  of you!")]
    [TestCase("/slidenotice Hello", "SlideNotice: Hello")]
    public async Task ShowToAllAsync(string message, string expected)
    {
        this.Add<ShowFireworksEffectChatCommandPlugIn>();
        this.Add<ShowXmasFireworksEffectChatCommandPlugIn>();
        this.Add<NoticeChatCommandPlugIn>();
        this.Add<SlideNoticeChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(Log(this.Bob), Is.EqualTo(expected));
    }

    /// <summary>A notice needs a text.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EmptyNoticeAsync()
    {
        this.Add<NoticeChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, "/goldnotice ").ConfigureAwait(false), Is.EqualTo("BlueNormal: The number of values is wrong. Needed: 1, given: 0."));
        Assert.That(Log(this.Bob), Is.Empty);
    }

    /// <summary>A game master jumps to another place of the map.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TeleportAsync()
    {
        this.Add<TeleportChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, "/teleport 20 30").ConfigureAwait(false), Does.Contain("teleported 20/30"));
        Assert.That(this.Admin.Position, Is.EqualTo(new HNMO.Pathfinding.Point(20, 30)));
    }

    /// <summary>Only who is in the world counts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlineAsync()
    {
        this.Add<OnlineChatCommandPlugIn>();
        var (guest, _) = await this.World.LogInAsync().ConfigureAwait(false);
        this.World.Players.Add(guest);
        var eve = await this.EnterAsync("Eve").ConfigureAwait(false);
        Log(this.Admin);
        Assert.That(await this.WriteAsync(this.Admin, "/online").ConfigureAwait(false), Is.EqualTo("BlueNormal: /online: Game masters in the game: 1, players: 2"));
        await eve.DisposeAsync().ConfigureAwait(false);
        await guest.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Everybody can ask for the commands which they may use.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HelpAsync()
    {
        this.Add<ListCommand>();
        this.Add<HelpCommand>();
        this.Add<TrackChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Bob, "/list").ConfigureAwait(false), Is.EqualTo("BlueNormal: /help {command}|BlueNormal: /list"));
        Assert.That(await this.WriteAsync(this.Admin, "/list").ConfigureAwait(false), Is.EqualTo("BlueNormal: /help {command}|BlueNormal: /list|BlueNormal: /track {char: CharacterName}"));
        Assert.That(await this.WriteAsync(this.Admin, "/help TRACK").ConfigureAwait(false), Is.EqualTo("BlueNormal: /track {char: CharacterName}"));
        Assert.That(await this.WriteAsync(this.Bob, "/help /list").ConfigureAwait(false), Is.EqualTo("BlueNormal: /list"));
        Assert.That(await this.WriteAsync(this.Bob, "/help /track").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no command /track."));
        Assert.That(await this.WriteAsync(this.Bob, "/help").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no command ."));
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
        var (first, second) = (this.World.FirstMap.Definition, this.World.SecondMap.Definition);
        (first.Name, second.Name) = ("First", "Second Land");
        this.World.Configuration.Maps.Add(first);
        this.World.Configuration.Maps.Add(second);
        var gate = new Model.ExitGate { Id = Guid.NewGuid(), Map = second, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6 };
        second.ExitGates.Add(gate);
        second.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = second, X1 = 7, X2 = 7, Y1 = 8, Y2 = 8, IsSpawnGate = true });
        this.World.Configuration.WarpList.Add(new Model.WarpInfo { Id = Guid.NewGuid(), Name = "Second Place||vi=Nơi thứ hai", Costs = 100, Gate = gate });
    }

    private void MakeGuild()
    {
        this.World.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] is "Lions" ? 4u : 0u;
        this.Bob.GuildStatus = new(4, GuildPosition.NormalMember);
    }
}
