// <copyright file="GuildWarAnswerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

/// <summary>Handles the answers of guild masters who were asked for a war.</summary>
public class GuildWarAnswerAction
{
    /// <summary>Handles the answer.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="isWarAccepted">Whether there shall be a war.</param>
    /// <returns>The task.</returns>
    public ValueTask ProcessAnswerAsync(Player player, bool isWarAccepted)
    {
        if (player.GuildWarContext is { Match: var match })
        {
            if (isWarAccepted)
            {
                match.Accept(player);
            }
            else
            {
                match.Refuse(player);
            }
        }

        return default;
    }
}
