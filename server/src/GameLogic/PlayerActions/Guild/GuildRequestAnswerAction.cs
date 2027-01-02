// <copyright file="GuildRequestAnswerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>
/// Action for a guild master player to answer the guild membership request.
/// </summary>
public class GuildRequestAnswerAction
{
    /// <summary>
    /// Answers the request.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="requesterId">The id of the player whose request is answered.</param>
    /// <param name="accept">If set to <c>true</c>, the membership has been accepted. Otherwise, not.</param>
    public async ValueTask AnswerRequestAsync(Player player, ushort requesterId, bool accept)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var guildServer = (player.GameContext as IGameServerContext)?.GuildServer;
        if (guildServer is null)
        {
            return;
        }

        if (player.LastGuildRequester is not null && player.LastGuildRequestDetails.RequesterId != requesterId)
        {
            // A late answer to a request which was replaced in the meantime. It must not count for the current one.
            return;
        }

        // The request is answered in any case. If it was kept, the guild master would stay busy for all further requests.
        var lastGuildRequester = player.LastGuildRequester;
        player.LastGuildRequester = null;
        if (lastGuildRequester?.SelectedCharacter is null || Bots.BotFairnessRules.IsBot(lastGuildRequester))
        {
            return;
        }

        if (lastGuildRequester.GuildStatus is not null)
        {
            await lastGuildRequester.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.AlreadyHaveGuild)).ConfigureAwait(false);
            return;
        }

        if (player.GuildStatus?.Position != GuildPosition.GuildMaster)
        {
            player.Logger.LogWarning("Suspicious request for player with name: {0} (player is not a guild master), could be hack attempt.", player.Name);
            await lastGuildRequester.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.NotTheGuildMaster)).ConfigureAwait(false);
            return;
        }

        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || lastGuildRequester.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            await lastGuildRequester.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.GuildMasterOrRequesterIsBusy)).ConfigureAwait(false);
            return;
        }

        if (accept
            && await GuildRequestAction.IsGuildJoinDeniedAsync(lastGuildRequester, player).ConfigureAwait(false))
        {
            // Checked again, because the players could have changed in the meantime, e.g. their gens.
            return;
        }

        if (accept)
        {
            await guildServer.CreateGuildMemberAsync(player.GuildStatus.GuildId, lastGuildRequester.SelectedCharacter.Id, lastGuildRequester.SelectedCharacter.Name, GuildPosition.NormalMember, ((IGameServerContext)player.GameContext).Id).ConfigureAwait(false);
            if (lastGuildRequester.GuildStatus?.GuildId != player.GuildStatus.GuildId)
            {
                var refusal = lastGuildRequester.GuildStatus is not null
                    ? GuildRequestAnswerResult.AlreadyHaveGuild
                    : GuildRequestAnswerResult.GuildMasterOrRequesterIsBusy;
                await lastGuildRequester.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(refusal)).ConfigureAwait(false);
                return;
            }
        }

        await lastGuildRequester.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(accept ? GuildRequestAnswerResult.Accepted : GuildRequestAnswerResult.Refused)).ConfigureAwait(false);
    }
}