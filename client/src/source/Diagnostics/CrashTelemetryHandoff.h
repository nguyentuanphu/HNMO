// Proprietary copyright notice and automatic crash/incident telemetry handoff (ITL-AN-01).
#pragma once

#include <cstdint>
#include <filesystem>
#include <functional>
#include <map>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>

namespace Diagnostics
{

/// Supported automatic incident categories aligned with Hub /api/telemetry/incident.
enum class IncidentCategory
{
    Crash,
    NetworkProtocol,
    GameplayBug,
    SecurityAnomaly,
};

/// Returns the wire category string expected by Hub telemetry endpoints.
[[nodiscard]] std::string_view ToWireCategory(IncidentCategory category) noexcept;

/// Canonical proprietary copyright metadata embedded in Main.exe PE VERSIONINFO and ClientLibrary.
struct CopyrightMetadata
{
    std::string product;
    std::string company;
    std::string legalCopyright;
    std::string rights;
};

/// Digests computed over copyright banner and composite release metadata (matching LauncherStartupGate).
struct CopyrightDigests
{
    std::string copyrightBanner;
    std::string copyrightBannerSha256;
    std::string releaseMetadataSha256;
};

/// Result of verifying the client binary copyright metadata seal.
struct SealVerificationResult
{
    bool ok{false};
    std::string code;
    std::string message;
};

inline constexpr std::string_view kCanonicalProductName = "HNMO";
inline constexpr std::string_view kCanonicalCompanyName = "HNMO Developments (HenryN)";
inline constexpr std::string_view kCanonicalLegalCopyright =
    "Copyright (c) 2026 HNMO Developments (HenryN). Proprietary and confidential. All rights reserved.";
inline constexpr std::string_view kCanonicalRightsBanner =
    "Copyright (c) 2026 HNMO Developments (HenryN). Proprietary runtime metadata. Unauthorized scraping, "
    "redistribution, or stripping is prohibited.";

inline constexpr std::size_t kMaxTelemetryPayloadBytes = 65536;
inline constexpr std::uint32_t kMaxHttpTimeoutMs = 4000;
inline constexpr std::uint64_t kDefaultSelectCharTimeoutMs = 10000;
inline constexpr std::uint64_t kDefaultNpcStuckTimeoutMs = 10000;
inline constexpr std::uint64_t kDefaultTickStallThresholdMs = 2000;

/// Returns the canonical compile-time copyright metadata for the desktop client.
[[nodiscard]] CopyrightMetadata CanonicalClientCopyrightMetadata();

/// Computes UTF-8 lowercase SHA-256 hex digest of arbitrary bytes.
[[nodiscard]] std::string ComputeSha256Hex(std::string_view data);

/// Computes copyright banner and composite release metadata SHA-256 digests.
[[nodiscard]] CopyrightDigests ComputeCopyrightMetadataDigests(const CopyrightMetadata& metadata);

/// Reads PE VERSIONINFO copyright metadata strings from a Windows executable path.
[[nodiscard]] CopyrightMetadata ReadExecutableCopyrightMetadata(const std::filesystem::path& exePath);

/// Strips emails, IPv4 addresses, local file paths, secrets, giftcodes, and revenue tokens from text.
[[nodiscard]] std::string RedactSensitiveText(std::string_view input);

/// Filters forbidden context keys (passwords, tokens, giftcodes, cashShopRevenue, emails, paths) and redacts values.
[[nodiscard]] std::map<std::string, std::string> SanitizeIncidentContext(
    const std::map<std::string, std::string>& rawContext);

/// Evaluates whether auto-incident reporting is active, honoring HNMO_DEVELOPER_HUB=off and opt-out env/settings.
[[nodiscard]] bool IsAutoIncidentReportEnabled(
    std::string_view version,
    std::optional<bool> explicitSetting,
    const std::function<std::optional<std::string>(std::string_view)>& getEnv = nullptr);

/// Manages redacted crash handoff files, optional non-blocking transport dispatch, and copyright seal checks.
class CrashTelemetryHandoff
{
public:
    using TransportFn = std::function<bool(std::string_view jsonPayload, std::uint32_t timeoutMs)>;
    using EnvLookupFn = std::function<std::optional<std::string>(std::string_view)>;

    CrashTelemetryHandoff(
        std::filesystem::path logDirectory,
        std::string version,
        std::string installId = "0000000000000000",
        std::optional<bool> explicitSetting = std::nullopt,
        std::uint32_t timeoutMs = kMaxHttpTimeoutMs,
        TransportFn transport = nullptr,
        EnvLookupFn envLookup = nullptr);

    /// Updates target log directory and version once client bootstrap resolves them.
    void Configure(
        const std::filesystem::path& logDirectory,
        std::string version,
        std::string season = "s6",
        std::optional<bool> explicitSetting = std::nullopt);

