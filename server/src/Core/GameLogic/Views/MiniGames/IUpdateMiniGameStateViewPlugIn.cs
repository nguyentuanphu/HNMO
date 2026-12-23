// <copyright file="IUpdateMiniGameStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;

/// <summary>Shows that the state of a game changes.</summary>
public interface IUpdateMiniGameStateViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="type">The type of the game.</param>
    /// <param name="state">The new state.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStateAsync(MiniGameType type, MiniGameState state);
}
