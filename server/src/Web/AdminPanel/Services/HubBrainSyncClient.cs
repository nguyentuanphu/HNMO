// <copyright file="HubBrainSyncClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.HubBrain;
using HNMO.Interfaces.SignedStudio;

/// <summary>Supported Hub Brain sync pack kinds (all <c>DEFAULT OFF</c>).</summary>
public enum HubBrainPackKind
{
    PresetPack,
    BrandPack,
    ReputationFeed,
    HolidayPack,
}

/// <summary>Outbound Mobile Host Remote Dashboard command (<c>i514</c> relay, &lt;= 5m restart TTL).</summary>
public sealed record MobileDashboardRelayCommand(
    string CommandId,
    string Action,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string? NoticeMessage = null);

/// <summary>Result of validating and executing a Mobile Host Remote Dashboard relay command.</summary>
public sealed record MobileDashboardRelayOutcome(
    bool Executed,
    string Code,
    string MessageEn,
    string MessageVi,
    int? RestartCountdownSeconds = null);

/// <summary>
/// Outbound-only HTTPS sync for Hub Brain packs (<c>preset-pack</c>, <c>brand-pack</c>,
/// <c>reputation-feed</c>, <c>holiday-pack</c>; zero polling, <c>DEFAULT OFF</c>) and
/// Mobile Host Remote Dashboard relay handler (<c>&lt;= 5m</c> restart TTL).
/// </summary>
public sealed partial class HubBrainSyncClient
{
    public const int MaxRestartCommandTtlSeconds = 300;
    public const int MaxBroadcastNoticeChars = 160;
    public const int RestartCountdownSeconds = 10;

    private readonly Dictionary<HubBrainPackKind, bool> _enabledSwitches = new()
    {
        [HubBrainPackKind.PresetPack] = false,
        [HubBrainPackKind.BrandPack] = false,
        [HubBrainPackKind.ReputationFeed] = false,
        [HubBrainPackKind.HolidayPack] = false,
    };

    /// <summary>Initializes a new instance of the <see cref="HubBrainSyncClient"/> class.</summary>
    public HubBrainSyncClient(HolidayOptInApplier? holidayOptInApplier = null)
    {
        this.HolidayApplier = holidayOptInApplier ?? new HolidayOptInApplier();
    }

    /// <summary>Gets the holiday opt-in applier wired to this sync client.</summary>
    public HolidayOptInApplier HolidayApplier { get; }

    /// <summary>Gets whether a Hub Brain pack kind is enabled (always defaults to <c>false</c>).</summary>
    public bool IsEnabled(HubBrainPackKind kind)
        => this._enabledSwitches.TryGetValue(kind, out bool enabled) && enabled;

    /// <summary>Updates a switch from verified Hub <c>B1</c> policy.</summary>
    public void ApplyFeaturePolicySwitch(HubBrainPackKind kind, bool enabled)
        => this._enabledSwitches[kind] = enabled;

    /// <summary>Performs an explicit outbound sync when enabled; returns <c>false</c> fail-closed when OFF.</summary>
    public async Task<bool> SyncPackAsync(
        HubBrainPackKind kind,
        Func<CancellationToken, Task<bool>> fetchAndApplyAsync,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsEnabled(kind))
        {
            return false;
        }

