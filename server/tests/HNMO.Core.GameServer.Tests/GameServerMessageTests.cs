// <copyright file="GameServerMessageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Collections.Immutable;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>What the other servers tell the players of a server.</summary>
[TestFixture]
internal class GameServerMessageTests : GameServerTestBase
{
    /// <summary>Starts the server.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task StartAsync() => await this.Server.StartAsync().ConfigureAwait(false);

    /// <summary>Everybody who is connected gets a message, also without a character. The world chat needs one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForAllAsync()
    {
        var (_, views) = await this.JoinAsync("A").ConfigureAwait(false);
        var (_, waiting) = await this.ConnectAsync().ConfigureAwait(false);
        waiting.TakeLog();
        await this.Server.SendGlobalMessageAsync("Hello", MessageType.GoldenCenter).ConfigureAwait(false);
        await this.Server.WorldChatMessageAsync("B", "Hi").ConfigureAwait(false);
        await ExpectAsync(views, "GoldenCenter: Hello", "World B: Hi").ConfigureAwait(false);
        await ExpectAsync(waiting, "GoldenCenter: Hello").ConfigureAwait(false);
    }

    /// <summary>A client which doesn't take its message holds up nobody.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SlowClientAsync()
    {
        var (_, slow) = await this.JoinAsync("A").ConfigureAwait(false);
        var (_, views) = await this.JoinAsync("B").ConfigureAwait(false);
        var isDone = new TaskCompletionSource();
        slow.Before = () => isDone.Task;
        await this.Server.SendGlobalMessageAsync("Hello", MessageType.BlueNormal).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        await ExpectAsync(views, "BlueNormal: Hello").ConfigureAwait(false);
        Assert.That(slow.TakeLog(), Is.Empty);
        isDone.SetResult();
        await ExpectAsync(slow, "BlueNormal: Hello").ConfigureAwait(false);
    }

    /// <summary>The chat of a guild and of an alliance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildChatAsync()
    {
        var (first, firstViews) = await this.JoinAsync("A").ConfigureAwait(false);
        var (second, secondViews) = await this.JoinAsync("B").ConfigureAwait(false);
        var (_, thirdViews) = await this.JoinAsync("C").ConfigureAwait(false);
        (first.GuildStatus, second.GuildStatus) = (new(1, GuildPosition.GuildMaster), new(2, GuildPosition.GuildMaster));
        this.Servers.Answers[nameof(IGuildServer.GetAllianceGuildsAsync)] = _ => ImmutableList.Create(new AllianceGuildEntry(1, "One", 1, default), new AllianceGuildEntry(2, "Two", 1, default));
        await this.Server.GuildChatMessageAsync(1, "X", "guild").ConfigureAwait(false);
        await this.Server.AllianceChatMessageAsync(1, "X", "all").ConfigureAwait(false);
        await ExpectAsync(firstViews, "Guild X: guild", "Alliance X: all").ConfigureAwait(false);
        await ExpectAsync(secondViews, "Alliance X: all").ConfigureAwait(false);
        await ExpectAsync(thirdViews).ConfigureAwait(false);
    }

    /// <summary>The own player hears that somebody else tries its account.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondLoginAsync()
    {
        var (_, views) = await this.JoinAsync("A", "first").ConfigureAwait(false);
        var (_, others) = await this.JoinAsync("B", "second").ConfigureAwait(false);
        await this.Server.PlayerAlreadyLoggedInAsync(5, "first").ConfigureAwait(false);
        await this.Server.PlayerAlreadyLoggedInAsync(4, "nobody").ConfigureAwait(false);
        await this.Server.PlayerAlreadyLoggedInAsync(4, "first").ConfigureAwait(false);
        await ExpectAsync(views, "BlueNormal: Somebody else has tried to log in to your account.").ConfigureAwait(false);
        await ExpectAsync(others).ConfigureAwait(false);
    }

    /// <summary>A player or an account can be sent away.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectAsync()
    {
        var (first, _) = await this.JoinAsync("A", "first").ConfigureAwait(false);
        var (second, secondViews) = await this.JoinAsync("B", "second").ConfigureAwait(false);
        var (third, thirdViews) = await this.JoinAsync("C", "third").ConfigureAwait(false);
        Assert.That(await this.Server.DisconnectPlayerAsync("x").ConfigureAwait(false) || await this.Server.DisconnectAccountAsync("x").ConfigureAwait(false), Is.False);
        Assert.That(await this.Server.DisconnectPlayerAsync("A").ConfigureAwait(false), Is.True);
        Assert.That(first.PlayerState.CurrentState.IsDisconnectedOrFinished() && second.PlayerState.CurrentState.IsLoggedIn(), Is.True);
        Assert.That(await this.Server.DisconnectAccountAsync("second").ConfigureAwait(false), Is.True);
        Assert.That(await this.Server.DisconnectAccountAsync("third", "Reason", 5).ConfigureAwait(false), Is.True);
        Assert.That(second.PlayerState.CurrentState.IsDisconnectedOrFinished() && third.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True);
        await ExpectAsync(secondViews).ConfigureAwait(false);
        await ExpectAsync(thirdViews, "BlueNormal: Reason").ConfigureAwait(false);
    }

