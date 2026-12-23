// <copyright file="IShowMiniGameOpeningStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Shows when a mini game opens.</summary>
public interface IShowMiniGameOpeningStatePlugIn : IViewPlugIn
{
    /// <summary>Shows when a mini game opens.</summary>
    /// <param name="miniGameType">The type of the mini game.</param>
    /// <param name="timeUntilOpening">The time until then; zero if it's open, <c>null</c> if it isn't known.</param>
    /// <param name="playerCount">The number of players who are already in.</param>
    /// <returns>The task.</returns>
    ValueTask ShowOpeningStateAsync(MiniGameType miniGameType, TimeSpan? timeUntilOpening, int playerCount);
}
