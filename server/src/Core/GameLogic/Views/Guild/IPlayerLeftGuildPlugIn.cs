// <copyright file="IPlayerLeftGuildPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows that a player isn't in a guild any more.
/// </summary>
public interface IPlayerLeftGuildPlugIn : IViewPlugIn
{
    /// <summary>Shows it.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerLeftGuildAsync(Player player);
}
