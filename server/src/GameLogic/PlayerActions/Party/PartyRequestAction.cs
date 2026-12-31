// <copyright file="PartyRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

using System.ComponentModel;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Party;

/// <summary>
/// The party request action.
/// </summary>
public class PartyRequestAction
{
    /// <summary>
    /// How long a player is kept free for the answer to one request. After that, the next request replaces it, so that a
    /// player who never answers can still be asked.
    /// </summary>
    internal static readonly TimeSpan AnswerTimeLimit = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Handles the party request from the <paramref name="player"/> to <paramref name="toRequest"/>.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="toRequest">The player which receives the request.</param>
    public async ValueTask HandlePartyRequestAsync(Player player, Player toRequest)
    {
        if (Equals(player, toRequest))
        {
            return;
        }

        var isPartyMember = player.Party != null && !Equals(player.Party.PartyMaster, player);
        if (player.CurrentMiniGame?.Definition.AllowParty is false)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PartyNotPossibleDuringEvent)).ConfigureAwait(false);
            return;
        }

        if (await IsPartyDeniedAsync(player, toRequest).ConfigureAwait(false))
        {
            return;
        }

        if (PlugIns.Qol.QolPlugIn.AreRequestsBlocked(toRequest))
        {
            await player.ShowBlueMessageAsync(player.Culture.TwoLetterISOLanguageName == "vi"
                ? $"{toRequest.Name} đang tắt nhận lời mời (/requests off)."
                : $"{toRequest.Name} has disabled incoming requests (/requests off).").ConfigureAwait(false);
            return;
        }

        if (toRequest.PlayerState.CurrentState == PlayerState.PartyRequest
            && toRequest.LastPartyRequester is { } previousRequester
            && DateTime.UtcNow - toRequest.LastPartyRequestDetails.AskedAt >= AnswerTimeLimit)
        {
            await toRequest.TryEndPartyRequestAsync(previousRequester).ConfigureAwait(false);
        }

        if (toRequest.Party != null || toRequest.LastPartyRequester != null)
        {
            // A server-side bot is asked as well when it is a plain member of its (bot) party: a living
            // player takes precedence over the bot's own company, so it leaves that party and joins the
            // inviter (see BotPartyHandler). Everyone else keeps the original rule - only the master of a
            // party can answer an invitation.
            var isBot = toRequest.Account?.IsBot == true;
            if (toRequest.Party != null && (isBot || Equals(toRequest.Party.PartyMaster, toRequest)))
            {
                if (await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(toRequest, player).ConfigureAwait(false))
                {
                    return;
                }
            }

            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerIsAlreadyInParty), toRequest.Name).ConfigureAwait(false);
            return;
        }

        if (isPartyMember)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.YouAreNotPartyMaster)).ConfigureAwait(false);
            return;
        }

        if (toRequest is Offline.OfflinePlayer)
        {
            if (await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(toRequest, player).ConfigureAwait(false))
            {
                return;
            }

            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerIsAlreadyInParty), toRequest.Name).ConfigureAwait(false);
            return;
        }

        if (player.IsAlive && await toRequest.TryBeginPartyRequestAsync(player).ConfigureAwait(false))
        {
            await this.SendPartyRequestAsync(toRequest, player).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.RequestedPlayerForParty), toRequest.Name).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determines whether a <see cref="IPartyRequestingPlugIn"/> denies the party between the players.
    /// </summary>
    /// <param name="requester">The player which requested the party.</param>
    /// <param name="target">The requested player.</param>
    /// <returns><c>true</c>, if the party is denied; otherwise, <c>false</c>.</returns>
    internal static async ValueTask<bool> IsPartyDeniedAsync(Player requester, Player target)
    {
        if (requester.GameContext.PlugInManager.GetPlugInPoint<IPartyRequestingPlugIn>() is not { } plugInPoint)
        {
            return false;
        }

        var eventArgs = new CancelEventArgs();
        await plugInPoint.PartyRequestingAsync(requester, target, eventArgs).ConfigureAwait(false);
        return eventArgs.Cancel;
    }

    private async ValueTask SendPartyRequestAsync(Player toRequest, Player requester)
    {
        if (await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(toRequest, requester).ConfigureAwait(false))
        {
            return;
        }

        if (!ReferenceEquals(toRequest.LastPartyRequester, requester))
        {
            // The request ended in the meantime, e.g. by the death of the player.
            return;
        }

        await toRequest.InvokeViewPlugInAsync<IShowPartyRequestPlugIn>(p => p.ShowPartyRequestAsync(requester)).ConfigureAwait(false);
    }
}