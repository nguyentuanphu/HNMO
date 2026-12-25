// <copyright file="FruitlessMapSearch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>
/// What a bot was like when it found no better map. As long as it's the same bot on the same map, another search soon after
/// would find nothing either.
/// </summary>
/// <param name="Map">The map on which the bot stood.</param>
/// <param name="Level">The level.</param>
/// <param name="MasterLevel">The master level.</param>
/// <param name="Resets">The resets.</param>
/// <param name="Equipment">A hash of the worn items.</param>
internal readonly record struct FruitlessMapSearch(GameMapDefinition? Map, int Level, int MasterLevel, int Resets, int Equipment)
{
    /// <summary>Reads the state of a bot.</summary>
    /// <param name="player">The bot.</param>
    /// <returns>The state.</returns>
    public static FruitlessMapSearch Of(Player player)
    {
        var equipment = default(HashCode);
        foreach (var item in player.Inventory?.EquippedItems ?? [])
        {
            equipment.Add(item);
            equipment.Add(item.ItemSlot);
            equipment.Add(item.Level);
            equipment.Add(item.Durability > 0);
            foreach (var option in item.ItemOptions)
            {
                equipment.Add(option.ItemOption);
                equipment.Add(option.Level);
            }
        }

        return new FruitlessMapSearch(
            player.CurrentMap?.Definition,
            (int)(player.Attributes?[Stats.Level] ?? 0),
            (int)(player.Attributes?[Stats.MasterLevel] ?? 0),
            (int)(player.Attributes?[Stats.Resets] ?? 0),
            equipment.ToHashCode());
    }
}
