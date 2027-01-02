// <copyright file="SharedEventObserverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using System.Threading;
using HNMO.GameServer;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="SharedEventRoom"/>, <see cref="EventSpectatorFanoutHub"/>,
/// and <see cref="SpectatorRoomScope.EventPublic"/> packet filtering.
/// </summary>
[TestFixture]
public sealed class SharedEventObserverTests
{
    private static byte[] C1Packet(byte code, params byte[] rest)
    {
        var buf = new byte[3 + rest.Length];
        buf[0] = 0xC1;
        buf[1] = (byte)buf.Length;
        buf[2] = code;
        rest.CopyTo(buf, 3);
        return buf;
    }

    [Test]
    public async Task TwoViewers_ShareOneObserver_AndBothReceiveLivePacketsAsync()
    {
        var attachEvents = new List<bool>();
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4),
            mapId: 14,
            mapName: "Blood Castle",
            mapNameVi: "Huyết Lâu",
            onObserverAttachedChanged: attachEvents.Add);

        var hub = new EventSpectatorFanoutHub(enabled: true, maxEventSpectators: 20, maxSpectatorsPerRoom: 10);
        hub.OpenRoom(room);

        var j1 = hub.Join("s6", room.Key.RoomId);
        var j2 = hub.Join("s6", room.Key.RoomId);
        Assert.Multiple(() =>
        {
            Assert.That(j1.Accepted, Is.True);
            Assert.That(j2.Accepted, Is.True);
            Assert.That(room.ObserverAttachCount, Is.EqualTo(1), "Two viewers must share exactly one observer.");
            Assert.That(room.ViewerCount, Is.EqualTo(2));
            Assert.That(attachEvents, Is.EqualTo(new[] { true }));
        });

        // ObjectAnimation (0x18) is public and allowed.
        var anim = C1Packet(0x18, 0x01, 0x02, 0x03);
        Assert.That(room.PublishPacket(anim), Is.True);

        var f1 = await ReadFramesAsync(j1.Subscription!, 2);
        var f2 = await ReadFramesAsync(j2.Subscription!, 2);
        Assert.Multiple(() =>
        {
            Assert.That(f1[0].Kind, Is.EqualTo(LiveSpectatorFrameKind.Message));
            Assert.That(f1[1].Data.ToArray(), Is.EqualTo(anim));
            Assert.That(f2[1].Data.ToArray(), Is.EqualTo(anim));
        });

        j1.Subscription!.Dispose();
        Assert.That(room.IsObserverAttached, Is.True, "Observer stays attached while viewer 2 remains.");
        j2.Subscription!.Dispose();
        Assert.That(room.IsObserverAttached, Is.False, "Observer detaches when last viewer leaves.");
    }

    [Test]
    public void PrivatePackets_NeverLeaveEventPublicRoom()
    {
        var pveRoom = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.DevilSquare, 3), 9, "Devil Square", "Quảng Trường Quỷ");
        var pvpRoom = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.CastleSiege, 0), 30, "Valley of Loren", "Thung Lũng Loren");

        Assert.Multiple(() =>
        {
            // Blocked in EventPublic PvE & PvP
            Assert.That(pveRoom.PublishPacket(C1Packet(0x27, 0xFF, 0x01)), Is.False, "0x27 Mana must be dropped");
            Assert.That(pveRoom.PublishPacket(C1Packet(0x00, 0x01)), Is.False, "0x00 Public chat must be dropped");
            Assert.That(pveRoom.PublishPacket(C1Packet(0x02, 0x01)), Is.False, "0x02 Whisper must be dropped");
            Assert.That(pveRoom.PublishPacket(C1Packet(0x31, 0x01)), Is.False, "0x31 Shop/Vault must be dropped");
            Assert.That(pveRoom.PublishPacket(C1Packet(0xF1, 0x01)), Is.False, "0xF1 Auth must be dropped");
            Assert.That(pveRoom.PublishPacket(C1Packet(0xF3, 0x01)), Is.False, "0xF3 Inventory must be dropped");
            Assert.That(pveRoom.PublishPacket(C1Packet(0x18, 0x01), SpectatorPacketDirection.ClientToServer), Is.False, "C2S must be dropped");
            Assert.That(pveRoom.PublishPacket([0xC3, 0x04, 0x18, 0x01]), Is.False, "Encrypted C3 must be dropped");

            // Health (0x26 FE/FF): ALWAYS DROPPED in EVERY public event room (both PvE and PvP).
            Assert.That(pveRoom.PublishPacket(C1Packet(0x26, 0xFF, 0x00, 0x64)), Is.False, "0x26 HP/SD must be dropped in PvE too");
            Assert.That(pvpRoom.PublishPacket(C1Packet(0x26, 0xFF, 0x00, 0x64)), Is.False, "0x26 HP/SD must be dropped in PvP");
            Assert.That(pvpRoom.PublishPacket(C1Packet(0x26, 0xFE, 0x00, 0x64)), Is.False, "0x26 MaxHP must be dropped in PvP");
        });
    }

    [Test]
    public async Task LateJoiner_ReceivesFullSceneSnapshotBeforeLiveDeltasAsync()
    {
        var room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu");
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        var snapChar = C1Packet(0x12, 0x01, 0x02);
        var snapMonsterOld = C1Packet(0x13, 0x05, 0x06);
        var snapMonsterNew = C1Packet(0x13, 0x05, 0x07);
        var snapDeadMonster = C1Packet(0x13, 0x09, 0x09);
        var liveMove = C1Packet(0x15, 0x10, 0x11);

        Assert.Multiple(() =>
        {
            Assert.That(room.RecordSnapshotFrame(1, snapChar), Is.True);
            Assert.That(room.RecordSnapshotFrame(10, snapMonsterOld), Is.True);
            // Updating object 10 replaces its previous frame (no unbounded growth).
            Assert.That(room.RecordSnapshotFrame(10, snapMonsterNew), Is.True);
            Assert.That(room.RecordSnapshotFrame(11, snapDeadMonster), Is.True);
            Assert.That(room.LiveEntityCount, Is.EqualTo(3));
            // Dead or departed object is removed so late joiners never see it.
            room.RemoveSnapshotObject(11);
            Assert.That(room.LiveEntityCount, Is.EqualTo(2));
            Assert.That(room.RecordSnapshotFrame(12, C1Packet(0x27, 0xFF)), Is.False, "Snapshot must also reject 0x27 Mana");
        });

        var lateJoin = hub.Join("s6", room.Key.RoomId);
        Assert.That(lateJoin.Accepted, Is.True);
        Assert.That(room.PublishPacket(liveMove), Is.True);

        var frames = await ReadFramesAsync(lateJoin.Subscription!, 4);
        Assert.Multiple(() =>
        {
            Assert.That(frames[0].Kind, Is.EqualTo(LiveSpectatorFrameKind.Message));
            Assert.That(frames[1].Data.ToArray(), Is.EqualTo(snapChar));
            Assert.That(frames[2].Data.ToArray(), Is.EqualTo(snapMonsterNew));
            Assert.That(frames[3].Data.ToArray(), Is.EqualTo(liveMove));
        });
    }

    [Test]
    public async Task PvpRoom_DelaysOutputBy30SecondsAsync()
    {
        // Chaos Castle and Illusion Temple are competitive PvP too (30s delay).
        Assert.Multiple(() =>
        {
            Assert.That(EventSpectatorRealmRules.IsCompetitivePvp(SpectatableEventKind.ChaosCastle), Is.True);
            Assert.That(EventSpectatorRealmRules.IsCompetitivePvp(SpectatableEventKind.IllusionTemple), Is.True);
            Assert.That(EventSpectatorRealmRules.IsCompetitivePvp(SpectatableEventKind.CastleSiege), Is.True);
            Assert.That(EventSpectatorRealmRules.IsCompetitivePvp(SpectatableEventKind.Arena5v5), Is.True);
            Assert.That(EventSpectatorRealmRules.IsCompetitivePvp(SpectatableEventKind.BloodCastle), Is.False);
            Assert.That(EventSpectatorRealmRules.IsCompetitivePvp(SpectatableEventKind.DevilSquare), Is.False);
        });

        var now = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.ChaosCastle, 4),
            mapId: 21,
            mapName: "Chaos Castle",
            mapNameVi: "Hỗn Nguyên Lâu",
            pvpDelaySeconds: 30,
            utcNow: () => now);
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        var join = hub.Join("s6", room.Key.RoomId);
        Assert.That(join.Accepted, Is.True);

        var snap = C1Packet(0x13, 0x05, 0x06);
        var anim = C1Packet(0x18, 0x07, 0x08);
        Assert.That(room.RecordSnapshotFrame(55, snap), Is.True);
        Assert.That(room.PublishPacket(anim), Is.True);

        // At t=+10s: BOTH live frames AND snapshot updates are still buffered (0 visible to late joiners).
        now = now.AddSeconds(10);
        Assert.Multiple(() =>
        {
            Assert.That(room.FlushDelayedFrames(), Is.Zero);
            Assert.That(room.LiveEntityCount, Is.Zero, "Delayed snapshot must not expose current state early.");
        });

        // At t=+30s: both snapshot and live frame release cleanly.
        now = now.AddSeconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(room.FlushDelayedFrames(), Is.EqualTo(1));
            Assert.That(room.LiveEntityCount, Is.EqualTo(1));
        });

        var frames = await ReadFramesAsync(join.Subscription!, 2);
        Assert.That(frames[1].Data.ToArray(), Is.EqualTo(anim));
    }

    [Test]
    public void TwoGameServers_SameEventLevel_HaveDistinctRoomIds()
    {
        var gs1 = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4, ServerId: 1), 14, "Blood Castle", "Huyết Lâu");
        var gs2 = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4, ServerId: 2), 14, "Blood Castle", "Huyết Lâu");
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(gs1);
        hub.OpenRoom(gs2);

        Assert.Multiple(() =>
        {
            Assert.That(gs1.Key.RoomId, Is.Not.EqualTo(gs2.Key.RoomId));
            Assert.That(hub.GetRooms("s6"), Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task RoomEnds_AndSwitchOff_CloseAllViewersCleanlyAsync()
    {
        var room1 = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.IllusionTemple, 1), 45, "Illusion Temple", "Đền Ảo Ảnh");
        var room2 = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 1), 11, "Blood Castle", "Huyết Lâu");
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room1);
        hub.OpenRoom(room2);

        var j1 = hub.Join("s6", room1.Key.RoomId);
        var j2 = hub.Join("s6", room2.Key.RoomId);

        Assert.That(hub.CloseRoom(room1.Key.RoomId, "room_ended"), Is.True);
        var end1 = await ReadFramesAsync(j1.Subscription!, 2);
        using (var doc1 = JsonDocument.Parse(end1[1].Data))
        {
            Assert.That(doc1.RootElement.GetProperty("reason").GetString(), Is.EqualTo("room_ended"));
        }

        Assert.That(room1.IsObserverAttached, Is.False);

        // Switch off closes remaining viewers with "disabled" and refuses new joins.
        hub.SetEnabled(false);
        var end2 = await ReadFramesAsync(j2.Subscription!, 2);
        using (var doc2 = JsonDocument.Parse(end2[1].Data))
        {
            Assert.That(doc2.RootElement.GetProperty("reason").GetString(), Is.EqualTo("disabled"));
        }

        var denied = hub.Join("s6", room2.Key.RoomId);
        Assert.Multiple(() =>
        {
            Assert.That(denied.Accepted, Is.False);
            Assert.That(denied.ErrorCode, Is.EqualTo("feature_disabled"));
        });
    }

    [Test]
    public async Task SlowViewerIsDroppedAlone_AndClassicBoundsEnforcedAsync()
    {
        var room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu", viewerQueueCapacity: 2);
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        var slow = hub.Join("s6", room.Key.RoomId).Subscription!;
        var fast = hub.Join("s6", room.Key.RoomId).Subscription!;

        // Drain hello from fast only.
        _ = await ReadFramesAsync(fast, 1);

        // Send 2 frames: slow (hello still unread, capacity 2) overflows on #2 and drops alone; fast fits both.
        var pkt = C1Packet(0x18, 0x01);
        room.PublishPacket(pkt);
        room.PublishPacket(pkt);

        Assert.Multiple(() =>
        {
            Assert.That(slow.IsClosed, Is.True);
            Assert.That(slow.EndReason, Is.EqualTo("too_slow"));
            Assert.That(fast.IsClosed, Is.False);
            Assert.That(room.SlowDisconnects, Is.EqualTo(1));
        });

        // Classic bounds.
        Assert.Multiple(() =>
        {
            Assert.That(EventSpectatorRealmRules.IsEventAllowed("classic", SpectatableEventKind.BloodCastle, 6), Is.True);
            Assert.That(EventSpectatorRealmRules.IsEventAllowed("classic", SpectatableEventKind.BloodCastle, 7), Is.False);
            Assert.That(EventSpectatorRealmRules.IsEventAllowed("classic", SpectatableEventKind.DevilSquare, 4), Is.True);
            Assert.That(EventSpectatorRealmRules.IsEventAllowed("classic", SpectatableEventKind.DevilSquare, 5), Is.False);
            Assert.That(EventSpectatorRealmRules.IsEventAllowed("classic", SpectatableEventKind.ChaosCastle, 1), Is.False);
            Assert.That(EventSpectatorRealmRules.IsEventAllowed("classic", SpectatableEventKind.IllusionTemple, 1), Is.False);
        });
    }

    [Test]
    public async Task ConcurrentJoins_NeverExceedMaxEventSpectators_AndWrongSeasonRefusedAsync()
    {
        var s6Room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu");
        var s9Room = new SharedEventRoom(new EventRoomKey("s9", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu");
        var hub = new EventSpectatorFanoutHub(enabled: true, maxEventSpectators: 3, maxSpectatorsPerRoom: 3);
        hub.OpenRoom(s6Room);
        hub.OpenRoom(s9Room);

        // Session asking for s9 room with s6 realm key is refused.
        var wrongSeason = hub.Join("s6", s9Room.Key.RoomId);
        Assert.Multiple(() =>
        {
            Assert.That(wrongSeason.Accepted, Is.False);
            Assert.That(wrongSeason.ErrorCode, Is.EqualTo("room_not_found"));
        });

        // 10 parallel joins against global cap 3 must admit strictly 3 viewers.
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            Task.Run(() => hub.Join(i % 2 == 0 ? "s6" : "s9", i % 2 == 0 ? s6Room.Key.RoomId : s9Room.Key.RoomId))));

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r.Accepted), Is.EqualTo(3));
            Assert.That(results.Count(r => !r.Accepted && r.ErrorCode == "cap_reached"), Is.EqualTo(7));
            Assert.That(s6Room.ViewerCount + s9Room.ViewerCount, Is.EqualTo(3));
        });
    }

    [Test]
    public void PublicRoomsJson_UsesExpectedContractAndExcludesHostTelemetry()
    {
        var endsUtc = new DateTimeOffset(2027, 1, 2, 11, 30, 0, TimeSpan.Zero);
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.BloodCastle, Level: 4, InstanceIndex: 0, ServerId: 1),
            mapId: 14,
            mapName: "Blood Castle",
            mapNameVi: "Huyết Lâu",
            endsUtc: endsUtc);
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        var json = JsonSerializer.Serialize(hub.GetPublicRooms("s6"));
        using var doc = JsonDocument.Parse(json);
        var item = doc.RootElement[0];

        Assert.Multiple(() =>
        {
            Assert.That(item.GetProperty("roomId").GetString(), Is.EqualTo("s6-gs1-bloodcastle-4-0"));
            Assert.That(item.GetProperty("eventKind").GetString(), Is.EqualTo("BloodCastle"));
            Assert.That(item.GetProperty("eventLevel").GetInt32(), Is.EqualTo(4));
            Assert.That(item.GetProperty("serverId").GetInt32(), Is.EqualTo(1));
            Assert.That(item.GetProperty("mapId").GetInt32(), Is.EqualTo(14));
            Assert.That(item.GetProperty("mapName").GetString(), Is.EqualTo("Blood Castle"));
            Assert.That(item.GetProperty("mapNameVi").GetString(), Is.EqualTo("Huyết Lâu"));
            Assert.That(item.GetProperty("viewerCount").GetInt32(), Is.EqualTo(0));
            Assert.That(item.GetProperty("isPvp").GetBoolean(), Is.False);
            Assert.That(item.GetProperty("delaySeconds").GetInt32(), Is.EqualTo(0));
            Assert.That(item.GetProperty("healthHidden").GetBoolean(), Is.True);
            Assert.That(item.GetProperty("endsUtc").GetDateTimeOffset(), Is.EqualTo(endsUtc));
            Assert.That(item.TryGetProperty("outboundKbps", out _), Is.False);
            Assert.That(item.TryGetProperty("sessionMb", out _), Is.False);
            Assert.That(item.TryGetProperty("observerAttachCount", out _), Is.False);
        });

        var sample = new HNMO.GameLogic.PlugIns.LiveEventStream.LiveEventSnapshot(
            EventType: "BloodCastle",
            GameLevel: 4,
            State: "Playing",
            MapNumber: 14,
            MapName: "Blood Castle",
            Participants: [],
            Monsters: [],
            RemainingSeconds: 600,
            Targets: [],
            ServerId: 1);
        var eventJson = JsonSerializer.Serialize(sample);
        using var eventDoc = JsonDocument.Parse(eventJson);
        Assert.That(eventDoc.RootElement.GetProperty("serverId").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public void CloseRoomByInstance_NeverClosesDifferentRoomWithSameId()
    {
        var key = new EventRoomKey("s6", SpectatableEventKind.BloodCastle, Level: 4, InstanceIndex: 1, ServerId: 1);
        var first = new SharedEventRoom(key, 14, "Blood Castle", "Huyết Lâu");
        var second = new SharedEventRoom(key, 14, "Blood Castle", "Huyết Lâu");
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(first);
        hub.OpenRoom(second);

        Assert.Multiple(() =>
        {
            Assert.That(hub.CloseRoom(first, "room_ended"), Is.False, "Old room instance must not remove replacement room.");
            Assert.That(hub.GetRoom(key.RoomId), Is.SameAs(second));
            Assert.That(hub.CloseRoom(second, "room_ended"), Is.True);
            Assert.That(hub.GetRoom(key.RoomId), Is.Null);
        });
    }

    [Test]
    public void ObserverAttachAndDetach_OnlyActiveWhileViewersPresent()
    {
        var attachEvents = new List<bool>();
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.BloodCastle, Level: 4, InstanceIndex: 7, ServerId: 1),
            mapId: 14,
            mapName: "Blood Castle",
            mapNameVi: "Huyết Lâu",
            onObserverAttachedChanged: attached => attachEvents.Add(attached));
        var hub = new EventSpectatorFanoutHub(enabled: false);
        hub.OpenRoom(room);

        // While switched off, joins fail and observer never attaches.
        Assert.That(hub.Join("s6", room.Key.RoomId).Accepted, Is.False);
        Assert.That(attachEvents, Is.Empty);

        // When enabled: attaches on first viewer, stays attached on second, detaches on last.
        hub.SetEnabled(true);
        var v1 = hub.Join("s6", room.Key.RoomId).Subscription!;
        var v2 = hub.Join("s6", room.Key.RoomId).Subscription!;
        Assert.That(attachEvents, Is.EqualTo(new[] { true }));

        v1.Dispose();
        Assert.That(attachEvents, Is.EqualTo(new[] { true }));

        v2.Dispose();
        Assert.That(attachEvents, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public async Task SharedEventRoomObserver_DetachesFromObjectOnLeaveAndOnDisposeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var mapDef = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 14, Name = "Blood Castle", TerrainData = new byte[256 * 256] };
        var map = new HNMO.GameLogic.GameMap(mapDef, TimeSpan.FromSeconds(10), 1);
        var gsMock = new Moq.Mock<HNMO.GameLogic.IGameServerContext>();
        gsMock.Setup(g => g.LoggerFactory).Returns(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        gsMock.Setup(g => g.Configuration).Returns(player.GameContext.Configuration);
        gsMock.Setup(g => g.PlugInManager).Returns(player.GameContext.PlugInManager);
        gsMock.Setup(g => g.FeaturePlugIns).Returns(player.GameContext.FeaturePlugIns);
        gsMock.Setup(g => g.PersistenceContextProvider).Returns(player.GameContext.PersistenceContextProvider);

        var room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4, InstanceIndex: 9, ServerId: 1), 14, "Blood Castle", "Huyết Lâu");
        await using var observer = new SharedEventRoomObserver(gsMock.Object, map, room);
        observer.Start();
        observer.Attach();

        await observer.LocateableAddedAsync(player).ConfigureAwait(false);
        Assert.That(observer.ObservedObjectCount, Is.EqualTo(1));

        // Even if the player leaves while invisible GM, RemoveObserverAsync must still run.
        player.SelectedCharacter!.CharacterStatus = HNMO.DataModel.Entities.CharacterStatus.GameMaster;
        player.Attributes![HNMO.GameLogic.Attributes.Stats.IsInvisible] = 1;
        await observer.LocateableRemovedAsync(player).ConfigureAwait(false);
        Assert.That(observer.ObservedObjectCount, Is.EqualTo(0));

        // Adding another normal object and disposing the observer must detach it too.
        player.SelectedCharacter!.CharacterStatus = HNMO.DataModel.Entities.CharacterStatus.Normal;
        player.Attributes![HNMO.GameLogic.Attributes.Stats.IsInvisible] = 0;
        await observer.LocateableAddedAsync(player).ConfigureAwait(false);
        Assert.That(observer.ObservedObjectCount, Is.EqualTo(1));

        await observer.DisposeAsync().ConfigureAwait(false);
        Assert.That(observer.ObservedObjectCount, Is.EqualTo(0));
    }

    [Test]
    public async Task PvpDelay_LeaveAndRejoinWithin30s_ShowsNothingNewerAndSendsWaitingDelayAsync()
    {
        var clock = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.CastleSiege, 0, InstanceIndex: 21, ServerId: 1),
            mapId: 30,
            mapName: "Valley of Loren",
            mapNameVi: "Thung lũng Loren",
            pvpDelaySeconds: 30,
            utcNow: () => clock);
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        // First viewer joins, sees waitingDelaySeconds == 30 and no live snapshot packet yet.
        var v1 = hub.Join("s6", room.Key.RoomId).Subscription!;
        room.RecordSnapshotFrame(100, C1Packet(0x18, 0x01));
        var frames1 = await ReadFramesAsync(v1, 1);
        using (var doc = JsonDocument.Parse(frames1[0].Data))
        {
            Assert.That(doc.RootElement.GetProperty("waitingDelaySeconds").GetInt32(), Is.EqualTo(30));
        }

        Assert.That(room.LiveEntityCount, Is.EqualTo(0), "Delayed room must not expose snapshot before 30s.");

        // Viewer leaves and rejoins 10 seconds later -> buffers cleared on detach / still nothing newer than 30s.
        v1.Dispose();
        room.ClearBuffers();
        clock = clock.AddSeconds(10);
        var v2 = hub.Join("s6", room.Key.RoomId).Subscription!;
        room.RecordSnapshotFrame(100, C1Packet(0x18, 0x02));
        var frames2 = await ReadFramesAsync(v2, 1);
        using (var doc = JsonDocument.Parse(frames2[0].Data))
        {
            Assert.That(doc.RootElement.GetProperty("waitingDelaySeconds").GetInt32(), Is.EqualTo(30));
        }

        Assert.That(room.LiveEntityCount, Is.EqualTo(0));
    }

    [Test]
    public void Detach_ClearsLiveEntitiesAndDelayQueue()
    {
        var clock = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.ChaosCastle, 4, InstanceIndex: 22, ServerId: 1),
            mapId: 21,
            mapName: "Chaos Castle",
            mapNameVi: "Hỗn Nguyên Lâu",
            pvpDelaySeconds: 30,
            utcNow: () => clock);
        room.RecordSnapshotFrame(1, C1Packet(0x18, 0x01), immediate: true);
        room.RecordSnapshotFrame(2, C1Packet(0x18, 0x02), immediate: false);
        Assert.That(room.LiveEntityCount, Is.EqualTo(1));

        room.ClearBuffers();
        clock = clock.AddSeconds(60);
        Assert.That(room.FlushDelayedFrames(), Is.EqualTo(0));
        Assert.That(room.LiveEntityCount, Is.EqualTo(0));
    }

    [Test]
    public async Task ReconcileAttachment_NeverEndsWithViewerAndDetachedObserverAsync()
    {
        var states = new List<bool>();
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4, InstanceIndex: 23, ServerId: 1),
            mapId: 14,
            mapName: "Blood Castle",
            mapNameVi: "Huyết Lâu",
            onObserverAttachedChanged: attached => states.Add(attached));
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        // Rapid join/leave churn must always leave observer attached iff ViewerCount > 0.
        for (var i = 0; i < 20; i++)
        {
            var s = hub.Join("s6", room.Key.RoomId).Subscription!;
            s.Dispose();
        }

        var final = hub.Join("s6", room.Key.RoomId).Subscription!;
        Assert.Multiple(() =>
        {
            Assert.That(room.ViewerCount, Is.EqualTo(1));
            Assert.That(room.IsObserverAttached, Is.True);
            Assert.That(states.Last(), Is.True);
        });

        final.Dispose();
        Assert.Multiple(() =>
        {
            Assert.That(room.ViewerCount, Is.EqualTo(0));
            Assert.That(room.IsObserverAttached, Is.False);
            Assert.That(states.Last(), Is.False);
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task SecondViewerJoin_SnapshotRefreshSendsNothingToFirstViewerAsync()
    {
        var firstSawExtra = false;
        SharedEventRoom? roomRef = null;
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4, InstanceIndex: 24, ServerId: 1),
            mapId: 14,
            mapName: "Blood Castle",
            mapNameVi: "Huyết Lâu",
            beforeLateJoinSnapshot: () => roomRef!.RecordSnapshotFrame(55, C1Packet(0x18, 0x09), immediate: true));
        roomRef = room;
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        var v1 = hub.Join("s6", room.Key.RoomId).Subscription!;
        _ = await ReadFramesAsync(v1, 1); // hello

        // Second viewer triggers beforeLateJoinSnapshot; v1 must receive NO extra frame.
        var v2 = hub.Join("s6", room.Key.RoomId).Subscription!;
        var v2Frames = await ReadFramesAsync(v2, 2); // hello + snapshot packet #55

        // Verify v1 still has nothing queued by checking a timed read.
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        try
        {
            await foreach (var _ in v1.ReadAllAsync(cts.Token))
            {
                firstSawExtra = true;
                break;
            }
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Multiple(() =>
        {
            Assert.That(firstSawExtra, Is.False, "Late join snapshot refresh must not broadcast to existing viewers.");
            Assert.That(v2Frames, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task DelayedRoom_FirstViewerGetsWholeSceneAt30s_SecondViewerAt40sGetsSnapshotAsync()
    {
        var clock = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var room = new SharedEventRoom(
            new EventRoomKey("s6", SpectatableEventKind.ChaosCastle, 4, InstanceIndex: 31, ServerId: 1),
            mapId: 21,
            mapName: "Chaos Castle",
            mapNameVi: "Hỗn Nguyên Lâu",
            pvpDelaySeconds: 30,
            utcNow: () => clock);
        var hub = new EventSpectatorFanoutHub(enabled: true);
        hub.OpenRoom(room);

        // First viewer joins at t=0. Seed queues BOTH snapshot update and frame through the 30s delay queue.
        var v1 = hub.Join("s6", room.Key.RoomId).Subscription!;
        var v1Hello = await ReadFramesAsync(v1, 1);
        using (var doc = JsonDocument.Parse(v1Hello[0].Data))
        {
            Assert.That(doc.RootElement.GetProperty("waitingDelaySeconds").GetInt32(), Is.EqualTo(30));
        }

        var obj1Pkt = C1Packet(0x18, 0x11);
        var obj2Pkt = C1Packet(0x18, 0x22);
        room.RecordSnapshotFrame(101, obj1Pkt, immediate: false);
        room.PublishPacket(obj1Pkt);
        room.RecordSnapshotFrame(102, obj2Pkt, immediate: false);
        room.PublishPacket(obj2Pkt);

        // Before 30s: nothing released yet.
        clock = clock.AddSeconds(29);
        Assert.Multiple(() =>
        {
            Assert.That(room.FlushDelayedFrames(), Is.EqualTo(0));
            Assert.That(room.LiveEntityCount, Is.EqualTo(0));
        });

        // At 30s: both objects released once to v1 AND stored in snapshot.
        clock = clock.AddSeconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(room.FlushDelayedFrames(), Is.EqualTo(2));
            Assert.That(room.LiveEntityCount, Is.EqualTo(2));
        });

        var v1Scene = await ReadFramesAsync(v1, 2);
        Assert.Multiple(() =>
        {
            Assert.That(v1Scene[0].Data.ToArray(), Is.EqualTo(obj1Pkt));
            Assert.That(v1Scene[1].Data.ToArray(), Is.EqualTo(obj2Pkt));
        });

        // At 40s: second viewer immediately gets hello + both snapshot objects.
        clock = clock.AddSeconds(10);
        var v2 = hub.Join("s6", room.Key.RoomId).Subscription!;
        var v2Frames = await ReadFramesAsync(v2, 3);
        using (var doc = JsonDocument.Parse(v2Frames[0].Data))
        {
            Assert.That(doc.RootElement.GetProperty("waitingDelaySeconds").GetInt32(), Is.EqualTo(0));
        }

        Assert.That(v2Frames.Count, Is.EqualTo(3));
    }

    private static async Task<List<LiveSpectatorFrame>> ReadFramesAsync(EventViewerSubscription sub, int count)
    {
        var list = new List<LiveSpectatorFrame>(count);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await foreach (var frame in sub.ReadAllAsync(cts.Token))
        {
            list.Add(frame);
            if (list.Count == count)
            {
                break;
            }
        }

        return list;
    }
}
