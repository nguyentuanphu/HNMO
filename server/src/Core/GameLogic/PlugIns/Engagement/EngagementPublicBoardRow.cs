// <copyright file="EngagementPublicBoardRow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Public leaderboard row exposing strictly rank, hashed account, display name, and score.</summary>
/// <param name="Rank">1-based rank position.</param>
/// <param name="AccountHash">Hashed account identifier.</param>
/// <param name="DisplayName">Public display name.</param>
/// <param name="Score">Score value.</param>
public sealed record EngagementPublicBoardRow(int Rank, string AccountHash, string DisplayName, long Score);
