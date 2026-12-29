// <copyright file="GuildWarAnswerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlugIns;

/// <summary>Handles the answers of guild masters who were asked for a war.</summary>
public class GuildWarAnswerAction
{
    /// <summary>Handles the answer.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="isWarAccepted">Whether there shall be a war.</param>
    /// <returns>The task.</returns>
    public async ValueTask ProcessAnswerAsync(Player player, bool isWarAccepted)
    {
        if (player.GuildWarContext is { Match: var match })
        {
            if (isWarAccepted)
            {
                if (!HostFeatureSwitches.IsEnabled(player.GameContext, s => match.WarType == GuildWarType.Soccer ? s.GuildSoccer : s.GuildWar))
                {
                    player.ShowMessage(() => match.WarType == GuildWarType.Soccer
                        ? player.GetText("Battle Soccer is disabled by the server plan.", "Bóng đá Guild đang tắt theo gói máy chủ.")
                        : player.GetText("Guild War is disabled by the server plan.", "Chiến tranh Guild đang tắt theo gói máy chủ."));
                    match.Refuse(player);
                    return;
                }

                var field = match.WarType == GuildWarType.Soccer ? await SoccerBattle.FindFieldAsync(player.GameContext).ConfigureAwait(false) : null;
                match.Accept(player, field);
            }
            else
            {
                match.Refuse(player);
            }
        }
    }
}
