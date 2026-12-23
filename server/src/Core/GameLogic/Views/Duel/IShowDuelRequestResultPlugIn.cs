// <copyright file="IShowDuelRequestResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows what became of the question for a duel.</summary>
public interface IShowDuelRequestResultPlugIn : IViewPlugIn
{
    /// <summary>Shows what became of the question for a duel.</summary>
    /// <param name="result">The result.</param>
    /// <param name="opponent">The other player.</param>
    /// <returns>The task.</returns>
    ValueTask ShowDuelRequestResultAsync(DuelStartResult result, Player opponent);
}
