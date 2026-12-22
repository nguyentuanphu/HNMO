// <copyright file="HubStatisticsAnswer.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The hub's answer to a statistics report.</summary>
/// <param name="Ok">Whether the hub took the report.</param>
/// <param name="StatusCode">The HTTP status; 0 without an answer.</param>
/// <param name="Accepted">The days the hub keeps; only these aren't sent again.</param>
/// <param name="NextUtc">When the hub wants the next report, if it said so.</param>
/// <param name="StatsHours">The hours between two reports, if it said so.</param>
public sealed record HubStatisticsAnswer(bool Ok, int StatusCode, IReadOnlyList<DateOnly> Accepted, DateTime? NextUtc, int? StatsHours);
