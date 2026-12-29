// <copyright file="GameServerEdgeCaseParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Threading;
using HNMO.GameLogic;
using HNMO.GameServer.Spectating;
using HNMO.Interfaces;

/// <summary>Deterministic edge-case tests for <see cref="GameServer"/> messaging/disconnects and <see cref="EventSpectatorRelay"/> multi-room isolation.</summary>
[TestFixture]
internal sealed class GameServerEdgeCaseParityTests : GameServerTestBase
{
    [SetUp]
    public async Task StartAsync() => await this.Server.StartAsync().ConfigureAwait(false);

    [Test]
    public async Task EmptyGlobalMessageIsSuppressedWhileWhitespaceAndWorldPrefixDeliverAsync()
    {
        var (player, views) = await this.JoinAsync("Hero").ConfigureAwait(false);
        await this.Server.SendGlobalMessageAsync(string.Empty, MessageType.BlueNormal).ConfigureAwait(false);
        await this.Server.SendGlobalMessageAsync("   ", MessageType.BlueNormal).ConfigureAwait(false);
        await this.Server.WorldChatMessageAsync("Sender", string.Empty).ConfigureAwait(false);
        await ExpectAsync(views, "BlueNormal:    ", "BlueNormal: [World] Sender: ").ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState.IsLoggedIn(), Is.True);
    }

    [Test]
    public async Task ConcurrentDisconnectRequestsCompleteSafelyAndLeaveOtherPlayersOnlineAsync()
    {
        var (target, _) = await this.JoinAsync("Target", "targetAcc").ConfigureAwait(false);
        var (bystander, _) = await this.JoinAsync("Bystander", "otherAcc").ConfigureAwait(false);

        var attempts = Enumerable.Range(0, 6)
            .Select(i => Task.Run(async () => i % 2 == 0
                ? await this.Server.DisconnectPlayerAsync("Target").ConfigureAwait(false)
                : await this.Server.DisconnectAccountAsync("targetAcc").ConfigureAwait(false)))
            .ToArray();

        var results = await Task.WhenAll(attempts).WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(results.Any(r => r), Is.True);
        Assert.That(target.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True);
        Assert.That(bystander.PlayerState.CurrentState.IsLoggedIn(), Is.True);
    }

    [Test]
    public async Task RelayIsolatesRoomsOrdersSnapshotsAndDetachesRemainingRoomsOnDispose()
    {
        var attaches = new List<string>();
        var detaches = new List<string>();
        var relay = new EventSpectatorRelay(
            defaultMaxViewersPerRoom: 4,
            onAttachUpstream: roomId => attaches.Add(roomId),
            onDetachUpstream: roomId => detaches.Add(roomId));

        var sinkA = new RecordingSink("viewer-shared");
        var sinkB1 = new RecordingSink("viewer-shared");
        var sinkB2 = new RecordingSink("viewer-b2");
        var sinkC = new RecordingSink("viewer-c");

        Assert.That(relay.JoinRoom("room-c", sinkC), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("room-a", sinkA), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("room-b", sinkB1), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("room-b", sinkB2), Is.EqualTo(SpectatorJoinResult.Joined));

        Assert.That(relay.GetSnapshots().Select(s => s.RoomId), Is.EqualTo(new[] { "room-a", "room-b", "room-c" }));
        Assert.That(attaches, Is.EquivalentTo(new[] { "room-a", "room-b", "room-c" }));

        // Publishing to room-a must not leak into room-b or room-c.
        Assert.That(await relay.PublishAsync("room-a", "evA", new byte[] { 1 }).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(sinkA.Count, Is.EqualTo(1));
        Assert.That(sinkB1.Count, Is.Zero);
        Assert.That(sinkB2.Count, Is.Zero);
        Assert.That(sinkC.Count, Is.Zero);

        // Removing shared viewer prunes room-a (empty) while keeping room-b alive for viewer-b2.
        Assert.That(relay.RemoveViewerFromAllRooms("viewer-shared"), Is.EqualTo(2));
        Assert.That(detaches, Is.EqualTo(new[] { "room-a" }));
        Assert.That(relay.GetRoomSnapshot("room-a"), Is.Null);
        Assert.That(relay.GetRoomSnapshot("room-b")?.ViewerCount, Is.EqualTo(1));
        Assert.That(await relay.PublishAsync("room-b", "evB", new byte[] { 2 }).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(sinkB2.Count, Is.EqualTo(1));
        Assert.That(sinkB1.Count, Is.Zero);

        // Closing room-c detaches only room-c.
        Assert.That(relay.CloseRoom("room-c"), Is.True);
        Assert.That(relay.CloseRoom("room-c"), Is.False);
        Assert.That(detaches, Is.EquivalentTo(new[] { "room-a", "room-c" }));

        // Dispose detaches remaining room-b once and blocks further joins.
        relay.Dispose();
        relay.Dispose();
        Assert.That(detaches, Is.EquivalentTo(new[] { "room-a", "room-c", "room-b" }));
        Assert.That(relay.ActiveRoomCount, Is.Zero);
        Assert.That(relay.JoinRoom("room-d", new RecordingSink("late")), Is.EqualTo(SpectatorJoinResult.Disposed));
    }

    private sealed class RecordingSink(string viewerId) : ISpectatorSink
    {
        public string ViewerId { get; } = viewerId;

        public int Count { get; private set; }

        public ValueTask DeliverAsync(SpectatorEventFrame frame, CancellationToken cancellationToken)
        {
            this.Count++;
            return ValueTask.CompletedTask;
        }
    }
}
