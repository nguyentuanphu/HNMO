// <copyright file="GuildHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Collections.Immutable;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets about guilds.</summary>
[TestFixture]
internal class GuildHandlerTests : HandlerTestBase
{
    private const string Emblem = "000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F";

    private OtherServers Servers => this.World.Servers;

    /// <summary>The client asks for joining a guild.</summary>
    [Test]
    public async Task RequestAsync()
    {
        this.SetStat(Stats.Level, 6);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var master = await this.OtherMasterAsync().ConfigureAwait(false);
        await this.SendAsync("C1 50 01").ConfigureAwait(false);
        Assert.That(master.LastGuildRequester, Is.Null);
        await this.SendAsync($"C1 50 {master.Id:X4}").ConfigureAwait(false);
        Assert.That(master.LastGuildRequester, Is.SameAs(this.Player));
        Assert.That((await this.SendAsync("C1 50 7FFF").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "51" }));
        Assert.That(await this.SendTooOftenAsync("C1 50 7FFF", 8).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The client answers somebody who wants to join.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="isAnswered">Whether that's an answer.</param>
    /// <param name="isAccepted">Whether it's a yes.</param>
    [TestCase("C1 51 01 0002", true, true)]
    [TestCase("C1 51 01", true, true)]
    [TestCase("C1 51 00", true, false)]
    [TestCase("C1 51", false, false)]
    public async Task AnswerRequestAsync(string packet, bool isAnswered, bool isAccepted)
    {
        await this.EnterAsMasterAsync().ConfigureAwait(false);
        var other = await this.OtherAsync(x => x.Attributes.Add(new Model.StatAttribute(GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.Level), 6) { Id = Guid.NewGuid() })).ConfigureAwait(false);
        await new GuildRequestAction().RequestGuildAsync(other, this.Player.Id).ConfigureAwait(false);
        Assert.That(this.Player.LastGuildRequester, Is.SameAs(other));
        this.Servers.TakeLog();
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That((this.Player.LastGuildRequester is null, this.Servers.TakeLog().Any(x => x.StartsWith("CreateGuildMemberAsync 4 "))), Is.EqualTo((isAnswered, isAccepted)));
    }

