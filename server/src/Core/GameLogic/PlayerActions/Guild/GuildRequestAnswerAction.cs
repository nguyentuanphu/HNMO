// <copyright file="GuildRequestAnswerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Handles the answers of guild masters to those who want to join.</summary>
public class GuildRequestAnswerAction
{
    /// <summary>Handles the answer.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="accept">Whether the other player may join.</param>
    /// <returns>The task.</returns>
    /// <remarks>Missing: the largest number of members. It isn't said whether and how it's checked.</remarks>
    public async ValueTask AnswerRequestAsync(Player player, bool accept)
    {
        // The state comes first. Otherwise the one who asks could be noted after the answer, and would stay noted.
        if (!await player.PlayerState.TryAdvanceFromAsync([PlayerState.GuildRequest], PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            return;
        }

        var requester = player.LastGuildRequester;
        player.LastGuildRequester = null;
        if (requester?.SelectedCharacter is not { } character)
        {
            return;
        }

        var result = !accept ? GuildRequestAnswerResult.Refused
            : !player.IsGuildMaster ? GuildRequestAnswerResult.NotTheGuildMaster
            : requester.GuildStatus is not null ? GuildRequestAnswerResult.AlreadyHaveGuild
            : GuildRequestAnswerResult.Accepted;
        if (result == GuildRequestAnswerResult.Accepted)
        {
            if (player.GuildStatus is not { GuildId: var guildId } || player.GameContext is not IGameServerContext { GuildServer: { } guilds } server)
            {
                return;
            }

            if (!await guilds.CreateGuildMemberAsync(guildId, character.Id, character.Name, GuildPosition.NormalMember, server.Id).ConfigureAwait(false))
            {
                result = requester.GuildStatus is not null
                    ? GuildRequestAnswerResult.AlreadyHaveGuild
                    : GuildRequestAnswerResult.Refused;
            }
        }

        requester.Show<IGuildJoinResponsePlugIn>(x => x.ShowGuildJoinResponseAsync(result));
    }
}
