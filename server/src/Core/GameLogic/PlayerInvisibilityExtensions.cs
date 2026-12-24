// <copyright file="PlayerInvisibilityExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Hides players who command the game.</summary>
public static class PlayerInvisibilityExtensions
{
    /// <summary>Hides a player from the others until it's shown again or leaves the world.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the player itself still sees its character, and doesn't get an effect.</remarks>
    public static ValueTask HideAsync(this Player player) => player.SetHiddenAsync(Player.Disguise.Hidden, true);

    /// <summary>Shows a hidden player to the others.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static ValueTask ShowAgainAsync(this Player player) => player.SetHiddenAsync(Player.Disguise.Hidden, false);
}
