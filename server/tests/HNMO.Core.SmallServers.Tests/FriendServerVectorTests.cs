// <copyright file="FriendServerVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using HNMO.FriendServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

[TestFixture]
public sealed class FriendServerVectorTests
{
    public static readonly string[] VectorIds =
    [
        "fs-request-offline-target",
        "fs-request-online-target",
        "fs-request-repeated-returns-false-still-notifies",
        "fs-response-accept-creates-reciprocal-row-and-pushes-online",
        "fs-response-decline-updates-requester-only",
        "fs-response-without-request-noop",
        "fs-delete-both-online-unsubscribes-and-deletes-both-rows",
        "fs-is-friend-both-online-uses-subscription",
        "fs-is-friend-one-offline-falls-back-to-db",
        "fs-get-online-server-id-visible-invisible-offline",
        "fs-set-visibility-false-maps-to-offline-255",
        "fs-set-visibility-offline-unknown-character-noop",
        "fs-create-chat-room-allows-invisible-friend-quirk",
        "fs-invite-to-chat-room-rejects-invisible-friend",
        "fs-invite-to-chat-room-succeeds-when-visible-friend",
        "fs-forward-letter-broadcasts-all-game-servers",
        "fs-online-friends-case-sensitive",
    ];

    [Test]
    public async Task Vector_FsRequestOfflineTarget()
    {
        var harness = new FriendTestHarness();
        await harness.SeedOnlineAsync("Alice", 1);

        var added = await harness.Sut.FriendRequestAsync("Alice", "Bob");

        Assert.That(added, Is.True);
        Assert.That(harness.Rows, Has.Count.EqualTo(1));
        Assert.That(harness.Rows[0].CharacterName, Is.EqualTo("Alice"));
        Assert.That(harness.Rows[0].FriendName, Is.EqualTo("Bob"));
        Assert.That(harness.Rows[0].Accepted, Is.False);
        Assert.That(harness.Rows[0].RequestOpen, Is.True);
        Assert.That(harness.NotifiedRequests, Is.Empty);
    }

    [Test]
    public async Task Vector_FsRequestOnlineTarget()
    {
        var harness = new FriendTestHarness();
        await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);

        var added = await harness.Sut.FriendRequestAsync("Alice", "Bob");

