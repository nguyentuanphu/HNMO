// <copyright file="PingAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.PlugIns;

/// <summary>Handles the regular report of a client.</summary>
public class PingAction
{
    /// <summary>Notes that the client is there, and lets a plug-in check its report.</summary>
    /// <param name="player">The player.</param>
    /// <param name="tickCount">The time of the client in milliseconds.</param>
    /// <param name="attackSpeed">The attack speed which the client uses.</param>
    /// <returns>The task.</returns>
    public async ValueTask PingAsync(Player player, uint tickCount, ushort attackSpeed)
    {
        player.ReportAlive();
        if (player.GameContext.PlugInManager.GetPlugInPoint<IPingCheckPlugIn>() is { } plugIn)
        {
            await plugIn.PingCheatCheckAsync(player, tickCount, attackSpeed).ConfigureAwait(false);
        }
    }
}
