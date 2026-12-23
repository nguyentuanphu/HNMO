// <copyright file="IMiniGameScoreTableViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows the ranking of a game, for example in the Devil Square.</summary>
public interface IMiniGameScoreTableViewPlugin : IViewPlugIn
{
    /// <summary>Shows the ranking.</summary>
    /// <param name="playerRank">The rank of the player who sees it.</param>
    /// <param name="scores">The players with their scores and rewards, the best one first.</param>
    /// <returns>The task.</returns>
    ValueTask ShowScoreTableAsync(byte playerRank, IReadOnlyCollection<(string Player, int Score, int BonusExp, int BonusMoney)> scores);
}
