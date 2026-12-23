// <copyright file="PartyKickAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

/// <summary>Takes somebody out of the party.</summary>
public class PartyKickAction
{
    /// <summary>Takes a member out. The leader can do that with everybody, the others only with themselves.</summary>
    /// <param name="player">The one who does it.</param>
    /// <param name="index">The place of the member in the list.</param>
    /// <returns>The task.</returns>
    public ValueTask KickPlayerAsync(Player player, byte index)
    {
        if (player.Party is { } party
            && party.PartyList is var members
            && index < members.Count
            && (members[index] == player || members[0] == player))
        {
            party.Remove(members[index]);
        }

        return default;
    }
}
