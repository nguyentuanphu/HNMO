// <copyright file="DuelAndMessengerViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Net;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.RemoteView.Messenger;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;
using DuelStartResult = HNMO.GameLogic.Views.Duel.DuelStartResult;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the client gets to know about duels, friends and letters.</summary>
[TestFixture]
internal class DuelAndMessengerViewTests : ViewTestBase
{
    /// <summary>Questions, results and names.</summary>
    [Test]
    public async Task DuelMessagesAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.EnterOtherAsync("Other", 0x0102).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IShowDuelRequestPlugIn>(x => x.ShowDuelRequestAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 10 AA 02 01 02 {Text("Other", 10)}")));
        Assert.That(await this.ShowOneAsync<IDuelSpectatorAddedPlugIn>(x => x.SpectatorAddedAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E AA 08 {Text("Other", 10)}")));
        Assert.That(await this.ShowOneAsync<IDuelSpectatorRemovedPlugIn>(x => x.SpectatorRemovedAsync(other)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E AA 0A {Text("Other", 10)}")));
        Assert.That(await this.ShowOneAsync<IDuelFinishedPlugIn>(x => x.DuelFinishedAsync(other, this.Player)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 18 AA 0C {Text("Other", 10)} {Text(this.Player.Name, 10)}")));
        foreach (var (result, expected) in new[]
        {
            (DuelStartResult.Undefined, 14), (DuelStartResult.Success, 0), (DuelStartResult.Refused, 15), (DuelStartResult.FailedByError, 14),
            (DuelStartResult.FailedByTooLowLevel, 12), (DuelStartResult.FailedByNoFreeRoom, 16), (DuelStartResult.FailedByNotEnoughMoney, 30),
        })
        {
            Assert.That(await this.ShowOneAsync<IShowDuelRequestResultPlugIn>(x => x.ShowDuelRequestResultAsync(result, other)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 11 AA 01 {expected:X2} 01 02 {Text("Other", 10)}")));
        }

        var many = await this.ShowOneAsync<IDuelSpectatorListUpdatePlugIn>(x => x.UpdateSpectatorListAsync([other, this.Player])).ConfigureAwait(false);
        Assert.That(many, Is.EqualTo(Hex($"C1 69 AA 0B 02 {Text("Other", 10)} {Text(this.Player.Name, 10)} {Text(string.Empty, 80)}")));
        many = await this.ShowOneAsync<IDuelSpectatorListUpdatePlugIn>(x => x.UpdateSpectatorListAsync([.. Enumerable.Repeat(other, 11)])).ConfigureAwait(false);
        Assert.That((many.Length, many[4]), Is.EqualTo((105, 10)));
    }

    /// <summary>A room with two players.</summary>
    [Test]
    public async Task DuelRoomAsync()
    {
        this.SetBase(Stats.MaximumHealth, 1000);
        this.SetBase(Stats.MaximumShield, 200);
        this.World.Configuration.DuelConfiguration = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MaximumSpectatorsPerDuelRoom = 10 };
        this.World.Configuration.DuelConfiguration.DuelAreas.Add(new Model.DuelArea { Id = Guid.NewGuid(), Index = 2 });
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.EnterOtherAsync("Other", 0x0102).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IDuelEndedPlugIn>(x => x.DuelEndedAsync()).ConfigureAwait(false), Is.EqualTo(Hex($"C1 11 AA 03 00 00 00 {Text(string.Empty, 10)}")));
        await new DuelActions().HandleDuelRequestAsync(other, this.Player).ConfigureAwait(false);
        var room = this.Player.DuelRoom!;
        this.Connection.TakePackets();
        var packets = await this.ShowAsync<IInitializeDuelPlugIn>(x => x.InitializeDuelAsync(room)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex($"C1 1E AA 07 00 02 {Text("Other", 10)} {Text(this.Player.Name, 10)} 01 02 02 00"), Hex("C1 05 AA 0D 00") }));
        Assert.That(await this.ShowOneAsync<IShowDuelScoreUpdatePlugIn>(x => x.UpdateScoreAsync(room)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A AA 04 01 02 02 00 00 00")));

        other.Attributes![Stats.CurrentHealth] = 255;
        other.Attributes.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.CurrentShield);
        this.Player.Attributes![Stats.CurrentHealth] = 1000;
        this.Connection.TakePackets();
        Assert.That(await this.ShowOneAsync<IDuelHealthUpdatePlugIn>(x => x.UpdateHealthAsync(room)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C AA 05 01 02 02 00 19 64 32 00")));
        Assert.That(
            await this.ShowOneAsync<IDuelStatusUpdatePlugIn>(x => x.UpdateStatusAsync([null, room, null, null, room])).ConfigureAwait(false),
            Is.EqualTo(Hex($"C1 5C AA 06 {Text(string.Empty, 22)} {Text("Other", 10)} {Text(this.Player.Name, 10)} 00 00 {Text(string.Empty, 44)}")));
        Assert.That(await this.ShowOneAsync<IDuelEndedPlugIn>(x => x.DuelEndedAsync()).ConfigureAwait(false), Is.EqualTo(Hex($"C1 11 AA 03 00 01 02 {Text("Other", 10)}")));
    }

    /// <summary>Clients before season 4 know only the answer to a question for a duel.</summary>
    [Test]
    public void OldClients()
    {
        this.Player.ClientVersion = Classic;
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<IShowDuelRequestResultPlugIn>(), Is.Not.Null);
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<IShowDuelRequestPlugIn>(), Is.Null);
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<IDuelEndedPlugIn>(), Is.Null);
        Assert.That(this.Player.ViewPlugIns.GetPlugIn<IInitializeDuelPlugIn>(), Is.Null);
    }

    /// <summary>Friends come and go.</summary>
    [Test]
    public async Task FriendsAsync()
    {
        Assert.That(await this.ShowOneAsync<IFriendAddedPlugIn>(x => x.FriendAddedAsync("Friend")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0F C1 01 {Text("Friend", 10)} FF")));
        Assert.That(await this.ShowOneAsync<IFriendDeletedPlugIn>(x => x.FriendDeletedAsync("Friend")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E C3 01 {Text("Friend", 10)}")));
        Assert.That(await this.ShowOneAsync<IFriendStateUpdatePlugIn>(x => x.FriendStateUpdateAsync("Friend", 2)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E C4 {Text("Friend", 10)} 02")));
        Assert.That(await this.ShowOneAsync<IShowFriendRequestPlugIn>(x => x.ShowFriendRequestAsync("Friend")).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0D C2 {Text("Friend", 10)}")));
        Assert.That(await this.ShowOneAsync<IShowFriendInvitationResultPlugIn>(x => x.ShowFriendInvitationResultAsync(true, 0x01020304)).ConfigureAwait(false), Is.EqualTo(Hex("C3 08 CB 01 01 02 03 04")));
        Assert.That(await this.ShowOneAsync<ILetterDeletedPlugIn>(x => x.LetterDeletedAsync(0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 C8 01 02 01")));
        foreach (var (result, expected) in new[]
        {
            (LetterSendSuccess.TryAgain, 0), (LetterSendSuccess.Success, 1), (LetterSendSuccess.MailboxFull, 2), (LetterSendSuccess.ReceiverNotExists, 3),
            (LetterSendSuccess.CantSendToYourself, 4), (LetterSendSuccess.NotEnoughMoney, 7),
        })
        {
            Assert.That(await this.ShowOneAsync<ILetterSendResultPlugIn>(x => x.LetterSendResultAsync(result, 0x01020304)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 08 C5 {expected:X2} 04 03 02 01")));
        }
    }

    /// <summary>The friends, then the letters, then the questions.</summary>
    [Test]
    public async Task InitializeAsync()
    {
        this.AddLetter("First", true);
        this.AddLetter("Second", false);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.ShowAsync<IInitializeMessengerPlugIn>(x => x.InitializeMessengerAsync(new MessengerInitializationData("Me", ["One", "Two"], ["Three"]), 50)).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(4));
        Assert.That(packets[0], Is.EqualTo(Hex($"C2 00 1D C0 02 32 02 {Text("One", 10)} FF {Text("Two", 10)} FF")));
        Assert.That(packets[1], Is.EqualTo(Hex($"C3 6B C6 00 00 00 {Text("Sender", 10)} {Text("2026-12-24 07:05:09", 30)} {Text("First", 60)} 00")));
        Assert.That(packets[2], Is.EqualTo(Hex($"C3 6B C6 00 01 00 {Text("Sender", 10)} {Text("2026-12-24 07:05:09", 30)} {Text("Second", 60)} 01")));
        Assert.That(packets[3], Is.EqualTo(Hex($"C1 0D C2 {Text("Three", 10)}")));
        var added = await this.ShowOneAsync<IAddToLetterListPlugIn>(x => x.AddToLetterListAsync(this.Character.Letters.First(), 0x0102, true)).ConfigureAwait(false);
        Assert.That((added[4], added[5], added[106]), Is.EqualTo((2, 1, 2)));
        Assert.That(await this.ShowOneAsync<IAddToLetterListPlugIn>(x => x.AddToLetterListAsync(new(), 0, false)).ConfigureAwait(false), Has.Length.EqualTo(107));
    }

    /// <summary>A letter shows how its sender looked.</summary>
    [Test]
    public async Task LetterAsync()
    {
        this.AddLetter("First", true);
        this.AddLetter("Second", true);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var letter = new Model.LetterBody { Id = Guid.NewGuid(), Header = this.Character.Letters.Last(), Message = "Hé", Rotation = 5, Animation = 6 };
        Assert.That(await this.ShowOneAsync<IShowLetterPlugIn>(x => x.ShowLetterAsync(letter)).ConfigureAwait(false), Is.EqualTo(Hex($"C4 00 20 C7 01 00 03 00 {Text(string.Empty, 18)} 05 06 48 C3 A9 00")));
        letter.SenderAppearance = new Model.AppearanceData { Id = Guid.NewGuid(), CharacterClass = this.World.Class };
        var appearance = new byte[this.Player.ViewPlugIns.GetPlugIn<HNMO.GameServer.RemoteView.IAppearanceSerializer>()!.NeededSpace];
        this.Player.ViewPlugIns.GetPlugIn<HNMO.GameServer.RemoteView.IAppearanceSerializer>()!.WriteAppearanceData(appearance, letter.SenderAppearance, false);
        Assert.That(appearance.Any(x => x != 0), Is.True);
        Assert.That((await this.ShowOneAsync<IShowLetterPlugIn>(x => x.ShowLetterAsync(letter)).ConfigureAwait(false))[8..26], Is.EqualTo(appearance));

        this.Player.ClientVersion = Extended;
        var extended = await this.ShowOneAsync<IShowLetterPlugIn>(x => x.ShowLetterAsync(letter)).ConfigureAwait(false);
        Assert.That((extended.Length, extended[4], Convert.ToHexString(extended[48..])), Is.EqualTo((54, 1, "050648C3A900")));
        Assert.That(extended[6..48].Any(x => x != 0), Is.True);
        letter.Header = new Model.LetterHeader { Id = Guid.NewGuid() };
        Assert.That(await this.ShowAsync<IShowLetterPlugIn>(x => x.ShowLetterAsync(letter)).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>How the client comes into a chat room.</summary>
    [Test]
    public async Task ChatRoomAsync()
    {
        ChatServerAuthenticationInfo Info(string token, string host = "8.8.4.4") => new(1, 0x0102, "Me", host, token);
        var expected = Hex($"C3 24 CA {Text("8.8.4.4", 15)} 02 01 {BitConverter.ToString(BitConverter.GetBytes(4000000000u)).Replace("-", " ", StringComparison.Ordinal)} 01 {Text("Friend", 10)} 01");
        Assert.That(await this.ShowOneAsync<IChatRoomCreatedPlugIn>(x => x.ChatRoomCreatedAsync(Info("4000000000"), "Friend", true)).ConfigureAwait(false), Is.EqualTo(expected));
        var failed = Hex($"C3 24 CA {Text(string.Empty, 21)} 01 {Text("Friend", 10)} 00");
        Assert.That(await this.ShowOneAsync<IChatRoomCreatedPlugIn>(x => x.ChatRoomCreatedAsync(Info("4000000000"), "Friend", false)).ConfigureAwait(false), Is.EqualTo(failed));
        Assert.That(await this.ShowOneAsync<IChatRoomCreatedPlugIn>(x => x.ChatRoomCreatedAsync(Info("-1"), "Friend", true)).ConfigureAwait(false), Is.EqualTo(failed));
        Assert.That(await this.ShowOneAsync<IChatRoomCreatedPlugIn>(x => x.ChatRoomCreatedAsync(Info("1", string.Empty), "Friend", true)).ConfigureAwait(false), Is.EqualTo(failed));
    }

    /// <summary>Clients from outside don't get addresses which only work inside.</summary>
    /// <param name="host">The configured address.</param>
    /// <param name="echo">The address over which the client came.</param>
    /// <param name="client">The address of the client.</param>
    /// <param name="isGatewayMode">Whether the clients come over a gateway.</param>
    /// <param name="expected">What the client gets.</param>
    [TestCase("8.8.4.4", null, "8.8.8.8", true, "8.8.4.4")]
    [TestCase("8.8.4.4", "9.9.9.9", "8.8.8.8", true, "9.9.9.9")]
    [TestCase("chat.example", null, "8.8.8.8", true, "chat.example")]
    [TestCase("chat.example", "9.9.9.9", null, false, "9.9.9.9")]
    [TestCase(" ", null, "8.8.8.8", false, null)]
    [TestCase("10.0.0.1", null, "8.8.8.8", false, "10.0.0.1")]
    [TestCase("10.0.0.1", null, "8.8.8.8", true, null)]
    [TestCase("10.0.0.1", null, null, true, null)]
    [TestCase("10.0.0.1", null, "192.168.0.3", true, "10.0.0.1")]
    [TestCase("10.0.0.1", null, "127.0.0.1", true, "10.0.0.1")]
    [TestCase("8.8.4.4", "10.0.0.1", "8.8.8.8", true, null)]
    [TestCase("127.0.0.1", null, "8.8.8.8", true, null)]
    [TestCase("169.254.3.4", null, "8.8.8.8", true, null)]
    [TestCase("0.0.0.0", null, "8.8.8.8", true, null)]
    [TestCase("::", null, "8.8.8.8", true, null)]
    [TestCase("fd00::1", null, "8.8.8.8", true, null)]
    [TestCase("2001:4860::1", null, "8.8.8.8", true, "2001:4860::1")]
    [TestCase("::ffff:100.64.0.1", null, "8.8.8.8", true, null)]
    [TestCase("100.127.255.255", null, "8.8.8.8", true, null)]
    [TestCase("100.128.0.1", null, "8.8.8.8", true, "100.128.0.1")]
    [TestCase("101.64.0.1", null, "8.8.8.8", true, "101.64.0.1")]
    public void ChatAddress(string host, string? echo, string? client, bool isGatewayMode, string? expected)
        => Assert.That(ChatServerAddress.Select(host, echo is null ? null : IPAddress.Parse(echo), client is null ? null : IPAddress.Parse(client), isGatewayMode), Is.EqualTo(expected));

    private static string Text(string text, int length) => Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(text), .. new byte[length - text.Length]]);

    private void AddLetter(string subject, bool isRead) => this.Character.Letters.Add(new Model.LetterHeader
    {
        Id = Guid.NewGuid(),
        SenderName = "Sender",
        Subject = subject,
        LetterDate = new DateTime(2026, 12, 24, 7, 5, 9, DateTimeKind.Utc),
        ReadFlag = isRead,
    });

    private async Task<Player> EnterOtherAsync(string name, ushort id)
    {
        var character = this.World.Character(130, 140);
        character.Name = name;
        var (other, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        other.Id = id;
        return other;
    }
}
