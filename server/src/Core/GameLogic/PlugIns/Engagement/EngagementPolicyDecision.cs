// <copyright file="EngagementPolicyDecision.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Independently switchable engagement subsystems.</summary>
public enum EngagementSubsystem
{
    /// <summary>Daily quests and the free-only milestone pass.</summary>
    DailyQuestsPass = 0,

    /// <summary>Automated weekly rankings and payouts.</summary>
    WeeklyRankings = 1,
}

/// <summary>Result of evaluating the signed engagement policy gate.</summary>
/// <param name="Allowed"><c>true</c> when recording and claiming are allowed; otherwise fail-closed.</param>
/// <param name="ReasonCode">Stable machine-readable reason code.</param>
/// <param name="MessageEn">English user-facing notice.</param>
/// <param name="MessageVi">Vietnamese user-facing notice.</param>
public sealed record EngagementPolicyDecision(bool Allowed, string ReasonCode, string MessageEn, string MessageVi)
{
    /// <summary>Gets a standard allowed decision.</summary>
    public static EngagementPolicyDecision Allow { get; } = new(true, "ok", string.Empty, string.Empty);

    /// <summary>Creates a fail-closed denied decision.</summary>
    /// <param name="reasonCode">Stable reason code.</param>
    /// <param name="messageEn">English notice.</param>
    /// <param name="messageVi">Vietnamese notice.</param>
    /// <returns>The denied decision.</returns>
    public static EngagementPolicyDecision Deny(string reasonCode, string messageEn, string messageVi)
        => new(false, reasonCode, messageEn, messageVi);
}
