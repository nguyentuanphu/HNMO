// <copyright file="StatFruit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rules of the fruits which add or remove points of a stat.</summary>
public static class StatFruit
{
    private const int MinimumCharacterLevel = 10;
    private const int MaximumFruitLevel = 4;
    private const int PointsWithFullChance = 10;

    /// <summary>Determines whether a character can use a fruit.</summary>
    /// <param name="characterLevel">The level of the character.</param>
    /// <param name="fruitLevel">The level of the fruit.</param>
    /// <param name="equippedItems">The number of items which the character wears.</param>
    /// <returns><c>true</c>, if the fruit can be used.</returns>
    public static bool IsUsable(int characterLevel, int fruitLevel, int equippedItems)
        => characterLevel >= MinimumCharacterLevel && fruitLevel <= MaximumFruitLevel && equippedItems == 0;

    /// <summary>Gets the chance in percent. It falls with the points which were used up before.</summary>
    /// <param name="usedPoints">The points which fruits added so far, or removed, if the fruit should remove points.</param>
    /// <param name="maximumPoints">The most points for the level of the character.</param>
    /// <returns>The chance in percent.</returns>
    public static int GetSuccessPercentage(int usedPoints, int maximumPoints)
    {
        var points = usedPoints - PointsWithFullChance;
        return points <= 0 ? 100
            : points < maximumPoints * 0.1 ? 90
            : points < maximumPoints * 0.3 ? 80
            : points < maximumPoints * 0.5 ? 70
            : points < maximumPoints * 0.8 ? 60
            : 50;
    }

    /// <summary>Adds points to a stat.</summary>
    /// <param name="usedPoints">The points which fruits added so far.</param>
    /// <param name="maximumPoints">The most points for the level of the character.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The outcome and the added points.</returns>
    public static (ConsumeOutcome Outcome, int Points) Add(int usedPoints, int maximumPoints, IRandomizer randomizer)
        => Use(usedPoints, maximumPoints, maximumPoints - usedPoints, roll => roll < 70 ? 1 : roll < 95 ? 2 : 3, randomizer);

    /// <summary>Removes points from a stat. The character gets them back as free points.</summary>
    /// <param name="usedPoints">The points which fruits removed so far.</param>
    /// <param name="maximumPoints">The most points for the level of the character.</param>
    /// <param name="stat">The value of the stat.</param>
    /// <param name="baseStat">The value with which the class starts. The stat doesn't fall below it.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The outcome and the removed points.</returns>
    public static (ConsumeOutcome Outcome, int Points) Remove(int usedPoints, int maximumPoints, int stat, int baseStat, IRandomizer randomizer)
        => Use(usedPoints, maximumPoints, Math.Min(maximumPoints - usedPoints, stat - baseStat), roll => roll < 50 ? 1 : roll < 75 ? 3 : roll < 91 ? 5 : roll < 98 ? 7 : 9, randomizer);

    /// <summary>Gets the points which a reset fruit of the cash shop removes. It always works and has no draw.</summary>
    /// <param name="pointsPerDurability">The points for each piece of durability.</param>
    /// <param name="durability">The durability of the fruit. It counts as at least 1.</param>
    /// <param name="stat">The value of the stat.</param>
    /// <param name="baseStat">The value with which the class starts.</param>
    /// <param name="equippedItems">The number of items which the character wears.</param>
    /// <returns>The outcome and the removed points.</returns>
    public static (ConsumeOutcome Outcome, int Points) Reset(int pointsPerDurability, int durability, int stat, int baseStat, int equippedItems)
    {
        if (equippedItems != 0 || stat <= baseStat)
        {
            return (ConsumeOutcome.Rejected, 0);
        }

        return (ConsumeOutcome.Succeeded, Math.Min(pointsPerDurability * Math.Max(1, durability), stat - baseStat));
    }

    private static (ConsumeOutcome Outcome, int Points) Use(int usedPoints, int maximumPoints, int limit, Func<int, int> getPoints, IRandomizer randomizer)
    {
        if (limit <= 0)
        {
            return (ConsumeOutcome.Rejected, 0);
        }

        if (!randomizer.NextRandomBool(GetSuccessPercentage(usedPoints, maximumPoints)))
        {
            return (ConsumeOutcome.Failed, 0);
        }

        return (ConsumeOutcome.Succeeded, Math.Min(getPoints(randomizer.NextInt(0, 101)), limit));
    }
}
