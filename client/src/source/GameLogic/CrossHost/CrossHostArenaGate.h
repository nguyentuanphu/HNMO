// <copyright file="CrossHostArenaGate.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::CrossHost
{
inline constexpr std::string_view kCrossHostGateDomain = "HNMO-CROSS-HOST-GATE-V1\n";
inline constexpr std::string_view kCrossHostVenueDomain = "HNMO-CROSS-HOST-VENUE-V1\n";
inline constexpr std::string_view kCrossHostStatCapDomain = "HNMO-CROSS-HOST-STATCAP-V1\n";
inline constexpr int kCurrentPlayerDisclaimerVersion = 1;
inline constexpr int kMinVenuePort = 1024;
inline constexpr int kMaxVenuePort = 49151;
inline constexpr std::int64_t kMaxIssuedClockSkewSeconds = 60;

enum class HubMasterGateState : std::uint8_t
{
    Off,
    Pilot,
    On,
};

enum class CrossHostRulesMode : std::uint8_t
{
    Equalized,
    CappedOpen,
};

enum class CrossHostVenueType : std::uint8_t
{
    DedicatedHubLinuxVps,
    VerifiedHostVenue,
};

struct HubSignedGateEnvelope
{
    std::string domain;
    HubMasterGateState gateState = HubMasterGateState::Off;
    std::vector<std::string> pilotHostTags;
    std::string kid;
    std::string issuedAtUtc;
    std::string expiresAtUtc;
    std::string signature;
};

struct CrossHostVenueInfo
{
    std::string venueId;
    CrossHostVenueType venueType = CrossHostVenueType::DedicatedHubLinuxVps;
    std::string displayName;
    std::string regionCode;
    std::string endpointHostPlaceholder;
    int port = 0;
    std::string venuePublicKeyFingerprint;
    std::string venueKeyDomain;
    std::string requiredVerificationTier;
    bool active = false;
    int maxConcurrentMatches = 1;
};

struct CappedOpenStatCap
{
    int maxLevel = 400;
    int maxMasterLevel = 0;
    int maxStatPerAttribute = 100;
    int maxTotalStats = 400;
    int maxItemLevel = 0;
    int maxExcellentOptions = 0;
    int maxWingTier = 0;
    int maxSocketLevel = 0;
    std::string capId;
    std::string capDomain;
    std::string capKid;
    std::string capIssuedAtUtc;
    std::string capExpiresAtUtc;
    std::string capSignature;
};

/// 4-layer fail-closed Cross-Host Arena policy. Every layer defaults strictly OFF.
struct CrossHostVenuePolicy
{
    int schemaVersion = 1;
    bool enabled = false;                                       // Layer 1 Hub kill-switch (default OFF)
    HubMasterGateState hubMasterGateState = HubMasterGateState::Off; // Layer 1 state (default off)
    bool hostOptInEnabled = false;                              // Layer 2 Host switch (default OFF)
    bool adminPanelEnabled = false;                             // Layer 3 Admin UI flag (default OFF)
    bool clientMenuVisible = false;                             // Layer 4 Client visibility (default OFF)
    std::optional<HubSignedGateEnvelope> hubSignedGateEnvelope;
    std::vector<CrossHostVenueInfo> venues;
    CrossHostRulesMode rulesMode = CrossHostRulesMode::Equalized;
    std::optional<CappedOpenStatCap> cappedOpenConfig;
    std::int64_t revision = 0;
};

/// First-time player disclaimer consent persisted locally on desktop client.
struct CrossHostPlayerConsentState
{
    bool accepted = false;
    int consentVersion = 0;
    std::string acceptedAtUtc;

    [[nodiscard]] bool IsAcceptedForVersion(int requiredVersion = kCurrentPlayerDisclaimerVersion) const;
};

struct CrossHostDisclaimerText
{
    int version = kCurrentPlayerDisclaimerVersion;
    std::string titleEn;
    std::string titleVi;
    std::string bodyEn;
    std::string bodyVi;
    std::string acceptLabelEn;
    std::string acceptLabelVi;
};

struct CrossHostClientDecision
{
    bool menuVisible = false;
    bool canJoin = false;
    bool requiresDisclaimerAcceptance = true;
    std::string reasonCode = "gate_default_off";
    std::string bannerEn;
    std::string bannerVi;
};

/// Parses a UTC ISO-8601 timestamp ("YYYY-MM-DDTHH:MM:SSZ" or ".sssZ") to Unix seconds; nullopt if invalid.
[[nodiscard]] std::optional<std::int64_t> ParseUtcIsoSeconds(std::string_view timestamp);

/// Rejects dotted-quad IPv4 literals and unsafe hostnames; accepts DNS names or `<placeholder>` tokens.
[[nodiscard]] bool IsValidEndpointHostOrPlaceholder(std::string_view host);

/// Parses `cross-host-venue-policy.v1` JSON fail-closed (nullopt on malformed or unsafe input).
[[nodiscard]] std::optional<CrossHostVenuePolicy> ParseCrossHostVenuePolicyJson(std::string_view jsonText,
                                                                                std::string* errorOut = nullptr);

/// Evaluates all 4 fail-closed layers (Hub master gate + signed envelope + Host opt-in + Admin + Client + rules).
[[nodiscard]] CrossHostClientDecision EvaluateCrossHostClientGate(const CrossHostVenuePolicy& policy,
                                                                  std::string_view currentHostTag,
                                                                  bool hubEnvelopeSignatureVerified,
                                                                  bool capSignatureVerified,
                                                                  std::int64_t nowUtcSeconds,
                                                                  const CrossHostPlayerConsentState& consent = {});

/// Records first-time player disclaimer acceptance with strict UTC timestamp and current consentVersion.
[[nodiscard]] bool AcceptCrossHostDisclaimer(CrossHostPlayerConsentState& state, std::string_view acceptedAtUtc);

/// Clears player disclaimer acceptance.
void ResetCrossHostDisclaimerConsent(CrossHostPlayerConsentState& state);

/// Returns EN/VI first-time Player Disclaimer copy (0 GitHub links, read-only exhibition clarity).
[[nodiscard]] CrossHostDisclaimerText GetCrossHostPlayerDisclaimer();

/// Serializes and parses player disclaimer consent JSON cleanly.
[[nodiscard]] std::string SerializeConsentStateJson(const CrossHostPlayerConsentState& state);
[[nodiscard]] CrossHostPlayerConsentState ParseConsentStateJson(std::string_view jsonText);
} // namespace GameLogic::CrossHost
