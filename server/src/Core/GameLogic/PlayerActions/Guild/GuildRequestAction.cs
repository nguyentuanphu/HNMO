// <copyright file="GuildRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Guild;

/// <summary>Asks guild masters for joining their guilds.</summary>
public class GuildRequestAction
{
    private const int MinimumLevel = 6;

    /// <summary>Asks a guild master whether the player may join.</summary>
    /// <param name="player">The player.</param>
    /// <param name="guildMasterId">The object number of the guild master.</param>
    /// <returns>The task.</returns>
    public async ValueTask RequestGuildAsync(Player player, ushort guildMasterId)
    {
        if (player.Attributes is not { } attributes)
        {
            return;
        }

        if (attributes[Stats.Level] < MinimumLevel)
        {
            Show(player, GuildRequestAnswerResult.MinimumLevel6);
            return;
        }

        if (player.GuildStatus is not null)
        {
            Show(player, GuildRequestAnswerResult.AlreadyHaveGuild);
            return;
        }

        if (player.CurrentMap?.GetObject(guildMasterId) is not Player { IsGuildMaster: true } master)
        {
            Show(player, GuildRequestAnswerResult.NotTheGuildMaster);
            return;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IGuildJoinRequestingPlugIn>() is { } plugIn)
        {
            var args = new GuildJoinRequestingArgs(player, master);
            await plugIn.GuildJoinRequestingAsync(args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return;
            }
        }

        if (!player.IsAlive
            || player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || !await master.PlayerState.TryAdvanceToAsync(PlayerState.GuildRequest).ConfigureAwait(false))
        {
            Show(player, GuildRequestAnswerResult.GuildMasterOrRequesterIsBusy);
            return;
        }

        // Nobody else gets here meanwhile, because of the state.
        master.LastGuildRequester = player;
        if (master.PlayerState.CurrentState != PlayerState.GuildRequest)
        {
            // The guild master has died or left at the same moment.
            master.LastGuildRequester = null;
            Show(player, GuildRequestAnswerResult.GuildMasterOrRequesterIsBusy);
            return;
        }

        master.Show<IShowGuildJoinRequestPlugIn>(x => x.ShowGuildJoinRequestAsync(player));
    }

    private static void Show(Player player, GuildRequestAnswerResult result)
        => player.Show<IGuildJoinResponsePlugIn>(x => x.ShowGuildJoinResponseAsync(result));
}
