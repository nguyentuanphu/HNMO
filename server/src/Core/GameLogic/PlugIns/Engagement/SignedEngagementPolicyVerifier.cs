// <copyright file="SignedEngagementPolicyVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Seasons;

/// <summary>Verifies a detached-signed <see cref="EngagementPolicyPayload"/> fail-closed.</summary>
public sealed class SignedEngagementPolicyVerifier : IEngagementPolicyVerifier
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>, bool> _signatureVerifier;
    private readonly byte[] _payload;
    private readonly byte[] _signature;
    private readonly string _expectedHostId;

    /// <summary>Initializes a new instance of the <see cref="SignedEngagementPolicyVerifier"/> class.</summary>
    /// <param name="signatureVerifier">Delegate verifying <c>(payload, signature)</c> bytes.</param>
    /// <param name="payload">Raw UTF-8 JSON policy payload bytes.</param>
    /// <param name="signature">Detached signature bytes.</param>
    /// <param name="expectedHostId">Expected host identifier (ordinal match).</param>
    public SignedEngagementPolicyVerifier(
        Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>, bool> signatureVerifier,
        byte[]? payload,
        byte[]? signature,
        string? expectedHostId)
    {
        ArgumentNullException.ThrowIfNull(signatureVerifier);
        this._signatureVerifier = signatureVerifier;
        this._payload = payload is null ? [] : [.. payload];
        this._signature = signature is null ? [] : [.. signature];
        this._expectedHostId = expectedHostId ?? string.Empty;
    }

    /// <inheritdoc />
    public EngagementPolicyDecision Verify(RealmKind realm, EngagementSubsystem subsystem, DateTime utcNow)
    {
        if (this._payload.Length == 0 || this._signature.Length == 0 || string.IsNullOrWhiteSpace(this._expectedHostId))
        {
            return EngagementPolicyDecision.Deny(
                "policy_missing",
                "Engagement feature is disabled because policy data is missing.",
                "Tính năng đang tắt vì thiếu dữ liệu chính sách.");
        }

        if (!this._signatureVerifier(this._payload, this._signature))
        {
            return EngagementPolicyDecision.Deny(
                "policy_unverified",
                "Engagement feature is disabled because policy signature could not be verified.",
                "Tính năng đang tắt vì không thể xác minh chữ ký chính sách.");
        }

        EngagementPolicyPayload? policy;
        try
        {
            policy = JsonSerializer.Deserialize<EngagementPolicyPayload>(this._payload, JsonOptions);
        }
        catch (JsonException)
        {
            return EngagementPolicyDecision.Deny(
                "policy_invalid",
                "Engagement feature is disabled because policy data is invalid.",
                "Tính năng đang tắt vì dữ liệu chính sách không hợp lệ.");
        }

        if (policy is null
            || string.IsNullOrWhiteSpace(policy.HostId)
            || string.IsNullOrWhiteSpace(policy.Nonce)
            || policy.AllowedRealms is null
            || policy.ExpiresAtUtc == default)
        {
            return EngagementPolicyDecision.Deny(
                "policy_invalid",
                "Engagement feature is disabled because policy fields are incomplete.",
                "Tính năng đang tắt vì chính sách thiếu thông tin bắt buộc.");
        }

        var now = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
        if (policy.ExpiresAtUtc <= now)
        {
            return EngagementPolicyDecision.Deny(
                "policy_expired",
                "Engagement feature is paused because the signed policy has expired.",
                "Tính năng tạm dừng vì chính sách đã hết hạn.");
        }

        if (!string.Equals(policy.HostId, this._expectedHostId, StringComparison.Ordinal))
        {
            return EngagementPolicyDecision.Deny(
                "policy_host_mismatch",
                "Engagement feature is disabled for this host.",
                "Tính năng đang tắt cho máy chủ này.");
        }

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(realm);
        if (!policy.AllowedRealms.Any(r => string.Equals(r, realmKey, StringComparison.OrdinalIgnoreCase)))
        {
            return EngagementPolicyDecision.Deny(
                "policy_realm_denied",
                "Engagement feature is not enabled for this realm.",
                "Tính năng chưa được bật cho máy chủ này.");
        }

        if (policy.CommercialGateEnabled)
        {
            return EngagementPolicyDecision.Deny(
                "commercial_gate_rejected",
                "Engagement feature is free-only; commercial gates are not allowed.",
                "Tính năng chỉ hỗ trợ miễn phí; không cho phép khóa thương mại.");
        }

        if (policy.ParentKillSwitch)
        {
            return EngagementPolicyDecision.Deny(
                "parent_kill_switch",
                "Engagement feature is temporarily frozen by operator policy.",
                "Tính năng đang tạm khóa theo chính sách vận hành.");
        }

        if (!policy.EngagementOptIn)
        {
            return EngagementPolicyDecision.Deny(
                "policy_not_opted_in",
                "Engagement feature is not opted in under the current policy.",
                "Tính năng chưa được bật trong chính sách hiện tại.");
        }

        if (subsystem == EngagementSubsystem.DailyQuestsPass)
        {
            if (policy.DailyQuestsKillSwitch)
            {
                return EngagementPolicyDecision.Deny(
                    "quests_kill_switch",
                    "Daily quests and pass claims are temporarily frozen.",
                    "Nhiệm vụ ngày và nhận thưởng vé miễn phí đang tạm khóa.");
            }

            if (!policy.DailyQuestsOptIn)
            {
                return EngagementPolicyDecision.Deny(
                    "quests_not_opted_in",
                    "Daily quests and free pass are not enabled under the current policy.",
                    "Nhiệm vụ ngày và vé miễn phí chưa được bật trong chính sách hiện tại.");
            }
        }
        else
        {
            if (policy.WeeklyRankingsKillSwitch)
            {
                return EngagementPolicyDecision.Deny(
                    "rankings_kill_switch",
                    "Weekly rankings are temporarily frozen.",
                    "Bảng xếp hạng tuần đang tạm khóa.");
            }

            if (!policy.WeeklyRankingsOptIn)
            {
                return EngagementPolicyDecision.Deny(
                    "rankings_not_opted_in",
                    "Weekly rankings are not enabled under the current policy.",
                    "Bảng xếp hạng tuần chưa được bật trong chính sách hiện tại.");
            }
        }

        return EngagementPolicyDecision.Allow;
    }
}
