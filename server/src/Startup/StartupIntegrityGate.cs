// <copyright file="StartupIntegrityGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.Integrity;

/// <summary>
/// Evaluates build integrity and stamp validation at startup according to <c>Integrity:OnMismatch</c>.
/// Fails closed on tampered signatures, invalid manifests, invalid build stamps, and unsigned builds when
/// <c>RequireSigned</c> is enabled, while keeping <see cref="IntegrityStatus.FileMismatch"/> online capped at
/// 10 players with an admin warning.
/// </summary>
internal static class StartupIntegrityGate
{
    /// <summary>Parses <c>Integrity:OnMismatch</c> (<c>warn</c> logs modified-file warnings while keeping the server online capped at 10 players).</summary>
    /// <param name="configuredValue">Raw configuration value.</param>
    /// <returns><c>true</c> only when explicitly set to <c>warn</c>.</returns>
    public static bool ParseAllowOnMismatch(string? configuredValue)
        => string.Equals(configuredValue?.Trim(), "warn", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses <c>Integrity:RequireSigned</c> / <c>HNMO_REQUIRE_SIGNED</c>.</summary>
    /// <param name="configuredValue">Config string.</param>
    /// <param name="envValue">Environment variable override.</param>
    /// <returns><c>true</c> if unsigned builds must also be refused.</returns>
    public static bool ParseRequireSigned(string? configuredValue, string? envValue = null)
        => IsTruthy(configuredValue) || IsTruthy(envValue);

    /// <summary>Parses <c>Integrity:RequireNative</c> / <c>HNMO_REQUIRE_NATIVE</c>.</summary>
    /// <param name="configuredValue">Config string.</param>
    /// <param name="envValue">Environment variable override.</param>
    /// <returns><c>true</c> if the <c>HNMO.Security.Native</c> shared library must be loaded at startup.</returns>
    public static bool ParseRequireNative(string? configuredValue, string? envValue = null)
        => IsTruthy(configuredValue) || IsTruthy(envValue);

    /// <summary>Evaluates whether server startup may proceed for the given integrity result and settings.</summary>
    /// <param name="result">Build integrity verification result.</param>
    /// <param name="onMismatchConfig">Configured <c>Integrity:OnMismatch</c> value (<c>warn</c>; non-credit <see cref="IntegrityStatus.FileMismatch"/> keeps running capped at 10 players with admin warning).</param>
    /// <param name="requireSigned">Whether <see cref="IntegrityStatus.Unsigned"/> is also refused.</param>
    /// <param name="buildStampValid">Whether compiled-in <see cref="HnmoBuildStamp"/> validated cleanly.</param>
    /// <param name="isPackagedBuild">Optional packaged-build override; defaults to <see cref="IntegrityVerifier.IsPackagedBuild"/>.</param>
    /// <param name="requireNative">Whether <c>HNMO.Security.Native</c> is required to be loaded.</param>
    /// <param name="nativeLoaded">Optional override for native loaded state (defaults to <see cref="IntegrityVerifier.IsNativeSecurityLoaded"/>).</param>
    /// <returns>Gate decision containing refusal status, telemetry integrity string, and refusal reason.</returns>
    public static StartupIntegrityDecision Evaluate(
        IntegrityResult result,
        string? onMismatchConfig,
        bool requireSigned = false,
        bool buildStampValid = true,
        bool? isPackagedBuild = null,
        bool requireNative = false,
        bool? nativeLoaded = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!buildStampValid)
        {
            return new StartupIntegrityDecision(
                Allowed: false,
                TelemetryStatus: "modified",
                RefusalReason: "HNMO integrity: build stamp validation failed; refusing startup.");
        }

        var isNativeLoaded = nativeLoaded ?? IntegrityVerifier.IsNativeSecurityLoaded;
        if (requireNative && !isNativeLoaded)
        {
            return new StartupIntegrityDecision(
                Allowed: false,
                TelemetryStatus: "modified",
                RefusalReason: "HNMO integrity: native security library required (Integrity:RequireNative=true), but HNMO.Security.Native is not loaded; refusing startup.");
        }

        if (result.Status == IntegrityStatus.Unsigned)
        {
            if (requireSigned)
            {
                return new StartupIntegrityDecision(
                    Allowed: false,
                    TelemetryStatus: "unsigned",
                    RefusalReason: "HNMO integrity: signed manifest required (Integrity:RequireSigned=true); refusing unsigned build startup.");
            }

            return new StartupIntegrityDecision(
                Allowed: true,
                TelemetryStatus: "unsigned",
                RefusalReason: null);
        }

        var packaged = isPackagedBuild ?? IntegrityVerifier.IsPackagedBuild;
        var allowOnMismatch = ParseAllowOnMismatch(onMismatchConfig);
        if (packaged && result.Status == IntegrityStatus.FileMismatch && result.HasCreditMismatch)
        {
            var creditFiles = result.MismatchedCreditFiles is { Count: > 0 }
                ? string.Join(", ", result.MismatchedCreditFiles)
                : string.Join(", ", result.MismatchedFiles);
            return new StartupIntegrityDecision(
                Allowed: false,
                TelemetryStatus: "modified",
                RefusalReason:
                    $"HNMO integrity: required developer credit or fixed theme files were modified or removed; startup refused. Please restore or reinstall HNMO. Files: {creditFiles}. "
                    + $"HNMO integrity: các tệp ghi công nhà phát triển hoặc giao diện cố định đã bị sửa hoặc xóa; từ chối khởi động. Vui lòng khôi phục hoặc cài đặt lại HNMO. Tệp: {creditFiles}.");
        }

        var refuseStartup = result.Status != IntegrityStatus.FileMismatch && result.ShouldRefuseStartup(allowOnMismatch, packaged);
        if (refuseStartup)
        {
            var mismatchDetail = result.MismatchedFiles.Count > 0
                ? $" Files: {string.Join(", ", result.MismatchedFiles)}"
                : string.Empty;
            return new StartupIntegrityDecision(
                Allowed: false,
                TelemetryStatus: "modified",
                RefusalReason: $"{result.Message}{mismatchDetail}");
        }

        var telemetry = result.Status == IntegrityStatus.Ok ? "ok" : "modified";
        return new StartupIntegrityDecision(
            Allowed: true,
            TelemetryStatus: telemetry,
            RefusalReason: null);
    }

