// <copyright file="PublicLeaderboardResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Read-only public leaderboard HTTP response exposing strictly non-PII ranking rows and snapshot metadata.</summary>
/// <param name="Realm">Canonical realm/season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="Category">Ranking category name.</param>
/// <param name="WeekKey">ISO-8601 week key (<c>yyyy-Www</c>).</param>
/// <param name="IsSnapshot"><c>true</c> when served from an immutable sealed snapshot.</param>
/// <param name="Skipped"><c>true</c> when the snapshot was skipped or leaderboards are unavailable.</param>
/// <param name="IntegrityHash">Canonical SHA-256 digest over sealed snapshot winners, or <c>null</c> for live rows.</param>
/// <param name="Rows">Redacted public leaderboard rows (rank, hashed account ID, display name, and score only).</param>
public sealed record PublicLeaderboardResponse(
    string Realm,
    string Category,
    string WeekKey,
    bool IsSnapshot,
    bool Skipped,
    string? IntegrityHash,
    IReadOnlyList<EngagementPublicBoardRow> Rows);
