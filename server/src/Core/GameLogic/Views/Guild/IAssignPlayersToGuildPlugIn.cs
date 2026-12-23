// <copyright file="IAssignPlayersToGuildPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows which guild other players are in.
/// </summary>
public interface IAssignPlayersToGuildPlugIn : IViewPlugIn
{
    /// <summary>Shows the guild of one player.</summary>
    /// <param name="guildPlayer">The player.</param>
    /// <param name="appearsNew">Whether the player has just come into sight or into the guild.</param>
    /// <returns>The task.</returns>
    ValueTask AssignPlayerToGuildAsync(Player guildPlayer, bool appearsNew);

    /// <summary>Shows the guilds of several players.</summary>
    /// <param name="guildPlayers">The players.</param>
    /// <param name="appearsNew">Whether the players have just come into sight.</param>
    /// <returns>The task.</returns>
    ValueTask AssignPlayersToGuildAsync(ICollection<Player> guildPlayers, bool appearsNew);
}
