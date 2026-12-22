// <copyright file="IBonusTerm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The formula of one excellent or ancient bonus, with its configured numbers.
/// </summary>
public interface IBonusTerm
{
    /// <summary>Calculates the bonus.</summary>
    /// <param name="value">The value which the bonus depends on.</param>
    /// <param name="dropLevel">The drop level.</param>
    /// <returns>The bonus.</returns>
    int Compute(int value, int dropLevel);
}
