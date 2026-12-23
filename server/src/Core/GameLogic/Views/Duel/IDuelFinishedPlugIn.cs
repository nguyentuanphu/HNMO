// <copyright file="IDuelFinishedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows who has won a duel.</summary>
public interface IDuelFinishedPlugIn : IViewPlugIn
{
    /// <summary>Shows who has won a duel.</summary>
    /// <param name="winner">The winner.</param>
    /// <param name="loser">The loser.</param>
    /// <returns>The task.</returns>
    ValueTask DuelFinishedAsync(Player winner, Player loser);
}
