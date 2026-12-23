// <copyright file="IDuelSpectatorRemovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows that somebody doesn't watch a duel any more.</summary>
public interface IDuelSpectatorRemovedPlugIn : IViewPlugIn
{
    /// <summary>Shows that somebody doesn't watch a duel any more.</summary>
    /// <param name="spectator">Who has gone.</param>
    /// <returns>The task.</returns>
    ValueTask SpectatorRemovedAsync(Player spectator);
}
