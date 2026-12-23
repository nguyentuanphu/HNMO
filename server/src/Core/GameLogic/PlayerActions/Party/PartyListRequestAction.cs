// <copyright file="PartyListRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

using HNMO.GameLogic.Views.Party;

/// <summary>Shows the members of the party to a player who asks for it.</summary>
public class PartyListRequestAction
{
    /// <summary>Shows the list. Without a party nothing is shown.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask RequestPartyListAsync(Player player)
    {
        if (player.Party is not null)
        {
            player.Show<IUpdatePartyListPlugIn>(x => x.UpdatePartyListAsync());
        }

        return default;
    }
}
