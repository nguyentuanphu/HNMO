// <copyright file="IDuelSpectatorAddedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows that somebody watches a duel.</summary>
public interface IDuelSpectatorAddedPlugIn : IViewPlugIn
{
    /// <summary>Shows that somebody watches a duel.</summary>
    /// <param name="spectator">Who watches.</param>
    /// <returns>The task.</returns>
    ValueTask SpectatorAddedAsync(Player spectator);
}
