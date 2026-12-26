// <copyright file="HubStatisticsAnswer.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The hub's answer to a statistics report.</summary>
/// <param name="Sent">Whether a report went out; without a proof of this computer none does.</param>
/// <param name="Ok">Whether the hub took it.</param>
/// <param name="StatusCode">The HTTP status; 0 without an answer.</param>
public sealed record HubStatisticsAnswer(bool Sent, bool Ok, int StatusCode);
