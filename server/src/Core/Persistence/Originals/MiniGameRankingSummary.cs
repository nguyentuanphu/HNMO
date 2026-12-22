// <copyright file="MiniGameRankingSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The results of a character in events.</summary>
/// <param name="CharacterName">The name of the character.</param>
/// <param name="TotalScore">The sum of the scores.</param>
/// <param name="BestScore">The highest score.</param>
/// <param name="Runs">The number of events.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record MiniGameRankingSummary(string CharacterName, long TotalScore, int BestScore, int Runs);