    /// <summary>A banned player leaves, and its account stays banned.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BanAsync()
    {
        var (player, _) = await this.JoinAsync("A").ConfigureAwait(false);
        var account = player.Account!;
        Assert.That(await this.Server.BanPlayerAsync("B").ConfigureAwait(false), Is.False);
        Assert.That(await this.Server.BanPlayerAsync("A").ConfigureAwait(false), Is.True);
        Assert.That((account.State, player.PlayerState.CurrentState.IsDisconnectedOrFinished()), Is.EqualTo((AccountState.Banned, true)));
    }

    /// <summary>Who comes into a guild or leaves it is shown with it. When it leaves, the clients still get its last position.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MembershipAsync()
    {
        var (player, views) = await this.JoinAsync("A").ConfigureAwait(false);
        var (_, others) = await this.JoinAsync("B").ConfigureAwait(false);
        views.TakeLog();
        await this.Server.AssignGuildToPlayerAsync("x", new(7, GuildPosition.GuildMaster)).ConfigureAwait(false);
        await this.Server.AssignGuildToPlayerAsync("A", new(7, GuildPosition.GuildMaster)).ConfigureAwait(false);
        await ExpectAsync(views, "A in 7 False").ConfigureAwait(false);
        await ExpectAsync(others, "A in 7 False").ConfigureAwait(false);
        await this.Server.GuildPlayerKickedAsync("B").ConfigureAwait(false);
        await this.Server.GuildPlayerKickedAsync("A").ConfigureAwait(false);
        Assert.That(player.GuildStatus, Is.Null);
        Assert.That((views.TakeLog(), others.TakeLog()), Is.EqualTo((new[] { "A left as GuildMaster" }, new[] { "A left as GuildMaster" })));
    }

    /// <summary>A client which doesn't answer holds up the end of a membership only for five seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SlowGuildClientAsync()
    {
        var (player, views) = await this.JoinAsync("A").ConfigureAwait(false);
        player.GuildStatus = new(7, GuildPosition.NormalMember);
        var isDone = new TaskCompletionSource();
        views.Before = () => isDone.Task;
        var leaving = this.Server.GuildPlayerKickedAsync("A").AsTask();
        await this.PassAsync(4900).ConfigureAwait(false);
        Assert.That((leaving.IsCompleted, player.GuildStatus?.GuildId), Is.EqualTo((false, 7u)));
        await this.PassAsync(200).ConfigureAwait(false);
        await leaving.WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(player.GuildStatus, Is.Null);
        isDone.SetResult();
    }

    /// <summary>With a guild all its members and its enemies end.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeletedGuildAsync()
    {
        var context = (GameServerContext)this.Server.Context;
        List<uint> deleted = [];
        context.GuildDeleted += (_, e) => deleted.Add(e.GuildId);
        var (first, views) = await this.JoinAsync("A").ConfigureAwait(false);
        var (second, _) = await this.JoinAsync("B").ConfigureAwait(false);
        views.TakeLog();
        (first.GuildStatus, second.GuildStatus) = (new(7, GuildPosition.NormalMember), new(8, GuildPosition.GuildMaster));
        await this.Server.GuildHostilityChangedAsync(7, [9], 8, [10], true).ConfigureAwait(false);
        Assert.That(context.AreGuildsRival(7, 8) && context.AreGuildsRival(9, 10) && first.IsGuildRival(second), Is.True);
        await this.Server.GuildDeletedAsync(7).ConfigureAwait(false);
        Assert.That((first.GuildStatus, second.GuildStatus?.GuildId, deleted.Single(), views.TakeLog().Single()), Is.EqualTo(((GuildMemberStatus?)null, (uint?)8, 7u, "A left as NormalMember")));
        Assert.That((context.AreGuildsRival(7, 8), context.AreGuildsRival(9, 10)), Is.EqualTo((false, true)));
        await this.Server.GuildHostilityChangedAsync(9, [], 10, [], false).ConfigureAwait(false);
        Assert.That(context.AreGuildsRival(9, 10), Is.False);
    }

