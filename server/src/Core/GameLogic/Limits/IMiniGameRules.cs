// <copyright file="IMiniGameRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>The rules of HNMO for mini games.</summary>
public interface IMiniGameRules
{
    /// <summary>Gets a value indicating whether bots can enter mini games.</summary>
    /// <remarks>Unconfirmed: they can't. The specifications contradict each other. What bots do in a mini game is ready for the case that they can.</remarks>
    bool AreBotsAllowed => false;

    /// <summary>Checks whether a realm has a mini game.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="definition">The mini game.</param>
    /// <returns><c>false</c> if it doesn't.</returns>
    bool IsMiniGameAllowed(RealmKind realm, MiniGameDefinition definition);

    /// <summary>Finds a free ticket.</summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameDefinition">The mini game.</param>
    /// <param name="ticketInventoryIndex">The slot which the client has named; 0xFF for none.</param>
    /// <returns>The ticket; <c>null</c> if there is none.</returns>
    Item? FindFreeTicket(Player player, MiniGameDefinition miniGameDefinition, byte ticketInventoryIndex);

    /// <summary>Puts a reward for which the inventory has no place into the case for rewards.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="source">The type of the mini game.</param>
    /// <param name="days">The number of days for which the case keeps it.</param>
    /// <returns>Whether the item is there.</returns>
    ValueTask<RewardCaseResult> KeepRewardAsync(Player player, Item item, MiniGameType source, int days);
}