        return await fetchAndApplyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Verifies a signed Hub Brain preset manifest fail-closed when <see cref="HubBrainPackKind.PresetPack"/> is enabled.</summary>
    public SignedPackVerificationResult<BrainPresetManifestPayload> VerifyPresetManifest(
        byte[] envelopeUtf8,
        SignedPackVerificationContext context)
        => this.IsEnabled(HubBrainPackKind.PresetPack)
            ? BrandAndFeedVerifiers.VerifyBrainManifest(envelopeUtf8, context)
            : SignedPackVerificationResult<BrainPresetManifestPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "preset_pack_disabled",
                "Hub Brain preset-pack sync is disabled.",
                "Đồng bộ gói preset Hub Brain đang tắt.");

    /// <summary>Verifies a signed Cloud Brand Studio pack fail-closed when <see cref="HubBrainPackKind.BrandPack"/> is enabled.</summary>
    public SignedPackVerificationResult<BrandPackPayload> VerifyBrandPack(
        byte[] envelopeUtf8,
        SignedPackVerificationContext context)
        => this.IsEnabled(HubBrainPackKind.BrandPack)
            ? BrandAndFeedVerifiers.VerifyBrandPack(envelopeUtf8, context)
            : SignedPackVerificationResult<BrandPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "brand_pack_disabled",
                "Cloud Brand Studio sync is disabled.",
                "Đồng bộ Cloud Brand Studio đang tắt.");

    /// <summary>Verifies a signed Global Anti-Cheat Reputation Feed fail-closed when <see cref="HubBrainPackKind.ReputationFeed"/> is enabled.</summary>
    public SignedPackVerificationResult<ReputationFeedPayload> VerifyReputationFeed(
        byte[] envelopeUtf8,
        SignedPackVerificationContext context)
        => this.IsEnabled(HubBrainPackKind.ReputationFeed)
            ? BrandAndFeedVerifiers.VerifyReputationFeed(envelopeUtf8, context)
            : SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "reputation_feed_disabled",
                "Reputation feed sync is disabled.",
                "Đồng bộ danh sách cảnh báo đang tắt.");

    /// <summary>Verifies a signed seasonal/holiday pack fail-closed when <see cref="HubBrainPackKind.HolidayPack"/> is enabled.</summary>
    public SignedPackVerificationResult<SeasonalPackPayload> VerifyHolidayPack(
        byte[] envelopeUtf8,
        SignedPackVerificationContext context)
        => this.IsEnabled(HubBrainPackKind.HolidayPack)
            ? HolidayOptInApplier.Verify(envelopeUtf8, context)
            : SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "holiday_pack_disabled",
                "Holiday pack sync is disabled.",
                "Đồng bộ gói sự kiện lễ hội đang tắt.");

    /// <summary>Gets the active holiday pack snapshot or vanilla fallback for <paramref name="realmKey"/>.</summary>
    public HolidayPackSnapshot GetActiveHolidayOrVanilla(string realmKey, DateTimeOffset nowUtc)
        => this.HolidayApplier.GetActiveOrVanilla(realmKey, nowUtc);

    /// <summary>
    /// Validates and executes a Mobile Host Remote Dashboard outbound relay command, enforcing
    /// kill-switch (<c>mobileDashboardEnabled</c>), <c>&lt;= 5m</c> TTL, and sanitized notice copy.
    /// </summary>
    public static async Task<MobileDashboardRelayOutcome> HandleMobileDashboardRelayAsync(
        bool mobileDashboardEnabled,
        MobileDashboardRelayCommand command,
        DateTimeOffset nowUtc,
        Func<string, string?, CancellationToken, Task<bool>> dispatchAsync,
        CancellationToken cancellationToken = default)
    {
        if (!mobileDashboardEnabled)
        {
            return new MobileDashboardRelayOutcome(
                Executed: false,
                "dashboard_disabled",
                "Mobile Host Remote Dashboard is disabled by Hub policy.",
                "Bảng điều khiển từ xa trên điện thoại đang tắt theo cấu hình Hub.");
        }

        if (command.ExpiresAtUtc <= nowUtc
            || (command.ExpiresAtUtc - command.IssuedAtUtc).TotalSeconds > MaxRestartCommandTtlSeconds)
        {
            return new MobileDashboardRelayOutcome(
                Executed: false,
                "command_expired",
                "Remote command expired or exceeded the 5-minute TTL window.",
                "Lệnh từ xa đã hết hạn hoặc vượt quá thời hạn 5 phút.");
        }

        if (string.Equals(command.Action, "restart_season", StringComparison.OrdinalIgnoreCase))
        {
            bool ok = await dispatchAsync("restart_season", null, cancellationToken).ConfigureAwait(false);
            return new MobileDashboardRelayOutcome(
                ok,
                ok ? "restarting" : "dispatch_failed",
                ok ? "Season restart scheduled with a 10-second in-game countdown." : "Could not dispatch restart.",
                ok ? "Đã lên lịch khởi động lại season với đếm ngược 10 giây." : "Không thể gửi lệnh khởi động lại.",
                ok ? RestartCountdownSeconds : null);
        }

        if (string.Equals(command.Action, "broadcast_notice", StringComparison.OrdinalIgnoreCase))
        {
            string? sanitized = SanitizeNotice(command.NoticeMessage);
            if (sanitized is null)
            {
                return new MobileDashboardRelayOutcome(
                    Executed: false,
                    "invalid_notice",
                    "Broadcast notice must be a clean single line (<= 160 chars, no links).",
                    "Thông báo phải là một dòng hợp lệ (<= 160 ký tự, không chứa liên kết).");
            }

            bool ok = await dispatchAsync("broadcast_notice", sanitized, cancellationToken).ConfigureAwait(false);
            return new MobileDashboardRelayOutcome(
                ok,
                ok ? "broadcast_sent" : "dispatch_failed",
                ok ? "Broadcast notice sent." : "Could not send broadcast notice.",
                ok ? "Đã gửi thông báo trong game." : "Không thể gửi thông báo.");
        }

        return new MobileDashboardRelayOutcome(
            Executed: false,
            "unsupported_action",
            "Unsupported remote dashboard action.",
            "Thao tác điều khiển từ xa không được hỗ trợ.");
    }

    private static string? SanitizeNotice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string singleLine = Regex.Replace(raw.Trim(), @"[\r\n]+", " ");
        if (singleLine.Length > MaxBroadcastNoticeChars
            || singleLine.Contains("http://", StringComparison.OrdinalIgnoreCase)
            || singleLine.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return singleLine;
    }
}