    /// <summary>A change of an alliance is a change of both guilds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllianceAsync()
    {
        List<uint> changed = [];
        ((GameServerContext)this.Server.Context).GuildChanged += (_, e) => changed.Add(e.GuildId);
        await this.Server.AllianceCreatedAsync(1, 2).ConfigureAwait(false);
        await this.Server.AllianceDisbandedAsync(3, 4).ConfigureAwait(false);
        Assert.That(changed, Is.EqualTo(new[] { 1u, 2u, 3u, 4u }));
    }

    /// <summary>Only who is logged in is told that the server restarts, and is saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartNoticeAsync()
    {
        var (_, views) = await this.JoinAsync("A").ConfigureAwait(false);
        await this.ConnectAsync().ConfigureAwait(false);
        Assert.That(await this.Server.SendHostUpdateNoticeAsync(3).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.Server.SendHostUpdateNoticeAsync(0).ConfigureAwait(false), Is.EqualTo(1));
        await ExpectAsync(
            views,
            "GoldenCenter: The server restarts for an update in 3 minutes.",
            "GoldenCenter: The server now restarts for an update. Please come back in a few minutes.").ConfigureAwait(false);
        var (_, vietnameseViews) = await this.JoinAsync("B", "other", "vi").ConfigureAwait(false);
        Assert.That(await this.Server.SendHostUpdateNoticeAsync(0).ConfigureAwait(false), Is.EqualTo(2));
        await ExpectAsync(vietnameseViews, "GoldenCenter: Máy chủ đang khởi động lại để cập nhật. Hãy quay lại sau vài phút.").ConfigureAwait(false);
        Assert.That(await this.Server.SaveAllPlayersAsync().ConfigureAwait(false), Is.EqualTo(2));
    }

    /// <summary>A letter is loaded into the data of the player before it's shown, and only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterAsync()
    {
        var (player, views) = await this.JoinAsync("A").ConfigureAwait(false);
        var letters = player.SelectedCharacter!.Letters;
        letters.Add(new Model.LetterHeader { Id = Guid.NewGuid() });
        var stored = player.PersistenceContext.CreateNew<LetterHeader>();
        (stored.Subject, stored.ReceiverName) = ("Title", "A");
        await this.Server.LetterReceivedAsync(new() { Id = Guid.NewGuid(), ReceiverName = "A" }).ConfigureAwait(false);
        await this.Server.LetterReceivedAsync(new() { Id = stored.Id, ReceiverName = "B" }).ConfigureAwait(false);
        await this.Server.LetterReceivedAsync(new() { Id = stored.Id }).ConfigureAwait(false);
        Assert.That(letters, Has.Count.EqualTo(1));
        await this.Server.LetterReceivedAsync(new() { Id = stored.Id, ReceiverName = "A" }).ConfigureAwait(false);
        await this.Server.LetterReceivedAsync(new() { Id = stored.Id, ReceiverName = "A" }).ConfigureAwait(false);
        Assert.That((letters.Count, letters[1]), Is.EqualTo((2, stored)));
        await ExpectAsync(views, "letter Title 1 True").ConfigureAwait(false);
    }

    /// <summary>What comes from the friends.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FriendsAsync()
    {
        this.World.Configuration.MaximumLetters = 50;
        var (_, views) = await this.JoinAsync("A").ConfigureAwait(false);
        await this.Server.FriendRequestAsync("B", "A").ConfigureAwait(false);
        await this.Server.FriendRequestAsync("A", "B").ConfigureAwait(false);
        await this.Server.FriendOnlineStateChangedAsync("A", "B", 2).ConfigureAwait(false);
        await this.Server.InitializeMessengerAsync(new("A", ["B", "C"], [])).ConfigureAwait(false);
        await ExpectAsync(views, "friend B?", "B on 2", "messenger B,C 50").ConfigureAwait(false);
    }

    /// <summary>Without a usable address a chat room can't be reached.</summary>
    /// <param name="host">The address of the chat server.</param>
    /// <param name="isUsable">Whether it's usable.</param>
    /// <returns>The task.</returns>
    [TestCase("203.0.113.5", true)]
    [TestCase("chat.example.com", true)]
    [TestCase("", false)]
    [TestCase("  ", false)]
    [TestCase("0.0.0.0", false)]
    [TestCase("a b", false)]
    public async Task ChatRoomAsync(string host, bool isUsable)
    {
        var (_, views) = await this.JoinAsync("A").ConfigureAwait(false);
        await this.Server.ChatRoomCreatedAsync(new(0, 1, "A", host, "123"), "B").ConfigureAwait(false);
        await ExpectAsync(views, $"chat with B {isUsable}").ConfigureAwait(false);
    }
}
