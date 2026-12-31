// <copyright file="UpdateChannelPolicyEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Linq;

/// <summary>Host update release channel (<c>HVR-110-CANARY-CHANNEL-CLIENT</c>).</summary>
public enum UpdateChannel
{
    /// <summary>Default production-ready Stable channel.</summary>
    Stable = 0,

    /// <summary>Opt-in Canary / live-testing channel.</summary>
    Canary = 1,
}

/// <summary>Hub release manifest candidate metadata.</summary>
public sealed record HubReleaseManifestEntry(
    string Version,
    UpdateChannel Channel,
    string? Sha256Hex,
    bool HasEd25519Signature);

/// <summary>Input for evaluating whether a host should apply a Hub release candidate.</summary>
public sealed record UpdateChannelEvaluationInput(
    UpdateChannel HostSelectedChannel,
    string CurrentInstalledVersion,
    HubReleaseManifestEntry? CandidateManifest,
    bool AllowExplicitRollback = false);

/// <summary>Result of evaluating update channel policy and signature/downgrade guards.</summary>
public sealed record UpdateChannelEvaluationResult(
    bool ShouldApplyUpdate,
    UpdateChannel EffectiveChannel,
    bool WaitingForNextStableOnOptOut,
    string RejectionReasonEn,
    string RejectionReasonVi,
    string StatusMessageEn,
    string StatusMessageVi);

/// <summary>
/// Deterministic host-side Canary vs Stable update channel evaluator (<c>HVR-110-CANARY-CHANNEL-CLIENT</c>):
/// evaluates <see cref="UpdateChannel.Stable"/> (default) vs <see cref="UpdateChannel.Canary"/> opt-in,
/// refuses unsigned or downgraded packs unless explicit rollback is set, and cleanly returns Canary opt-outs
/// to Stable on the next release without corrupting local state.
/// </summary>
public static class UpdateChannelPolicyEvaluator
{
    /// <summary>Evaluates whether a candidate manifest should be applied for the host's selected channel.</summary>
    /// <param name="input">Evaluation input.</param>
    /// <returns>Deterministic <see cref="UpdateChannelEvaluationResult"/>.</returns>
    public static UpdateChannelEvaluationResult Evaluate(UpdateChannelEvaluationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        string channelEn = input.HostSelectedChannel == UpdateChannel.Canary ? "Canary channel active" : "Pinned to Stable";
        string channelVi = input.HostSelectedChannel == UpdateChannel.Canary ? "Đang dùng kênh thử nghiệm (Canary)" : "Đang ghim kênh Ổn định (Stable)";

        if (input.CandidateManifest is null)
        {
            return new UpdateChannelEvaluationResult(
                false,
                input.HostSelectedChannel,
                false,
                "No Hub manifest available.",
                "Chưa có manifest phát hành từ Hub.",
                $"{channelEn}: no manifest.",
                $"{channelVi}: chưa có manifest.");
        }

        var candidate = input.CandidateManifest;
        if (!candidate.HasEd25519Signature || !IsValidSha256Hex(candidate.Sha256Hex))
        {
            return new UpdateChannelEvaluationResult(
                false,
                input.HostSelectedChannel,
                false,
                "Refused unsigned or unverified pack (missing Ed25519 signature or SHA-256).",
                "Từ chối gói chưa ký hoặc thiếu SHA-256 hợp lệ.",
                $"{channelEn}: unsigned pack refused.",
                $"{channelVi}: từ chối gói chưa ký.");
        }

        if (input.HostSelectedChannel == UpdateChannel.Stable && candidate.Channel == UpdateChannel.Canary)
        {
            return new UpdateChannelEvaluationResult(
                false,
                UpdateChannel.Stable,
                true,
                "Host is pinned to Stable; skipping Canary build.",
                "Máy chủ đang ghim kênh Stable; bỏ qua bản Canary.",
                "Pinned to Stable: skipping Canary build.",
                "Đang ghim kênh Ổn định (Stable): bỏ qua bản Canary.");
        }

        if (!TryParseCoreVersion(input.CurrentInstalledVersion, out var currentVer) ||
            !TryParseCoreVersion(candidate.Version, out var candidateVer))
        {
            return new UpdateChannelEvaluationResult(
                false,
                input.HostSelectedChannel,
                false,
                "Invalid version format.",
                "Định dạng phiên bản không hợp lệ.",
                $"{channelEn}: invalid version.",
                $"{channelVi}: phiên bản không hợp lệ.");
        }

        int cmp = candidateVer.CompareTo(currentVer);
        if (cmp < 0 && !input.AllowExplicitRollback)
        {
            bool optOutWait = input.HostSelectedChannel == UpdateChannel.Stable;
            return new UpdateChannelEvaluationResult(
                false,
                input.HostSelectedChannel,
                optOutWait,
                optOutWait
                    ? $"Pinned to Stable; waiting for next Stable release > {input.CurrentInstalledVersion} (downgrade refused)."
                    : $"Downgrade from {input.CurrentInstalledVersion} to {candidate.Version} refused without explicit rollback.",
                optOutWait
                    ? $"Đang ghim kênh Stable; chờ bản Stable mới > {input.CurrentInstalledVersion} (từ chối hạ phiên bản)."
                    : $"Từ chối hạ phiên bản từ {input.CurrentInstalledVersion} xuống {candidate.Version} khi chưa bật rollback.",
                $"{channelEn}: downgrade refused.",
                $"{channelVi}: từ chối hạ phiên bản.");
        }

        if (cmp == 0)
        {
            return new UpdateChannelEvaluationResult(
                false,
                input.HostSelectedChannel,
                false,
                "Already up to date.",
                "Đã ở phiên bản mới nhất.",
                $"{channelEn}: up to date ({candidate.Version}).",
                $"{channelVi}: đã mới nhất ({candidate.Version}).");
        }

        return new UpdateChannelEvaluationResult(
            true,
            input.HostSelectedChannel,
            false,
            string.Empty,
            string.Empty,
            $"{channelEn}: update ready ({candidate.Version}).",
            $"{channelVi}: sẵn sàng cập nhật ({candidate.Version}).");
    }

    private static bool IsValidSha256Hex(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) &&
        hex.Trim().Length == 64 &&
        hex.Trim().All(Uri.IsHexDigit);

    private static bool TryParseCoreVersion(string? raw, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim().TrimStart('v', 'V');
        int dash = trimmed.IndexOf('-');
        if (dash >= 0)
        {
            trimmed = trimmed[..dash];
        }

        return Version.TryParse(trimmed, out version!);
    }
}
