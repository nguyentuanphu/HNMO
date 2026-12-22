// <copyright file="IRandomizer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Draws random numbers. Upper bounds are exclusive.
/// </summary>
public interface IRandomizer
{
    /// <summary>Flips a fair coin with one integer draw.</summary>
    /// <returns><c>true</c> in half of the cases.</returns>
    bool NextRandomBool();

    /// <summary>
    /// Rolls a percentage. 0 and 100 are decided without a draw; every other value draws from 0 to 99 and succeeds
    /// when the roll is lower than or <em>equal to</em> the percentage, so 50 succeeds in 51 of 100 cases.
    /// </summary>
    /// <param name="percent">The percentage.</param>
    /// <returns>Whether the roll succeeded.</returns>
    bool NextRandomBool(int percent);

    /// <summary>
    /// Rolls a chance out of a basis. It always draws and succeeds when the roll is lower than or <em>equal to</em>
    /// the chance, so a chance of 0 still succeeds once per basis.
    /// </summary>
    /// <param name="chance">The chance.</param>
    /// <param name="basis">The exclusive upper bound of the roll.</param>
    /// <returns>Whether the roll succeeded.</returns>
    bool NextRandomBool(int chance, int basis);

    /// <summary>
    /// Rolls a probability. Only exactly 0 is decided without a draw; 1 and negative values still draw.
    /// </summary>
    /// <param name="chance">The probability, usually between 0 and 1.</param>
    /// <returns>Whether the roll succeeded.</returns>
    bool NextRandomBool(double chance);

    /// <summary>Draws an integer.</summary>
    /// <param name="min">The inclusive lower bound.</param>
    /// <param name="max">The exclusive upper bound. When it equals <paramref name="min"/>, that value is returned.</param>
    /// <returns>The drawn number.</returns>
    int NextInt(int min, int max);

    /// <summary>Draws an integer from unsigned bounds. Bounds above <see cref="int.MaxValue"/> turn into negative ones.</summary>
    /// <param name="min">The inclusive lower bound.</param>
    /// <param name="max">The exclusive upper bound.</param>
    /// <returns>The drawn number.</returns>
    int NextInt(uint min, uint max);

    /// <summary>Draws an unsigned integer. Bounds above <see cref="int.MaxValue"/> turn into negative ones.</summary>
    /// <param name="min">The inclusive lower bound.</param>
    /// <param name="max">The exclusive upper bound.</param>
    /// <returns>The drawn number.</returns>
    uint NextUInt(uint min, uint max);

    /// <summary>Draws a floating point number.</summary>
    /// <returns>A number from 0 (inclusive) to 1 (exclusive).</returns>
    double NextDouble();
}
