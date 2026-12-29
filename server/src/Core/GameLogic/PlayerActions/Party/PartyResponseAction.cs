// <copyright file="PartyResponseAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Party;

using HNMO.GameLogic.PlugIns;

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
        // The state comes first. Otherwise the one who asks could be noted after the answer, and would stay noted.
        if (!await player.PlayerState.TryAdvanceFromAsync([PlayerState.PartyRequest], PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            return;
        }

        var requester = player.LastPartyRequester;
        var requestedAt = player.LastPartyRequestUtc;
        player.LastPartyRequester = null;
        player.LastPartyRequestUtc = null;
        if (!accepted || requester is null || requester.IsInDuel || player.IsInDuel
            || (requestedAt is { } at && player.GameContext.Clock.UtcNow - at >= PartyRequestAction.RequestTimeout)
            || requester.PlayerState.CurrentState == PlayerState.Disconnected
            || requester.PlayerState.CurrentState == PlayerState.Finished
            || player.Party is not null || player.CurrentMiniGame is { Definition.AllowParty: false } || requester.CurrentMiniGame is { Definition.AllowParty: false })
        {
            return;
        }

        // Both can have gone somewhere else, or changed, since the question.
        if (player.GameContext.PlugInManager.GetPlugInPoint<IPartyRequestingPlugIn>() is { } plugIn)
        {
            var args = new PartyRequestingArgs(requester, player);
            await plugIn.PartyRequestingAsync(args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return;
            }
        }

        Join(requester, player);
    }

    /// <summary>Takes a player into the party of another one, which begins with it if there is none.</summary>
    /// <param name="requester">The one who asked.</param>
    /// <param name="player">The one who comes in.</param>
    /// <returns><c>false</c> if the party is full, or if the one who asked has joined somebody else.</returns>
    internal static bool Join(Player requester, Player player)
        => requester.Party is not { } party
            ? player.GameContext.PartyManager.CreateParty(requester, player) is not null
            : party.PartyMaster == requester && party.Add(player);
}
