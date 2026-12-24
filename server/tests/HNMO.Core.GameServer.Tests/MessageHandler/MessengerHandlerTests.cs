// <copyright file="MessengerHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets about friends, letters and chats.</summary>
[TestFixture]
internal class MessengerHandlerTests : HandlerTestBase
{
    /// <summary>What the server for friends is told.</summary>
    /// <param name="packet">The packet; "NAME" is a name with ten bytes, and "SHORT" one with nine.</param>
    /// <param name="call">The call, in which "A" is the player; <c>null</c> for none.</param>
    [TestCase("C1 C2 01 NAME", "FriendResponseAsync A Friend True")]
    [TestCase("C1 C2 00 NAME", "FriendResponseAsync A Friend False")]
    [TestCase("C1 C2 01 SHORT", null)]
    [TestCase("C1 C3 NAME", "DeleteFriendAsync A Friend")]
    [TestCase("C1 C3 SHORT", null)]
    [TestCase("C1 C4", null)]
    [TestCase("C1 CA NAME", "CreateChatRoomAsync A Friend")]
    [TestCase("C1 CA SHORT", null)]
    [TestCase("C1 CB NAME 00 0201 06050403", "InviteFriendToChatRoomAsync A Friend 258")]
    [TestCase("C1 CB NAME 00 0201 060504", null)]
    public async Task FriendsAsync(string packet, string? call)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.World.Servers.TakeLog();
        await this.SendAsync(packet.Replace("NAME", Text("Friend", 10), StringComparison.Ordinal).Replace("SHORT", Text("Friend", 9), StringComparison.Ordinal)).ConfigureAwait(false);
        Assert.That(this.World.Servers.TakeLog(), Is.EqualTo(call is null ? Array.Empty<string>() : [call.Replace(" A ", $" {this.Player.Name} ", StringComparison.Ordinal)]));
    }

    /// <summary>The client wants a friend, who doesn't exist.</summary>
    [Test]
    public async Task AddFriendAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 C1" + Text("Friend", 9)).ConfigureAwait(false), Is.Empty);
        var packets = await this.SendAsync("C1 C1" + Text("Friend", 10)).ConfigureAwait(false);
        Assert.That(System.Text.Encoding.UTF8.GetString(packets.Single()), Does.Contain("Friend"));
    }

    /// <summary>The client shows or hides itself.</summary>
    [Test]
    public async Task OnlineStateAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync("C1 C4 00").ConfigureAwait(false);
        Assert.That(this.Player.OnlineAsFriend, Is.False);
        await this.SendAsync("C1 C4 01").ConfigureAwait(false);
        Assert.That(this.Player.OnlineAsFriend, Is.True);
    }

    /// <summary>The number of the request comes back with the result of the invitation, in the other order of bytes.</summary>
    [Test]
    public async Task InvitationResultAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.SendAsync("C1 CB" + Text("Friend", 10) + "00 0201 06050403").ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex("C3 08 CB 00 03 04 05 06") }));
    }

    /// <summary>A letter which is too short can be sent again. Without its number, the number is 0.</summary>
    /// <param name="length">The length of the packet.</param>
    /// <param name="number">The number as the client gets it.</param>
    [TestCase(82, "04 03 02 01")]
    [TestCase(8, "04 03 02 01")]
    [TestCase(7, "00 00 00 00")]
    public async Task ShortLetterAsync(int length, string number)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.SendLetterAsync("", length).ConfigureAwait(false);
        Assert.That(packets.Select(CodeOf), Is.EqualTo(new[] { "0D", "C5" }));
        Assert.That(packets[1], Is.EqualTo(Hex($"C1 08 C5 00 {number}")));
        Assert.That(this.World.Servers.TakeLog().Where(x => x.StartsWith("Forward")), Is.Empty);
    }

    /// <summary>The parts of a letter.</summary>
    [TestCase("Hello", 88)]
    [TestCase("", 83)]
    public async Task LetterAsync(string message, int length)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.SendLetterAsync(message, length).ConfigureAwait(false);

        // The receiver doesn't exist.
        Assert.That(packets.Last(), Is.EqualTo(Hex("C1 08 C5 03 04 03 02 01")));
    }

    /// <summary>The client opens and deletes letters.</summary>
    [Test]
    public async Task ReadAndDeleteAsync()
    {
        this.AddLetter("First");
        this.AddLetter("Second");
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync("C1 C7 00 01").ConfigureAwait(false);
        await this.SendAsync("C1 C7 00 0200").ConfigureAwait(false);
        Assert.That(this.Problems, Is.Empty);

        // It has no content.
        await this.SendAsync("C1 C7 00 0100").ConfigureAwait(false);
        this.ExpectProblem();
        await this.SendAsync("C1 C8 00 01").ConfigureAwait(false);
        await this.SendAsync("C1 C8 00 0200").ConfigureAwait(false);
        Assert.That(this.Character.Letters, Has.Count.EqualTo(2));
        await this.SendAsync("C1 C8 07 0100").ConfigureAwait(false);
        this.ExpectProblem();
        Assert.That(this.World.Logger.Messages, Has.Some.Contains("unknown way 7"));
        Assert.That(await this.SendAsync("C1 C8 00 0100").ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 06 C8 01 01 00") }));
        Assert.That(this.Character.Letters.Select(x => x.Subject), Is.EqualTo(new[] { "First" }));
    }

    private async Task<List<byte[]>> SendLetterAsync(string message, int length)
    {
        var parts = Hex("C4 0000 C5 04030201" + Text("Nobody", 10) + Text("Title", 60) + "07 08" + "0500" + Text(message, Math.Max(length - 82, 0)));
        var packet = parts[..length];
        packet[2] = (byte)length;
        await this.Connection.ReceiveAsync(packet).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        return this.Connection.TakePackets();
    }

    private void AddLetter(string subject)
        => this.Character.Letters.Add(new Model.LetterHeader { Id = Guid.NewGuid(), SenderName = "Sender", Subject = subject });
}
