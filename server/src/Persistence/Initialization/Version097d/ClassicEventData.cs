// <copyright file="ClassicEventData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Version097d;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Keeps the data of the events in line with what is open in Classic 0.97d.
/// </summary>
internal static class ClassicEventData
{
    /// <summary>
    /// The monsters of the Devil Square which came after 0.97d, with the ones which take their place. The maps name the
    /// same ones for versions without Kalima and without Land of Trials.
    /// </summary>
    private static readonly IReadOnlyDictionary<short, short> DevilSquareReplacements = new Dictionary<short, short>
    {
        [180] = 34, // Schriker 2 => Cursed Wizard
        [294] = 69, // Axe Warrior => Alquamos
    };

    /// <summary>
    /// Replaces the monsters of the open Devil Squares which don't exist in Classic. Without that, their places stay empty.
    /// Places at which the host has put another monster aren't touched.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    public static void ReplaceDevilSquareMonsters(GameConfiguration gameConfiguration)
    {
        const short devilSquareMap = 9;
        var spawns = gameConfiguration.Maps
            .Where(map => map.Number == devilSquareMap && map.Discriminator is >= 1 and <= ClassicRules.HighestDevilSquare)
            .SelectMany(map => map.MonsterSpawns);
        foreach (var spawn in spawns)
        {
            if (spawn.MonsterDefinition is { IsActive: false } missing
                && DevilSquareReplacements.TryGetValue(missing.Number, out var number)
                && gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == number) is { IsActive: true } replacement)
            {
                spawn.MonsterDefinition = replacement;
            }
        }
    }

    /// <summary>
    /// Removes the drops of ticket ingredients for events which are closed in Classic. The monsters which dropped them
    /// drop the ingredients of the highest open event instead.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public static async ValueTask RemoveClosedEventDropsAsync(IContext context, GameConfiguration gameConfiguration)
    {
        await RemoveAsync(14, 17, ClassicRules.HighestDevilSquare, 69).ConfigureAwait(false); // Devil's Eye
        await RemoveAsync(14, 18, ClassicRules.HighestDevilSquare, 69).ConfigureAwait(false); // Devil's Key
        await RemoveAsync(13, 16, ClassicRules.HighestBloodCastle, 83).ConfigureAwait(false); // Scroll of Archangel
        await RemoveAsync(13, 17, ClassicRules.HighestBloodCastle, 83).ConfigureAwait(false); // Blood Bone

        async ValueTask RemoveAsync(byte itemGroup, short itemNumber, byte highestLevel, byte formerMaximum)
        {
            var groups = gameConfiguration.DropItemGroups
                .Where(group => group.PossibleItems.Count == 1 && group.PossibleItems.First() is { } item && item.Group == itemGroup && item.Number == itemNumber)
                .ToList();
            foreach (var group in groups.Where(group => group.ItemLevel > highestLevel))
            {
                foreach (var map in gameConfiguration.Maps)
                {
                    map.DropItemGroups.Remove(group);
                }

                foreach (var monster in gameConfiguration.Monsters)
                {
                    monster.DropItemGroups.Remove(group);
                }

                group.PossibleItems.Clear();
                gameConfiguration.DropItemGroups.Remove(group);
                await context.DeleteAsync(group).ConfigureAwait(false);
            }

            foreach (var group in groups.Where(group => group.ItemLevel == highestLevel && group.MaximumMonsterLevel == formerMaximum))
            {
                group.MaximumMonsterLevel = null;
            }
        }
    }
}
