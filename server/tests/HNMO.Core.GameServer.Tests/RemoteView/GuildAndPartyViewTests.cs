// <copyright file="GuildAndPartyViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Party;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;
using GuildRelationshipRequestType = HNMO.GameLogic.Views.Guild.GuildRelationshipRequestType;
using GuildRelationshipType = HNMO.GameLogic.Views.Guild.GuildRelationshipType;
using GuildWarType = HNMO.GameLogic.GuildWar.GuildWarType;

/// <summary>Tests what the client gets to know about guilds and parties.</summary>
[TestFixture]
internal class GuildAndPartyViewTests : ViewTestBase
{
    private static readonly string LogoText = string.Concat(Enumerable.Range(1, 32).Select(x => x.ToString("X2", null)));

    private readonly Dictionary<uint, Guild> _guilds = [];

    /// <summary>Makes the guilds.</summary>
    [SetUp]
    public void MakeGuilds()
    {
        this._guilds.Clear();
        this._guilds.Add(3, new() { Name = "Three", Logo = [.. Enumerable.Range(1, 32).Select(x => (byte)x)], Score = 0x01020304 });
        this._guilds.Add(0x01020304, new() { Name = "Fourfour", AllianceGuild = this._guilds[3] });
        this.World.Servers.Answers[nameof(IGuildServer.GetGuildAsync)] = args => this._guilds.GetValueOrDefault((uint)args[0]!);
        this.World.Servers.Answers[nameof(IGuildServer.GetGuildRelationshipAsync)] = args => (uint)args[1]! == 3 ? GuildRelationship.Rival : GuildRelationship.None;
    }

    /// <summary>The name and the logo of a guild.</summary>
    [Test]
    public async Task GuildInfoAsync()
    {
        Assert.That(await this.ShowOneAsync<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(3)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 3C 66 00 03 00 00 00 00 {Text(string.Empty, 8)} {Text("Three", 8)} {LogoText} 00 00 00")));
        GuildInformationRef other = await this.ShowOneAsync<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(0x01020304)).ConfigureAwait(false);
        Assert.That((other.GuildId, other.GuildName, other.AllianceGuildName, other.Logo.IndexOfAnyExcept((byte)0)), Is.EqualTo((0x01020304u, "Fourfour", "Three", -1)));
        Assert.That(await this.ShowAsync<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(5)).ConfigureAwait(false), Is.Empty);

