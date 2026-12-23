// <copyright file="IPartyManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Keeps the parties of a running game.</summary>
public interface IPartyManager
{
    /// <summary>Makes a party of two players.</summary>
    /// <param name="master">The player who leads it.</param>
    /// <param name="member">The other player.</param>
    /// <returns>The party; <c>null</c> if one of them has no character in the world, or is in a party already.</returns>
    Party? CreateParty(Player master, Player member);

    /// <summary>A character has left the world.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterId">The stored id of the character.</param>
    /// <param name="isDisconnected">Whether the connection has ended. Then the place is kept.</param>
    void OnMemberLeft(Player player, Guid characterId, bool isDisconnected);

    /// <summary>A character has come into the world. It gets the place back which was kept for it.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask OnMemberReconnectedAsync(Player player);

    /// <summary>Shows the health of the members where it has changed, and counts who is nearby. Call it once per second.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateAsync();
}
