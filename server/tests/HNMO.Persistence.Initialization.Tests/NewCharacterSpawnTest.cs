// <copyright file="NewCharacterSpawnTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;

/// <summary>
/// Tests that new characters start on a walkable cell of their home map's spawn gate, with the shipped data.
/// </summary>
[TestFixture]
internal class NewCharacterSpawnTest
{
    /// <summary>
    /// Lorencia's spawn gate has blocked cells (52 of the 306 a warp used to pick from); a new character never starts
    /// on one. Before, the start cell was picked without the terrain: a character on a blocked cell was warped to
    /// another cell when its client was ready, and a walk sent right then was put back.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewCharactersOfLorenciaNeverStartOnABlockedCellAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var characterClass = gameConfiguration.CharacterClasses.First(c => c.HomeMap?.Number == 0 && c.CanGetCreated);
        var lorencia = characterClass.HomeMap!;
        var terrain = new GameMapTerrain(lorencia);
        var spawnGates = lorencia.ExitGates.Where(g => g.IsSpawnGate).ToList();
        Assert.That(spawnGates, Is.Not.Empty);
        Assert.That(
            spawnGates.Sum(g => CellsOf(g).Count(p => !terrain.WalkMap[p.X, p.Y])),
            Is.GreaterThan(0),
            "Lorencia's spawn gate has blocked cells; otherwise this test proves nothing");

        for (var i = 0; i < 500; i++)
        {
            var character = context.CreateNew<Character>();
            context.InitializeNewCharacter(character, characterClass);

            Assert.That(character.CurrentMap, Is.SameAs(lorencia));
            Assert.That(terrain.WalkMap[character.PositionX, character.PositionY], Is.True, $"character {i} starts at ({character.PositionX}, {character.PositionY})");
            Assert.That(spawnGates.Any(g => CellsOf(g).Contains((character.PositionX, character.PositionY))), Is.True);
        }
    }

    private static IEnumerable<(byte X, byte Y)> CellsOf(ExitGate gate)
    {
        for (int x = gate.X1; x <= gate.X2; x++)
        {
            for (int y = gate.Y1; y <= gate.Y2; y++)
            {
                yield return ((byte)x, (byte)y);
            }
        }
    }
}
