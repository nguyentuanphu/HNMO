// <copyright file="IBloodCastleScoreTableViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows the result of a game in the Blood Castle.</summary>
public interface IBloodCastleScoreTableViewPlugin : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="success">Whether the player has won.</param>
    /// <param name="playerName">The name of the player.</param>
    /// <param name="totalScore">The score.</param>
    /// <param name="bonusExp">The experience as a reward.</param>
    /// <param name="bonusMoney">The money as a reward.</param>
    /// <returns>The task.</returns>
    ValueTask ShowScoreTableAsync(bool success, string playerName, int totalScore, int bonusExp, int bonusMoney);
}
