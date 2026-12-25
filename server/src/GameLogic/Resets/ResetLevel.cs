// <copyright file="ResetLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using HNMO.DataModel.Configuration;

/// <summary>
/// The level which a reset asks for.
/// </summary>
public static class ResetLevel
{
    /// <summary>
    /// Limits a configured level to the highest level a character of the realm can reach. The defaults go up to level 400,
    /// but Classic ends at 350: without the limit, its characters could never do these resets.
    /// </summary>
    /// <param name="configuredLevel">The configured level.</param>
    /// <param name="maximumLevel">The realm's highest level (<see cref="GameConfiguration.MaximumLevel"/>); 0 when it isn't known.</param>
    /// <returns>The level to ask for.</returns>
    public static int Limit(int configuredLevel, int maximumLevel) => maximumLevel > 0 ? Math.Min(configuredLevel, maximumLevel) : configuredLevel;
}
