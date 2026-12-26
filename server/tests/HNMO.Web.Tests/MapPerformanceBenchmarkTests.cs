// <copyright file="MapPerformanceBenchmarkTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Web.Map;
using HNMO.Web.Map.Map;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;
using Moq;

/// <summary>
/// Benchmarks and regression tests for i389 live map interop call count, argument shape, and payload size on a full map.
/// </summary>
[TestFixture]
public class MapPerformanceBenchmarkTests
{
    [Test]
    public async Task MeasureFullMapInteropTraffic_400MonstersAnd200MovesAsync()
    {
        var recorder = new TrafficRecordingBrowser();
        var gameServer = new Mock<IObservableGameServer>();
        var controller = new MapController(
            recorder.Object,
            NullLoggerFactory.Instance,
            "map_0_app0",
            gameServer.Object,
            Guid.NewGuid(),
            new CircuitConnectionState());

        var mapDef = new GameMapDefinition { Number = 0, Name = "Lorencia" };
        var map = new GameMap(mapDef, TimeSpan.FromSeconds(10), 4);
        var npcs = CreateNpcs(map, 400);
        var players = CreatePlayers(50);

        var npcPlugIn = controller.ViewPlugIns.GetPlugIn<INewNpcsInScopePlugIn>()!;
        var playerPlugIn = controller.ViewPlugIns.GetPlugIn<INewPlayersInScopePlugIn>()!;
        var movePlugIn = controller.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!;
        var outPlugIn = controller.ViewPlugIns.GetPlugIn<IObjectsOutOfScopePlugIn>()!;

        var sw = Stopwatch.StartNew();
        await npcPlugIn.NewNpcsInScopeAsync(npcs).ConfigureAwait(false);
        await playerPlugIn.NewPlayersInScopeAsync(players).ConfigureAwait(false);
        for (var i = 0; i < 200; i++)
        {
            var npc = npcs[i];
            npc.Position = new Point((byte)((npc.Position.X + 1) & 0xFF), npc.Position.Y);
            await movePlugIn.ObjectMovedAsync(npc, MoveType.Instant).ConfigureAwait(false);
        }

        await outPlugIn.ObjectsOutOfScopeAsync(npcs).ConfigureAwait(false);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && recorder.CallCount < 203)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        sw.Stop();

        TestContext.Out.WriteLine($"FullMap(400 NPCs + 50 players + 200 moves + 400 out): calls={recorder.CallCount}, bytes={recorder.TotalBytes}, elapsedMs={sw.ElapsedMilliseconds}");
        Assert.That(recorder.CallCount, Is.EqualTo(203));
        Assert.That(recorder.TotalBytes, Is.LessThan(110000));

        var npcBatch = recorder.Calls.Single(c => c.Identifier == "map_0_app0.world.addOrUpdateNpcs");
        Assert.That(npcBatch.Args, Has.Length.EqualTo(1));
        Assert.That((npcBatch.Args[0] as ICollection)?.Count, Is.EqualTo(400));

        var playerBatch = recorder.Calls.Single(c => c.Identifier == "map_0_app0.world.addOrUpdatePlayers");
        Assert.That(playerBatch.Args, Has.Length.EqualTo(1));
        Assert.That((playerBatch.Args[0] as ICollection)?.Count, Is.EqualTo(50));

        var removeBatch = recorder.Calls.Single(c => c.Identifier == "map_0_app0.world.removeObjects");
        Assert.That(removeBatch.Args, Has.Length.EqualTo(1));
        Assert.That((removeBatch.Args[0] as ICollection)?.Count, Is.EqualTo(400));

