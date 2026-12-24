// <copyright file="BotPresence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>How many bots are there at which time of the day.</summary>
public static class BotPresence
{
    private static readonly double[] ActivityByHour =
    [
        0.30, 0.15, 0.05, 0.00, 0.00, 0.05, 0.10, 0.20, 0.30, 0.35, 0.40, 0.45,
        0.50, 0.50, 0.55, 0.60, 0.70, 0.80, 0.90, 1.00, 1.00, 0.95, 0.80, 0.50,
    ];

    /// <summary>Gets how many bots should be there.</summary>
    /// <param name="population">The number of bots of the server.</param>
    /// <param name="minimumSharePercent">The part, in percent, which is always there.</param>
    /// <param name="hour">The hour of the day at the place of the server.</param>
    /// <returns>The number of bots.</returns>
    public static int GetTarget(int population, int minimumSharePercent, int hour)
    {
        var minimum = Math.Clamp(minimumSharePercent, 0, 100) / 100.0;
        return (int)Math.Round(population * (minimum + ((1.0 - minimum) * ActivityByHour[hour])), MidpointRounding.ToEven);
    }
}
