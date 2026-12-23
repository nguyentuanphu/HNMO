// <copyright file="IRateTuning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Knows how the host has changed the chances of jewels.</summary>
/// <remarks>The settings themselves are an original part of HNMO.</remarks>
public interface IRateTuning
{
    /// <summary>Gets the chances of the Jewel of Soul.</summary>
    /// <param name="player">The player.</param>
    /// <param name="defaultSuccess">The chance in percent without the changes.</param>
    /// <param name="defaultLuckBonus">What luck adds without the changes, in percent.</param>
    /// <returns>The chance and what luck adds, both in percent.</returns>
    (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus);

    /// <summary>Gets the settings of the Jewel of Life.</summary>
    /// <param name="player">The player.</param>
    /// <param name="defaultChance">The chance without the changes, from 0 to 1.</param>
    /// <returns>The chance and the highest level of the option; <c>null</c> if only the option itself limits it.</returns>
    (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance);
}
