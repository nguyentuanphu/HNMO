// <copyright file="KillExperience.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The experience of a character who isn't in a party, and of rewards.
/// </summary>
public static class KillExperience
{
    /// <summary>Applies all rates to the value of a monster.</summary>
    /// <param name="baseExperience">The value of the monster, see <see cref="BaseExperience"/>.</param>
    /// <param name="serverRate">The rate of the server.</param>
    /// <param name="characterRate">The rate of the character, including the bonus.</param>
    /// <param name="mapMultiplier">The multiplier of the map.</param>
    /// <returns>The experience before the random roll.</returns>
    public static double BeforeRandom(double baseExperience, float serverRate, float characterRate, double mapMultiplier)
    {
        return baseExperience * serverRate * characterRate * mapMultiplier;
    }

    /// <summary>Calculates the experience of a kill, with at most one draw.</summary>
    /// <param name="baseExperience">The value of the monster, see <see cref="BaseExperience"/>.</param>
    /// <param name="serverRate">The rate of the server.</param>
    /// <param name="characterRate">The rate of the character, including the bonus.</param>
    /// <param name="mapMultiplier">The multiplier of the map.</param>
    /// <param name="range">The random range of the character.</param>
    /// <param name="randomizer">The random source.</param>
    /// <param name="adjust">An optional adjustment before the draw, for example by events.</param>
    /// <returns>The experience.</returns>
    public static int Solo(
        double baseExperience,
        float serverRate,
        float characterRate,
        double mapMultiplier,
        RandomExperienceRange range,
        IRandomizer randomizer,
        Func<double, double>? adjust = null)
    {
        var experience = BeforeRandom(baseExperience, serverRate, characterRate, mapMultiplier);
        return range.Roll(adjust?.Invoke(experience) ?? experience, randomizer);
    }

    /// <summary>
    /// Calculates the experience of a reward. It isn't random, and the rates of the character and the map don't count.
    /// </summary>
    /// <param name="reward">The base experience of the reward.</param>
    /// <param name="serverRate">The rate of the server. Rates which aren't positive count as 1.</param>
    /// <returns>The experience, limited to the integer range.</returns>
    public static int Reward(int reward, float serverRate)
    {
        return (int)Math.Clamp(reward * (double)(serverRate > 0 ? serverRate : 1f), 0, int.MaxValue);
    }

    /// <summary>
    /// Gets the multiplier of a bonus event which runs beside the happy hour. The higher one of both counts, they don't multiply.
    /// </summary>
    /// <param name="bonusEvent">The multiplier of the bonus event.</param>
    /// <param name="happyHour">The multiplier of the happy hour. It only counts when it is above 1.</param>
    /// <returns>The multiplier to apply in addition to the one of the happy hour.</returns>
    public static double BonusEventFactor(double bonusEvent, double happyHour)
    {
        return happyHour > 1 ? Math.Max(bonusEvent, happyHour) / happyHour : bonusEvent;
    }
}
