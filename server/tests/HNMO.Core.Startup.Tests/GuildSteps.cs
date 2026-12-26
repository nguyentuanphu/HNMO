// <copyright file="GuildSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using static HNMO.Startup.Tests.JourneySteps;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What a client does with a guild.</summary>
internal static class GuildSteps
{
    /// <summary>The version which has its own packet to found a guild.</summary>
    public const string Oldest = "09704";

    /// <summary>Warps to Devias if the player is somewhere else, and walks to the one who founds guilds.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The one who founds guilds.</returns>
    public static async Task<NonPlayerCharacter> GoToGuildMasterAsync(TestClient client, Player player)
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

    /// <summary>Tries to found a guild, and looks at it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="version">The version of the client.</param>
    /// <param name="name">The name of the guild.</param>
    /// <param name="isAllowed">Whether the character may do it.</param>
    /// <returns>The task.</returns>
    public static async Task FoundAsync(TestClient client, Player player, string version, string name, bool isAllowed)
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

    /// <summary>Asks a guild master, who says yes. Both stand near each other.</summary>
    /// <param name="client">The client of the master.</param>
    /// <param name="master">The master.</param>
    /// <param name="otherClient">The client of the new member.</param>
    /// <param name="member">The new member.</param>
    /// <param name="others">The names of those who are in the guild already, without the master.</param>
    /// <returns>The task.</returns>
    public static async Task JoinAsync(TestClient client, Player master, TestClient otherClient, Player member, params string[] others)
    {
        await otherClient.Connection.SendGuildJoinRequestAsync(master.Id).ConfigureAwait(false);
        await client.WaitForAsync("50").ConfigureAwait(false);
        await client.Connection.SendGuildJoinResponseAsync(true, member.Id).ConfigureAwait(false);
        ToClient.GuildJoinResponse response = (await otherClient.WaitForAsync("51").ConfigureAwait(false)).AsMemory();
        Assert.That(response.Result, Is.EqualTo(ToClient.GuildJoinResponse.GuildJoinRequestResult.Accepted));
        await WaitUntilAsync(client, () => member.GuildStatus?.GuildId == master.GuildStatus!.GuildId, "The new one isn't in the guild.").ConfigureAwait(false);
        await CheckListAsync(otherClient, [master.Name, member.Name, .. others]).ConfigureAwait(false);
    }

    /// <summary>Checks who is in the guild.</summary>
    /// <param name="client">The client.</param>
    /// <param name="names">The names of all members.</param>
    /// <returns>The task.</returns>
    public static async Task CheckListAsync(TestClient client, params string[] names)
    {
        await client.Connection.SendGuildListRequestAsync().ConfigureAwait(false);
        var packet = await client.WaitForAsync("52").ConfigureAwait(false);
        Assert.That((packet[4], packet[5]), Is.EqualTo(((byte)1, (byte)names.Length)));
        Assert.That(names.Where(x => !Encoding.UTF8.GetString(packet).Contains(x, StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>One member says something, and the other one hears it.</summary>
    /// <param name="from">The client of the first one.</param>
    /// <param name="to">The client of the second one.</param>
    /// <returns>The task.</returns>
    public static async Task TalkAsync(TestClient from, TestClient to)
    {
        await from.Connection.SendPublicChatMessageAsync(string.Empty, "@Hello guild").ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(await to.WaitForAsync("00").ConfigureAwait(false)), Does.Contain("Hello guild"));
    }

    /// <summary>Takes somebody out of the guild.</summary>
    /// <param name="client">The client.</param>
    /// <param name="name">The name of the member.</param>
    /// <param name="code">The password of the account.</param>
    /// <returns>The answer.</returns>
    public static async Task<ToClient.GuildKickResponse.GuildKickSuccess> KickAsync(TestClient client, string name, string code)
    {
        await client.Connection.SendGuildKickPlayerRequestAsync(name, code).ConfigureAwait(false);
        ToClient.GuildKickResponse response = (await client.WaitForAsync("53").ConfigureAwait(false)).AsMemory();
        return response.Result;
    }
}
