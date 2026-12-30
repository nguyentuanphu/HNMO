// <copyright file="DevQaBotStudio.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>
#include <set>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::DevQa
{
inline constexpr std::string_view kDevQaLeaseDomain = "HNMO-DEV-QA-LEASE-V1\n";
inline constexpr std::string_view kDevQaLeaseDomainName = "HNMO-DEV-QA-LEASE-V1";
inline constexpr std::string_view kDevQaFeatureSwitch = "dev-qa:bot-studio";

inline constexpr std::int64_t kTtl24HoursSeconds = 86400;
inline constexpr std::int64_t kTtl7DaysSeconds = 604800;
inline constexpr std::int64_t kClockSkewToleranceSeconds = 300; // 5m tolerance

inline constexpr int kMinVisibleBots = 1;
inline constexpr int kMaxVisibleBotsLimit = 5;
inline constexpr int kMinSwarmBots = 10;
inline constexpr int kMaxSwarmBotsLimit = 50;

inline constexpr std::size_t kMaxRedactedPackets = 10;
inline constexpr std::size_t kMaxFailureScreenshotBytes = 2U * 1024U * 1024U; // 2 MB

enum class DriverRunState : std::uint8_t
{
    Idle,
    Running,
    Paused,
    Stopped,
};

enum class BotScaleMode : std::uint8_t
{
    Visible,
    Swarm,
};

struct VerifiedDevQaLease
{
    std::string leaseId;
    std::string kid;
    std::string devGoogleIdHash;
    std::string targetHostId;
    std::string targetOriginHash;
    std::int64_t ttlSeconds = 0;
    std::int64_t revision = 0;
    std::int64_t issuedAtUnixSeconds = 0;
    std::int64_t expiresAtUnixSeconds = 0;
    std::string nonce;
    int maxVisibleBots = 1;
    int maxSwarmBots = 10;
    bool allowIsolatedTestSpeedMultiplier = false;
    bool revoked = false;
};

struct LeaseVerificationContext
{
    std::string_view expectedKid;
    std::string_view signedInDevGoogleIdHash;
    std::string_view connectedHostId;
    std::string_view connectedOriginHash;
    std::int64_t nowUnixSeconds = 0;
    bool hubSwitchEnabled = false;
    bool serverConfirmedIsolatedTestMode = false;
    std::int64_t minRevision = 0;
    std::set<std::string> revokedLeaseIds;
    std::set<std::string> consumedNonces;
    std::optional<std::filesystem::path> clockHighWaterFilePath;
};

struct LeaseVerificationResult
{
    bool accepted = false;
    std::string errorCode;
    std::optional<VerifiedDevQaLease> lease;
};

struct PacketTraceSample
{
    std::uint16_t opcode = 0;
    bool isClientToServer = true;
    std::size_t byteLength = 0;
    std::int64_t offsetMs = 0;
    std::string rawHexOrPreview;
    bool containsSensitivePayload = false;
};

struct RedactedPacketEntry
{
    std::uint16_t opcode = 0;
    std::string direction; // "C2S" or "S2C"
    std::size_t byteLength = 0;
    std::int64_t offsetMs = 0;
    std::string preview; // Scrubbed with "<redacted>" where sensitive
};

struct QaFinding
{
    std::string severity; // "P0", "P1", "P2"
    std::string code;
    std::string messageEn;
    std::string messageVi;
    int mapId = 0;
    int coordX = 0;
    int coordY = 0;
    std::string screenshotRef;
    std::vector<RedactedPacketEntry> lastPacketsRedacted;
};

struct QaScreenshotAttachment
{
    bool canvasOnly = false;
    std::size_t byteSize = 0;
    std::string mimeType; // "image/webp" or "image/png"
    std::string ref;
};

struct QaRunCounters
{
    int total = 0;
    int passed = 0;
    int failed = 0;
    int p0 = 0;
    int p1 = 0;
    int p2 = 0;
};

struct OverlayViewModel
{
    bool visible = false;
    DriverRunState runState = DriverRunState::Idle;
    int pacingMultiplier = 1; // 1, 2, or 4 (step cadence only)
    int effectiveServerSpeedMultiplier = 1;
    BotScaleMode scaleMode = BotScaleMode::Visible;
    int botCount = 0;
    std::string currentScenarioId;
    int stepIndex = 0;
    int totalSteps = 0;
    QaRunCounters counters{};
    std::int64_t remainingLeaseSeconds = 0;
    std::string titleLabel;
    std::string statusLabel;
    bool emergencyStopVisible = false;
};

/**
 * Hardened Ed25519 lease verifier (HNMO-DEV-QA-LEASE-V1\n) + F9 overlay/driver controller.
 * Strict DEFAULT OFF: invisible & inert unless a signed, non-expired, non-revoked lease passes on load & disk reload.
 */
class DevQaBotDriver
{
public:
    /// Verifies raw JSON envelope bytes + Ed25519 signature (base64url) against publicKeyPem.
    LeaseVerificationResult LoadAndVerifyLeaseEnvelope(
        std::string_view rawEnvelopeJson,
        std::string_view publicKeyPem,
        const LeaseVerificationContext& context);

    /// Re-verifies raw envelope bytes from disk (never accepts unsigned cached JSON).
    LeaseVerificationResult LoadAndVerifyLeaseFromDisk(
        const std::filesystem::path& envelopePath,
        std::string_view publicKeyPem,
        const LeaseVerificationContext& context);

    void PersistClockHighWater(const std::filesystem::path& path, std::int64_t timestampUnixSeconds);
    [[nodiscard]] std::int64_t ReadClockHighWater(const std::filesystem::path& path) const;

    /// Returns false without modifying state unless an active verified lease is held.
    bool HandleToggleHotkeyF9();
    [[nodiscard]] bool HasActiveVerifiedLease() const noexcept { return m_activeLease.has_value(); }
    [[nodiscard]] bool ShouldRenderOverlay() const noexcept { return m_activeLease.has_value() && m_overlayVisible; }

    bool Play();
    bool Pause();
    bool Step();
    void Stop();
    void EmergencyStopAll();

    bool SetPacingMultiplier(int pacingMultiplier);
    bool SetRequestedServerSpeedMultiplier(int multiplier, bool serverConfirmedIsolatedTestMode);
    bool SetScaleConfiguration(BotScaleMode mode, int botCount);
    bool SetFilters(std::optional<int> mapId, std::optional<int> classCode, std::string_view seasonCode);
    void SetScenarioProgress(std::string_view scenarioId, int stepIndex, int totalSteps, const QaRunCounters& counters);

    /// Immediately clears active lease, despawns bots, and hides overlay on revoke/expiry/switch-off.
    bool EnforceLeaseLiveness(
        std::int64_t nowUnixSeconds,
        bool hubSwitchEnabled,
        const std::set<std::string>& revokedLeaseIds);

    [[nodiscard]] DriverRunState RunState() const noexcept { return m_runState; }
    [[nodiscard]] int PacingMultiplier() const noexcept { return m_pacingMultiplier; }
    [[nodiscard]] int EffectiveServerSpeedMultiplier() const noexcept { return m_effectiveServerSpeedMultiplier; }
    [[nodiscard]] BotScaleMode ScaleMode() const noexcept { return m_scaleMode; }
    [[nodiscard]] int ActiveBotCount() const noexcept { return m_activeBotCount; }
    [[nodiscard]] std::optional<int> MapFilter() const noexcept { return m_mapFilter; }
    [[nodiscard]] std::optional<int> ClassFilter() const noexcept { return m_classFilter; }
    [[nodiscard]] std::int64_t ClockHighWaterUnixSeconds() const noexcept { return m_clockHighWaterUnix; }
    [[nodiscard]] const std::optional<VerifiedDevQaLease>& ActiveLease() const noexcept { return m_activeLease; }

    [[nodiscard]] OverlayViewModel BuildOverlayViewModel(std::string_view locale, std::int64_t nowUnixSeconds) const;

    /// Redacts up to 10 most recent packet samples (strips auth/tickets/emails/IPs/chat).
    [[nodiscard]] static std::vector<RedactedPacketEntry> RedactPacketTail(
        const std::vector<PacketTraceSample>& packets);

    /// Scrubs PII/tokens/GitHub URLs from arbitrary message strings before leaving client.
    [[nodiscard]] static std::string ScrubSensitiveText(std::string_view input);

    /// Validates failure screenshot attachment (<= 2 MB, canvas-only, PNG/WebP).
    [[nodiscard]] static bool IsValidFailureScreenshot(const QaScreenshotAttachment& shot) noexcept;

    /// Serializes a private report payload for POST /api/dev-qa/reports (PII scrubbed, zero GitHub links).
    [[nodiscard]] std::optional<std::string> BuildPrivateReportJson(
        std::string_view reportId,
        std::string_view scenarioId,
        std::string_view seasonCode,
        std::string_view buildVersion,
        std::int64_t startedAtUnixSeconds,
        std::int64_t endedAtUnixSeconds,
        const QaRunCounters& counters,
        const std::vector<QaFinding>& findings,
        const std::optional<QaScreenshotAttachment>& screenshot = std::nullopt) const;

private:
    std::optional<VerifiedDevQaLease> m_activeLease;
    std::int64_t m_clockHighWaterUnix = 0;
    std::int64_t m_lastAcceptedRevision = 0;
    std::set<std::string> m_consumedNonces;

    bool m_overlayVisible = false;
    DriverRunState m_runState = DriverRunState::Idle;
    int m_pacingMultiplier = 1;
    int m_effectiveServerSpeedMultiplier = 1;
    BotScaleMode m_scaleMode = BotScaleMode::Visible;
    int m_activeBotCount = 0;
    std::optional<int> m_mapFilter;
    std::optional<int> m_classFilter;
    std::string m_currentScenarioId;
    int m_stepIndex = 0;
    int m_totalSteps = 0;
    QaRunCounters m_counters{};
};

[[nodiscard]] DevQaBotDriver& GlobalDevQaBotDriver();
[[nodiscard]] std::optional<std::int64_t> ParseIsoUtcUnixSeconds(std::string_view isoUtc);
} // namespace GameLogic::DevQa
