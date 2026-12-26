// <copyright file="GuildRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using System.ComponentModel;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>
/// Action to request guild membership from a guild master player.
/// </summary>
public class GuildRequestAction
{
    /// <summary>
    /// How long a guild master is kept free for the answer to one request. After that, the next request replaces it, so
    /// that a master who never answers can still be asked.
    /// </summary>
    internal static readonly TimeSpan AnswerTimeLimit = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Requests the guild from the guild master player with the specified id.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="guildMasterId">The guild master identifier.</param>
    public async ValueTask RequestGuildAsync(Player player, ushort guildMasterId)
    {
        if (Bots.BotFairnessRules.IsBot(player))
        {
            return;
        }

        if (player.Level < 6)
        {
            await player.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.MinimumLevel6)).ConfigureAwait(false);
            return;
        }

        if (player.GuildStatus is not null)
        {
            await player.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.AlreadyHaveGuild)).ConfigureAwait(false);
            return;
        }

        var guildMaster = player.CurrentMap?.GetObject(guildMasterId) as Player;

        if (guildMaster?.GuildStatus?.Position != GuildPosition.GuildMaster)
        {
            await player.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.NotTheGuildMaster)).ConfigureAwait(false);
            return; // targeted player not in a guild or not the guild master
        }

        if (Bots.BotFairnessRules.IsBot(guildMaster))
        {
            await player.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.Refused)).ConfigureAwait(false);
            _ = Bots.BotReplies.DeclineAsync(player, guildMaster, Bots.BotReplies.Topic.Guild);
            return;
        }

        if (await IsGuildJoinDeniedAsync(player, guildMaster).ConfigureAwait(false))
        {
            return;
        }

        var isGuildMasterBusy = guildMaster.LastGuildRequester is not null
            && DateTime.UtcNow - guildMaster.LastGuildRequestDetails.AskedAt < AnswerTimeLimit;
        if (isGuildMasterBusy || player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            await player.InvokeViewPlugInAsync<IGuildJoinResponsePlugIn>(p => p.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.GuildMasterOrRequesterIsBusy)).ConfigureAwait(false);
            return;
        }

        guildMaster.LastGuildRequester = player;
        guildMaster.LastGuildRequestDetails = (DateTime.UtcNow, player.Id);
        await guildMaster.InvokeViewPlugInAsync<IShowGuildJoinRequestPlugIn>(p => p.ShowGuildJoinRequestAsync(player)).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether a <see cref="IGuildJoinRequestingPlugIn"/> denies the request to join the guild.
    /// </summary>
    /// <param name="requester">The player which requests to join the guild.</param>
    /// <param name="guildMaster">The guild master.</param>
    /// <returns><c>true</c>, if the request is denied; otherwise, <c>false</c>.</returns>
    internal static async ValueTask<bool> IsGuildJoinDeniedAsync(Player requester, Player guildMaster)
    {
        if (requester.GameContext.PlugInManager.GetPlugInPoint<IGuildJoinRequestingPlugIn>() is not { } plugInPoint)
        {
            return false;
        }

        var eventArgs = new CancelEventArgs();
        await plugInPoint.GuildJoinRequestingAsync(requester, guildMaster, eventArgs).ConfigureAwait(false);
        return eventArgs.Cancel;
    }
}