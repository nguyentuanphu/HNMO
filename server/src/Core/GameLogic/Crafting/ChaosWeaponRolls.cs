// <copyright file="ChaosWeaponRolls.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The rolls for the options of a new chaos weapon or of the first wings. All depend on the chance of the combination.</summary>
public static class ChaosWeaponRolls
{
    /// <summary>Rolls the luck option.</summary>
    /// <param name="percentage">The chance of the combination.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns><c>true</c>, if the item gets it.</returns>
    public static bool RollLuck(int percentage, IRandomizer randomizer) => randomizer.NextRandomBool((percentage / 5) + 4);

    /// <summary>Rolls the level of the normal option. Lower levels have a better chance.</summary>
    /// <param name="percentage">The chance of the combination.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The level from 1 to 3, or 0 for no option.</returns>
    public static int RollOptionLevel(int percentage, IRandomizer randomizer)
    {
        var draw = randomizer.NextInt(0, 3);
        return randomizer.NextRandomBool((percentage / 5) + (4 * (draw + 1))) ? 3 - draw : 0;
    }

    /// <summary>Rolls the skill. It is only rolled for items which can have one.</summary>
    /// <param name="percentage">The chance of the combination.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns><c>true</c>, if the item gets it.</returns>
    public static bool RollSkill(int percentage, IRandomizer randomizer) => randomizer.NextRandomBool((percentage / 5) + 6);
}
