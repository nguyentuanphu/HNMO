// <copyright file="GateNpcTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>
/// Tests for the <see cref="GateNpc"/> (e.g. the Kalima gate of the lost map).
/// </summary>
[TestFixture]
public class GateNpcTest
{
    private static readonly Point TargetPoint = new(20, 20);

    /// <summary>
    /// Tests that the gate is removed from the map when its lifespan is over.
    /// Before the fix, the warp task awaited itself while closing the gate, so the gate stayed on the map forever.
    /// </summary>
    [Test]
    public async Task GateIsRemovedFromMapAfterLifespanAsync()
    {
        var (map, gate) = await CreateGateAsync(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
        Assert.That(map.GetObject(gate.Id), Is.SameAs(gate));

        Assert.That(await WaitUntilRemovedAsync(map, gate).ConfigureAwait(false), Is.True, "The gate should disappear after its lifespan.");
    }

    /// <summary>
    /// Tests that disposing the gate from outside (e.g. map shutdown) removes it and doesn't hang.
    /// </summary>
    [Test]
    public async Task DisposingGateFromOutsideRemovesItAsync()
    {
        var (map, gate) = await CreateGateAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);

        var disposeTask = gate.DisposeAsync().AsTask();
        var finished = await Task.WhenAny(disposeTask, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);

        Assert.That(finished, Is.SameAs(disposeTask), "DisposeAsync should not hang.");
        Assert.That(map.GetObject(gate.Id), Is.Null);
    }

    /// <summary>
    /// Tests that the gate is removed from the map when the player who opened it is dead.
    /// </summary>
    [Test]
    public async Task GateIsRemovedFromMapWhenItsSummonerIsDeadAsync()
    {
        var (map, gate) = await CreateGateAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);

        gate.SummonedBy.IsAlive = false;

        Assert.That(await WaitUntilRemovedAsync(map, gate).ConfigureAwait(false), Is.True, "The gate should disappear with its summoner.");
    }

    /// <summary>
    /// Tests that the gate is removed from the map when the last allowed player passed it.
    /// </summary>
    [Test]
    public async Task GateIsRemovedFromMapAfterTheLastPlayerPassedAsync()
    {
        var (map, gate) = await CreateGateAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        var player = gate.SummonedBy;
        player.GameContext.Configuration.MaximumPartySize = 1;
        player.Position = gate.Position;

        Assert.That(await WaitUntilRemovedAsync(map, gate).ConfigureAwait(false), Is.True, "The gate should disappear after the last entrance.");
        Assert.That(player.Position, Is.EqualTo(TargetPoint), "The player should have passed the gate.");
    }

    /// <summary>
    /// Tests that disposing the gate again does no harm, no matter whether it closed itself or was disposed from outside.
    /// </summary>
    /// <param name="closesItself">If set to <c>true</c>, the gate closes itself before it's disposed.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DisposingAgainDoesNoHarmAsync(bool closesItself)
    {
        var (map, gate) = await CreateGateAsync(closesItself ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        if (closesItself)
        {
            Assert.That(await WaitUntilRemovedAsync(map, gate).ConfigureAwait(false), Is.True);
        }

        Assert.That(async () => await gate.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false), Throws.Nothing);
        Assert.That(async () => await gate.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false), Throws.Nothing);
        Assert.That(gate.Dispose, Throws.Nothing);
        Assert.That(map.GetObject(gate.Id), Is.Null);
    }

    private static async Task<bool> WaitUntilRemovedAsync(GameMap map, GateNpc gate)
    {
        for (var i = 0; i < 50; i++)
        {
            if (map.GetObject(gate.Id) is null)
            {
                return true;
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        return false;
    }

    private static async ValueTask<(GameMap Map, GateNpc Gate)> CreateGateAsync(TimeSpan lifespan)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;
        player.Position = new Point(10, 10);
        await player.CurrentMap!.AddAsync(player).ConfigureAwait(false);

        var map = player.CurrentMap!;
        var gateDefinition = new MonsterDefinition { Id = Guid.NewGuid(), Number = 152, ObjectKind = NpcObjectKind.Gate };
        var spawnArea = new MonsterSpawnArea
        {
            MonsterDefinition = gateDefinition,
            GameMap = map.Definition,
            X1 = 100,
            Y1 = 100,
            X2 = 100,
            Y2 = 100,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.ManuallyForEvent,
        };

        var targetGate = new Mock<ExitGate>();
        targetGate.SetupAllProperties();
        targetGate.Object.Map = map.Definition;
        targetGate.Object.X1 = targetGate.Object.X2 = TargetPoint.X;
        targetGate.Object.Y1 = targetGate.Object.Y2 = TargetPoint.Y;

        var gate = new GateNpc(spawnArea, gateDefinition, map, player, targetGate.Object, lifespan);
        gate.Initialize();
        await map.AddAsync(gate).ConfigureAwait(false);
        return (map, gate);
    }
}