        Assert.That(added, Is.True);
        Assert.That(harness.Rows, Has.Count.EqualTo(1));
        Assert.That(harness.NotifiedRequests, Is.EqualTo(new[] { ("Alice", "Bob", 2) }));
    }

    [Test]
    public async Task Vector_FsRequestRepeatedReturnsFalseStillNotifies()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Alice", "Bob", accepted: false, requestOpen: true);
        await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);

        var added = await harness.Sut.FriendRequestAsync("Alice", "Bob");

        Assert.That(added, Is.False);
        Assert.That(harness.Rows, Has.Count.EqualTo(1));
        Assert.That(harness.NotifiedRequests, Is.EqualTo(new[] { ("Alice", "Bob", 2) }));
    }

    [Test]
    public async Task Vector_FsResponseAcceptCreatesReciprocalRowAndPushesOnline()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Alice", "Bob", accepted: false, requestOpen: true);
        await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);
        harness.StateChanges.Clear();

        await harness.Sut.FriendResponseAsync("Bob", "Alice", accepted: true);

        Assert.That(harness.Rows, Has.Count.EqualTo(2));
        Assert.That(harness.Rows.All(r => r.Accepted && !r.RequestOpen), Is.True);
        Assert.That(
            harness.StateChanges,
            Is.EqualTo(new[]
            {
                (2, "Bob", "Alice", 1),
                (1, "Alice", "Bob", 2),
            }));
    }

    [Test]
    public async Task Vector_FsResponseDeclineUpdatesRequesterOnly()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Alice", "Bob", accepted: false, requestOpen: true);
        await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);
        harness.StateChanges.Clear();

        await harness.Sut.FriendResponseAsync("Bob", "Alice", accepted: false);

        Assert.That(harness.Rows, Has.Count.EqualTo(1));
        Assert.That(harness.Rows[0].Accepted, Is.False);
        Assert.That(harness.Rows[0].RequestOpen, Is.False);
        Assert.That(harness.StateChanges, Is.Empty);
    }

    [Test]
    public async Task Vector_FsResponseWithoutRequestNoop()
    {
        var harness = new FriendTestHarness();
        await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);
        harness.StateChanges.Clear();

        await harness.Sut.FriendResponseAsync("Bob", "Alice", accepted: true);

        Assert.That(harness.Rows, Is.Empty);
        Assert.That(harness.StateChanges, Is.Empty);
    }

    [Test]
    public async Task Vector_FsDeleteBothOnlineUnsubscribesAndDeletesBothRows()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Alice", "Bob", accepted: true, requestOpen: false);
        harness.AddRow("Bob", "Alice", accepted: true, requestOpen: false);
        await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);
        harness.StateChanges.Clear();

        await harness.Sut.DeleteFriendAsync("Alice", "Bob");

        Assert.That(harness.Rows, Is.Empty);
        Assert.That(
            harness.StateChanges,
            Is.EqualTo(new[]
            {
                (2, "Bob", "Alice", 255),
                (1, "Alice", "Bob", 255),
            }));
        Assert.That(await harness.Sut.IsFriendAsync("Alice", "Bob"), Is.False);
    }

    [Test]
    public async Task Vector_FsIsFriendBothOnlineUsesSubscription()
    {
        var harness = new FriendTestHarness();
        var alice = new OnlineFriend(harness.NotifierMock.Object, "Alice", 1);
        var bob = new OnlineFriend(harness.NotifierMock.Object, "Bob", 2);
        FriendServer.BindSymmetricalSubscriptions(alice, bob);
        harness.Sut.OnlineFriends["Alice"] = alice;
        harness.Sut.OnlineFriends["Bob"] = bob;
        harness.DbQueryCount = 0;

        var areFriends = await harness.Sut.IsFriendAsync("Alice", "Bob");

        Assert.That(areFriends, Is.True);
        Assert.That(harness.DbQueryCount, Is.EqualTo(0));
    }

    [Test]
    public async Task Vector_FsIsFriendOneOfflineFallsBackToDb()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Alice", "Bob", accepted: true, requestOpen: false);
        await harness.SeedOnlineAsync("Alice", 1);
        harness.DbQueryCount = 0;

        var areFriends = await harness.Sut.IsFriendAsync("Alice", "Bob");

        Assert.That(areFriends, Is.True);
        Assert.That(harness.DbQueryCount, Is.GreaterThan(0));
    }

    [Test]
    public async Task Vector_FsGetOnlineServerIdVisibleInvisibleOffline()
    {
        var harness = new FriendTestHarness();
        harness.Sut.OnlineFriends["Visible"] = new OnlineFriend(harness.NotifierMock.Object, "Visible", 3);
        harness.Sut.OnlineFriends["Hidden"] = new OnlineFriend(harness.NotifierMock.Object, "Hidden", FriendServer.InvisibleServerId);
        harness.Sut.OnlineFriends["Gone"] = new OnlineFriend(harness.NotifierMock.Object, "Gone", FriendServer.OfflineServerId);

        Assert.That(await harness.Sut.GetOnlineServerIdAsync("Visible"), Is.EqualTo((byte?)3));
        Assert.That(await harness.Sut.GetOnlineServerIdAsync("Hidden"), Is.Null);
        Assert.That(await harness.Sut.GetOnlineServerIdAsync("Gone"), Is.Null);
        Assert.That(await harness.Sut.GetOnlineServerIdAsync("Absent"), Is.Null);
    }

    [Test]
    public async Task Vector_FsSetVisibilityFalseMapsToOffline255()
    {
        var harness = new FriendTestHarness();
        harness.AddRow("Alice", "Bob", accepted: true, requestOpen: false);
        harness.AddRow("Bob", "Alice", accepted: true, requestOpen: false);
        var aliceId = await harness.SeedOnlineAsync("Alice", 1);
        await harness.SeedOnlineAsync("Bob", 2);
        harness.StateChanges.Clear();

        await harness.Sut.SetPlayerVisibilityStateAsync(1, aliceId, "Alice", isVisible: false);

        Assert.That(harness.Sut.OnlineFriends["Alice"].ServerId, Is.EqualTo(255));
        Assert.That(harness.StateChanges, Is.EqualTo(new[] { (2, "Bob", "Alice", 255) }));
        Assert.That(await harness.Sut.GetOnlineServerIdAsync("Alice"), Is.Null);
    }

    [Test]
    public async Task Vector_FsSetVisibilityOfflineUnknownCharacterNoop()
    {
        var harness = new FriendTestHarness();
        await harness.Sut.SetPlayerVisibilityStateAsync(1, Guid.NewGuid(), "Ghost", isVisible: false);

        Assert.That(harness.Sut.OnlineFriends.ContainsKey("Ghost"), Is.False);
        Assert.That(harness.StateChanges, Is.Empty);
    }

    [Test]
    public async Task Vector_FsCreateChatRoomAllowsInvisibleFriendQuirk()
    {
        var harness = new FriendTestHarness();
        var alice = new OnlineFriend(harness.NotifierMock.Object, "Alice", 1);
        var bob = new OnlineFriend(harness.NotifierMock.Object, "Bob", FriendServer.InvisibleServerId);
        FriendServer.BindSymmetricalSubscriptions(alice, bob);
        harness.Sut.OnlineFriends["Alice"] = alice;
        harness.Sut.OnlineFriends["Bob"] = bob;

        await harness.Sut.CreateChatRoomAsync("Alice", "Bob");

        Assert.That(harness.CreatedRoomCount, Is.EqualTo(1));
        Assert.That(harness.RegisteredChatNames, Is.EqualTo(new[] { "Alice", "Bob" }));
    }

    [Test]
    public async Task Vector_FsInviteToChatRoomRejectsInvisibleFriend()
    {
        var harness = new FriendTestHarness();
        var alice = new OnlineFriend(harness.NotifierMock.Object, "Alice", 1);
        var bob = new OnlineFriend(harness.NotifierMock.Object, "Bob", FriendServer.InvisibleServerId);
        FriendServer.BindSymmetricalSubscriptions(alice, bob);
        harness.Sut.OnlineFriends["Alice"] = alice;
        harness.Sut.OnlineFriends["Bob"] = bob;

        var invited = await harness.Sut.InviteFriendToChatRoomAsync("Alice", "Bob", 5);

        Assert.That(invited, Is.False);
        Assert.That(harness.RegisteredChatNames, Is.Empty);
    }

    [Test]
    public async Task Vector_FsInviteToChatRoomSucceedsWhenVisibleFriend()
    {
        var harness = new FriendTestHarness();
        var alice = new OnlineFriend(harness.NotifierMock.Object, "Alice", 1);
        var bob = new OnlineFriend(harness.NotifierMock.Object, "Bob", 2);
        FriendServer.BindSymmetricalSubscriptions(alice, bob);
        harness.Sut.OnlineFriends["Alice"] = alice;
        harness.Sut.OnlineFriends["Bob"] = bob;

        var invited = await harness.Sut.InviteFriendToChatRoomAsync("Alice", "Bob", 5);

        Assert.That(invited, Is.True);
        Assert.That(harness.ChatRoomNotifications, Has.Count.EqualTo(1));
        Assert.That(harness.ChatRoomNotifications[0].ServerId, Is.EqualTo(2));
        Assert.That(harness.ChatRoomNotifications[0].FriendName, Is.EqualTo("Alice"));
    }

    [Test]
    public async Task Vector_FsForwardLetterBroadcastsAllGameServers()
    {
        var delivered = new List<byte>();
        var gameServers = new Dictionary<byte, IGameServer>();
        foreach (byte serverId in new byte[] { 0, 1, 2 })
        {
            var captured = serverId;
            var mockGs = new Mock<IGameServer>();
            mockGs.Setup(g => g.LetterReceivedAsync(It.IsAny<LetterHeader>()))
                .Callback(() => delivered.Add(captured))
                .Returns(ValueTask.CompletedTask);
            gameServers[captured] = mockGs.Object;
        }

        var notifier = new FriendNotifierToGameServer(gameServers);
        var chatMock = new Mock<IChatServer>();
        var persistenceMock = new Mock<IPersistenceContextProvider>();
        var sut = new FriendServer(notifier, chatMock.Object, persistenceMock.Object, NullLogger<FriendServer>.Instance);

        var letter = new LetterHeader { Id = Guid.NewGuid(), SenderName = "Alice", ReceiverName = "Bob", Subject = "Hello" };
        await sut.ForwardLetterAsync(letter);

        Assert.That(delivered, Is.EqualTo(new byte[] { 0, 1, 2 }));
    }

    [Test]
    public async Task Vector_FsOnlineFriendsCaseSensitive()
    {
        var harness = new FriendTestHarness();
        await harness.SeedOnlineAsync("Alice", 1);

        Assert.That(await harness.Sut.GetOnlineServerIdAsync("alice"), Is.Null);
        Assert.That(await harness.Sut.GetOnlineServerIdAsync("Alice"), Is.EqualTo((byte?)1));
    }

    [Test]
    public async Task Edge_PlayerEnteredGameIsolatesBootstrapExceptionAndStillSetsOnline()
    {
        var harness = new FriendTestHarness { ThrowOnInitializeMessenger = true };
        await harness.Sut.PlayerEnteredGameAsync(3, Guid.NewGuid(), "ResilientPlayer");

        Assert.That(await harness.Sut.GetOnlineServerIdAsync("ResilientPlayer"), Is.EqualTo((byte?)3));
    }

    private sealed class FriendTestHarness
    {
        private readonly Dictionary<string, Guid> _characterIds = new(StringComparer.Ordinal);
        private ushort _nextRoomId = 1;
        private byte _nextChatIndex;

        public FriendTestHarness()
        {
            this.NotifierMock = new Mock<IFriendNotifier>();
            this.NotifierMock
                .Setup(n => n.FriendRequestAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
                .Callback<string, string, int>((req, recv, srv) => this.NotifiedRequests.Add((req, recv, srv)))
                .Returns(ValueTask.CompletedTask);
            this.NotifierMock
                .Setup(n => n.FriendOnlineStateChangedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
                .Callback<int, string, string, int>((srv, player, friend, fSrv) => this.StateChanges.Add((srv, player, friend, fSrv)))
                .Returns(ValueTask.CompletedTask);
            this.NotifierMock
                .Setup(n => n.ChatRoomCreatedAsync(It.IsAny<int>(), It.IsAny<ChatServerAuthenticationInfo>(), It.IsAny<string>()))
                .Callback<int, ChatServerAuthenticationInfo, string>((srv, info, friend) => this.ChatRoomNotifications.Add((srv, info, friend)))
                .Returns(ValueTask.CompletedTask);
            this.NotifierMock
                .Setup(n => n.InitializeMessengerAsync(It.IsAny<int>(), It.IsAny<MessengerInitializationData>()))
                .Returns(() => this.ThrowOnInitializeMessenger
                    ? ValueTask.FromException(new InvalidOperationException("Simulated messenger failure"))
                    : ValueTask.CompletedTask);

            var chatMock = new Mock<IChatServer>();
            chatMock.Setup(c => c.CreateChatRoomAsync())
                .Returns(() =>
                {
                    this.CreatedRoomCount++;
                    return ValueTask.FromResult(this._nextRoomId++);
                });
            chatMock.Setup(c => c.RegisterClientAsync(It.IsAny<ushort>(), It.IsAny<string>()))
                .Returns<ushort, string>((roomId, clientName) =>
                {
                    this.RegisteredChatNames.Add(clientName);
                    var info = new ChatServerAuthenticationInfo(this._nextChatIndex++, roomId, clientName, "127.0.0.1", "123456");
                    return ValueTask.FromResult<ChatServerAuthenticationInfo?>(info);
                });

            var persistenceMock = new Mock<IPersistenceContextProvider>();
            persistenceMock.Setup(p => p.CreateNewFriendServerContext())
                .Returns(this.BuildContextMock);

            this.Sut = new FriendServer(
                this.NotifierMock.Object,
                chatMock.Object,
                persistenceMock.Object,
                NullLogger<FriendServer>.Instance);
        }

        public FriendServer Sut { get; }

        public Mock<IFriendNotifier> NotifierMock { get; }

        public List<FriendViewItem> Rows { get; } = [];

        public List<(string Requester, string Receiver, int ServerId)> NotifiedRequests { get; } = [];

        public List<(int ServerId, string Player, string Friend, int FriendServerId)> StateChanges { get; } = [];

        public List<(int ServerId, ChatServerAuthenticationInfo Info, string FriendName)> ChatRoomNotifications { get; } = [];

        public List<string> RegisteredChatNames { get; } = [];

        public int CreatedRoomCount { get; private set; }

        public int DbQueryCount { get; set; }

        public bool ThrowOnInitializeMessenger { get; set; }

        public Guid EnsureCharacter(string name)
        {
            if (!this._characterIds.TryGetValue(name, out var id))
            {
                id = Guid.NewGuid();
                this._characterIds[name] = id;
            }

            return id;
        }

        public void AddRow(string characterName, string friendName, bool accepted, bool requestOpen)
        {
            var charId = this.EnsureCharacter(characterName);
            var friendId = this.EnsureCharacter(friendName);
            this.Rows.Add(new FriendViewItem
            {
                CharacterName = characterName,
                FriendName = friendName,
                Id = Guid.NewGuid(),
                CharacterId = charId,
                FriendId = friendId,
                Accepted = accepted,
                RequestOpen = requestOpen,
            });
        }

        public async Task<Guid> SeedOnlineAsync(string name, byte serverId)
        {
            var id = this.EnsureCharacter(name);
            await this.Sut.PlayerEnteredGameAsync(serverId, id, name);
            return id;
        }

        private IFriendServerContext BuildContextMock()
        {
            var ctx = new Mock<IFriendServerContext>();
            ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            ctx.Setup(c => c.GetFriendByNamesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, string, CancellationToken>((charName, friendName, _) =>
                {
                    this.DbQueryCount++;
                    var match = this.Rows.FirstOrDefault(r => r.CharacterName == charName && r.FriendName == friendName);
                    return ValueTask.FromResult<Friend?>(match);
                });
            ctx.Setup(c => c.CreateNewFriendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, string, CancellationToken>((charName, friendName, _) =>
                {
                    var item = new FriendViewItem
                    {
                        CharacterName = charName,
                        FriendName = friendName,
                        Id = Guid.NewGuid(),
                        CharacterId = this.EnsureCharacter(charName),
                        FriendId = this.EnsureCharacter(friendName),
                    };
                    this.Rows.Add(item);
                    return ValueTask.FromResult<Friend>(item);
                });
            ctx.Setup(c => c.DeleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((charName, friendName, _) =>
                {
                    this.Rows.RemoveAll(r => r.CharacterName == charName && r.FriendName == friendName);
                })
                .Returns(ValueTask.CompletedTask);
            ctx.Setup(c => c.GetFriendsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((charId, _) =>
                {
                    IEnumerable<FriendViewItem> list = this.Rows.Where(r => r.CharacterId == charId).ToArray();
                    return ValueTask.FromResult(list);
                });
            ctx.Setup(c => c.GetFriendNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((charId, _) =>
                {
                    IEnumerable<string> list = this.Rows.Where(r => r.CharacterId == charId && r.Accepted).Select(r => r.FriendName).ToArray();
                    return ValueTask.FromResult(list);
                });
            ctx.Setup(c => c.GetOpenFriendRequesterNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((charId, _) =>
                {
                    IEnumerable<string> list = this.Rows.Where(r => r.FriendId == charId && r.RequestOpen).Select(r => r.CharacterName).ToArray();
                    return ValueTask.FromResult(list);
                });
            return ctx.Object;
        }
    }
}
