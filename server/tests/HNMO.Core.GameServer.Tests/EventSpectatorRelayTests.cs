// <copyright file="EventSpectatorRelayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Threading;
using HNMO.GameServer.Spectating;
using HNMO.Interfaces;

/// <summary>Tests the shared per-room observer/relay invariants for event spectating.</summary>
[TestFixture]
internal sealed class EventSpectatorRelayTests
{
    [Test]
    public async Task RelayAttachesUpstreamOnceOnFirstViewerAndDetachesOnceOnLastViewer()
    {
        var attaches = new List<string>();
        var detaches = new List<string>();
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 29, 1, 0, 0, TimeSpan.Zero));

        using var relay = new EventSpectatorRelay(
            defaultMaxViewersPerRoom: 3,
            onAttachUpstream: roomId => attaches.Add(roomId),
            onDetachUpstream: roomId => detaches.Add(roomId),
            timeProvider: clock);

        var viewer1 = new RecordingSink("v1");
        var viewer2 = new RecordingSink("v2");
        var viewer3 = new RecordingSink("v3");
        var viewer4 = new RecordingSink("v4");

        Assert.That(relay.JoinRoom("bc-1", viewer1), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("bc-1", viewer2), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("bc-1", viewer2), Is.EqualTo(SpectatorJoinResult.AlreadyJoined));
        Assert.That(relay.JoinRoom("bc-1", viewer3), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("bc-1", viewer4), Is.EqualTo(SpectatorJoinResult.RoomFull));

        Assert.That(attaches, Is.EqualTo(new[] { "bc-1" }));
        Assert.That(detaches, Is.Empty);
        Assert.That(relay.ActiveRoomCount, Is.EqualTo(1));
        Assert.That(relay.TotalViewerCount, Is.EqualTo(3));

        var targeted = await relay.PublishAsync("bc-1", "wave", new byte[] { 1, 2, 3 }).ConfigureAwait(false);
        Assert.That(targeted, Is.EqualTo(3));
        Assert.That(viewer1.Frames.Single().Sequence, Is.EqualTo(1));
        Assert.That(viewer2.Frames.Single().EventKind, Is.EqualTo("wave"));
        Assert.That(viewer3.Frames.Single().TimestampUtc, Is.EqualTo(clock.GetUtcNow()));

        Assert.That(relay.LeaveRoom("bc-1", "v1"), Is.True);
        Assert.That(relay.LeaveRoom("bc-1", "v1"), Is.False);
        Assert.That(detaches, Is.Empty);

        Assert.That(relay.LeaveRoom("bc-1", "v2"), Is.True);
        Assert.That(detaches, Is.Empty);

        Assert.That(relay.LeaveRoom("bc-1", "v3"), Is.True);
        Assert.That(detaches, Is.EqualTo(new[] { "bc-1" }));
        Assert.That(relay.ActiveRoomCount, Is.Zero);
        Assert.That(relay.GetRoomSnapshot("bc-1"), Is.Null);
    }

    [Test]
    public async Task FailingSinkIsIsolatedAndRecordedWithoutAffectingOtherViewers()
    {
        var errors = new List<(string RoomId, string ViewerId)>();
        using var relay = new EventSpectatorRelay(
            defaultMaxViewersPerRoom: 8,
            onSinkError: (roomId, viewerId, _) => errors.Add((roomId, viewerId)));

        var healthyBefore = new RecordingSink("ok-1");
        var throwing = new ThrowingSink("bad");
        var healthyAfter = new RecordingSink("ok-2");

        Assert.That(relay.JoinRoom("cc-2", healthyBefore), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("cc-2", throwing), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(relay.JoinRoom("cc-2", healthyAfter), Is.EqualTo(SpectatorJoinResult.Joined));

        var targeted = await relay.PublishAsync("cc-2", "score", new byte[] { 9 }).ConfigureAwait(false);
        Assert.That(targeted, Is.EqualTo(3));
        Assert.That(healthyBefore.Frames, Has.Count.EqualTo(1));
        Assert.That(healthyAfter.Frames, Has.Count.EqualTo(1));
        Assert.That(errors, Is.EqualTo(new[] { ("cc-2", "bad") }));

        var snapshot = relay.GetRoomSnapshot("cc-2")!;
        Assert.That(snapshot.IsUpstreamAttached, Is.True);
        Assert.That(snapshot.PublishedFrames, Is.EqualTo(1));
        Assert.That(snapshot.DroppedOrFailedDeliveries, Is.EqualTo(1));
    }

    [Test]
    public void CloseAndDisposeDetachUpstreamOnceAndRejectFurtherJoins()
    {
        var detachCount = 0;
        var room = new EventSpectatorRoom("ds-1", 4, onDetachUpstream: _ => detachCount++);
        Assert.That(room.TryJoin(new RecordingSink("v1")), Is.EqualTo(SpectatorJoinResult.Joined));
        room.Close();
        room.Close();
        Assert.That(room.TryJoin(new RecordingSink("v2")), Is.EqualTo(SpectatorJoinResult.RoomClosed));
        Assert.That(room.IsUpstreamAttached, Is.False);
        Assert.That(detachCount, Is.EqualTo(1));

        room.Dispose();
        Assert.That(room.TryJoin(new RecordingSink("v3")), Is.EqualTo(SpectatorJoinResult.Disposed));
        Assert.That(detachCount, Is.EqualTo(1));
    }

    [Test]
    public async Task RemoveViewerFromAllRoomsAndAttachFailureRollbackStayConsistent()
    {
        var attaches = 0;
        var detaches = 0;
        var failAttach = true;

        using var failingRelay = new EventSpectatorRelay(
            onAttachUpstream: _ =>
            {
                if (failAttach)
                {
                    throw new InvalidOperationException("upstream unavailable");
                }

                attaches++;
            },
            onDetachUpstream: _ => detaches++);

        Assert.Throws<InvalidOperationException>(() => failingRelay.JoinRoom("room-a", new RecordingSink("v1")));
        Assert.That(failingRelay.ActiveRoomCount, Is.Zero);
        Assert.That(failingRelay.TotalViewerCount, Is.Zero);

        failAttach = false;
        Assert.That(failingRelay.JoinRoom("room-a", new RecordingSink("shared")), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(failingRelay.JoinRoom("room-b", new RecordingSink("shared")), Is.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(attaches, Is.EqualTo(2));

        Assert.That(failingRelay.RemoveViewerFromAllRooms("shared"), Is.EqualTo(2));
        Assert.That(detaches, Is.EqualTo(2));
        Assert.That(failingRelay.ActiveRoomCount, Is.Zero);
        Assert.That(await failingRelay.PublishAsync("room-a", "tick", ReadOnlyMemory<byte>.Empty).ConfigureAwait(false), Is.Zero);
    }

    [Test]
    public async Task ConcurrentJoinsAndLeavesAttachOnceAndDetachOnce()
    {
        var attachCount = 0;
        var detachCount = 0;
        using var room = new EventSpectatorRoom(
            "siege-1",
            maxViewers: 64,
            onAttachUpstream: _ => Interlocked.Increment(ref attachCount),
            onDetachUpstream: _ => Interlocked.Increment(ref detachCount));

        var joinTasks = Enumerable.Range(0, 32)
            .Select(i => Task.Run(() => room.TryJoin(new RecordingSink($"v-{i}"))))
            .ToArray();
        var results = await Task.WhenAll(joinTasks).ConfigureAwait(false);
        Assert.That(results, Is.All.EqualTo(SpectatorJoinResult.Joined));
        Assert.That(attachCount, Is.EqualTo(1));
        Assert.That(detachCount, Is.Zero);
        Assert.That(room.ViewerCount, Is.EqualTo(32));

        var leaveTasks = Enumerable.Range(0, 32)
            .Select(i => Task.Run(() => room.Leave($"v-{i}")))
            .ToArray();
        var left = await Task.WhenAll(leaveTasks).ConfigureAwait(false);
        Assert.That(left, Is.All.True);
        Assert.That(attachCount, Is.EqualTo(1));
        Assert.That(detachCount, Is.EqualTo(1));
        Assert.That(room.ViewerCount, Is.Zero);
    }

    private sealed class RecordingSink(string viewerId) : ISpectatorSink
    {
        public string ViewerId { get; } = viewerId;

        public List<SpectatorEventFrame> Frames { get; } = [];

        public ValueTask DeliverAsync(SpectatorEventFrame frame, CancellationToken cancellationToken)
        {
            this.Frames.Add(frame);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowingSink(string viewerId) : ISpectatorSink
    {
        public string ViewerId { get; } = viewerId;

        public ValueTask DeliverAsync(SpectatorEventFrame frame, CancellationToken cancellationToken)
            => ValueTask.FromException(new InvalidOperationException("slow/broken viewer"));
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
