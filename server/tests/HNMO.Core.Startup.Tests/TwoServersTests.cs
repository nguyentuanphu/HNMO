// <copyright file="TwoServersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Globalization;
using System.Text;
using HNMO.GameLogic;
using HNMO.Network.Packets.ChatServer;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Xor;
using static HNMO.Startup.Tests.GuildSteps;
using static HNMO.Startup.Tests.JourneySteps;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>Two players at two game servers of a realm, through the real ports and with the real rows: what connects them, and how one goes to the other server.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class TwoServersTests
{
    private const string First = "quest1Dk";
    private const string Second = "test4Dk";
    private const string GuildName = "Friends";
    private const string LetterText = "Meet me in Devias";
    private const int ChatPort = 45980;
    private const byte Offline = 0xFF;
    private const byte AlreadyConnected = 3;

    /// <summary>One changes the server and finds everything there. The guild, the friends, the letters and the messenger work between the servers, and most of it is still there after a restart.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the first game server at the first realm. The second one has the port after the next.</param>
    /// <param name="version">The version of the client.</param>
    /// <param name="chatVersion">The version whose encryption the messenger has.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404", "10404")]
    [TestCase("s9", 45902, "20404", "10404")]
    [TestCase("classic", 45901, Oldest, "20404")]
    public async Task TwoServersAsync(string season, int port, string version, string chatVersion)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var player = await EnterAsync(realm, client, "quest1", First).ConfigureAwait(false);
            string state;
            await using (var before = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                var second = await EnterAsync(realm, before, "test4", Second).ConfigureAwait(false);
                await FoundAsync(client, player, version, GuildName, true).ConfigureAwait(false);
                await GoToGuildMasterAsync(before, second).ConfigureAwait(false);
                await WalkNearAsync(client, player, second).ConfigureAwait(false);
                await JoinAsync(client, player, before, second).ConfigureAwait(false);

                // The account is in the game, and so it can't enter at another server.
                await using (var twin = await ConnectAsync(realm, port + 2, version).ConfigureAwait(false))
                {
                    Assert.That(await twin.LogInAsync("test4").ConfigureAwait(false), Is.EqualTo(AlreadyConnected), "The login at another server");
                }

                state = Describe(second);
                await LeaveAsync(before, realm, Second).ConfigureAwait(false);
            }

            await using var otherClient = await ConnectAsync(realm, port + 2, version).ConfigureAwait(false);
            var other = await EnterAsync(realm, otherClient, "test4", Second).ConfigureAwait(false);
            Assert.That((GetServer(player), GetServer(other)), Is.EqualTo(((byte)0, (byte)1)));
            Assert.That(Describe(other), Is.EqualTo(state));
            await WaitUntilAsync(client, () => other.GuildStatus is not null, "The guild is gone at the other server.").ConfigureAwait(false);
            await TalkAsync(client, otherClient).ConfigureAwait(false);
            await TalkAsync(otherClient, client).ConfigureAwait(false);
            await MakeFriendsAsync(client, otherClient).ConfigureAwait(false);
            await WriteAsync(client, player, otherClient, other).ConfigureAwait(false);
            await ChatAsync(realm, client, otherClient, chatVersion).ConfigureAwait(false);
            await LeaveAsync(otherClient, realm, Second).ConfigureAwait(false);
            await WaitForStateAsync(client, Second, Offline).ConfigureAwait(false);
            await LeaveAsync(client, realm, First).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await EnterAsync(realm, client, "quest1", First).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port + 2, version).ConfigureAwait(false);
            var other = await EnterAsync(realm, otherClient, "test4", Second).ConfigureAwait(false);
            await CheckMessengerAsync(otherClient).ConfigureAwait(false);
            await WaitForStateAsync(client, Second, 1).ConfigureAwait(false);
            await EndFriendshipAsync(client, otherClient, other).ConfigureAwait(false);
            await LeaveAsync(otherClient, realm, Second).ConfigureAwait(false);
            await LeaveAsync(client, realm, First).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    private static byte GetServer(Player player) => ((IGameServerContext)player.GameContext).Id;

    /// <summary>Tells what the player takes to the other server.</summary>
    private static string Describe(Player player)
    {
        var character = player.SelectedCharacter!;
        var items = player.Inventory!.Items.OrderBy(x => x.ItemSlot).Select(x => $"{x.ItemSlot}:{x.Definition?.Group}/{x.Definition?.Number}+{x.Level}");
        return $"{character.Experience} {character.LevelUpPoints} {player.Money} {player.CurrentMap?.Definition.Number} {player.Position} {string.Join(' ', items)}";
    }

    private static async Task WaitForStateAsync(TestClient client, string friend, byte server)
    {
        ToClient.FriendOnlineStateUpdate update;
        do
        {
            update = (await client.WaitForAsync("C4").ConfigureAwait(false)).AsMemory();
        }
        while (update.FriendName != friend || update.ServerId != server);
    }

    private static async Task MakeFriendsAsync(TestClient client, TestClient otherClient)
    {
        await client.Connection.SendFriendAddRequestAsync(Second).ConfigureAwait(false);
        Assert.That(((ToClient.FriendAdded)(await client.WaitForAsync("C1").ConfigureAwait(false)).AsMemory()).FriendName, Is.EqualTo(Second));
        Assert.That(((ToClient.FriendRequest)(await otherClient.WaitForAsync("C2").ConfigureAwait(false)).AsMemory()).Requester, Is.EqualTo(First));
        await otherClient.Connection.SendFriendAddResponseAsync(true, First).ConfigureAwait(false);
        await WaitForStateAsync(client, Second, 1).ConfigureAwait(false);
        await WaitForStateAsync(otherClient, First, 0).ConfigureAwait(false);
    }

    private static async Task WriteAsync(TestClient client, Player player, TestClient otherClient, Player other)
    {
        var money = player.Money;
        await client.Connection.SendLetterSendRequestAsync(7, Second, "Hello", 1, 2, (ushort)LetterText.Length, LetterText).ConfigureAwait(false);
        ToClient.LetterSendResponse sent = (await client.WaitForAsync("C5").ConfigureAwait(false)).AsMemory();
        Assert.That((sent.LetterId, sent.Result), Is.EqualTo((7u, ToClient.LetterSendResponse.LetterSendRequestResult.Success)));
        Assert.That(player.Money, Is.EqualTo(money - player.GameContext.Configuration.LetterSendPrice));
        ToClient.AddLetter added = (await otherClient.WaitForAsync("C6").ConfigureAwait(false)).AsMemory();
        Assert.That((added.LetterIndex, added.SenderName, added.Subject, added.State), Is.EqualTo(((ushort)0, First, "Hello", ToClient.AddLetter.LetterState.New)));
        await ReadAsync(otherClient).ConfigureAwait(false);
        Assert.That(other.SelectedCharacter!.Letters.Single().ReadFlag, Is.True);
    }

    private static async Task ReadAsync(TestClient client)
    {
        await client.Connection.SendLetterReadRequestAsync(0).ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(await client.WaitForAsync("C7").ConfigureAwait(false)), Does.Contain(LetterText));
    }

    /// <summary>Both go to the room of the messenger with their own tickets, and talk.</summary>
    private static async Task ChatAsync(RunningRealm realm, TestClient client, TestClient otherClient, string chatVersion)
    {
        await client.Connection.SendChatRoomCreateRequestAsync(Second).ConfigureAwait(false);
        await using var chat = await JoinRoomAsync(realm, client, Second, chatVersion).ConfigureAwait(false);
        await using var otherChat = await JoinRoomAsync(realm, otherClient, First, chatVersion).ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(await chat.WaitForAsync("01").ConfigureAwait(false)), Does.Contain(Second));
        var text = Encoding.UTF8.GetBytes("Xin chào");
        new Xor3Encryptor().Encrypt(text);
        await chat.SendAsync([0xC1, (byte)(5 + text.Length), 0x04, 0, (byte)text.Length, .. text]).ConfigureAwait(false);
        Assert.That((await otherChat.WaitForAsync("04").ConfigureAwait(false))[4..], Is.EqualTo(new[] { (byte)text.Length }.Concat(text)));
    }

    private static async Task<TestClient> JoinRoomAsync(RunningRealm realm, TestClient client, string friend, string chatVersion)
    {
        ToClient.ChatRoomConnectionInfo info = (await client.WaitForAsync("CA").ConfigureAwait(false)).AsMemory();
        Assert.That((info.Success, info.FriendName), Is.EqualTo((true, friend)));
        Assert.That(info.ChatServerIp, Does.StartWith("127."));
        var token = new byte[10];
        Encoding.ASCII.GetBytes(info.AuthenticationToken.ToString(CultureInfo.InvariantCulture), token);
        new Xor3Encryptor().Encrypt(token);
        var chat = await TestClient.ConnectSilentlyAsync(ChatPort + realm.PortOffset, GetEncryption(realm, chatVersion), chatVersion).ConfigureAwait(false);
        await chat.Connection.SendAuthenticateAsync(info.ChatRoomId, token).ConfigureAwait(false);
        await chat.WaitForAsync("02").ConfigureAwait(false);
        return chat;
    }

    /// <summary>The friend and the letter are still there.</summary>
    private static async Task CheckMessengerAsync(TestClient client)
    {
        ToClient.MessengerInitialization start = (await client.WaitForAsync("C0").ConfigureAwait(false)).AsMemory();
        Assert.That((start.LetterCount, start.FriendCount), Is.EqualTo(((byte)1, (byte)1)));
        Assert.That(start[0].Name, Is.EqualTo(First));
        await ReadAsync(client).ConfigureAwait(false);
    }

    private static async Task EndFriendshipAsync(TestClient client, TestClient otherClient, Player other)
    {
        await otherClient.Connection.SendLetterDeleteRequestAsync(0).ConfigureAwait(false);
        Assert.That(((ToClient.RemoveLetter)(await otherClient.WaitForAsync("C8").ConfigureAwait(false)).AsMemory()).LetterIndex, Is.Zero);
        Assert.That(other.SelectedCharacter!.Letters, Is.Empty);
        await otherClient.Connection.SendFriendDeleteAsync(First).ConfigureAwait(false);
        await otherClient.WaitForAsync("C3").ConfigureAwait(false);
        await WaitForStateAsync(client, Second, Offline).ConfigureAwait(false);
        using var context = other.GameContext.PersistenceContextProvider.CreateNewFriendServerContext();
        Assert.That(await context.GetFriendNamesAsync(other.SelectedCharacter.Id).ConfigureAwait(false), Is.Empty);
    }
}
