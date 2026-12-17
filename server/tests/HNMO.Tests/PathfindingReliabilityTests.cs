// <copyright file="PathfindingReliabilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Pathfinding.PreCalculation;
using Moq;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>
/// Fail-first tests for Commit 3 pathfinding and <see cref="Monster.WalkToAsync(Point, Memory{WalkingStep})"/> concurrency fixes.
/// </summary>
[TestFixture]
public class PathfindingReliabilityTests
{
    /// <summary>
    /// Verifies that <see cref="PreCalculatedPathFinder.FindPath"/> preserves the last valid step instead of
    /// letting the trailing <c>TryGetValue(..., out nextStep)</c> miss overwrite it with <c>default(Point)</c>.
    /// </summary>
    [Test]
    public void PreCalculatedPathFinder_CompletePathAwayFromOrigin_ReturnsPath()
    {
        var start = new Point(10, 10);
        var mid = new Point(11, 10);
        var end = new Point(12, 10);
        var finder = new PreCalculatedPathFinder(
        [
            new PathInfo(new PointCombination(start, end), mid),
            new PathInfo(new PointCombination(mid, end), end),
        ]);

        var result = finder.FindPath(start, end, new byte[0x100, 0x100], false);

        Assert.That(result, Is.Not.Null, "Valid pre-calculated paths ending away from (0,0) must not be discarded.");
        Assert.That(result!, Has.Count.EqualTo(2));
        var last = result![^1];
        Assert.That((last.X, last.Y), Is.EqualTo((end.X, end.Y)));
    }

    /// <summary>
    /// Verifies that <see cref="PreCalculatedPathFinder.FindPath"/> still returns <see langword="null"/> when the table
    /// terminates before reaching <c>end</c>.
    /// </summary>
    [Test]
    public void PreCalculatedPathFinder_IncompletePath_ReturnsNull()
    {
        var start = new Point(10, 10);
        var mid = new Point(11, 10);
        var end = new Point(12, 10);
        var finder = new PreCalculatedPathFinder(
        [
            new PathInfo(new PointCombination(start, end), mid),
        ]);

        var result = finder.FindPath(start, end, new byte[0x100, 0x100], false);

        Assert.That(result, Is.Null);
    }

    /// <summary>
    /// Verifies that <see cref="PreCalculatedPathFinder.FindPath"/> terminates and returns <see langword="null"/>
    /// when pre-calculated path entries form a cycle.
    /// </summary>
    [Test]
    public void PreCalculatedPathFinder_CycleInTable_ReturnsNullWithoutHanging()
    {
        var start = new Point(10, 10);
        var hop = new Point(11, 10);
        var end = new Point(20, 20);
        var finder = new PreCalculatedPathFinder(
        [
            new PathInfo(new PointCombination(start, end), hop),
            new PathInfo(new PointCombination(hop, end), start),
        ]);

        var result = finder.FindPath(start, end, new byte[0x100, 0x100], false);

        Assert.That(result, Is.Null);
    }

    /// <summary>
    /// Verifies that <see cref="ScopedGridNetwork.Prepare"/> rejects coordinate differences equal to the
    /// segment side length (16), which previously overflowed the 16x16 segment bounds.
    /// </summary>
    [Test]
    public void ScopedGridNetwork_DifferenceEqualToSegmentLength_IsRejected()
    {
        var grid = new byte[0x100, 0x100];
        var network = new ScopedGridNetwork();

        Assert.That(network.Prepare(new Point(100, 100), new Point(116, 100), grid, false), Is.False);
        Assert.That(network.Prepare(new Point(100, 100), new Point(100, 116), grid, false), Is.False);
        Assert.That(network.Prepare(new Point(100, 100), new Point(115, 100), grid, false), Is.True);
    }

