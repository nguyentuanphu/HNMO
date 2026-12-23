// <copyright file="IChaosCastleStateViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows how far a game in the Chaos Castle is.</summary>
public interface IChaosCastleStateViewPlugin : IViewPlugIn
{
    /// <summary>Shows how far the game is.</summary>
    /// <param name="status">How far it is.</param>
    /// <param name="remainingTime">The time which is left.</param>
    /// <param name="maxMonster">The number of monsters to kill.</param>
    /// <param name="curMonster">The number of monsters now.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStateAsync(ChaosCastleStatus status, TimeSpan remainingTime, int maxMonster, int curMonster);
}
