#include "doctest.h"

#include "GameLogic/CrossHost/CrossHostArenaGate.h"

#include <string>

namespace
{
constexpr std::int64_t kNowSeconds = 1798588800LL; // 2026-12-30T00:00:00Z

std::string ValidSignature()
{
    return std::string(86, 'A');
}

std::string MakePolicyJson(bool enabled,
                           std::string_view masterState,
                           bool hostOptIn,
                           bool adminEnabled,
                           bool menuVisible,
                           std::string_view rulesMode = "equalized",
                           std::string_view domain = "HNMO-CROSS-HOST-GATE-V1\\n",
                           std::string_view expiresAt = "2026-12-31T00:00:00Z",
                           std::string_view pilotTag = "S6AU")
{
    std::string j = "{";
    j += "\"schemaVersion\":1,";
    j += "\"enabled\":" + std::string(enabled ? "true" : "false") + ",";
    j += "\"hubMasterGateState\":\"" + std::string(masterState) + "\",";
    j += "\"hostOptInEnabled\":" + std::string(hostOptIn ? "true" : "false") + ",";
    j += "\"adminPanelEnabled\":" + std::string(adminEnabled ? "true" : "false") + ",";
    j += "\"clientMenuVisible\":" + std::string(menuVisible ? "true" : "false") + ",";
    j += "\"rulesMode\":\"" + std::string(rulesMode) + "\",";
    j += "\"hubSignedGateEnvelope\":{\"domain\":\"" + std::string(domain) + "\",\"gateState\":\"" +
         std::string(masterState) + "\",\"pilotHostTags\":[\"" + std::string(pilotTag) +
         "\"],\"kid\":\"xha-gate-1\",\"issuedAtUtc\":\"2026-12-29T00:00:00Z\",\"expiresAtUtc\":\"" +
         std::string(expiresAt) + "\",\"signature\":\"" + ValidSignature() + "\"},";
    j += "\"venues\":[{\"venueId\":\"hub-vps-1\",\"venueType\":\"dedicated_hub_linux_vps\","
         "\"displayName\":\"SG Hub Venue\",\"regionCode\":\"ap-southeast\","
         "\"endpointHostPlaceholder\":\"venue.example.invalid\",\"port\":44800,"
         "\"venuePublicKeyFingerprint\":\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\","
         "\"venueKeyDomain\":\"HNMO-CROSS-HOST-VENUE-V1\\n\",\"requiredVerificationTier\":\"hub-managed\","
         "\"active\":true,\"maxConcurrentMatches\":8}]";
    j += "}";
    return j;
}
} // namespace

TEST_CASE("XHA-01 Default CrossHostVenuePolicy fails closed OFF across all 4 layers [gamelogic][cross-host]")
{
    const GameLogic::CrossHost::CrossHostVenuePolicy def;
    CHECK(def.schemaVersion == 1);
    CHECK_FALSE(def.enabled);
    CHECK(def.hubMasterGateState == GameLogic::CrossHost::HubMasterGateState::Off);
    CHECK_FALSE(def.hostOptInEnabled);
    CHECK_FALSE(def.adminPanelEnabled);
    CHECK_FALSE(def.clientMenuVisible);

    const auto decision = GameLogic::CrossHost::EvaluateCrossHostClientGate(def, "S6AU", true, true, kNowSeconds);
    CHECK_FALSE(decision.menuVisible);
    CHECK_FALSE(decision.canJoin);
    CHECK(decision.reasonCode == "hub_master_gate_off");
    CHECK_FALSE(decision.bannerEn.empty());
    CHECK_FALSE(decision.bannerVi.empty());
}

