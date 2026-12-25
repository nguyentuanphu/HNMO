// <copyright file="KillExperience.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The experience of a kill, as far as it doesn't depend on the player: used by the game and by the drop test.
/// </summary>
public static class KillExperience
{
    /// <summary>
    /// Calculates the base experience of a kill from the levels.
    /// </summary>
    /// <param name="targetLevel">The level of the killed monster.</param>
    /// <param name="killerLevel">The level of the killer.</param>
    /// <returns>The base experience, before all rates.</returns>
    public static double CalculateBase(float targetLevel, float killerLevel)
    {
        var tempExperience = (targetLevel + 25) * targetLevel / 3.0;

        if (killerLevel > targetLevel + 10)
        {
            tempExperience *= (targetLevel + 10) / killerLevel;
        }

        if (targetLevel >= 65)
        {
            tempExperience += (targetLevel - 64) * (targetLevel / 4);
        }

        return Math.Max(tempExperience, 0) * 1.25;
    }

    /// <summary>
    /// Selects the experience of one kill between a minimum and a maximum.
    /// </summary>
    /// <param name="experience">The experience after all rates.</param>
    /// <param name="minimumMultiplier">The multiplier for the smallest amount; 0 or less for no spread.</param>
    /// <param name="maximumMultiplier">The multiplier for the largest amount; 0 or less for no spread.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <returns>The experience of the kill.</returns>
    public static int Randomize(double experience, float minimumMultiplier, float maximumMultiplier, IRandomizer randomizer)
    {
        if (minimumMultiplier > 0 && maximumMultiplier > 0)
        {
            var minimumExperience = (int)(experience * minimumMultiplier);
            var maximumExperience = (int)(experience * maximumMultiplier);
            if (minimumExperience < maximumExperience)
            {
                return randomizer.NextInt(minimumExperience, maximumExperience);
            }
        }

        return (int)experience;
    }
}
