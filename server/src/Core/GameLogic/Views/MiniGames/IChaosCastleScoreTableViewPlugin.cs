// <copyright file="IChaosCastleScoreTableViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows the result of a game in the Chaos Castle.</summary>
public interface IChaosCastleScoreTableViewPlugin : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="success">Whether the player has won.</param>
    /// <param name="playerName">The name of the player.</param>
    /// <param name="monsterKillCount">The number of killed monsters.</param>
    /// <param name="playerKillCount">The number of killed players.</param>
    /// <param name="bonusExp">The experience as a reward.</param>
    /// <returns>The task.</returns>
    ValueTask ShowScoreTableAsync(bool success, string playerName, int monsterKillCount, int playerKillCount, int bonusExp);
}
