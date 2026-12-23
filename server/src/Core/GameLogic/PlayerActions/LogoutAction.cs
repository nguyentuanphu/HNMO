// <copyright file="LogoutAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Views.Login;
using Microsoft.Extensions.Logging;

/// <summary>Lets a player leave the game, or go back to its characters or to the servers.</summary>
public class LogoutAction
{
    /// <summary>Takes the character out of the world, saves it and answers the client.</summary>
    /// <param name="player">The player.</param>
    /// <param name="logoutType">What the player wants to do next.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: if the character can't be saved, the connection ends, because its data isn't certain any more.</remarks>
    public async ValueTask LogoutAsync(Player player, LogoutType logoutType)
    {
        try
        {
            await player.RemoveFromGameAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever happened, the client mustn't stay with half a logout.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "A player couldn't log out.");
            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            return;
        }

        if (logoutType == LogoutType.BackToCharacterSelection)
        {
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        }

        await player.InvokeViewPlugInAsync<ILogoutPlugIn>(x => x.LogoutAsync(logoutType)).ConfigureAwait(false);
        if (logoutType == LogoutType.CloseGame)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }
}
