// <copyright file="SystemClockDriftEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;

/// <summary>Clock drift severity classification (<c>HVR-110-CLOCK-DRIFT</c>).</summary>
public enum ClockDriftSeverity
{
    /// <summary>Absolute drift &lt; 30 seconds.</summary>
    Healthy = 0,

    /// <summary>Absolute drift between 30 and 240 seconds inclusive.</summary>
    Warn = 1,

    /// <summary>Absolute drift &gt; 240 seconds (Google OAuth / TOTP expiry risk).</summary>
    Critical = 2,
}

/// <summary>Result of evaluating host UTC clock drift against an injectable reference UTC timestamp.</summary>
public sealed record ClockDriftEvaluationResult(
    ClockDriftSeverity Severity,
    double SignedDriftSeconds,
    double AbsoluteDriftSeconds,
    bool IsOAuthExpiryRisk,
    string MessageEn,
    string MessageVi,
    string WindowsRemediation,
    string LinuxRemediation);

/// <summary>
/// Deterministic host system-clock drift evaluator &amp; OAuth expiry prevention (<c>HVR-110-CLOCK-DRIFT</c>):
/// compares local UTC time against an injectable Hub/NTP UTC timestamp, classifies <c>&lt;30s</c> Healthy,
/// <c>30s..240s</c> Warn, and <c>&gt;240s</c> Critical (<c>Google OAuth expired</c> risk), and emits EN/VI
/// remediation commands (<c>w32tm /resync</c> on Windows, <c>timedatectl</c> on Linux).
/// </summary>
public static class SystemClockDriftEvaluator
{
    /// <summary>Minimum absolute drift (seconds) for <see cref="ClockDriftSeverity.Warn"/>.</summary>
    public const double WarnThresholdSeconds = 30.0;

    /// <summary>Maximum absolute drift (seconds) before <see cref="ClockDriftSeverity.Critical"/>.</summary>
    public const double CriticalThresholdSeconds = 240.0;

    /// <summary>Windows clock resync command.</summary>
    public const string WindowsResyncCommand = "w32tm /resync";

    /// <summary>Linux NTP resync command.</summary>
    public const string LinuxResyncCommand = "sudo timedatectl set-ntp true && timedatectl status";

    /// <summary>Evaluates local UTC clock drift relative to an injectable reference UTC timestamp.</summary>
    /// <param name="localUtc">Local host UTC timestamp.</param>
    /// <param name="referenceUtc">Reference UTC timestamp (e.g. Hub or NTP response).</param>
    /// <returns>Deterministic <see cref="ClockDriftEvaluationResult"/>.</returns>
    public static ClockDriftEvaluationResult Evaluate(DateTimeOffset localUtc, DateTimeOffset referenceUtc)
    {
        double signedSeconds = (localUtc.UtcDateTime - referenceUtc.UtcDateTime).TotalSeconds;
        double absSeconds = Math.Abs(signedSeconds);

        var severity = absSeconds < WarnThresholdSeconds
            ? ClockDriftSeverity.Healthy
            : absSeconds <= CriticalThresholdSeconds
                ? ClockDriftSeverity.Warn
                : ClockDriftSeverity.Critical;

        bool oauthRisk = severity == ClockDriftSeverity.Critical;
        string directionEn = signedSeconds >= 0 ? "ahead" : "behind";
        string directionVi = signedSeconds >= 0 ? "chạy nhanh" : "chạy chậm";

        string messageEn = severity switch
        {
            ClockDriftSeverity.Healthy => $"System clock healthy ({absSeconds:0.##}s {directionEn}).",
            ClockDriftSeverity.Warn => $"Clock drift warning ({absSeconds:0.##}s {directionEn}). Sync time via '{WindowsResyncCommand}' (Windows) or 'timedatectl' (Linux).",
            _ => $"Critical clock drift ({absSeconds:0.##}s {directionEn}): Google OAuth expired / token validation risk! Run '{WindowsResyncCommand}' (Windows) or 'timedatectl' (Linux).",
        };

        string messageVi = severity switch
        {
            ClockDriftSeverity.Healthy => $"Đồng hồ hệ thống ổn định ({directionVi} {absSeconds:0.##} giây).",
            ClockDriftSeverity.Warn => $"Cảnh báo lệch giờ ({directionVi} {absSeconds:0.##} giây). Đồng bộ lại bằng '{WindowsResyncCommand}' (Windows) hoặc 'timedatectl' (Linux).",
            _ => $"Lệch giờ nghiêm trọng ({directionVi} {absSeconds:0.##} giây): nguy cơ lỗi Google OAuth expired! Chạy '{WindowsResyncCommand}' (Windows) hoặc 'timedatectl' (Linux).",
        };

        return new ClockDriftEvaluationResult(
            severity,
            signedSeconds,
            absSeconds,
            oauthRisk,
            messageEn,
            messageVi,
            WindowsResyncCommand,
            LinuxResyncCommand);
    }
}
