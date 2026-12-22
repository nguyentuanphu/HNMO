// <copyright file="ItemDurability.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The maximum durability of items.
/// </summary>
public static class ItemDurability
{
    private const int Maximum = 255;
    private const int AncientBonus = 20;
    private const int ExcellentBonus = 15;

    private static readonly int[] LevelBonus = [0, 1, 2, 3, 4, 6, 8, 10, 12, 14, 17, 21, 26, 32, 39, 47];

    /// <summary>Gets the maximum durability of a single piece of an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The maximum durability: 1 for items which can't be worn, otherwise at most 255.</returns>
    /// <exception cref="IndexOutOfRangeException">The level of a worn item, other than a pet, isn't between 0 and 15.</exception>
    public static int GetMaximumOfOnePiece(IDurableItem item)
    {
        if (!item.IsWearable)
        {
            return 1;
        }

        if (item.IsTrainablePet)
        {
            return Maximum;
        }

        var bonus = item.IsAncient ? AncientBonus : item.IsExcellent ? ExcellentBonus : 0;
        return Math.Min(Maximum, item.BaseDurability + LevelBonus[item.Level] + bonus);
    }
}
