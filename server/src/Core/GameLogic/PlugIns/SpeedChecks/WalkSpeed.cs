// <copyright file="WalkSpeed.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

/// <summary>How much time a way needs at least.</summary>
public static class WalkSpeed
{
    /// <summary>The time of a step at the usual speed, in milliseconds.</summary>
    private const double UsualStep = 300;

    private const double UsualMargin = 50;

    /// <summary>Gets the time which a step costs.</summary>
    /// <param name="stepDelay">The time of the step in milliseconds.</param>
    /// <param name="distance">Its length in tiles.</param>
    /// <returns>The time in milliseconds, a bit less than the step really takes.</returns>
    public static double GetCost(double stepDelay, double distance)
    {
        var perTile = GetDelayPerTile(stepDelay, distance);
        return distance * Math.Max(Math.Min(UsualMargin, perTile), perTile - (UsualMargin * perTile / UsualStep));
    }

    /// <summary>Gets the time which all steps within the measured time can cost.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="stepDelay">The time of the last step in milliseconds.</param>
    /// <param name="distance">Its length in tiles.</param>
    /// <returns>The time in milliseconds.</returns>
    public static double GetBudget(SpeedHackDetectConfiguration settings, double stepDelay, double distance)
        => GetWindow(settings) + Math.Max(0, settings.WalkSpeedToleranceMs * GetDelayPerTile(stepDelay, distance) / UsualStep);

    /// <summary>Gets the measured time.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The time in milliseconds.</returns>
    public static double GetWindow(SpeedHackDetectConfiguration settings)
        => (settings.WalkSpeedWindowSeconds > 0 ? settings.WalkSpeedWindowSeconds : 15) * 1000.0;

    /// <summary>Gets how much a way counts which was too fast.</summary>
    /// <param name="cost">What it cost.</param>
    /// <param name="budget">What it could cost.</param>
    /// <returns>The weight.</returns>
    public static double GetWeight(double cost, double budget) => 1 + ((cost - budget) / Math.Max(1, budget));

    private static double GetDelayPerTile(double stepDelay, double distance) => stepDelay / Math.Max(1, distance);
}
