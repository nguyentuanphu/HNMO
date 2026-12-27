// <copyright file="DeduplicateMapSpawnsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;

/// <summary>
/// Removes exact unchanged duplicate monster/trap spawn entries from older databases
/// (Lost Tower trap, Aida, Crywolf Fortress, Barracks of Balgass, and Elvenland) while
/// preserving any spawn customized by a host.
/// </summary>
public abstract class DeduplicateMapSpawnsUpdatePlugInBase : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Deduplicate identical map monster spawns";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Removes exact unchanged duplicate monster/trap spawns in Lost Tower, Aida, Crywolf Fortress, Barracks of Balgass, and Elvenland on older databases.";

    private static readonly (short MapNumber, short MonsterNumber, byte X, byte Y, Direction Direction)[] Targets =
    [
        (4, 103, 45, 110, Direction.SouthWest), // Lost Tower Fire Trap
        (33, 305, 94, 158, Direction.Undefined), // Aida Blue Golem
        (33, 306, 126, 156, Direction.Undefined), // Aida Death Rider
        (34, 313, 204, 130, Direction.Undefined), // Crywolf Werewolf
        (34, 314, 236, 156, Direction.Undefined), // Crywolf Scout(Hero)
        (41, 409, 71, 101, Direction.Undefined), // Barracks of Balgass Balram
        (51, 425, 205, 16, Direction.Undefined), // Elvenland Captain Grizzly
        (51, 425, 219, 74, Direction.Undefined), // Elvenland Captain Grizzly
        (51, 423, 230, 143, Direction.Undefined), // Elvenland Totem Golem
        (51, 423, 196, 171, Direction.Undefined), // Elvenland Totem Golem
        (51, 420, 74, 81, Direction.Undefined), // Elvenland Werewolf
        (51, 423, 202, 193, Direction.Undefined), // Elvenland Totem Golem
        (51, 423, 184, 194, Direction.Undefined), // Elvenland Totem Golem
        (51, 419, 139, 141, Direction.Undefined), // Elvenland Hideous Rabbit
        (51, 419, 129, 119, Direction.Undefined), // Elvenland Hideous Rabbit
        (51, 419, 130, 132, Direction.Undefined), // Elvenland Hideous Rabbit
        (51, 418, 45, 160, Direction.Undefined), // Elvenland Strange Rabbit
        (51, 418, 31, 157, Direction.Undefined), // Elvenland Strange Rabbit
        (51, 418, 50, 149, Direction.Undefined), // Elvenland Strange Rabbit
        (51, 418, 24, 144, Direction.Undefined), // Elvenland Strange Rabbit
        (51, 421, 68, 137, Direction.Undefined), // Elvenland Polluted Butterfly
        (51, 421, 122, 189, Direction.Undefined), // Elvenland Polluted Butterfly
    ];

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 9, 25, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (mapNumber, monsterNumber, x, y, direction) in Targets)
        {
            if (gameConfiguration.Maps.FirstOrDefault(m => m.Number == mapNumber && m.Discriminator == 0) is not { } map)
            {
                continue;
            }

            var duplicates = map.MonsterSpawns
                .Where(s => s.MonsterDefinition?.Number == monsterNumber
                    && s.X1 == x
                    && s.X2 == x
                    && s.Y1 == y
                    && s.Y2 == y
                    && s.Quantity == 1
                    && s.Direction == direction
                    && s.SpawnTrigger == SpawnTrigger.Automatic
                    && s.WaveNumber == 0
                    && s.MaximumHealthOverride is null)
                .Skip(1)
                .ToList();

            foreach (var duplicate in duplicates)
            {
                map.MonsterSpawns.Remove(duplicate);
                await context.DeleteAsync(duplicate).ConfigureAwait(false);
            }
        }
    }
}
