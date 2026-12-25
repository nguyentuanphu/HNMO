// <copyright file="ClientReadyAfterMapChangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;
using HNMO.GameLogic.Views.World;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for the handling of the client-ready packet which is sent after a map change.
/// </summary>
[TestFixture]
public class ClientReadyAfterMapChangeTests
{
    /// <summary>
    /// Tests that a repeated client-ready packet does not add the player to the
    /// area of interest a second time. The bucket does not deduplicate its entries,
    /// and its removal only strips the first occurrence, so a duplicate entry would
    /// outlive the player on the map.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RepeatedClientReadyDoesNotAddPlayerTwiceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        var map = player.CurrentMap;
        Assert.That(map, Is.Not.Null);
        var occurrencesAfterFirst = map!.GetAttackablesInRange(player.Position, 1).Count(o => o == player);
        Assert.That(occurrencesAfterFirst, Is.EqualTo(1));

        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        var occurrencesAfterSecond = map.GetAttackablesInRange(player.Position, 1).Count(o => o == player);
        Assert.That(occurrencesAfterSecond, Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that the player is fully removed from the area of interest after a
    /// repeated client-ready packet. A duplicate entry would leave a ghost behind,
    /// because the removal only takes out the first occurrence.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerLeavesNoGhostAfterRepeatedClientReadyAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        var map = player.CurrentMap;
        Assert.That(map, Is.Not.Null);
        var position = player.Position;
        await map!.RemoveAsync(player).ConfigureAwait(false);

        Assert.That(map.GetAttackablesInRange(position, 1).Any(o => o == player), Is.False);
    }

