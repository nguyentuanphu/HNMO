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
        => GetTarget(population, minimumSharePercent, hour, realPlayerCount: 0, hostMaximum: null);

    /// <summary>
    /// Gets how many bots should be there for the given local hour, reducing the count as real players join
    /// and never exceeding <paramref name="hostMaximum"/> when configured.
    /// </summary>
    /// <param name="population">The configured bot population of the server.</param>
    /// <param name="minimumSharePercent">The part, in percent, which stays during quiet hours.</param>
    /// <param name="hour">The hour of the day (0–23) in the host's time zone.</param>
    /// <param name="realPlayerCount">The current number of real (non-bot) players online.</param>
    /// <param name="hostMaximum">Optional hard maximum allowed by the host.</param>
    /// <returns>The target number of bots.</returns>
    public static int GetTarget(int population, int minimumSharePercent, int hour, int realPlayerCount, int? hostMaximum = null)
    {
        var safePopulation = Math.Max(0, population);
        var safeHour = Math.Clamp(hour, 0, 23);
        var minimum = Math.Clamp(minimumSharePercent, 0, 100) / 100.0;
        var scheduled = (int)Math.Round(safePopulation * (minimum + ((1.0 - minimum) * ActivityByHour[safeHour])), MidpointRounding.ToEven);
        var adjusted = Math.Max(0, scheduled - Math.Max(0, realPlayerCount));
        if (hostMaximum is { } max)
        {
            adjusted = Math.Min(adjusted, Math.Max(0, max));
        }

        return adjusted;
    }
}
