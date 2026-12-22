// <copyright file="RandomExperienceRange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The multipliers between which the experience of a kill is random.
/// </summary>
/// <param name="Minimum">The multiplier for the inclusive lower bound.</param>
/// <param name="Maximum">The multiplier for the exclusive upper bound.</param>
public readonly record struct RandomExperienceRange(float Minimum, float Maximum)
{
    /// <summary>Gets the default range.</summary>
    public static RandomExperienceRange Default { get; } = new(0.8f, 1.2f);

    /// <summary>Rolls the experience. Without a range there is no draw, and the experience is just cut to an integer.</summary>
    /// <param name="experience">The experience.</param>
    /// <param name="randomizer">The random source.</param>
    /// <returns>The rolled experience.</returns>
    public int Roll(double experience, IRandomizer randomizer)
    {
        if (this.Minimum > 0 && this.Maximum > 0)
        {
            var lower = ToInteger(experience * this.Minimum);
            var upper = ToInteger(experience * this.Maximum);
            if (lower < upper)
            {
                return randomizer.NextInt(lower, upper);
            }
        }

        return ToInteger(experience);
    }

    /// <summary>
    /// Cuts experience to an integer. Values outside of the integer range become <see cref="int.MinValue"/>. A plain
    /// cast isn't used, because it returns the nearest integer instead on .NET 10.
    /// </summary>
    /// <param name="experience">The experience.</param>
    /// <returns>The integer.</returns>
    internal static int ToInteger(double experience)
    {
        return experience is > int.MinValue - 1.0 and < int.MaxValue + 1.0 ? (int)experience : int.MinValue;
    }
}
