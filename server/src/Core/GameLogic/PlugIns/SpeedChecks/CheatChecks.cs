// <copyright file="CheatChecks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

using Microsoft.Extensions.Logging;

/// <summary>Asks <see cref="ISpeedHackCheatCheckPlugIn"/>.</summary>
internal static class CheatChecks
{
    /// <summary>Asks the plug-ins about something what a player wants to do.</summary>
    /// <param name="player">The player.</param>
    /// <param name="check">Asks them.</param>
    /// <param name="tolerated">What isn't refused.</param>
    /// <returns><c>false</c> if it's refused.</returns>
    public static async ValueTask<bool> IsAllowedAsync(Player player, Func<ISpeedHackCheatCheckPlugIn, SpeedHackCheckEventArgs, ValueTask> check, SpeedHackViolationSeverity tolerated)
    {
        if (player.GameContext.PlugInManager.GetPlugInPoint<ISpeedHackCheatCheckPlugIn>() is not { } plugIn)
        {
            return true;
        }

        var args = new SpeedHackCheckEventArgs();
        await check(plugIn, args).ConfigureAwait(false);
        if (args.Severity != SpeedHackViolationSeverity.None)
        {
            player.Logger.LogInformation("A check has noticed that the player is too fast: {Severity}.", args.Severity);
        }

        return args.Severity <= tolerated;
    }
}
