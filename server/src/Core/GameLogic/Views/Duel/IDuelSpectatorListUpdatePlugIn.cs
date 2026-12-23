// <copyright file="IDuelSpectatorListUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows who watches a duel.</summary>
public interface IDuelSpectatorListUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows who watches a duel.</summary>
    /// <param name="spectators">All who watch.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateSpectatorListAsync(IList<Player> spectators);
}
