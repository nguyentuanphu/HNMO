// <copyright file="WingRolls.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The rolls for the options of new second and third wings.</summary>
public static class WingRolls
{
    private static readonly int[] SecondWingPercentages = [20, 10, 4];
    private static readonly int[] ThirdWingPercentages = [0, 12, 6, 3];
    private static readonly int[] SpecialOptionPercentages = [4, 2, 7, 7];

    /// <summary>Rolls the normal option of second wings.</summary>
    /// <param name="optionCount">The number of options which the wings can have.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The level from 1 to 3 and the index of the option, which is one of the first two, or <c>null</c> for no option.</returns>
    public static (int Level, int Index)? RollSecondWingOption(int optionCount, IRandomizer randomizer)
    {
        var draw = randomizer.NextInt(0, SecondWingPercentages.Length);
        if (!randomizer.NextRandomBool(SecondWingPercentages[draw]))
        {
            return null;
        }

        return (draw + 1, optionCount > 1 ? randomizer.NextInt(0, 2) : 0);
    }

    /// <summary>Rolls the normal option of third wings.</summary>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The option, or <c>null</c> for none.</returns>
    public static ThirdWingNormalOption? RollThirdWingOption(IRandomizer randomizer)
    {
        var level = randomizer.NextInt(0, ThirdWingPercentages.Length);
        if (!randomizer.NextRandomBool(ThirdWingPercentages[level]))
        {
            return null;
        }

        var isFirstType = randomizer.NextRandomBool();
        return new(level, isFirstType, randomizer.NextRandomBool(isFirstType ? 40 : 30));
    }

    /// <summary>Rolls the special option of third wings.</summary>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The option.</returns>
    public static ThirdWingOption RollThirdWingSpecialOption(IRandomizer randomizer)
    {
        var draw = randomizer.NextInt(0, SpecialOptionPercentages.Length);
        return randomizer.NextRandomBool(SpecialOptionPercentages[draw]) ? ThirdWingOption.IgnoreDefense + draw : ThirdWingOption.None;
    }
}
