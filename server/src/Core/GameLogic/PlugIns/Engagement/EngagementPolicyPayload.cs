// <copyright file="EngagementPolicyPayload.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Signed engagement policy document payload controlling opt-in and kill-switches.</summary>
/// <param name="HostId">Target host identifier permitted to run this policy.</param>
/// <param name="AllowedRealms">Realm keys authorized by this policy.</param>
/// <param name="EngagementOptIn">Parent opt-in flag for the engagement suite.</param>
/// <param name="DailyQuestsOptIn">Subsystem opt-in flag for daily quests and free-only pass.</param>
/// <param name="WeeklyRankingsOptIn">Subsystem opt-in flag for weekly rankings.</param>
/// <param name="ParentKillSwitch">Global kill-switch immediately disabling both subsystems.</param>
/// <param name="DailyQuestsKillSwitch">Kill-switch disabling daily quests and pass claims.</param>
/// <param name="WeeklyRankingsKillSwitch">Kill-switch disabling weekly rankings and payouts.</param>
/// <param name="CommercialGateEnabled">Must remain <c>false</c>; commercial/paid gates are rejected.</param>
/// <param name="ExpiresAtUtc">UTC expiration timestamp of the policy.</param>
/// <param name="Nonce">Unique policy nonce.</param>
public sealed record EngagementPolicyPayload(
    string? HostId,
    string[]? AllowedRealms,
    bool EngagementOptIn,
    bool DailyQuestsOptIn,
    bool WeeklyRankingsOptIn,
    bool ParentKillSwitch,
    bool DailyQuestsKillSwitch,
    bool WeeklyRankingsKillSwitch,
    bool CommercialGateEnabled,
    DateTimeOffset ExpiresAtUtc,
    string? Nonce);