    /// <summary>
    /// Refreshes runtime build integrity in <see cref="Program"/> without synchronously killing active sessions.
    /// Retries once when credit-tagged tampering is observed in a packaged build so transient disk locks are ignored;
    /// confirmed tampering reports to <see cref="HNMO.GameLogic.DeveloperHub"/> and signals clean state-save shutdown.
    /// </summary>
    /// <param name="verifyFolder">Callback invoking <see cref="IntegrityVerifier.VerifyFolder"/>.</param>
    /// <param name="isPackagedBuild">Whether the server runs as a packaged distribution.</param>
    /// <returns>The runtime refresh outcome.</returns>
    public static RuntimeIntegrityRefreshResult VerifyRuntimeRefresh(Func<IntegrityResult> verifyFolder, bool isPackagedBuild)
    {
        ArgumentNullException.ThrowIfNull(verifyFolder);

        var current = verifyFolder();
        if (isPackagedBuild && current.Status == IntegrityStatus.FileMismatch && current.HasCreditMismatch)
        {
            // Retry once to avoid transient file-replacement or antivirus-scan false positives.
            current = verifyFolder();
            if (current.Status == IntegrityStatus.FileMismatch && current.HasCreditMismatch)
            {
                var files = current.MismatchedCreditFiles is { Count: > 0 }
                    ? string.Join(", ", current.MismatchedCreditFiles)
                    : string.Join(", ", current.MismatchedFiles);
                return new RuntimeIntegrityRefreshResult(
                    Result: current,
                    TelemetryStatus: "modified",
                    CreditTamperConfirmed: true,
                    ShouldScheduleCleanShutdown: true,
                    CreditTamperFiles: files);
            }
        }

        var telemetry = current.Status switch
        {
            IntegrityStatus.Ok => "ok",
            IntegrityStatus.Unsigned => "unsigned",
            _ => "modified",
        };
        return new RuntimeIntegrityRefreshResult(
            Result: current,
            TelemetryStatus: telemetry,
            CreditTamperConfirmed: false,
            ShouldScheduleCleanShutdown: false,
            CreditTamperFiles: null);
    }

    private static bool IsTruthy(string? value)
        => value?.Trim().ToLowerInvariant() is "1" or "true" or "yes";

    /// <summary>Outcome of evaluating <see cref="StartupIntegrityGate"/>.</summary>
    /// <param name="Allowed">Whether startup may continue.</param>
    /// <param name="TelemetryStatus">Status reported to <see cref="HNMO.GameLogic.DeveloperHub.Integrity"/>.</param>
    /// <param name="RefusalReason">Non-null refusal message when <paramref name="Allowed"/> is <c>false</c>.</param>
    internal sealed record StartupIntegrityDecision(bool Allowed, string TelemetryStatus, string? RefusalReason);

    /// <summary>Outcome of a periodic runtime integrity refresh.</summary>
    /// <param name="Result">Final integrity verification result (after retry, if triggered).</param>
    /// <param name="TelemetryStatus">Status reported to <see cref="HNMO.GameLogic.DeveloperHub.Integrity"/>.</param>
    /// <param name="CreditTamperConfirmed">Whether credit-tagged files remained tampered on retry.</param>
    /// <param name="ShouldScheduleCleanShutdown">Whether clean server save and next-restart refusal should be scheduled.</param>
    /// <param name="CreditTamperFiles">Comma-separated list of tampered credit files, if confirmed.</param>
    internal sealed record RuntimeIntegrityRefreshResult(
        IntegrityResult Result,
        string TelemetryStatus,
        bool CreditTamperConfirmed,
        bool ShouldScheduleCleanShutdown,
        string? CreditTamperFiles);
}
