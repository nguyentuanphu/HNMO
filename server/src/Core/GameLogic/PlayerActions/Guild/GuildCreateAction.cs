// <copyright file="GuildCreateAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Guild;

/// <summary>Founds guilds.</summary>
public class GuildCreateAction
{
    /// <summary>Founds a guild.</summary>
    /// <param name="creator">The player, who becomes its master.</param>
    /// <param name="guildName">The name of the guild.</param>
    /// <param name="guildEmblem">The emblem.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: a player whose level is too low also gets the result which the client waits for.</remarks>
    public async ValueTask CreateGuildAsync(Player creator, string guildName, byte[] guildEmblem)
    {
        if (!GuildMasterAnswerAction.CanCreateGuild(creator) || creator is not { SelectedCharacter: { } character, Attributes: { } attributes })
        {
            return;
        }

        var context = creator.GameContext;
        var minimum = GuildLimitsPlugIn.GetMinimumCreateLevel(context);
        var isLevelTooLow = attributes[Stats.Level] < minimum;
        if (creator.GuildStatus is null && isLevelTooLow)
        {
            creator.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.GuildCreationNeedsLevel, minimum));
        }

        if (creator.GuildStatus is not null)
        {
            Show(creator, GuildCreateErrorDetail.AlreadyInGuild);
            return;
        }

        if (isLevelTooLow
            || string.IsNullOrWhiteSpace(guildName)
            || !await context.GuildRules.IsNameAllowedAsync(guildName).ConfigureAwait(false))
        {
            Show(creator, GuildCreateErrorDetail.GuildAlreadyExist);
            return;
        }

        if (context.PlugInManager.GetPlugInPoint<IGuildCreatingPlugIn>() is { } plugIn)
        {
            var args = new GuildCreatingArgs(creator, guildName);
            await plugIn.GuildCreatingAsync(args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return;
            }
        }

        if (context is not IGameServerContext { GuildServer: { } guilds } server)
        {
            return;
        }

        // The guild server tells the player its position.
        var isCreated = !await guilds.GuildExistsAsync(guildName).ConfigureAwait(false)
            && await guilds.CreateGuildAsync(guildName, character.Name, character.Id, guildEmblem, server.Id).ConfigureAwait(false);
        var error = isCreated
            ? GuildCreateErrorDetail.None
            : creator.GuildStatus is not null
                ? GuildCreateErrorDetail.AlreadyInGuild
                : GuildCreateErrorDetail.GuildAlreadyExist;
        Show(creator, error);
    }

    private static void Show(Player player, GuildCreateErrorDetail result)
        => player.Show<IShowGuildCreateResultPlugIn>(x => x.ShowGuildCreateResultAsync(result));
}
