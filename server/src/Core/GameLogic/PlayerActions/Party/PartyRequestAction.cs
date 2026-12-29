// <copyright file="PartyRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

using System.Globalization;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Party;

/// <summary>Asks another player to join the party.</summary>
/// <remarks>
/// Missing until their parts are there: players who don't want any requests, and bots, who agree at once. Unconfirmed: nobody is told that an
/// offline player doesn't want to.
/// </remarks>
public class PartyRequestAction
{
    /// <summary>Duration after which an unanswered party request expires and no longer blocks new requests.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(1);

    /// <summary>Asks a player.</summary>
    /// <param name="player">The one who asks.</param>
    /// <param name="toRequest">The one who is asked.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: nobody is told anything if the other player is busy, if somebody asks the own player, or if one of them is in a duel.
    /// </remarks>
    public async ValueTask HandlePartyRequestAsync(Player player, Player toRequest)
    {
        if (player == toRequest)
        {
            return;
        }

        if (player.CurrentMiniGame is { Definition.AllowParty: false })
        {
            player.ShowMessage(() => PlayerMessage.PartyNotPossibleDuringEvent);
            return;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IPartyRequestingPlugIn>() is { } plugIn)
        {
            var args = new PartyRequestingArgs(player, toRequest);
            await plugIn.PartyRequestingAsync(args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return;
            }
        }

        if (player.IsInDuel || toRequest.IsInDuel)
        {
            return;
        }

        // Expire stale or disconnected pending party requests so targets never stay permanently blocked.
        if (toRequest.LastPartyRequester is { } existingRequester
            && (existingRequester.PlayerState.CurrentState == PlayerState.Disconnected
                || existingRequester.PlayerState.CurrentState == PlayerState.Finished
                || (toRequest.LastPartyRequestUtc is { } requestedAt && player.GameContext.Clock.UtcNow - requestedAt >= RequestTimeout)))
        {
            toRequest.LastPartyRequester = null;
            toRequest.LastPartyRequestUtc = null;
            await toRequest.PlayerState.TryAdvanceFromAsync([PlayerState.PartyRequest], PlayerState.EnteredWorld).ConfigureAwait(false);
        }

        // A bot can leave its party of bots.
        if ((toRequest.Party is not null && toRequest is not BotPlayer) || toRequest.LastPartyRequester is not null)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerIsAlreadyInParty, toRequest.Name));
        }
        else if (player.Party is { } party && party.PartyMaster != player)
        {
            player.ShowMessage(() => PlayerMessage.YouAreNotPartyMaster);
        }
        else if (toRequest is OfflinePlayer)
        {
            if (!await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(toRequest, player).ConfigureAwait(false))
            {
                player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerIsAlreadyInParty, toRequest.Name));
            }
        }
        else if (await toRequest.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false))
        {
            // Nobody else gets here meanwhile, because of the state.
            toRequest.LastPartyRequester = player;
            toRequest.LastPartyRequestUtc = player.GameContext.Clock.UtcNow;
            if (toRequest.PlayerState.CurrentState != PlayerState.PartyRequest)
            {
                // The player has died or left at the same moment.
                toRequest.LastPartyRequester = null;
                toRequest.LastPartyRequestUtc = null;
                return;
            }

            toRequest.Show<IShowPartyRequestPlugIn>(x => x.ShowPartyRequestAsync(player));
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.RequestedPlayerForParty, toRequest.Name));
        }
        else
        {
            // The player is busy.
        }
    }
}
