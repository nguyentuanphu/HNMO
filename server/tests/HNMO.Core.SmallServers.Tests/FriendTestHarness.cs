// <copyright file="FriendTestHarness.cs" company="HNMO">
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

/// <summary>A friend server with a stand-in for the database.</summary>
internal sealed class FriendTestHarness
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

    public int SaveCallCount { get; set; }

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
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => this.SaveCallCount++).ReturnsAsync(true);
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
