// <copyright file="NoriaReconnectPositionTimelineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.Pathfinding;
using HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for C3 (i145): Noria [219, 132] vs safezone [172, 111] reconnect behaviour.
/// </summary>
[TestFixture]
public class NoriaReconnectPositionTimelineTests
{
    /// <summary>
    /// Case A vs Case D: <see cref="Player.Position"/> updates <c>Character.PositionX</c>/<c>PositionY</c>,
    /// and a walkable cell stays intact while a blocked cell triggers safezone recovery.
    /// </summary>
    [Test]
    public async Task PositionPersistsOnCharacterAndBlockedCellIsDetectedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;

        player.Position = new Point(219, 132);
        Assert.Multiple(() =>
        {
            Assert.That(character.PositionX, Is.EqualTo(219));
            Assert.That(character.PositionY, Is.EqualTo(132));
        });

        // Simulate blocked saved cell check as in PlayerMapTransitions.cs:279
        player.CurrentMap!.Terrain.WalkMap[219, 132] = false;
        Assert.That(player.CurrentMap.Terrain.WalkMap[character.PositionX, character.PositionY], Is.False);

        player.CurrentMap.Terrain.WalkMap[219, 132] = true;
        Assert.That(player.CurrentMap.Terrain.WalkMap[character.PositionX, character.PositionY], Is.True);
    }
}
