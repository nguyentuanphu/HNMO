// <copyright file="StepDelays.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates how long steps take, and how far client and server may be apart.
/// </summary>
public static class StepDelays
{
    /// <summary>The lowest speed of a player and the speed in every safezone, before the factor is applied.</summary>
    public const float MinimumSpeed = 12;

    /// <summary>The default of the largest distance between the client and the server when a walk starts.</summary>
    public const double DefaultWalkStartOffset = 5;

    private const double SmallestWalkStartOffset = 1.5;

    /// <summary>Gets the time of a player's step.</summary>
    /// <param name="speed">The speed of the player.</param>
    /// <param name="isInSafezone">Whether the step starts in the safezone.</param>
    /// <param name="step">The step; without one, the time of a straight step is returned.</param>
    /// <returns>The time.</returns>
    public static TimeSpan ForPlayer(WalkingSpeed speed, bool isInSafezone, WalkingStep? step)
    {
        var ownSpeed = speed.IsUnderwater ? speed.Underwater : speed.Normal;
        double baseSpeed = isInSafezone ? MinimumSpeed : Math.Max(MinimumSpeed, ownSpeed);
        return TimeSpan.FromMilliseconds(100.0 * GetLength(step) / (baseSpeed * GetEffectiveFactor(speed.Factor)) * 40.0);
    }

    /// <summary>Gets the time of a monster's step.</summary>
    /// <param name="moveDelay">The configured time of a straight step.</param>
    /// <param name="factor">The factor of effects such as ice. Values of 0 and below count as 1.</param>
    /// <param name="step">The step; without one, the time of a straight step is returned.</param>
    /// <returns>The time.</returns>
    public static TimeSpan ForMonster(TimeSpan moveDelay, float factor, WalkingStep? step)
    {
        return TimeSpan.FromMilliseconds(moveDelay.TotalMilliseconds * GetLength(step) / GetEffectiveFactor(factor));
    }

    /// <summary>
    /// Gets the time until the first step of a new walk. It keeps its own delay as the distance to the last step.
    /// </summary>
    /// <param name="sinceLastStep">The time since the last step.</param>
    /// <param name="firstStepDelay">The time which the first step of the new walk takes.</param>
    /// <returns>The time to wait.</returns>
    public static TimeSpan GetRemaining(TimeSpan sinceLastStep, TimeSpan firstStepDelay)
    {
        return sinceLastStep < firstStepDelay ? firstStepDelay - sinceLastStep : TimeSpan.Zero;
    }

    /// <summary>Gets how many tiles client and server may be apart during a walk.</summary>
    /// <param name="sinceLastStep">The time since the last step.</param>
    /// <param name="stepDelay">The time which a step takes.</param>
    /// <returns>The number of tiles.</returns>
    public static double GetLagOffset(TimeSpan sinceLastStep, TimeSpan stepDelay)
    {
        return 1.0 + CountSteps(sinceLastStep, stepDelay);
    }

    /// <summary>Gets the largest accepted distance between client and server when a walk starts.</summary>
    /// <param name="lagOffset">
    /// The result of <see cref="GetLagOffset"/> if the client is on the path which the server still walks; otherwise <c>null</c>.
    /// </param>
    /// <param name="configuredOffset">The configured distance for every other case.</param>
    /// <returns>The number of tiles.</returns>
    public static double GetWalkStartOffset(double? lagOffset, double configuredOffset = DefaultWalkStartOffset)
    {
        return Math.Max(SmallestWalkStartOffset, lagOffset + 1.0 ?? configuredOffset);
    }

    /// <summary>Counts the steps which fit into a time. A step takes at least one millisecond.</summary>
    /// <param name="elapsed">The time.</param>
    /// <param name="stepDelay">The time which a step takes.</param>
    /// <returns>The number of steps, with fractions.</returns>
    internal static double CountSteps(TimeSpan elapsed, TimeSpan stepDelay)
    {
        return elapsed.TotalMilliseconds / Math.Max(1.0, stepDelay.TotalMilliseconds);
    }

    private static double GetLength(WalkingStep? step) => step is { } value ? Math.Max(1.0, value.From.EuclideanDistanceTo(value.To)) : 1.0;

    private static double GetEffectiveFactor(float factor) => factor > 0 ? factor : 1.0;
}
