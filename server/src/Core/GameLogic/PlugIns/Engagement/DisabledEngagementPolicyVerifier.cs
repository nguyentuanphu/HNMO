// <copyright file="DisabledEngagementPolicyVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using HNMO.DataModel.Configuration;

/// <summary>Fail-closed default policy verifier denying engagement until a signed policy is installed.</summary>
public sealed class DisabledEngagementPolicyVerifier : IEngagementPolicyVerifier
{
    private DisabledEngagementPolicyVerifier()
    {
    }

    /// <summary>Gets the shared fail-closed instance.</summary>
    public static DisabledEngagementPolicyVerifier Instance { get; } = new();

    /// <inheritdoc />
    public EngagementPolicyDecision Verify(RealmKind realm, EngagementSubsystem subsystem, DateTime utcNow)
        => EngagementPolicyDecision.Deny(
            "policy_missing",
            "Engagement feature is currently disabled (no signed policy).",
            "Tính năng nhiệm vụ và bảng xếp hạng hiện đang tắt (chưa có chính sách được ký).");
}