        await controller.DisposeAsync().ConfigureAwait(false);
    }

    [TestCase((short)0, "Lorencia Classic")]
    [TestCase((short)56, "Swamp of Calmness S9")]
    [TestCase((short)79, "Loren Market S9")]
    public async Task SeasonNineAndClassicMaps_WithMonstersAndMoves_BatchCleanlyAsync(short mapNumber, string mapName)
    {
        var recorder = new TrafficRecordingBrowser();
        var gameServer = new Mock<IObservableGameServer>();
        var controller = new MapController(
            recorder.Object,
            NullLoggerFactory.Instance,
            "map_0_app0",
            gameServer.Object,
            Guid.NewGuid(),
            new CircuitConnectionState());

        var map = new GameMap(new GameMapDefinition { Number = mapNumber, Name = mapName }, TimeSpan.FromSeconds(10), 4);
        var npcs = CreateNpcs(map, 100);
        await controller.ViewPlugIns.GetPlugIn<INewNpcsInScopePlugIn>()!.NewNpcsInScopeAsync(npcs).ConfigureAwait(false);

        var movePlugIn = controller.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!;
        for (var i = 0; i < 20; i++)
        {
            npcs[i].Position = new Point((byte)((npcs[i].Position.X + 1) & 0xFF), npcs[i].Position.Y);
            await movePlugIn.ObjectMovedAsync(npcs[i], MoveType.Instant).ConfigureAwait(false);
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && recorder.CallCount < 21)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(recorder.CallCount, Is.EqualTo(21));
        var npcBatch = recorder.Calls.Single(c => c.Identifier == "map_0_app0.world.addOrUpdateNpcs");
        Assert.That(npcBatch.Args, Has.Length.EqualTo(1));
        Assert.That((npcBatch.Args[0] as ICollection)?.Count, Is.EqualTo(100));

        await controller.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MapChange_WhileObjectsMove_DisposesOldMapAndPopulatesNewMapAsync()
    {
        var recorder = new TrafficRecordingBrowser();
        var gameServer = new Mock<IObservableGameServer>();

        var controllerA = new MapController(
            recorder.Object,
            NullLoggerFactory.Instance,
            "map_0_appA",
            gameServer.Object,
            Guid.NewGuid(),
            new CircuitConnectionState());

        var mapA = new GameMap(new GameMapDefinition { Number = 0, Name = "Lorencia" }, TimeSpan.FromSeconds(10), 4);
        var npcsA = CreateNpcs(mapA, 100);
        await controllerA.ViewPlugIns.GetPlugIn<INewNpcsInScopePlugIn>()!.NewNpcsInScopeAsync(npcsA).ConfigureAwait(false);

        var moveA = controllerA.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!;
        for (var i = 0; i < 10; i++)
        {
            npcsA[i].Position = new Point((byte)(10 + i), 20);
            await moveA.ObjectMovedAsync(npcsA[i], MoveType.Instant).ConfigureAwait(false);
        }

        // Switch map while objects are moving.
        await controllerA.DisposeAsync().ConfigureAwait(false);

        var controllerB = new MapController(
            recorder.Object,
            NullLoggerFactory.Instance,
            "map_0_appB",
            gameServer.Object,
            Guid.NewGuid(),
            new CircuitConnectionState());

        var mapB = new GameMap(new GameMapDefinition { Number = 2, Name = "Devias" }, TimeSpan.FromSeconds(10), 4);
        var npcsB = CreateNpcs(mapB, 100);
        await controllerB.ViewPlugIns.GetPlugIn<INewNpcsInScopePlugIn>()!.NewNpcsInScopeAsync(npcsB).ConfigureAwait(false);
        await controllerB.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!.ObjectMovedAsync(npcsB[0], MoveType.Instant).ConfigureAwait(false);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !recorder.Calls.Any(c => c.Identifier == "map_0_appB.world.objectMoved"))
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(recorder.Calls.Any(c => c.Identifier == "DisposeMap"), Is.True);
        var batchB = recorder.Calls.Single(c => c.Identifier == "map_0_appB.world.addOrUpdateNpcs");
        Assert.That((batchB.Args[0] as ICollection)?.Count, Is.EqualTo(100));
        Assert.That(recorder.Calls.Any(c => c.Identifier == "map_0_appB.world.objectMoved"), Is.True);

        await controllerB.DisposeAsync().ConfigureAwait(false);
    }

    private static List<NonPlayerCharacter> CreateNpcs(GameMap map, int count)
    {
        var def = new MonsterDefinition
        {
            Number = 2,
            Designation = "Budged Dragon",
            ObjectKind = NpcObjectKind.Monster,
        };
        var list = new List<NonPlayerCharacter>(count);
        for (var i = 0; i < count; i++)
        {
            var spawn = new MonsterSpawnArea
            {
                MonsterDefinition = def,
                X1 = (byte)(i % 200),
                Y1 = (byte)((i / 200) * 10),
                X2 = (byte)(i % 200),
                Y2 = (byte)((i / 200) * 10),
                Quantity = 1,
            };
            var npc = new NonPlayerCharacter(spawn, def, map);
            npc.Id = (ushort)(i + 1);
            list.Add(npc);
        }

        return list;
    }

    private static List<Player> CreatePlayers(int count)
    {
        var list = new List<Player>(count);
        for (var i = 0; i < count; i++)
        {
            var p = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
            p.Id = (ushort)(10000 + i);
            list.Add(p);
        }

        return list;
    }

    private sealed class TrafficRecordingBrowser
    {
        private readonly Mock<IJSRuntime> _mock = new();
        private long _callCount;
        private long _totalBytes;

        public TrafficRecordingBrowser()
        {
            this._mock
                .Setup(r => r.InvokeAsync<IJSVoidResult>(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<object?[]>()))
                .Returns((string identifier, CancellationToken _, object?[] args) =>
                {
                    this.Record(identifier, args);
                    return ValueTask.FromResult<IJSVoidResult>(null!);
                });
            this._mock
                .Setup(r => r.InvokeAsync<IJSVoidResult>(It.IsAny<string>(), It.IsAny<object?[]>()))
                .Returns((string identifier, object?[] args) =>
                {
                    this.Record(identifier, args);
                    return ValueTask.FromResult<IJSVoidResult>(null!);
                });
        }

        public IJSRuntime Object => this._mock.Object;

        public long CallCount => Interlocked.Read(ref this._callCount);

        public long TotalBytes => Interlocked.Read(ref this._totalBytes);

        public ConcurrentQueue<(string Identifier, object?[] Args)> Calls { get; } = new();

        private void Record(string identifier, object?[]? args)
        {
            var safeArgs = args ?? [];
            this.Calls.Enqueue((identifier, safeArgs));
            Interlocked.Increment(ref this._callCount);
            var json = JsonSerializer.Serialize(new { identifier, args = safeArgs });
            Interlocked.Add(ref this._totalBytes, json.Length);
        }
    }
}