    /// <summary>The client asks for lists and names.</summary>
    [Test]
    public async Task ListsAsync()
    {
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild { Name = "Lions", Logo = new byte[32] };
        this.Servers.Answers["GetGuildListAsync"] = _ => ImmutableList<GuildListEntry>.Empty;
        this.Servers.Answers["GetAllianceGuildsAsync"] = _ => ImmutableList.Create(new AllianceGuildEntry(4, "Lions", 1, new byte[32]));
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That((await this.SendAsync("C1 E9").ConfigureAwait(false), await this.SendAsync("C1 52").ConfigureAwait(false)), Is.EqualTo((Array.Empty<byte[]>(), Array.Empty<byte[]>())));
        this.Player.GuildStatus = new(4, GuildPosition.NormalMember);
        Assert.That((await this.SendAsync("C1 E9").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "E9" }));
        Assert.That((await this.SendAsync("C1 52").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "52" }));
        this.Servers.TakeLog();
        Assert.That(await this.SendAsync("C1 66 00 040302").ConfigureAwait(false), Is.Empty);
        Assert.That((await this.SendAsync("C1 66 00 04030201").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "66" }));
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(new[] { $"GetGuildAsync {0x01020304}" }));
    }

    /// <summary>The client removes a member.</summary>
    /// <param name="code">The security code.</param>
    /// <param name="call">What the guild server is told.</param>
    [TestCase("1234567", "KickMemberAsync 4 Member")]
    [TestCase("7654321", null)]
    [TestCase("", null)]
    public async Task KickAsync(string code, string? call)
    {
        this.Account.SecurityCode = "1234567";
        await this.EnterAsMasterAsync().ConfigureAwait(false);
        await this.SendAsync("C1 53" + Text("Member", 10) + Text(code, code.Length)).ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(call is null ? Array.Empty<string>() : [call]));
        Assert.That(await this.SendAsync("C1 53" + Text("Member", 9)).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The guild master asks whether the player wants to found a guild.</summary>
    /// <param name="packet">The answer.</param>
    /// <param name="code">What the client gets.</param>
    /// <param name="isClosed">Whether the dialog is over.</param>
    [TestCase("C1 54 01", "55", false)]
    [TestCase("C1 54 00", null, true)]
    [TestCase("C1 54", null, false)]
    [TestCase("C1 57", null, true)]
    public async Task DialogAsync(string packet, string? code, bool isClosed)
    {
        this.SetStat(Stats.Level, 150);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.GuildMaster, 241).ConfigureAwait(false);
        Assert.That((await this.SendAsync(packet).ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(code is null ? Array.Empty<string>() : [code]));
        Assert.That(this.Player.OpenedNpc is null, Is.EqualTo(isClosed));
    }

    /// <summary>The client founds a guild.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="gap">What stands before the name.</param>
    [TestCase("6.3", "00")]
    [TestCase("0.97", "")]
    public async Task CreateAsync(string version, string gap)
    {
        byte[]? logo = null;
        this.Servers.Answers["CreateGuildAsync"] = args =>
        {
            logo = (byte[])args[3]!;
            return true;
        };
        this.SetStat(Stats.Level, 400);
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        this.Servers.TakeLog();
        await this.SendAsync($"C1 55 {gap}" + Text("Lions", 8) + Emblem[..^2]).ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.Empty);
        await this.SendAsync($"C1 55 {gap}" + Text("Lions", 8) + Emblem).ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog().Select(x => string.Join(' ', x.Split(' ')[..2])), Is.EqualTo(new[] { "GuildExistsAsync Lions", "CreateGuildAsync Lions" }));
        Assert.That(logo, Is.EqualTo(Hex(Emblem)));
        Assert.That(await this.SendTooOftenAsync($"C1 55 {gap}" + Text("Lions", 8) + Emblem, 8).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The client answers whether there should be a war.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="expected">The state of the war.</param>
    [TestCase("C1 61 01", GuildWarState.Started)]
    [TestCase("C1 61 00", GuildWarState.Ended)]
    [TestCase("C1 61", GuildWarState.Requested)]
    public async Task WarAsync(string packet, GuildWarState expected)
    {
        this.Servers.Answers["GetGuildAsync"] = args => new Guild { Name = (uint)args[0]! == 4 ? "Lions" : "Bears" };
        this.Servers.Answers["GetGuildIdByNameAsync"] = _ => 4u;
        await this.EnterAsMasterAsync().ConfigureAwait(false);
        var other = await this.OtherMasterAsync().ConfigureAwait(false);
        this.World.Players.Add(this.Player);
        await new GuildWarRequestAction().RequestWarAsync(other, "Lions").ConfigureAwait(false);
        var war = this.Player.GuildWarContext!;
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(war.State, Is.EqualTo(expected));
    }

    /// <summary>The client gives a member a position. What makes no sense is a warning.</summary>
    /// <param name="packet">The packet without the name.</param>
    /// <param name="position">The position; <c>null</c> if it's refused.</param>
    [TestCase("C1 E1 01 00", GuildPosition.NormalMember)]
    [TestCase("C1 E1 02 20", GuildPosition.BattleMaster)]
    [TestCase("C1 E1 03 40", GuildPosition.AssistantMaster)]
    [TestCase("C1 E1 01 80", null)]
    [TestCase("C1 E1 01 FF", null)]
    [TestCase("C1 E1 01 01", null)]
    [TestCase("C1 E1 00 20", null)]
    [TestCase("C1 E1 04 20", null)]
    public async Task AssignAsync(string packet, GuildPosition? position)
    {
        await this.EnterAsMasterAsync().ConfigureAwait(false);
        await this.SendAsync(packet + Text("Member", 10)).ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(position is null ? Array.Empty<string>() : [$"ChangeGuildMemberPositionByNameAsync 4 Member {position} 1"]));
        Assert.That(this.Problems, Has.Count.EqualTo(position is null ? 1 : 0));
        this.Problems.Clear();
        await this.SendAsync("C1 E1 01 00" + Text("Member", 9)).ConfigureAwait(false);
        this.ExpectProblem();
    }

    /// <summary>The client asks another guild master, who answers.</summary>
    [Test]
    public async Task RelationshipAsync()
    {
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild { Name = "Lions" };
        await this.EnterAsMasterAsync().ConfigureAwait(false);
        var other = await this.OtherMasterAsync().ConfigureAwait(false);
        Assert.That(await this.SendAsync($"C1 E5 02 01 {other.Id >> 8:X2}").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync($"C1 E5 02 01 {other.Id:X4}").ConfigureAwait(false), Is.Empty);
        var action = new GuildRelationshipChangeAction();
        await action.ProcessResponseAsync(other, GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join, false).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets().Select(CodeOf), Is.EqualTo(new[] { "E6" }));

        await action.RequestAsync(other, this.Player.Id, GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join).ConfigureAwait(false);
        this.Servers.TakeLog();
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        await this.SendAsync($"C1 E6 02 01 01 {other.Id >> 8:X2}").ConfigureAwait(false);
        await this.SendAsync($"C1 E6 01 01 01 {other.Id:X4}").ConfigureAwait(false);
        await this.SendAsync($"C1 E6 02 02 01 {other.Id:X4}").ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.Empty);
        await this.SendAsync($"C1 E6 02 01 01 {other.Id:X4}").ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(new[] { "SetHostilityAsync 9 4 True" }));
    }

    /// <summary>The end of an alliance: with the own number the guild leaves itself, and with a name another one is removed. Another guild master is only asked.</summary>
    /// <param name="packet">The packet; "0304" is the player, and "0305" the other one.</param>
    /// <param name="removed">The guild which is removed.</param>
    [TestCase("C1 E5 01 02 0304", 4)]
    [TestCase("C1 E5 01 02 0305", null)]
    [TestCase("C1 E5 01 01 0304", null)]
    [TestCase("C1 E5 02 02 0304", null)]
    [TestCase("C1 EB 01 4265617273000000", 9)]
    [TestCase("C1 EB 01 42656172730000", null)]
    [TestCase("C1 EB 01 2020000000000000", null)]
    [TestCase("C1 EB 02 4265617273000000", null)]
    public async Task LeaveAllianceAsync(string packet, int? removed)
    {
        this.Servers.Answers["GetGuildAsync"] = _ => new Guild();
        this.Servers.Answers["GetGuildIdByNameAsync"] = args => (string)args[0]! == "Bears" ? 9u : 4u;
        this.Servers.Answers["IsAllianceMasterAsync"] = _ => true;
        this.Servers.Answers["GetAllianceGuildsAsync"] = _ => ImmutableList.Create(new AllianceGuildEntry(4, "Lions", 1, default), new AllianceGuildEntry(9, "Bears", 1, default));
        await this.EnterAsMasterAsync().ConfigureAwait(false);
        var other = await this.OtherMasterAsync().ConfigureAwait(false);
        await this.SendAsync(packet.Replace("0304", $"{this.Player.Id:X4}", StringComparison.Ordinal).Replace("0305", $"{other.Id:X4}", StringComparison.Ordinal)).ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog().Where(x => x.StartsWith("Remove")), Is.EqualTo(removed is null ? Array.Empty<string>() : [$"RemoveAllianceAsync {removed}"]));
        this.Problems.Clear();
    }

    private async Task EnterAsMasterAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.GuildStatus = new(4, GuildPosition.GuildMaster);
        this.Servers.TakeLog();
    }

    private async Task<Player> OtherMasterAsync()
    {
        var result = await this.OtherAsync().ConfigureAwait(false);
        result.GuildStatus = new(9, GuildPosition.GuildMaster);
        this.Servers.TakeLog();
        return result;
    }
}
