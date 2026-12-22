// <copyright file="NovaCharge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

/// <summary>The stages of the skill Nova, which gets stronger while it is charged.</summary>
public static class NovaCharge
{
    /// <summary>The highest stage.</summary>
    public const int MaximumStage = 12;

    private static readonly int[] Damages = [20, 50, 90, 140, 200, 270, 350, 440, 540, 650, 770, 900, 1040];

    /// <summary>Gets the time for each stage.</summary>
    public static TimeSpan StageDuration { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets the stage after some time.</summary>
    /// <param name="elapsed">The time since the start.</param>
    /// <returns>The stage from 0 to 12.</returns>
    public static int GetStage(TimeSpan elapsed) => (int)Math.Clamp(elapsed.Ticks / StageDuration.Ticks, 0, MaximumStage);

    /// <summary>Gets the damage which a stage adds.</summary>
    /// <param name="stage">The stage from 0 to 12.</param>
    /// <returns>The additional damage.</returns>
    public static int GetDamage(int stage) => Damages[stage];
}
