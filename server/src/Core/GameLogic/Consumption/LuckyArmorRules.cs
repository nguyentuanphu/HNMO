// <copyright file="LuckyArmorRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Shared identification rules for Season 6 Lucky Armor pieces.</summary>
public static class LuckyArmorRules
{
    /// <summary>First armor group (Helm = 7 through Boots = 11).</summary>
    public const byte FirstArmorGroup = 7;

    /// <summary>Last armor group (Boots = 11).</summary>
    public const byte LastArmorGroup = 11;

    /// <summary>First Lucky Armor item number within armor groups 7..11.</summary>
    public const short FirstLuckyNumber = 62;

    /// <summary>Last Lucky Armor item number within armor groups 7..11.</summary>
    public const short LastLuckyNumber = 72;

    /// <summary>Returns whether <paramref name="item"/> is a Lucky Armor piece.</summary>
    /// <param name="item">The candidate item.</param>
    /// <returns><c>true</c> if it is Lucky Armor.</returns>
    public static bool IsLuckyArmor(Item? item) => IsLuckyArmor(item?.Definition);

    /// <summary>Returns whether <paramref name="definition"/> defines a Lucky Armor piece.</summary>
    /// <param name="definition">The candidate definition.</param>
    /// <returns><c>true</c> if it is Lucky Armor.</returns>
    public static bool IsLuckyArmor(ItemDefinition? definition)
        => definition is { Group: >= FirstArmorGroup and <= LastArmorGroup, Number: >= FirstLuckyNumber and <= LastLuckyNumber };
}