        // It was unknown before, so it isn't kept that way. What was sent once is kept.
        this._guilds.Add(5, new() { Name = "Five", Logo = new byte[40] });
        this._guilds[3].Name = "New";
        GuildInformationRef five = await this.ShowOneAsync<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(5)).ConfigureAwait(false);
        Assert.That(five.GuildName, Is.EqualTo("Five"));
        GuildInformationRef three = await this.ShowOneAsync<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(3)).ConfigureAwait(false);
        Assert.That(three.GuildName, Is.EqualTo("Three"));
    }

    /// <summary>Players in a guild come after the description of their guilds.</summary>
    [Test]
    public async Task AssignAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var first = await this.EnterOtherAsync("First", 0x0102, 3, GuildPosition.GuildMaster).ConfigureAwait(false);
        var second = await this.EnterOtherAsync("Second", 0x0103, 0x01020304, GuildPosition.BattleMaster).ConfigureAwait(false);
        var third = await this.EnterOtherAsync("Third", 0x0104, 3, GuildPosition.NormalMember).ConfigureAwait(false);
        var free = await this.EnterOtherAsync("Free", 0x0105, 0, GuildPosition.Undefined).ConfigureAwait(false);
        this.Player.GuildStatus = new(0x01020304, GuildPosition.AssistantMaster);
        foreach (var version in new[] { SeasonSix, Extended, Classic, new(0, 90, ClientLanguage.English) })
        {
            this.Player.ClientVersion = version;
            var packets = await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayersToGuildAsync([first, second, free, third, this.Player], true)).ConfigureAwait(false);
            Assert.That(packets.Select(x => x[0] == 0xC1 ? x[4] : 0), Is.EqualTo(new[] { 3, 4, 0 }));
            Assert.That(packets[2], Is.EqualTo(Hex("C2 00 35 65 04 03 00 00 00 80 00 02 81 02 00 00 00 04 03 02 01 20 00 00 81 03 00 00 00 03 00 00 00 00 00 02 81 04 00 00 00 04 03 02 01 40 00 00 82 00 00 00 00")));
            packets = await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayerToGuildAsync(first, false)).ConfigureAwait(false);
            Assert.That(packets, Has.Count.EqualTo(2));
            Assert.That(packets[1], Is.EqualTo(Hex("C2 00 11 65 01 03 00 00 00 80 00 02 01 02 00 00 00")));
            Assert.That(await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayersToGuildAsync([free], false)).ConfigureAwait(false), Is.Empty);
        }

        // Without an own guild there is no relation.
        this.Player.GuildStatus = null;
        Assert.That((await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayerToGuildAsync(first, false)).ConfigureAwait(false))[1][11], Is.Zero);
    }

    /// <summary>Old clients get the description of each guild once.</summary>
    [Test]
    public async Task AssignToOldClientAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var first = await this.EnterOtherAsync("First", 0x0102, 3, GuildPosition.GuildMaster).ConfigureAwait(false);
        var second = await this.EnterOtherAsync("Second", 0x0103, 0x01020304, GuildPosition.BattleMaster).ConfigureAwait(false);
        var unknown = await this.EnterOtherAsync("Unknown", 0x0104, 7, GuildPosition.BattleMaster).ConfigureAwait(false);
        this.Player.ClientVersion = new(0, 89, ClientLanguage.English);
        var packets = await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayerToGuildAsync(first, true)).ConfigureAwait(false);
        Assert.That(packets[0], Is.EqualTo(Hex($"C2 00 2F 5A 01 00 03 {Text("Three", 8)} {LogoText}")));
        Assert.That(packets[1], Is.EqualTo(Hex("C2 00 09 5B 01 01 02 00 03")));
        packets = await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayersToGuildAsync([first, second, unknown], false)).ConfigureAwait(false);
        Assert.That(packets[0][..15], Is.EqualTo(Hex($"C2 00 2F 5A 01 03 04 {Text("Fourfour", 8)}")));
        Assert.That(packets[1], Is.EqualTo(Hex("C2 00 11 5B 03 01 02 00 03 01 03 03 04 01 04 00 07")));
        packets = await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayersToGuildAsync([second, first], false)).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(1));
        this.Player.GuildStatus = null;
        Assert.That(await this.ShowAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayersToGuildAsync([this.Player], false)).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The members of a guild.</summary>
    [Test]
    public async Task GuildListAsync()
    {
        GuildListEntry[] members =
        [
            new() { PlayerName = "TenLetters", ServerId = 2, PlayerPosition = GuildPosition.GuildMaster },
            new() { PlayerName = "Off", ServerId = 0xFF, PlayerPosition = GuildPosition.NormalMember },
        ];
        this._guilds[3].Hostility = this._guilds[0x01020304];
        foreach (var version in new[] { SeasonSix, Extended, Classic, new(0, 90, ClientLanguage.English) })
        {
            this.Player.ClientVersion = version;
            Assert.That(
                await this.ShowOneAsync<IShowGuildListPlugIn>(x => x.ShowGuildListAsync(members, this._guilds[3])).ConfigureAwait(false),
                Is.EqualTo(Hex($"C2 00 32 52 01 02 00 00 04 03 02 01 00 {Text("Fourfour", 8)} 00 00 00 {Text("TenLetters", 10)} 02 82 80 {Text("Off", 10)} FF 7F 00")));
        }

        foreach (var version in new[] { new(0, 89, ClientLanguage.English), Oldest })
        {
            this.Player.ClientVersion = version;
            Assert.That(
                await this.ShowOneAsync<IShowGuildListPlugIn>(x => x.ShowGuildListAsync(members, this._guilds[3])).ConfigureAwait(false),
                Is.EqualTo(Hex($"C2 00 25 52 01 02 00 00 04 03 02 01 00 {Text("TenLetters", 10)} 02 82 {Text("Off", 10)} FF 7F")));
        }
    }

    /// <summary>The client gets answers by its own numbers.</summary>
    /// <param name="response">The answer.</param>
    /// <param name="expected">The number.</param>
    [TestCase(GuildRequestAnswerResult.Refused, 0)]
    [TestCase(GuildRequestAnswerResult.Accepted, 1)]
    [TestCase(GuildRequestAnswerResult.GuildFull, 2)]
    [TestCase(GuildRequestAnswerResult.Disconnected, 3)]
    [TestCase(GuildRequestAnswerResult.NotTheGuildMaster, 4)]
    [TestCase(GuildRequestAnswerResult.AlreadyHaveGuild, 5)]
    [TestCase(GuildRequestAnswerResult.GuildMasterOrRequesterIsBusy, 6)]
    [TestCase(GuildRequestAnswerResult.MinimumLevel6, 7)]
    [TestCase(GuildRequestAnswerResult.GuildMasterNotInGens, 161)]
    [TestCase(GuildRequestAnswerResult.GuildMasterInDifferentGens, 162)]
    [TestCase(GuildRequestAnswerResult.NotInGensOfGuildMaster, 163)]
    public async Task JoinResponseAsync(GuildRequestAnswerResult response, int expected)
        => Assert.That(await this.ShowOneAsync<IGuildJoinResponsePlugIn>(x => x.ShowGuildJoinResponseAsync(response)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 04 51 {expected:X2}")));

    /// <summary>The numbers for the removal of a member are in another order than in the game.</summary>
    /// <param name="result">The result.</param>
    /// <param name="expected">The number.</param>
    [TestCase(GuildKickSuccess.Failed, 3)]
    [TestCase(GuildKickSuccess.FailedBecausePlayerIsNotGuildMaster, 2)]
    [TestCase(GuildKickSuccess.KickSucceeded, 1)]
    [TestCase(GuildKickSuccess.GuildDisband, 4)]
    public async Task KickResultAsync(GuildKickSuccess result, int expected)
        => Assert.That(await this.ShowOneAsync<IGuildKickResultPlugIn>(x => x.GuildKickResultAsync(result)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 04 53 {expected:X2}")));

    /// <summary>Each result of a change between guilds has a number.</summary>
    /// <param name="result">The result.</param>
    [Test]
    public async Task RelationshipResultAsync([Values] GuildRelationshipChangeResultType result)
    {
        int[] expected = [0, 1, 16, 16, 17, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 32, 161, 162, 163];
        Assert.That(
            await this.ShowOneAsync<IGuildRelationshipChangeResultPlugIn>(x => x.ShowResultAsync(GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join, result, 0x0102)).ConfigureAwait(false),
            Is.EqualTo(Hex($"C1 08 E6 02 01 {expected[(int)result]:X2} 01 02")));
    }

    /// <summary>Questions and results between guilds.</summary>
    [Test]
    public async Task RelationshipAsync()
    {
        Assert.That(await this.ShowOneAsync<IGuildRelationshipChangeResultPlugIn>(x => x.ShowResultAsync(GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.Success, null)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 E6 01 02 01 00 00")));
        Assert.That(await this.ShowOneAsync<IGuildRelationshipChangeResultPlugIn>(x => x.ShowRemoveResultAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 EB 01 01 02 01")));
        Assert.That(await this.ShowOneAsync<IGuildRelationshipChangeResultPlugIn>(x => x.ShowRemoveResultAsync(false, GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 EB 01 00 01 02")));
        Assert.That(await this.ShowOneAsync<IShowGuildRelationshipRequestPlugIn>(x => x.ShowRequestAsync(this.Player, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 E5 01 02 02 00")));
        Assert.That(async () => await this.ShowAsync<IGuildRelationshipChangeResultPlugIn>(x => x.ShowRemoveResultAsync(true, requestType: GuildRelationshipRequestType.Disband)).ConfigureAwait(false), Throws.ArgumentException, "The client doesn't know it.");
    }

    /// <summary>The guilds of an alliance.</summary>
    [Test]
    public async Task AllianceListAsync()
    {
        var packet = await this.ShowOneAsync<IShowAllianceListPlugIn>(x => x.ShowListAsync([new(3, "Three", 5, this._guilds[3].Logo), new(4, "Fourfour", 80, default)])).ConfigureAwait(false);
        Assert.That(packet, Is.EqualTo(Hex($"C2 00 5A E9 02 01 00 00 05 {LogoText} {Text("Three", 8)} 50 {Text(string.Empty, 32)} {Text("Fourfour", 8)}")));
        Assert.That(await this.ShowOneAsync<IShowAllianceListPlugIn>(x => x.ShowListAsync([])).ConfigureAwait(false), Is.EqualTo(Hex("C2 00 08 E9 00 01 00 00")));
    }

    /// <summary>Windows, questions and results.</summary>
    [Test]
    public async Task SmallGuildViewsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.EnterOtherAsync("Other", 0x0102, 3, GuildPosition.NormalMember).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IShowGuildCreationDialogPlugIn>(x => x.ShowGuildCreationDialogAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 03 55")));
        Assert.That(await this.ShowOneAsync<IShowGuildMasterDialogPlugIn>(x => x.ShowGuildMasterDialogAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 03 54")));
        Assert.That(await this.ShowOneAsync<IShowGuildCreateResultPlugIn>(x => x.ShowGuildCreateResultAsync(GuildCreateErrorDetail.None)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 56 01 00")));
        Assert.That(await this.ShowOneAsync<IShowGuildCreateResultPlugIn>(x => x.ShowGuildCreateResultAsync(GuildCreateErrorDetail.GuildAlreadyExist)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 56 00 B3")));
        Assert.That(await this.ShowOneAsync<IShowGuildJoinRequestPlugIn>(x => x.ShowGuildJoinRequestAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 50 01 02")));
        Assert.That(await this.ShowOneAsync<IPlayerLeftGuildPlugIn>(x => x.PlayerLeftGuildAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 5D 01 02")));
        other.GuildStatus = new(3, GuildPosition.GuildMaster);
        Assert.That(await this.ShowOneAsync<IPlayerLeftGuildPlugIn>(x => x.PlayerLeftGuildAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 5D 81 02")));
        other.GuildStatus = null;
        Assert.That(await this.ShowOneAsync<IPlayerLeftGuildPlugIn>(x => x.PlayerLeftGuildAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 5D 01 02")));
        Assert.That(await this.ShowOneAsync<IShowGuildWarRequestPlugIn>(x => x.ShowRequestAsync("Three", GuildWarType.Soccer)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C 61 {Text("Three", 8)} 01")));
        Assert.That(await this.ShowAsync<IShowGuildWarDeclaredPlugIn>(x => x.ShowDeclaredAsync()).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.ShowAsync<IGuildWarScoreUpdatePlugIn>(x => x.UpdateScoreAsync()).ConfigureAwait(false), Is.Empty);
        foreach (var (result, number) in Enum.GetValues<GameLogic.Views.Guild.GuildWarRequestResult>().Select((x, i) => (x, i)))
        {
            Assert.That(await this.ShowOneAsync<IShowShowGuildWarRequestResultPlugIn>(x => x.ShowResultAsync(result)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 04 60 {number:X2}")));
        }

        foreach (var (result, number) in Enum.GetValues<GuildWarResult>().Select((x, i) => (x, i)))
        {
            Assert.That(await this.ShowOneAsync<IShowGuildWarResultPlugIn>(x => x.ShowResultAsync("Three", result)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C 63 {number:X2} {Text("Three", 8)}")));
        }
    }

    /// <summary>A war between guilds: each side sees its own points first.</summary>
    /// <param name="isAsked">Whether the player was asked for the war.</param>
    [Test]
    public async Task WarAsync([Values] bool isAsked)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.EnterOtherAsync("Other", 0x0102, 3, GuildPosition.GuildMaster).ConfigureAwait(false);
        this.Player.GuildStatus = new(0x01020304, GuildPosition.GuildMaster);
        this.World.Servers.Answers[nameof(IGuildServer.GetGuildIdByNameAsync)] = args => this._guilds.Single(x => x.Value.Name == (string)args[0]!).Key;
        this.World.Players.Add(this.Player);
        this.World.Players.Add(other);
        var (asked, requester) = isAsked ? (this.Player, other) : (other, (Player)this.Player);
        await new GuildWarRequestAction().RequestWarAsync(requester, isAsked ? "Fourfour" : "Three").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(asked, true).ConfigureAwait(false);
        Assert.That(this.Player.GuildWarContext?.Score.AddPoints(isAsked ? GuildWarTeam.First : GuildWarTeam.Second, 2), Is.True);
        await this.WaitAsync().ConfigureAwait(false);
        _ = this.Connection.TakePackets();
        Assert.That(await this.ShowOneAsync<IShowGuildWarDeclaredPlugIn>(x => x.ShowDeclaredAsync()).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D 62 {Text("Three", 8)} 00 {(isAsked ? "00" : "01")}")));
        Assert.That(await this.ShowOneAsync<IGuildWarScoreUpdatePlugIn>(x => x.UpdateScoreAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 64 02 00 00")));
    }

    /// <summary>The members of the party, and their health in tenths.</summary>
    [Test]
    public async Task PartyAsync()
    {
        this.SetBase(GameLogic.Attributes.Stats.MaximumHealth, 1000);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.ShowAsync<IUpdatePartyListPlugIn>(x => x.UpdatePartyListAsync()).ConfigureAwait(false), Is.Empty);
        var health = this.Player.ViewPlugIns.GetPlugIn<IPartyHealthViewPlugIn>()!;
        Assert.That(health.IsHealthUpdateNeeded(), Is.False);
        var other = await this.EnterOtherAsync("Other", 0x0102, 0, GuildPosition.Undefined).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IShowPartyRequestPlugIn>(x => x.ShowPartyRequestAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 40 01 02")));
        Assert.That(await this.ShowOneAsync<IPartyMemberRemovedPlugIn>(x => x.PartyMemberRemovedAsync(4)).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 43 04")));
        other.Position = this.Player.Position;
        await new PartyRequestAction().HandlePartyRequestAsync(other, this.Player).ConfigureAwait(false);
        await new PartyResponseAction().HandleResponseAsync(this.Player, true).ConfigureAwait(false);
        Assert.That(this.Player.Party, Is.Not.Null);
        await this.WaitAsync().ConfigureAwait(false);
        _ = this.Connection.TakePackets();

        IPartyMember[] members = [.. this.Player.Party!.PartyList];
        Assert.That(members, Is.EqualTo(new IPartyMember[] { other, this.Player }));
        var map = this.World.FirstMap.Definition.Number;
        string Member(int index, bool isFull) => $"{Text(members[index].Name, 10)} {index:X2} {map:X2} {members[index].Position.X:X2} {members[index].Position.Y:X2}"
            + (isFull ? $"00 00 {Number(members[index].CurrentHealth)} {Number(members[index].MaximumHealth)}" : string.Empty);
        foreach (var version in new[] { SeasonSix, Extended, Classic, new(0, 90, ClientLanguage.English) })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowOneAsync<IUpdatePartyListPlugIn>(x => x.UpdatePartyListAsync()).ConfigureAwait(false), Is.EqualTo(Hex($"C1 35 42 01 02 {Member(0, true)} {Member(1, true)}")));
        }

        foreach (var version in new[] { new(0, 89, ClientLanguage.English), Oldest })
        {
            this.Player.ClientVersion = version;
            Assert.That(await this.ShowOneAsync<IUpdatePartyListPlugIn>(x => x.UpdatePartyListAsync()).ConfigureAwait(false), Is.EqualTo(Hex($"C1 21 42 01 02 {Member(0, false)} {Member(1, false)}")));
            Assert.That(this.Player.ViewPlugIns.GetPlugIn<IPartyHealthViewPlugIn>(), Is.Null);
        }

        this.Player.ClientVersion = SeasonSix;
        health = this.Player.ViewPlugIns.GetPlugIn<IPartyHealthViewPlugIn>()!;
        var maximum = other.Attributes![GameLogic.Attributes.Stats.MaximumHealth];
        other.Attributes[GameLogic.Attributes.Stats.CurrentHealth] = maximum;
        this.Player.Attributes![GameLogic.Attributes.Stats.CurrentHealth] = this.Player.Attributes[GameLogic.Attributes.Stats.MaximumHealth];
        Assert.That(await this.ShowOneAsync<IPartyHealthViewPlugIn>(x => x.UpdatePartyHealthAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 44 02 0A 1A")));
        Assert.That(health.IsHealthUpdateNeeded(), Is.False);
        other.Attributes[GameLogic.Attributes.Stats.CurrentHealth] = MathF.Floor(maximum * 0.59f);
        Assert.That(health.IsHealthUpdateNeeded(), Is.True);
        Assert.That(await this.ShowOneAsync<IPartyHealthViewPlugIn>(x => x.UpdatePartyHealthAsync()).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 44 02 0{(int)(other.Attributes[GameLogic.Attributes.Stats.CurrentHealth] / maximum * 10)} 1A")));
        Assert.That(health.IsHealthUpdateNeeded(), Is.False);

        // Who isn't connected keeps the place.
        await other.DisposeAsync().ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        _ = this.Connection.TakePackets();
        Assert.That(this.Player.Party, Is.Not.Null);
        Assert.That(await this.ShowOneAsync<IPartyHealthViewPlugIn>(x => x.UpdatePartyHealthAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 44 02 00 1A")));
        Assert.That((await this.ShowOneAsync<IUpdatePartyListPlugIn>(x => x.UpdatePartyListAsync()).ConfigureAwait(false))[16], Is.Zero, "It's on no map.");
    }

    private static string Text(string text, int length) => Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(text), .. new byte[length - text.Length]]);

    private static string Number(uint value) => Convert.ToHexString(BitConverter.GetBytes(value));

    private async Task<Player> EnterOtherAsync(string name, ushort id, uint guildId, GuildPosition position)
    {
        var character = this.World.Character(130, 140);
        character.Name = name;
        var (other, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        other.Id = id;
        if (guildId != 0)
        {
            other.GuildStatus = new(guildId, position);
        }

        return other;
    }
}
