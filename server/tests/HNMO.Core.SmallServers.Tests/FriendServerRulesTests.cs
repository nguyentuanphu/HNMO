// <copyright file="FriendServerRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using HNMO.FriendServer;
using HNMO.Interfaces;
using Moq;
using NUnit.Framework;

/// <summary>Rules of the friend server which the vectors don't have.</summary>
[TestFixture]
public sealed class FriendServerRulesTests
{
    /// <summary>Only the server of the player is told, but every server gets a letter.</summary>
    [Test]
    public async Task OnlyServerOfPlayerIsToldAsync()
    {
        var servers = new Dictionary<byte, Mock<IGameServer>> { [0] = new(), [3] = new(), [255] = new() };
        var notifier = new FriendNotifierToGameServer(servers.ToDictionary(x => (int)x.Key, x => x.Value.Object));
        var data = new MessengerInitializationData("Ann", [], []);
        var room = new ChatServerAuthenticationInfo(1, 2, "Ann", "127.0.0.1", "3");
        foreach (var id in new[] { 3, 4, 256 + 3, -1 })
        {
            await notifier.FriendRequestAsync("Ben", "Ann", id);
            await notifier.InitializeMessengerAsync(id, data);
            await notifier.FriendOnlineStateChangedAsync(id, "Ann", "Ben", 7);
            await notifier.ChatRoomCreatedAsync(id, room, "Ben");
        }

        servers[3].Verify(x => x.FriendRequestAsync("Ben", "Ann"), Times.Once);
        servers[3].Verify(x => x.InitializeMessengerAsync(data), Times.Once);
        servers[3].Verify(x => x.FriendOnlineStateChangedAsync("Ann", "Ben", 7), Times.Once);
        servers[3].Verify(x => x.ChatRoomCreatedAsync(room, "Ben"), Times.Once);
        foreach (var server in servers.Values)
        {
            server.VerifyNoOtherCalls();
        }
    }

    [Test]
    public async Task EndOfFriendshipIsSavedAsync()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Ann", "Ben", accepted: true, requestOpen: false);
        await harness.Sut.DeleteFriendAsync("Ann", "Ben");
        Assert.That((harness.Rows.Count, harness.SaveCallCount), Is.EqualTo((0, 1)));
    }

    /// <summary>The friends and open requests come when the player enters the game.</summary>
    [Test]
    public async Task MessengerIsFilledAsync()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Ann", "Ben", accepted: true, requestOpen: false);
        harness.AddRow("Cid", "Ann", accepted: false, requestOpen: true);
        await harness.SeedOnlineAsync("Ann", 4);
        harness.NotifierMock.Verify(
            x => x.InitializeMessengerAsync(4, It.Is<MessengerInitializationData>(d => d.PlayerName == "Ann" && d.Friends.SequenceEqual(new[] { "Ben" }) && d.OpenFriendRequests.SequenceEqual(new[] { "Cid" }))),
            Times.Once);
    }

    /// <summary>Both get their own ticket for the same room, with the name of the other one.</summary>
    [Test]
    public async Task BothGetTheirTicketAsync()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Ann", "Ben", accepted: true, requestOpen: false);
        harness.AddRow("Ben", "Ann", accepted: true, requestOpen: false);
        await harness.SeedOnlineAsync("Ann", 1);
        await harness.SeedOnlineAsync("Ben", 2);
        await harness.Sut.CreateChatRoomAsync("Ann", "Ben");
        Assert.That(
            harness.ChatRoomNotifications.Select(x => (x.ServerId, x.Info.ClientName, x.Info.RoomId, x.FriendName)),
            Is.EqualTo(new[] { (1, "Ann", (ushort)1, "Ben"), (2, "Ben", (ushort)1, "Ann") }));
    }

    /// <summary>A change is told to the end before the next one, and an error stays without effect.</summary>
    [Test]
    public void ChangeWaitsUntilItIsTold()
    {
        var told = false;
        var notifier = new Mock<IFriendNotifier>();
        notifier.Setup(x => x.FriendOnlineStateChangedAsync(1, "Ann", "Ben", It.IsAny<int>())).Returns(async () =>
        {
            await Task.Delay(100);
            told = true;
            throw new InvalidOperationException("The server is gone.");
        });
        var ann = new OnlineFriend(notifier.Object, "Ann", 1);
        Assert.DoesNotThrow(() => ann.OnNext(new OnlineFriend(notifier.Object, "Ben", 2)));
        Assert.That(told, Is.True);
    }

    /// <summary>An old subscription which is given back again doesn't end a new one.</summary>
    [Test]
    public void OldSubscriptionEndsOnce()
    {
        var notifier = Mock.Of<IFriendNotifier>();
        var (ann, ben) = (new OnlineFriend(notifier, "Ann", 1), new OnlineFriend(notifier, "Ben", 2));
        var old = ann.Subscribe(ben);
        old.Dispose();
        Assert.That(ann.HasSubscriber(ben), Is.False);
        ann.Subscribe(ben);
        old.Dispose();
        Assert.That(ann.HasSubscriber(ben), Is.True);
    }

    /// <summary>Who has gone gives back its subscriptions, once, and tells nobody anything any more.</summary>
    [Test]
    public void GoneFriendEndsEverything()
    {
        var notifier = new Mock<IFriendNotifier>();
        var (ann, ben) = (new OnlineFriend(notifier.Object, "Ann", 1), new OnlineFriend(notifier.Object, "Ben", 2));
        var link = new Mock<IDisposable>();
        ann.AddSubscription(link.Object);
        ann.Subscribe(ben);
        ann.Dispose();
        ann.Dispose();
        link.Verify(x => x.Dispose(), Times.Once);
        Assert.That(ann.HasSubscriber(ben), Is.False);
        ann.ChangeServer(5);
        Assert.That(ann.ServerId, Is.EqualTo(1));
        notifier.VerifyNoOtherCalls();
    }
}
