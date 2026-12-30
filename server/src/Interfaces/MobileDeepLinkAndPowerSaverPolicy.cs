// <copyright file="MobileDeepLinkAndPowerSaverPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

/// <summary>Result of validating a mobile <c>hnmo://</c> deep link (<c>mobile-hud-and-power-saver.v1.json</c>).</summary>
public sealed record MobileDeepLinkValidationResult(
    bool IsValid,
    string? Route,
    string? SanitizedTargetHostUrl,
    bool RequiresUserBookmarkConfirmation,
    IReadOnlyDictionary<string, string> KeptQueryParams,
    string ErrorEn,
    string ErrorVi);

/// <summary>Result of validating mobile AutoPlay Power Saver policy (<c>mobile-hud-and-power-saver.v1.json</c>).</summary>
public sealed record AutoPlayPowerSaverValidationResult(
    bool IsValid,
    bool EffectiveEnabled,
    int EffectiveTargetFpsCap,
    double EffectiveDimOpacity,
    IReadOnlyList<string> ErrorsEn,
    IReadOnlyList<string> ErrorsVi);

/// <summary>
/// Server/launcher-side validator for <c>1.1.1 / 1.2</c> Mobile Deep-Link Allowlist (<c>hnmo://</c>)
/// and AutoPlay Power Saver Policy (<c>Classic 0.97d</c> locked OFF).
/// </summary>
public static class MobileDeepLinkAndPowerSaverPolicy
{
    /// <summary>Permitted <c>hnmo://</c> deep-link routes.</summary>
    public static readonly IReadOnlySet<string> AllowedRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "connect",
        "server-bookmark",
        "arena-invite",
        "planner",
    };

    /// <summary>Permitted Power Saver exit gestures.</summary>
    public static readonly IReadOnlySet<string> AllowedExitGestures = new HashSet<string>(StringComparer.Ordinal)
    {
        "slide-to-unlock",
        "double-tap",
        "hold-2s",
    };

    private static readonly IReadOnlySet<string> AllowedQueryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "host",
        "server",
        "realm",
        "invite",
        "build",
    };

    private static readonly IReadOnlySet<string> RedirectQueryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "redirect",
        "redirect_uri",
        "next",
        "return",
        "return_to",
        "url",
        "target",
    };

    /// <summary>Maximum allowed <c>hnmo://</c> URI length.</summary>
    public const int MaxDeepLinkLength = 1024;

    /// <summary>Minimum Power Saver FPS cap.</summary>
    public const int MinPowerSaverFps = 1;

    /// <summary>Default Power Saver FPS cap.</summary>
    public const int DefaultPowerSaverFps = 15;

    /// <summary>Maximum Power Saver FPS cap.</summary>
    public const int MaxPowerSaverFps = 20;

    /// <summary>Validates a <c>hnmo://</c> deep link against route, HTTPS, IP-literal, credential, open-redirect, and origin-allowlist guardrails.</summary>
    /// <param name="rawUri">Incoming <c>hnmo://</c> URI.</param>
    /// <param name="allowedHostSuffixes">Optional saved/allowed host suffixes; hosts outside this set require explicit user confirmation.</param>
    /// <returns>Deterministic <see cref="MobileDeepLinkValidationResult"/>.</returns>
    public static MobileDeepLinkValidationResult ValidateDeepLink(
        string? rawUri,
        IReadOnlyCollection<string>? allowedHostSuffixes = null)
    {
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            return InvalidDeepLink("Deep link URI is required.", "Thiếu đường dẫn deep link.");
        }

        string trimmed = rawUri.Trim();
        if (trimmed.Length > MaxDeepLinkLength)
        {
            return InvalidDeepLink(
                $"Deep link URI exceeds {MaxDeepLinkLength} characters.",
                $"Đường dẫn deep link vượt quá {MaxDeepLinkLength} ký tự.");
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) ||
            !string.Equals(uri.Scheme, "hnmo", StringComparison.OrdinalIgnoreCase))
        {
            return InvalidDeepLink(
                "Only the hnmo:// deep link scheme is permitted.",
                "Chỉ cho phép giao thức deep link hnmo://.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return InvalidDeepLink(
                "Credentials in deep link URI are forbidden.",
                "Không được phép chứa thông tin đăng nhập trong deep link.");
        }

        string route = uri.Host.ToLowerInvariant();
        if (!AllowedRoutes.Contains(route))
        {
            return InvalidDeepLink(
                $"Deep link route '{route}' is not in the allowlist.",
                $"Tuyến deep link '{route}' không nằm trong danh sách cho phép.");
        }

        var keptParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string query = uri.Query.TrimStart('?');
        if (!string.IsNullOrEmpty(query))
        {
            foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string key = Uri.UnescapeDataString(eq >= 0 ? pair[..eq] : pair);
                string value = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..]) : string.Empty;

                if (RedirectQueryKeys.Contains(key))
                {
                    return InvalidDeepLink(
                        $"Open-redirect parameter '{key}' is rejected.",
                        $"Từ chối tham số chuyển hướng mở '{key}'.");
                }

                if (AllowedQueryKeys.Contains(key) && !string.IsNullOrWhiteSpace(value))
                {
                    keptParams[key.ToLowerInvariant()] = value.Trim();
                }
            }
        }

        string? sanitizedHostUrl = null;
        bool requiresConfirmation = false;
        if (keptParams.TryGetValue("host", out string? hostRaw) || keptParams.TryGetValue("server", out hostRaw))
        {
            if (!Uri.TryCreate(hostRaw, UriKind.Absolute, out Uri? targetUri) ||
                !string.Equals(targetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return InvalidDeepLink(
                    "Target server URL in deep link must use HTTPS.",
                    "Địa chỉ máy chủ trong deep link phải dùng HTTPS.");
            }

            if (!string.IsNullOrEmpty(targetUri.UserInfo))
            {
                return InvalidDeepLink(
                    "Target server URL must not embed credentials.",
                    "Địa chỉ máy chủ không được nhúng thông tin đăng nhập.");
            }

            if (IPAddress.TryParse(targetUri.DnsSafeHost, out _))
            {
                return InvalidDeepLink(
                    "Raw IP literals are rejected in mobile deep links; use an HTTPS DNS hostname.",
                    "Từ chối địa chỉ IP thô trong deep link; hãy dùng tên miền HTTPS.");
            }

            sanitizedHostUrl = targetUri.GetLeftPart(UriPartial.Authority);
            if (allowedHostSuffixes is { Count: > 0 })
            {
                string host = targetUri.DnsSafeHost.ToLowerInvariant();
                bool matchesAllowed = allowedHostSuffixes.Any(s =>
                {
                    string suffix = s.Trim().TrimStart('.').ToLowerInvariant();
                    return !string.IsNullOrEmpty(suffix) &&
                           (host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal));
                });
                requiresConfirmation = !matchesAllowed;
            }
        }
        else if (route is "connect" or "server-bookmark")
        {
            return InvalidDeepLink(
                $"Route '{route}' requires an HTTPS host parameter.",
                $"Tuyến '{route}' yêu cầu tham số máy chủ HTTPS.");
        }

        return new MobileDeepLinkValidationResult(
            IsValid: true,
            Route: route,
            SanitizedTargetHostUrl: sanitizedHostUrl,
            RequiresUserBookmarkConfirmation: requiresConfirmation,
            KeptQueryParams: keptParams,
            ErrorEn: string.Empty,
            ErrorVi: string.Empty);
    }

    /// <summary>Validates mobile AutoPlay Power Saver policy (<c>Classic 0.97d</c> strictly locked OFF).</summary>
    public static AutoPlayPowerSaverValidationResult ValidatePowerSaverPolicy(
        string? realmKey,
        bool enabled,
        bool classicAutoPlayLockedOff = true,
        int targetFpsCap = DefaultPowerSaverFps,
        double dimOpacity = 0.85,
        int idleAutoEnterSeconds = 180,
        string exitGesture = "slide-to-unlock",
        bool requireUnlockBeforeWorldInput = true)
    {
        var errorsEn = new List<string>();
        var errorsVi = new List<string>();

        if (!classicAutoPlayLockedOff)
        {
            errorsEn.Add("classicAutoPlayLockedOff must remain true.");
            errorsVi.Add("classicAutoPlayLockedOff bắt buộc phải giữ là true.");
        }

        bool isClassic = string.Equals((realmKey ?? string.Empty).Trim(), "classic", StringComparison.OrdinalIgnoreCase);
        if (isClassic && enabled)
        {
            errorsEn.Add("Classic 0.97d AutoPlay Power Saver must remain locked OFF (enabled=false).");
            errorsVi.Add("Chế độ Tiết kiệm pin AutoPlay trên Classic 0.97d bắt buộc phải TẮT (enabled=false).");
        }

        if (targetFpsCap < MinPowerSaverFps || targetFpsCap > MaxPowerSaverFps)
        {
            errorsEn.Add($"targetFpsCap ({targetFpsCap}) must be between {MinPowerSaverFps} and {MaxPowerSaverFps}.");
            errorsVi.Add($"targetFpsCap ({targetFpsCap}) phải nằm trong khoảng {MinPowerSaverFps} đến {MaxPowerSaverFps}.");
        }

        if (double.IsNaN(dimOpacity) || dimOpacity < 0.65 || dimOpacity > 0.95)
        {
            errorsEn.Add("dimOpacity must be between 0.65 and 0.95.");
            errorsVi.Add("dimOpacity phải nằm trong khoảng 0.65 đến 0.95.");
        }

        if (idleAutoEnterSeconds < 15 || idleAutoEnterSeconds > 1800)
        {
            errorsEn.Add("idleAutoEnterSeconds must be between 15 and 1800.");
            errorsVi.Add("idleAutoEnterSeconds phải nằm trong khoảng 15 đến 1800.");
        }

        if (!AllowedExitGestures.Contains(exitGesture ?? string.Empty))
        {
            errorsEn.Add($"Unsupported exitGesture '{exitGesture}'.");
            errorsVi.Add($"Cử chỉ thoát '{exitGesture}' không được hỗ trợ.");
        }

        if (!requireUnlockBeforeWorldInput)
        {
            errorsEn.Add("requireUnlockBeforeWorldInput must be true to prevent accidental world inputs.");
            errorsVi.Add("requireUnlockBeforeWorldInput phải là true để tránh thao tác nhầm.");
        }

        bool effectiveEnabled = errorsEn.Count == 0 && enabled && !isClassic;
        return new AutoPlayPowerSaverValidationResult(
            IsValid: errorsEn.Count == 0,
            EffectiveEnabled: effectiveEnabled,
            EffectiveTargetFpsCap: Math.Clamp(targetFpsCap, MinPowerSaverFps, MaxPowerSaverFps),
            EffectiveDimOpacity: Math.Clamp(double.IsNaN(dimOpacity) ? 0.85 : dimOpacity, 0.65, 0.95),
            ErrorsEn: errorsEn,
            ErrorsVi: errorsVi);
    }

    private static MobileDeepLinkValidationResult InvalidDeepLink(string errorEn, string errorVi) =>
        new(false, null, null, false, new Dictionary<string, string>(), errorEn, errorVi);
}
