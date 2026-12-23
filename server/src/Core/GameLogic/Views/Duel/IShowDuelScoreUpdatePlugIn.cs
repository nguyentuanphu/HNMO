// <copyright file="IShowDuelScoreUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows the score of a duel.</summary>
public interface IShowDuelScoreUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows the score of a duel.</summary>
    /// <param name="duelRoom">The room.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateScoreAsync(DuelRoom duelRoom);
}
