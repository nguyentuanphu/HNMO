// <copyright file="GuildDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using static HNMO.Startup.Tests.JourneySteps;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>A guild from its foundation to its end, through the real port and with the real rows.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class GuildDayTests
{
    private const string Master = "quest1Dk";
    private const string Member = "test4Dk";
    private const string OtherMaster = "quest2Dk";
    private const string GuildName = "Friends";
    private const string OtherGuildName = "Others";
    private const string Oldest = "09704";

    /// <summary>Somebody founds a guild at the guild master of Devias, takes a member in, talks with it and lets it go. After a restart both are still in the guild.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the game server at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    [TestCase("classic", 45901, Oldest)]
    public async Task GuildDayAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var master = await EnterAsync(realm, client, "quest1", Master).ConfigureAwait(false);
            var member = await EnterAsync(realm, otherClient, "test4", Member).ConfigureAwait(false);

            // The one has exactly the level which is needed, the other one is far below it.
            await FoundAsync(otherClient, member, version, GuildName, false).ConfigureAwait(false);
            await FoundAsync(client, master, version, GuildName, true).ConfigureAwait(false);
            await WalkNearAsync(client, master, member).ConfigureAwait(false);
            await JoinAsync(client, master, otherClient, member).ConfigureAwait(false);
            await TalkAsync(client, otherClient).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var master = await EnterAsync(realm, client, "quest1", Master).ConfigureAwait(false);
            var member = await EnterAsync(realm, otherClient, "test4", Member).ConfigureAwait(false);
            await WaitUntilAsync(client, () => master.GuildStatus is not null && member.GuildStatus is not null, "The guild is gone after the restart.").ConfigureAwait(false);
            Assert.That((master.GuildStatus!.Position, member.GuildStatus!.Position), Is.EqualTo((GuildPosition.GuildMaster, GuildPosition.NormalMember)));
            await CheckListAsync(client, Master, Member).ConfigureAwait(false);
            await TalkAsync(otherClient, client).ConfigureAwait(false);
            await EndAsync(client, master, otherClient, member).ConfigureAwait(false);
            await LeaveAsync(otherClient, realm, Member).ConfigureAwait(false);
            await LeaveAsync(client, realm, Master).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    /// <summary>Two guilds form an alliance, but not as long as they are too small. Who is in an alliance can't end the guild before it has left.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the game server at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task AllianceDayAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var master = await EnterAsync(realm, client, "quest1", Master).ConfigureAwait(false);
            var other = await EnterAsync(realm, otherClient, "quest2", OtherMaster).ConfigureAwait(false);
            await FoundAsync(client, master, version, GuildName, true).ConfigureAwait(false);
            await FoundAsync(otherClient, other, version, OtherGuildName, true).ConfigureAwait(false);
            await WalkNearAsync(client, master, other).ConfigureAwait(false);

            // The rows want ten members in each guild. The refusal is only a message.
            await AskForAllianceAsync(client, other).ConfigureAwait(false);
            Assert.That(Encoding.UTF8.GetString(await client.WaitForAsync("0D").ConfigureAwait(false)), Does.Contain("10"));
            new FeaturePlugInContainer(master.GameContext.PlugInManager).GetPlugIn<GuildLimitsPlugIn>()!.Configuration!.MinimumAllianceGuildMembers = 1;
            await AskForAllianceAsync(client, other).ConfigureAwait(false);
            await otherClient.WaitForAsync("E5").ConfigureAwait(false);
            await otherClient.Connection.SendGuildRelationshipChangeResponseAsync(GuildRelationshipType.Alliance, GuildRequestType.Join, true, master.Id).ConfigureAwait(false);
            foreach (var asked in new[] { client, otherClient })
            {
                ToClient.GuildRelationshipChangeResult result = (await asked.WaitForAsync("E6").ConfigureAwait(false)).AsMemory();
                Assert.That(result.Result, Is.EqualTo(ToClient.GuildRelationshipChangeResult.GuildRelationshipChangeResultType.Success));
            }

            Assert.That(await GetAllianceAsync(master).ConfigureAwait(false), Is.EquivalentTo(new[] { GuildName, OtherGuildName }));
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var other = await EnterAsync(realm, otherClient, "quest2", OtherMaster).ConfigureAwait(false);
            await WaitUntilAsync(otherClient, () => other.GuildStatus is not null, "The guild is gone after the restart.").ConfigureAwait(false);
            Assert.That(await GetAllianceAsync(other).ConfigureAwait(false), Is.EquivalentTo(new[] { GuildName, OtherGuildName }));
            Assert.That(await KickAsync(otherClient, OtherMaster, "quest2").ConfigureAwait(false), Is.EqualTo(ToClient.GuildKickResponse.GuildKickSuccess.Failed));
            Assert.That(other.GuildStatus, Is.Not.Null);
            await otherClient.Connection.SendGuildRelationshipChangeRequestAsync(GuildRelationshipType.Alliance, GuildRequestType.Leave, other.Id).ConfigureAwait(false);
            ToClient.RemoveAllianceGuildResult result = (await otherClient.WaitForAsync("EB01").ConfigureAwait(false)).AsMemory();
            Assert.That(result.Result, Is.True);
            Assert.That(await GetAllianceAsync(other).ConfigureAwait(false), Is.Empty);
            Assert.That(await KickAsync(otherClient, OtherMaster, "quest2").ConfigureAwait(false), Is.EqualTo(ToClient.GuildKickResponse.GuildKickSuccess.GuildDisband));
            await LeaveAsync(otherClient, realm, OtherMaster).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    private static ValueTask AskForAllianceAsync(TestClient client, Player other)
        => client.Connection.SendGuildRelationshipChangeRequestAsync(GuildRelationshipType.Alliance, GuildRequestType.Join, other.Id);

    private static async Task<string[]> GetAllianceAsync(Player player)
    {
        var guilds = await ((IGameServerContext)player.GameContext).GuildServer.GetAllianceGuildsAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);
        return [.. guilds.Select(x => x.GuildName)];
    }

    /// <summary>Warps to Devias if the player is somewhere else, and walks to the one who founds guilds.</summary>
    private static async Task<NonPlayerCharacter> GoToGuildMasterAsync(TestClient client, Player player)
    {
        var warp = player.GameContext.Configuration.WarpList
            .Where(x => x.Gate?.Map?.MonsterSpawns.Any(s => s.MonsterDefinition?.NpcWindow == NpcWindow.GuildMaster) is true)
            .MinBy(x => x.Index)!;
        if (player.CurrentMap!.Definition.Number != warp.Gate!.Map!.Number)
        {
            await client.Connection.SendWarpCommandRequestAsync(0, (ushort)warp.Index).ConfigureAwait(false);
            await client.WaitForAsync("1C").ConfigureAwait(false);
            await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await WaitUntilAsync(client, () => player.CurrentMap?.Definition.Number == warp.Gate.Map.Number, "The map wasn't entered.").ConfigureAwait(false);
        }

        var result = player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.NpcWindow == NpcWindow.GuildMaster);
        await WalkNearAsync(client, player, result).ConfigureAwait(false);
        return result;
    }

    private static async Task FoundAsync(TestClient client, Player player, string version, string name, bool isAllowed)
    {
        var npc = await GoToGuildMasterAsync(client, player).ConfigureAwait(false);
        await client.Connection.SendTalkToNpcRequestAsync(npc.Id).ConfigureAwait(false);
        await client.WaitForAsync("54").ConfigureAwait(false);
        await client.Connection.SendGuildMasterAnswerAsync(true).ConfigureAwait(false);
        await client.WaitForAsync("55").ConfigureAwait(false);
        var emblem = Enumerable.Range(1, 32).Select(x => (byte)x).ToArray();
        if (version == Oldest)
        {
            await client.Connection.SendGuildCreateRequest075Async(name, emblem).ConfigureAwait(false);
        }
        else
        {
            await client.Connection.SendGuildCreateRequestAsync(name, emblem).ConfigureAwait(false);
        }

        ToClient.GuildCreationResult result = (await client.WaitForAsync("56").ConfigureAwait(false)).AsMemory();
        Assert.That(result.Success, Is.EqualTo(isAllowed));
        await client.Connection.SendCloseNpcRequestAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.OpenedNpc is null, "The dialog is still open.").ConfigureAwait(false);
        if (!isAllowed)
        {
            Assert.That(player.GuildStatus, Is.Null);
            return;
        }

        await WaitUntilAsync(client, () => player.GuildStatus is not null, "The founder isn't in the guild.").ConfigureAwait(false);
        await CheckListAsync(client, player.Name).ConfigureAwait(false);
        var guild = await ((IGameServerContext)player.GameContext).GuildServer.GetGuildAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);
        Assert.That((guild?.Name, guild?.Logo), Is.EqualTo((name, emblem)));
    }

    private static async Task JoinAsync(TestClient client, Player master, TestClient otherClient, Player member)
    {
        await otherClient.Connection.SendGuildJoinRequestAsync(master.Id).ConfigureAwait(false);
        await client.WaitForAsync("50").ConfigureAwait(false);
        await client.Connection.SendGuildJoinResponseAsync(true, member.Id).ConfigureAwait(false);
        ToClient.GuildJoinResponse response = (await otherClient.WaitForAsync("51").ConfigureAwait(false)).AsMemory();
        Assert.That(response.Result, Is.EqualTo(ToClient.GuildJoinResponse.GuildJoinRequestResult.Accepted));
        await WaitUntilAsync(client, () => member.GuildStatus?.GuildId == master.GuildStatus!.GuildId, "The new one isn't in the guild.").ConfigureAwait(false);
        await CheckListAsync(otherClient, Master, Member).ConfigureAwait(false);
    }

    private static async Task CheckListAsync(TestClient client, params string[] names)
    {
        await client.Connection.SendGuildListRequestAsync().ConfigureAwait(false);
        var packet = await client.WaitForAsync("52").ConfigureAwait(false);
        Assert.That((packet[4], packet[5]), Is.EqualTo(((byte)1, (byte)names.Length)));
        Assert.That(names.Where(x => !Encoding.UTF8.GetString(packet).Contains(x, StringComparison.Ordinal)), Is.Empty);
    }

    private static async Task TalkAsync(TestClient from, TestClient to)
    {
        await from.Connection.SendPublicChatMessageAsync(string.Empty, "@Hello guild").ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(await to.WaitForAsync("00").ConfigureAwait(false)), Does.Contain("Hello guild"));
    }

    /// <summary>A member can't send the master away. The member leaves, and then the master ends the guild.</summary>
    private static async Task EndAsync(TestClient client, Player master, TestClient otherClient, Player member)
    {
        Assert.That(await KickAsync(otherClient, Master, "test4").ConfigureAwait(false), Is.EqualTo(ToClient.GuildKickResponse.GuildKickSuccess.KickFailedBecausePlayerIsNotGuildMaster));
        Assert.That(await KickAsync(otherClient, Member, "test4").ConfigureAwait(false), Is.EqualTo(ToClient.GuildKickResponse.GuildKickSuccess.KickSucceeded));
        await WaitUntilAsync(client, () => member.GuildStatus is null, "The member is still in the guild.").ConfigureAwait(false);
        await CheckListAsync(client, Master).ConfigureAwait(false);
        var guilds = ((IGameServerContext)master.GameContext).GuildServer;
        Assert.That(await guilds.GuildExistsAsync(GuildName).ConfigureAwait(false), Is.True);
        Assert.That(await KickAsync(client, Master, "quest1").ConfigureAwait(false), Is.EqualTo(ToClient.GuildKickResponse.GuildKickSuccess.GuildDisband));
        await WaitUntilAsync(client, () => master.GuildStatus is null, "The master is still in the guild.").ConfigureAwait(false);
        Assert.That(await guilds.GuildExistsAsync(GuildName).ConfigureAwait(false), Is.False);
    }

    private static async Task<ToClient.GuildKickResponse.GuildKickSuccess> KickAsync(TestClient client, string name, string code)
    {
        await client.Connection.SendGuildKickPlayerRequestAsync(name, code).ConfigureAwait(false);
        ToClient.GuildKickResponse response = (await client.WaitForAsync("53").ConfigureAwait(false)).AsMemory();
        return response.Result;
    }
}
