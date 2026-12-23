// <copyright file="IRateTuning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>Knows how the host has changed the chances of jewels and recipes.</summary>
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

    /// <summary>Gets the chance to combine items.</summary>
    /// <param name="player">The player.</param>
    /// <param name="craftingNumber">The number of the recipe.</param>
    /// <param name="successRate">The chance in percent without the changes.</param>
    /// <returns>The chance in percent.</returns>
    int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate);

    /// <summary>Gets what a won Crywolf event adds to the chance to make the ticket for an event.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The addition in percent.</returns>
    int GetEventTicketBonus(Player player);

    /// <summary>Tells everybody of an item which was made by combining, if the host wants that for its level.</summary>
    /// <param name="player">The player who made it.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    ValueTask AnnounceCraftingAsync(Player player, Item item);
}
