// <copyright file="PartyResponseAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

/// <summary>Answers a player who asked to join the party.</summary>
public class PartyResponseAction
{
    /// <summary>Handles the answer.</summary>
    /// <param name="player">The one who was asked.</param>
    /// <param name="accepted">Whether the answer is yes.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: nobody is told about a no, or if the party is full or not possible anymore, such as in a duel. Missing: the greatest difference of the
    /// levels, for which there is no setting yet, and the end of a question which nobody answers.
    /// </remarks>
    public async ValueTask HandleResponseAsync(Player player, bool accepted)
    {
        if (player.PlayerState.CurrentState != PlayerState.PartyRequest)
        {
            return;
        }

        var requester = player.LastPartyRequester;
        player.LastPartyRequester = null;
        if (!await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false) || !accepted || requester is null
            || player.IsInDuel || requester.IsInDuel)
        {
            return;
        }

        if (requester.Party is not { } party)
        {
            player.GameContext.PartyManager.CreateParty(requester, player);
        }
        else if (party.PartyMaster == requester)
        {
            party.Add(player);
        }
        else
        {
            // The one who asked has joined somebody else.
        }
    }
}