TEST_CASE("XHA-02 Unverified/expired Hub gate, wrong domain, or host opt-out fail closed [gamelogic][cross-host]")
{
    const std::string jsonAllOn = MakePolicyJson(true, "on", true, true, true);
    const auto parsed = GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(jsonAllOn);
    REQUIRE(parsed.has_value());

    // Invalid Hub signature -> refuse & hide menu
    const auto badSig = GameLogic::CrossHost::EvaluateCrossHostClientGate(*parsed, "S6AU", false, true, kNowSeconds);
    CHECK_FALSE(badSig.menuVisible);
    CHECK_FALSE(badSig.canJoin);
    CHECK(badSig.reasonCode == "hub_gate_signature_invalid");

    // Wrong domain string (e.g. reused B1/HVR key) -> refuse
    const auto wrongDomain = GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(
        MakePolicyJson(true, "on", true, true, true, "equalized", "HNMO-B1-POLICY-V1\\n"));
    REQUIRE(wrongDomain.has_value());
    const auto badDomainDec =
        GameLogic::CrossHost::EvaluateCrossHostClientGate(*wrongDomain, "S6AU", true, true, kNowSeconds);
    CHECK_FALSE(badDomainDec.menuVisible);
    CHECK(badDomainDec.reasonCode == "hub_gate_envelope_invalid");

    // Expired Hub envelope -> refuse
    const auto expired = GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(
        MakePolicyJson(true, "on", true, true, true, "equalized", "HNMO-CROSS-HOST-GATE-V1\\n",
                       "2026-12-29T12:00:00Z"));
    REQUIRE(expired.has_value());
    const auto expDec = GameLogic::CrossHost::EvaluateCrossHostClientGate(*expired, "S6AU", true, true, kNowSeconds);
    CHECK_FALSE(expDec.menuVisible);
    CHECK(expDec.reasonCode == "hub_gate_envelope_expired");

    // Pilot allowlist blocks unlisted host, allows listed host
    const auto pilot = GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(
        MakePolicyJson(true, "pilot", true, true, true, "equalized", "HNMO-CROSS-HOST-GATE-V1\\n",
                       "2026-12-31T00:00:00Z", "S6AU"));
    REQUIRE(pilot.has_value());
    CHECK(GameLogic::CrossHost::EvaluateCrossHostClientGate(*pilot, "S9EU", true, true, kNowSeconds).reasonCode ==
          "host_not_in_pilot_allowlist");

    // Host opt-out refuses even when Hub gate is ON
    const auto hostOff = GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(
        MakePolicyJson(true, "on", false, true, true));
    REQUIRE(hostOff.has_value());
    CHECK(GameLogic::CrossHost::EvaluateCrossHostClientGate(*hostOff, "S6AU", true, true, kNowSeconds).reasonCode ==
          "host_opt_out");

    // Raw IPv4 literal or out-of-range port in venue policy fails parsing
    std::string err;
    const std::string badIpv4 =
        "{\"schemaVersion\":1,\"hubMasterGateState\":\"off\",\"venues\":[{\"venueId\":\"v1\","
        "\"venueType\":\"dedicated_hub_linux_vps\",\"displayName\":\"V1\",\"regionCode\":\"ap-southeast\","
        "\"endpointHostPlaceholder\":\"203.0.113.5\",\"port\":44800,"
        "\"venuePublicKeyFingerprint\":\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\","
        "\"venueKeyDomain\":\"HNMO-CROSS-HOST-VENUE-V1\\n\",\"requiredVerificationTier\":\"hub-managed\","
        "\"active\":true,\"maxConcurrentMatches\":4}]}";
    CHECK_FALSE(GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(badIpv4, &err).has_value());
    CHECK(err == "invalid_venue_security_fields");
}

TEST_CASE("XHA-03 Player disclaimer consent EN/VI blocks first join until accepted with version+UTC [gamelogic][cross-host]")
{
    const auto allOn = GameLogic::CrossHost::ParseCrossHostVenuePolicyJson(MakePolicyJson(true, "on", true, true, true));
    REQUIRE(allOn.has_value());

    GameLogic::CrossHost::CrossHostPlayerConsentState consent;
    const auto needDisclaimer =
        GameLogic::CrossHost::EvaluateCrossHostClientGate(*allOn, "S6AU", true, true, kNowSeconds, consent);
    CHECK(needDisclaimer.menuVisible);
    CHECK_FALSE(needDisclaimer.canJoin);
    CHECK(needDisclaimer.requiresDisclaimerAcceptance);
    CHECK(needDisclaimer.reasonCode == "player_disclaimer_required");

    const auto text = GameLogic::CrossHost::GetCrossHostPlayerDisclaimer();
    CHECK(text.version == GameLogic::CrossHost::kCurrentPlayerDisclaimerVersion);
    CHECK_FALSE(text.titleEn.empty());
    CHECK_FALSE(text.titleVi.empty());
    CHECK_FALSE(text.bodyEn.empty());
    CHECK_FALSE(text.bodyVi.empty());
    CHECK(text.bodyEn.find("github") == std::string::npos);
    CHECK(text.bodyVi.find("github") == std::string::npos);

    // Invalid timestamp rejected
    CHECK_FALSE(GameLogic::CrossHost::AcceptCrossHostDisclaimer(consent, "not-a-timestamp"));
    CHECK_FALSE(consent.IsAcceptedForVersion());

    // Valid acceptance unlocks join and round-trips through JSON cleanly
    CHECK(GameLogic::CrossHost::AcceptCrossHostDisclaimer(consent, "2026-12-30T00:00:00Z"));
    CHECK(consent.consentVersion == 1);
    CHECK(consent.acceptedAtUtc == "2026-12-30T00:00:00Z");

    const std::string saved = GameLogic::CrossHost::SerializeConsentStateJson(consent);
    const auto reloaded = GameLogic::CrossHost::ParseConsentStateJson(saved);
    CHECK(reloaded.IsAcceptedForVersion());

    const auto allowed =
        GameLogic::CrossHost::EvaluateCrossHostClientGate(*allOn, "S6AU", true, true, kNowSeconds, reloaded);
    CHECK(allowed.menuVisible);
    CHECK(allowed.canJoin);
    CHECK_FALSE(allowed.requiresDisclaimerAcceptance);
    CHECK(allowed.reasonCode == "allowed");

    GameLogic::CrossHost::ResetCrossHostDisclaimerConsent(consent);
    CHECK_FALSE(consent.IsAcceptedForVersion());
}
