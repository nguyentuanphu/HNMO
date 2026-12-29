// <copyright file="PartyResponseAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

using HNMO.GameLogic;

/// <summary>
/// The party response action.
/// </summary>
public class PartyResponseAction
{
    /// <summary>
    /// Handles the response of the party request of <see cref="IPartyMember.LastPartyRequester"/>.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="requesterId">The id of the player whose request is answered.</param>
    /// <param name="accepted">if set to <c>true</c> the player accepted the party request of <see cref="IPartyMember.LastPartyRequester"/>.</param>
    public async ValueTask HandleResponseAsync(Player player, ushort requesterId, bool accepted)
    {
        if (player.PlayerState.CurrentState == PlayerState.PartyRequest
            && player.LastPartyRequester is not null
            && player.LastPartyRequestDetails.RequesterId != requesterId)
        {
            // A late answer to a request which was replaced in the meantime. It must not count for the current one.
            return;
        }

        if (await player.TryEndPartyRequestAsync().ConfigureAwait(false) is not { } partyRequester)
        {
            if (player.PlayerState.CurrentState != PlayerState.PartyRequest)
            {
                // An answer without an open request; nothing may be left which blocks the next one.
                player.LastPartyRequester = null;
            }

            return;
        }

        if (!accepted || player.Party != null || partyRequester is Player { IsAlive: false })
        {
            return;
        }

        if (player.CurrentMiniGame?.Definition.AllowParty is false)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PartyNotPossibleDuringEvent)).ConfigureAwait(false);
            return;
        }

        // Checked again, because the players could have changed in the meantime, e.g. their gens.
        if (partyRequester is Player requester
            && await PartyRequestAction.IsPartyDeniedAsync(requester, player).ConfigureAwait(false))
        {
            return;
        }

        if (!player.IsAlive)
        {
            return;
        }

        if (partyRequester.Party != null)
        {
            // The Requester got a party already, so add him to his party
            await partyRequester.Party.AddAsync(player).ConfigureAwait(false);
        }
        else
        {
            var party = player.GameContext.PartyManager.CreateParty();
            await party.AddAsync(partyRequester).ConfigureAwait(false);
            await party.AddAsync(player).ConfigureAwait(false);
        }
    }
}