    /// Returns whether telemetry capture/dispatch is currently permitted.
    [[nodiscard]] bool IsEnabled() const;

    /// Serializes a redacted <= 64 KB JSON incident payload matching the Hub telemetry v1 contract.
    [[nodiscard]] std::string BuildRedactedIncidentJson(
        IncidentCategory category,
        std::string_view severity,
        std::string_view code,
        std::string_view summary,
        const std::map<std::string, std::string>& context = {},
        std::string_view season = "s6",
        std::string_view occurredAtUtc = {}) const;

    /// Records an incident to the Launcher handoff spool (and transport if configured) when enabled.
    bool RecordIncident(
        IncidentCategory category,
        std::string_view severity,
        std::string_view code,
        std::string_view summary,
        const std::map<std::string, std::string>& context = {},
        std::string_view season = "s6");

    /// Writes a redacted HNMO-error.log handoff marker + spooled crash payload (e.g., 0xc0000409 / abort / terminate).
    bool RecordCrashHandoff(
        std::uint32_t exitCode,
        std::string_view phase,
        std::string_view detail,
        std::string_view season = "s6");

    /// Lists spooled JSON handoff file paths created under telemetry-handoff/.
    [[nodiscard]] std::size_t PendingHandoffCount() const;

private:
    bool WriteHandoffArtifactLocked(std::string_view code, std::string_view jsonPayload) const;
    void AppendRedactedErrorLogLocked(std::string_view markerLine) const;

    // Recursive: a fault inside a report runs the crash handler on the same thread.
    mutable std::recursive_mutex m_mutex;
    std::filesystem::path m_logDirectory;
    std::string m_version;
    std::string m_installId;
    std::string m_season{"s6"};
    std::optional<bool> m_explicitSetting;
    std::uint32_t m_timeoutMs{kMaxHttpTimeoutMs};
    TransportFn m_transport;
    EnvLookupFn m_envLookup;
};

/// Verifies copyright metadata against expected digests; fails closed with EN/VI message and security_anomaly on tamper.
[[nodiscard]] SealVerificationResult VerifyCopyrightMetadataSeal(
    const CopyrightMetadata& actual,
    std::string_view expectedBannerSha256 = {},
    std::string_view expectedCompositeSha256 = {},
    CrashTelemetryHandoff* handoff = nullptr,
    std::string_view season = "s6");

/// Verifies the running executable's embedded PE VERSIONINFO seal (on Windows builds with HNMO VERSIONINFO).
[[nodiscard]] SealVerificationResult VerifyRunningExecutableCopyrightSeal(
    CrashTelemetryHandoff* handoff = nullptr,
    std::string_view season = "s6");

/// Tracks runtime f3 03 character-select timeouts, NPC dialog hangs, and >2s gameplay tick stalls.
class ClientIncidentWatchdog
{
public:
    explicit ClientIncidentWatchdog(CrashTelemetryHandoff& handoff);

    void BeginSelectCharacter(std::uint64_t nowMs);
    void CompleteSelectCharacter();

    void BeginNpcDialogWait(std::uint64_t nowMs);
    void CompleteNpcDialogWait();

    bool PollTimeouts(
        std::uint64_t nowMs,
        std::string_view season = "s6",
        std::uint64_t selectCharLimitMs = kDefaultSelectCharTimeoutMs,
        std::uint64_t npcStuckLimitMs = kDefaultNpcStuckTimeoutMs);

    bool RecordFrameDeltaMs(
        std::uint64_t nowMs,
        std::uint64_t deltaMs,
        bool inGameplayWorld,
        std::string_view season = "s6",
        std::uint64_t thresholdMs = kDefaultTickStallThresholdMs);

private:
    CrashTelemetryHandoff& m_handoff;
    mutable std::mutex m_mutex;
    bool m_selectCharPending{false};
    bool m_selectCharReported{false};
    std::uint64_t m_selectCharStartedMs{0};

    bool m_npcWaitPending{false};
    bool m_npcWaitReported{false};
    std::uint64_t m_npcWaitStartedMs{0};

    std::uint64_t m_lastStallReportMs{0};
};

/// Returns process-wide CrashTelemetryHandoff instance used by Main.exe hooks.
CrashTelemetryHandoff& GlobalCrashTelemetryHandoff();

/// Returns process-wide ClientIncidentWatchdog instance used by scene/UI hooks.
ClientIncidentWatchdog& GlobalIncidentWatchdog();

/// Monotonic steady clock milliseconds helper for callers.
[[nodiscard]] std::uint64_t MonotonicNowMs() noexcept;

} // namespace Diagnostics
