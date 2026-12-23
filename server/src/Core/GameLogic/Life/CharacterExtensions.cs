// <copyright file="CharacterExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Extensions for characters.</summary>
public static class CharacterExtensions
{
    /// <summary>Gets how many stat points a character can win by fruits, and also how many it can take back.</summary>
    /// <param name="character">The character.</param>
    /// <param name="level">Its level, from 1 to 400.</param>
    /// <returns>The number of points.</returns>
    /// <exception cref="IndexOutOfRangeException">The level is outside of its range.</exception>
    public static int GetMaximumFruitPoints(this Character character, int level) => FruitPoints.GetMaximum(
        character.CharacterClass?.FruitCalculation switch
        {
            FruitCalculationStrategy.MagicGladiator => CharacterFamily.MagicGladiator,
            FruitCalculationStrategy.DarkLord => CharacterFamily.DarkLord,
            _ => CharacterFamily.DarkWizard,
        },
        level);
}