    /// <summary>
    /// Tests that a bot which arrives on a blocked tile of a map whose safezone spawn gate is itself
    /// blocked is recovered without recursing. The recovery warps to the safezone, and for a
    /// connection-less player that warp calls back into the client-ready handler inline - so an
    /// unconditional recovery recursed until the stack overflowed and took the game server down.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BlockedSpawnGateRecoversWithoutRecursingAsync()
    {
        const byte gateX1 = 10;
        const byte gateY1 = 10;
        const byte gateX2 = 13;
        const byte gateY2 = 13;

        var gameContext = GameContextTestHelper.CreateGameContext();
        var mapDefinition = gameContext.Configuration.Maps.First();
        BlockTerrain(mapDefinition.TerrainData!, gateX1, gateY1, gateX2, gateY2);
        mapDefinition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
        {
            Id = Guid.NewGuid(),
            Map = mapDefinition,
            X1 = gateX1,
            Y1 = gateY1,
            X2 = gateX2,
            Y2 = gateY2,
            IsSpawnGate = true,
        });

        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);

        // Warping into the blocked gate is what the bot does when it picks this map; the arrival
        // triggers the recovery, inline, on this very stack.
        await player.WarpToAsync(mapDefinition.ExitGates.First()).ConfigureAwait(false);

        Assert.That(player.CurrentMap, Is.Not.Null);
        var position = player.Position;
        Assert.That(player.CurrentMap!.Terrain.WalkMap[position.X, position.Y], Is.True, "the bot ends up on a tile it can stand on");
    }

    /// <summary>
    /// Tests that a character which was saved on a cell that is blocked now (the ground of its map was corrected) enters
    /// the game at the spawn gate instead of staying on that cell.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharacterSavedOnABlockedCellEntersAtTheSpawnGateAsync()
    {
        const byte blocked = 50;
        var gameContext = GameContextTestHelper.CreateGameContext();
        var mapDefinition = gameContext.Configuration.Maps.First();
        BlockTerrain(mapDefinition.TerrainData!, blocked, blocked, blocked, blocked);
        mapDefinition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
        {
            Id = Guid.NewGuid(),
            Map = mapDefinition,
            X1 = 10,
            Y1 = 10,
            X2 = 13,
            Y2 = 13,
            IsSpawnGate = true,
        });

        // A player without a client confirms each map change itself, so the whole login runs here.
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.PositionX = blocked;
        character.PositionY = blocked;
        var player = new OfflinePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);

        Assert.That(player.CurrentMap, Is.Not.Null);
        Assert.That(player.Position.X, Is.InRange(10, 13));
        Assert.That(player.Position.Y, Is.InRange(10, 13));
    }

    /// <summary>
    /// Tests that the safezone of a player whose map change is not yet acknowledged by the client
    /// (F3 12) can still be found. A disconnect, or the end of a mini game, in that moment warps
    /// the player to the safezone - which threw, since the current map is not set until then.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SafezoneWarpDuringMapChangeDoesNotThrowAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var mapDefinition = gameContext.Configuration.Maps.First();
        mapDefinition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
        {
            Id = Guid.NewGuid(),
            Map = mapDefinition,
            X1 = 10,
            Y1 = 10,
            X2 = 13,
            Y2 = 13,
            IsSpawnGate = true,
        });

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        // What a warp does until the client acknowledges the new map.
        player.CurrentMap = null;

        Assert.That(async () => await player.WarpToSafezoneAsync().ConfigureAwait(false), Throws.Nothing);
        Assert.That(player.SelectedCharacter!.CurrentMap, Is.SameAs(mapDefinition));
    }

    /// <summary>
    /// A warp gate with blocked cells among its landing points (Lorencia's town gate of <c>/move lorencia</c> has 52 of
    /// 306): the player lands on a walkable cell, so the client's first walk right after its ready packet is applied,
    /// and the client is not put back. Before, a landing on a blocked cell was found only when the client was ready,
    /// and the server then warped the player again, to the safezone: a walk sent right after the ready arrived while
    /// the player was between two maps, was dropped, and the client was put back when it was ready again ("walked while
    /// changing maps"), about a second after the walk.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AWalkRightAfterTheReadyIsAppliedAfterAWarpToAPartlyBlockedGateAsync()
    {
        // Landing points of the gate: x and y 10 to 12 (the upper bounds are exclusive for the random landing).
        // All but (12, 11) are blocked; the cell east of it, (13, 11), is walkable.
        var gameContext = GameContextTestHelper.CreateGameContext();
        var mapDefinition = gameContext.Configuration.Maps.First();
        BlockTerrain(mapDefinition.TerrainData!, 10, 10, 12, 12);
        UnblockTerrain(mapDefinition.TerrainData!, 12, 11);
        var gate = new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = mapDefinition, X1 = 10, Y1 = 10, X2 = 13, Y2 = 13 };
        mapDefinition.ExitGates.Add(gate);
        mapDefinition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = mapDefinition, X1 = 50, Y1 = 50, X2 = 53, Y2 = 53, IsSpawnGate = true });
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        // 20 warps: with 8 of 9 landing points blocked, a random landing hits a blocked one almost surely.
        for (var warp = 0; warp < 20; warp++)
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(player.CurrentMap, Is.Not.Null, $"warp {warp}: on the map once the client is ready, not warped again");
            Assert.That(player.Position, Is.EqualTo(new Point(12, 11)), $"warp {warp}: the walkable landing point");

            var movedBefore = InstantMovesOf(player);
            var target = new Point(13, 11);
            await player.WalkToAsync(target, new[] { new WalkingStep { From = player.Position, To = target, Direction = Direction.East } }).ConfigureAwait(false);

            // The walker takes the step a moment later.
            for (var wait = 0; wait < 100 && player.Position != target; wait++)
            {
                await Task.Delay(20).ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(player.Position, Is.EqualTo(target), $"warp {warp}: the walk is applied");
                Assert.That(InstantMovesOf(player), Is.EqualTo(movedBefore), $"warp {warp}: the client is not put back");
            });
            await player.StopWalkingAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Makes the given rectangle of the terrain non-walkable.
    /// </summary>
    /// <param name="terrainData">The terrain data, including its three byte header.</param>
    /// <param name="x1">The left coordinate.</param>
    /// <param name="y1">The top coordinate.</param>
    /// <param name="x2">The right coordinate.</param>
    /// <param name="y2">The bottom coordinate.</param>
    private static void BlockTerrain(byte[] terrainData, byte x1, byte y1, byte x2, byte y2)
    {
        for (int x = x1; x <= x2; x++)
        {
            for (int y = y1; y <= y2; y++)
            {
                // Only the values 0 (walkable) and 1 (safezone) are walkable - see GameMapTerrain.
                terrainData[3 + (y * 256) + x] = 4;
            }
        }
    }

    private static void UnblockTerrain(byte[] terrainData, byte x, byte y) => terrainData[3 + (y * 256) + x] = 0;

    private static int InstantMovesOf(Player player)
    {
        var plugIn = player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>();
        Assert.That(plugIn, Is.Not.Null);
        return Mock.Get(plugIn!).Invocations.Count(i =>
            i.Method.Name == nameof(IObjectMovedPlugIn.ObjectMovedAsync)
            && ReferenceEquals(i.Arguments[0], player)
            && (MoveType)i.Arguments[1] == MoveType.Instant);
    }
}
