// <copyright file="MapPerformanceBenchmarkTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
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
/// Benchmarks and regression tests for i389 live map interop call count and payload size on a full map.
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

        var npcs = CreateNpcs(400);
        var npcPlugIn = controller.ViewPlugIns.GetPlugIn<INewNpcsInScopePlugIn>()!;
        var movePlugIn = controller.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!;
        var outPlugIn = controller.ViewPlugIns.GetPlugIn<IObjectsOutOfScopePlugIn>()!;

        var sw = Stopwatch.StartNew();
        await npcPlugIn.NewNpcsInScopeAsync(npcs).ConfigureAwait(false);
        for (var i = 0; i < 200; i++)
        {
            var npc = npcs[i];
            npc.Position = new Point((byte)((npc.Position.X + 1) & 0xFF), npc.Position.Y);
            await movePlugIn.ObjectMovedAsync(npc, MoveType.Instant).ConfigureAwait(false);
        }

        await outPlugIn.ObjectsOutOfScopeAsync(npcs).ConfigureAwait(false);

        // Wait for the background JsInteropQueue pump to drain all queued calls.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && recorder.CallCount == 0)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        await Task.Delay(150).ConfigureAwait(false);
        sw.Stop();

        TestContext.Out.WriteLine($"FullMap(400 NPCs + 200 moves + 400 out): calls={recorder.CallCount}, bytes={recorder.TotalBytes}, elapsedMs={sw.ElapsedMilliseconds}");
        Assert.That(recorder.CallCount, Is.EqualTo(202));
        Assert.That(recorder.TotalBytes, Is.LessThan(95000));
        await controller.DisposeAsync().ConfigureAwait(false);
    }

    private static List<NonPlayerCharacter> CreateNpcs(int count)
    {
        var def = new MonsterDefinition
        {
            Number = 2,
            Designation = "Budged Dragon",
            ObjectKind = NpcObjectKind.Monster,
        };
        var mapDef = new GameMapDefinition { Number = 0, Name = "Lorencia" };
        var map = new GameMap(mapDef, TimeSpan.FromSeconds(10), 4);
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
                    Record(identifier, args);
                    return ValueTask.FromResult<IJSVoidResult>(null!);
                });
            this._mock
                .Setup(r => r.InvokeAsync<IJSVoidResult>(It.IsAny<string>(), It.IsAny<object?[]>()))
                .Returns((string identifier, object?[] args) =>
                {
                    Record(identifier, args);
                    return ValueTask.FromResult<IJSVoidResult>(null!);
                });
        }

        public IJSRuntime Object => this._mock.Object;

        public long CallCount => Interlocked.Read(ref this._callCount);

        public long TotalBytes => Interlocked.Read(ref this._totalBytes);

        private void Record(string identifier, object?[]? args)
        {
            Interlocked.Increment(ref this._callCount);
            var json = JsonSerializer.Serialize(new { identifier, args });
            Interlocked.Add(ref this._totalBytes, json.Length);
        }
    }
}
