// <copyright file="MiniGameScore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>The result of one player in a mini game.</summary>
/// <param name="Player">The player.</param>
/// <param name="Rank">The rank, beginning with 1.</param>
/// <param name="Score">The score with everything which the rewards add to it.</param>
/// <param name="ShownExperience">The experience which the table shows. As before, it's not always what the player has got.</param>
/// <param name="Money">The money which the player has got.</param>
public sealed record MiniGameScore(Player Player, int Rank, int Score, int ShownExperience, int Money);