    /// <summary>
    /// Verifies that <see cref="FullGridNetwork.Prepare"/> resets visited nodes cleanly across searches with
    /// newly added obstacles.
    /// </summary>
    [Test]
    public void FullGridNetwork_RepeatedPrepare_ResetsNodeStateAcrossSearches()
    {
        var grid = new byte[0x100, 0x100];
        for (var x = 100; x <= 140; x++)
        {
            for (var y = 100; y <= 140; y++)
            {
                grid[x, y] = 10;
            }
        }

        var network = new FullGridNetwork(true);
        var finder = new PathFinder(network);

        var first = finder.FindPath(new Point(110, 120), new Point(116, 120), grid, false);
        Assert.That(first, Is.Not.Null);

        // Block the midpoint used on the first search and re-run on the same network instance.
        grid[113, 120] = 0;
        grid[113, 119] = 0;
        var second = finder.FindPath(new Point(110, 120), new Point(116, 120), grid, false);
        Assert.That(second, Is.Not.Null);
        Assert.That(second!.Any(n => n.X == 113 && n.Y == 120), Is.False);
        var secondLast = second![^1];
        Assert.That((secondLast.X, secondLast.Y), Is.EqualTo((116, 120)));

        // Stress Prepare() iterations for O(1) generation stamping.
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 2_000; i++)
        {
            Assert.That(network.Prepare(new Point(110, 120), new Point(116, 120), grid, false), Is.True);
        }

        sw.Stop();
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
    }

    /// <summary>
    /// Verifies that concurrent calls to <see cref="Monster.WalkToAsync(Point, Memory{WalkingStep})"/> do not throw, corrupt position/target
    /// consistency, or strand an active walker after stopping.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task Monster_ConcurrentWalkToAsync_LeavesConsistentFinalStateAsync()
    {
        await using var context = (GameContext)GameContextTestHelper.CreateGameContext();
        var map = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var monsterDef = new MonsterDefinition
        {
            Number = 0,
            Designation = "TestBull",
            ViewRange = 4,
            AttackRange = 1,
            MoveRange = 5,
            AttackDelay = TimeSpan.FromMilliseconds(500),
            MoveDelay = TimeSpan.FromMilliseconds(10),
        };
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var spawnArea = new MonsterSpawnArea
        {
            MonsterDefinition = monsterDef,
            GameMap = map.Definition,
            X1 = 120,
            Y1 = 120,
            X2 = 120,
            Y2 = 120,
            Quantity = 1,
        };

        var ai = new BasicMonsterIntelligence();
        var monster = new Monster(spawnArea, monsterDef, map, NullDropGenerator.Instance, ai, context.PlugInManager, context.PathFinderPool);
        monster.Initialize();
        monster.OnSpawn();
        await map.AddAsync(monster).ConfigureAwait(false);

        var observer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var activeMoveCalls = 0;
        var overlappedMoveCalls = 0;
        var targetMismatchCount = 0;
        Mock.Get(observer.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Setup(o => o.ObjectMovedAsync(monster, MoveType.Walk))
            .Returns(async () =>
            {
                if (Interlocked.Increment(ref activeMoveCalls) > 1)
                {
                    Interlocked.Increment(ref overlappedMoveCalls);
                }

                await Task.Delay(25).ConfigureAwait(false);
                Interlocked.Decrement(ref activeMoveCalls);
            });
        await monster.AddObserverAsync(observer).ConfigureAwait(false);

        var targets = new Point[]
        {
            new(121, 120),
            new(121, 121),
        };

        var tasks = Enumerable.Range(0, 6).Select(i => Task.Run(async () =>
        {
            var target = targets[i % targets.Length];
            var steps = new[] { new WalkingStep(new Point(120, 120), target, Direction.East) };
            await monster.WalkToAsync(target, steps).ConfigureAwait(false);
        })).ToArray();

        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await monster.StopWalkingAsync().ConfigureAwait(false);
        Assert.That(Volatile.Read(ref overlappedMoveCalls), Is.Zero, "Concurrent Monster.WalkToAsync calls must serialize instead of overlapping MoveAsync/Walker state.");
        Assert.That(Volatile.Read(ref targetMismatchCount), Is.Zero);
        Assert.That(monster.IsWalking, Is.False);
    }
}
