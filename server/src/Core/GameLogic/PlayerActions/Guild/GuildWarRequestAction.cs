// <copyright file="GuildWarRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Asks other guilds for a war.</summary>
public class GuildWarRequestAction
{
    /// <summary>Asks for a war in which kills count.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="targetGuildName">The name of the other guild.</param>
    /// <returns>The task.</returns>
    public ValueTask RequestWarAsync(Player player, string targetGuildName) => RequestAsync(player, targetGuildName, GuildWarType.Normal);

    /// <summary>Asks for a soccer match.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="targetGuildName">The name of the other guild.</param>
    /// <returns>The task.</returns>
    public ValueTask RequestBattleSoccerAsync(Player player, string targetGuildName) => RequestAsync(player, targetGuildName, GuildWarType.Soccer);

    private static async ValueTask RequestAsync(Player player, string targetGuildName, GuildWarType warType)
    {
        if (!HostFeatureSwitches.IsEnabled(player.GameContext, s => warType == GuildWarType.Soccer ? s.GuildSoccer : s.GuildWar))
        {
            player.ShowMessage(() => warType == GuildWarType.Soccer
                ? player.GetText("Battle Soccer is disabled by the server plan.", "Bóng đá Guild đang tắt theo gói máy chủ.")
                : player.GetText("Guild War is disabled by the server plan.", "Chiến tranh Guild đang tắt theo gói máy chủ."));
            player.Show<IShowShowGuildWarRequestResultPlugIn>(x => x.ShowResultAsync(GuildWarRequestResult.Failed));
            return;
        }

        if (player.GameContext is IGameServerContext { GuildServer: { } guilds } server)
        {
            if (await TryRequestAsync(player, server, guilds, targetGuildName, warType).ConfigureAwait(false) is { } failure)
            {
                player.Show<IShowShowGuildWarRequestResultPlugIn>(x => x.ShowResultAsync(failure));
            }
        }
    }

    /// <remarks>Unconfirmed: the order of the checks, and that nobody can ask the own guild.</remarks>
    private static async ValueTask<GuildWarRequestResult?> TryRequestAsync(Player player, IGameServerContext server, IGuildServer guilds, string targetGuildName, GuildWarType warType)
    {
        if (player.GuildStatus is not { GuildId: var guildId })
        {
            return GuildWarRequestResult.NotInGuild;
        }

        if (!player.IsGuildMaster)
        {
            return GuildWarRequestResult.NotTheGuildMaster;
        }

        if (player.IsInGuildWar)
        {
            return GuildWarRequestResult.AlreadyInWar;
        }

        var targetId = await guilds.GetGuildIdByNameAsync(targetGuildName).ConfigureAwait(false);
        if (targetId == 0 || (await guilds.GetGuildAsync(targetId).ConfigureAwait(false))?.Name is not { } targetName)
        {
            return GuildWarRequestResult.GuildNotFound;
        }

        if (targetId == guildId || (await guilds.GetGuildAsync(guildId).ConfigureAwait(false))?.Name is not { } ownName)
        {
            return GuildWarRequestResult.Failed;
        }

        // It has to be on the same server.
        var players = await server.GetPlayersAsync().ConfigureAwait(false);
        if (players.FirstOrDefault(x => x.IsGuildMaster && x.GuildStatus?.GuildId == targetId) is not { } master)
        {
            return GuildWarRequestResult.GuildMasterOffline;
        }

        return GuildWarMatch.TryRequest(warType, guilds, (master, targetId, targetName), (player, guildId, ownName))
            ? null
            : GuildWarRequestResult.AlreadyInWar;
    }
}
