// <copyright file="CrossHostArenaGate.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/CrossHost/CrossHostArenaGate.h"

#include "json.hpp"

#include <algorithm>

namespace GameLogic::CrossHost
{
namespace
{
using nlohmann::json;

bool IsDigits(std::string_view s)
{
    return !s.empty() && std::all_of(s.begin(), s.end(), [](unsigned char ch) { return ch >= '0' && ch <= '9'; });
}

int ParseIntRange(std::string_view s, int minVal, int maxVal, bool& ok)
{
    if (!IsDigits(s))
    {
        ok = false;
        return 0;
    }
    int v = 0;
    for (char ch : s)
        v = v * 10 + (ch - '0');
    if (v < minVal || v > maxVal)
    {
        ok = false;
        return 0;
    }
    return v;
}

std::int64_t DaysFromCivil(int y, unsigned m, unsigned d)
{
    y -= m <= 2;
    const int era = (y >= 0 ? y : y - 399) / 400;
    const unsigned yoe = static_cast<unsigned>(y - era * 400);
    const unsigned doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
    const unsigned doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    return static_cast<std::int64_t>(era) * 146097 + static_cast<std::int64_t>(doe) - 719468;
}

bool IsValidKeyId(std::string_view kid)
{
    if (kid.size() < 3 || kid.size() > 48)
        return false;
    const auto first = static_cast<unsigned char>(kid.front());
    if (!((first >= 'a' && first <= 'z') || (first >= '0' && first <= '9')))
        return false;
    return std::all_of(kid.begin(), kid.end(), [](unsigned char ch) {
        return (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '.' || ch == '_' || ch == '-';
    });
}

bool IsValidBase64UrlSig(std::string_view sig)
{
    if (sig.size() < 86 || sig.size() > 88)
        return false;
    return std::all_of(sig.begin(), sig.end(), [](unsigned char ch) {
        return (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-' ||
               ch == '_';
    });
}

bool IsValidSafeSlug(std::string_view slug)
{
    if (slug.size() < 3 || slug.size() > 48)
        return false;
    const auto first = static_cast<unsigned char>(slug.front());
    if (!((first >= 'a' && first <= 'z') || (first >= '0' && first <= '9')))
        return false;
    return std::all_of(slug.begin(), slug.end(), [](unsigned char ch) {
        return (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
    });
}

bool IsValidHostTag(std::string_view tag)
{
    if (tag.size() < 2 || tag.size() > 12)
        return false;
    const auto first = static_cast<unsigned char>(tag.front());
    if (!((first >= 'A' && first <= 'Z') || (first >= '0' && first <= '9')))
        return false;
    return std::all_of(tag.begin(), tag.end(), [](unsigned char ch) {
        return (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '-';
    });
}

bool IsValidLowerSha256(std::string_view hex)
{
    return hex.size() == 64 && std::all_of(hex.begin(), hex.end(), [](unsigned char ch) {
               return (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
           });
}

std::optional<HubMasterGateState> ParseGateState(std::string_view s)
{
    if (s == "off")
        return HubMasterGateState::Off;
    if (s == "pilot")
        return HubMasterGateState::Pilot;
    if (s == "on")
        return HubMasterGateState::On;
    return std::nullopt;
}

bool IsIpv4Literal(std::string_view s)
{
    int parts = 0;
    std::size_t pos = 0;
    while (pos <= s.size())
    {
        const std::size_t dot = s.find('.', pos);
        const std::string_view seg = (dot == std::string_view::npos) ? s.substr(pos) : s.substr(pos, dot - pos);
        if (seg.empty() || seg.size() > 3 || !IsDigits(seg))
            return false;
        bool ok = true;
        (void)ParseIntRange(seg, 0, 255, ok);
        if (!ok)
            return false;
        ++parts;
        if (dot == std::string_view::npos)
            break;
        pos = dot + 1;
    }
    return parts == 4;
}

CrossHostClientDecision Refuse(std::string_view code, std::string_view en, std::string_view vi,
                               bool menuVisible = false, bool needsConsent = true)
{
    CrossHostClientDecision out;
    out.menuVisible = menuVisible;
    out.canJoin = false;
    out.requiresDisclaimerAcceptance = needsConsent;
    out.reasonCode = std::string(code);
    out.bannerEn = std::string(en);
    out.bannerVi = std::string(vi);
    return out;
}
} // namespace

bool CrossHostPlayerConsentState::IsAcceptedForVersion(int requiredVersion) const
{
    return accepted && consentVersion >= requiredVersion && ParseUtcIsoSeconds(acceptedAtUtc).has_value();
}

std::optional<std::int64_t> ParseUtcIsoSeconds(std::string_view ts)
{
    if (ts.size() < 20 || ts.size() > 24 || ts.back() != 'Z')
        return std::nullopt;
    if (ts[4] != '-' || ts[7] != '-' || ts[10] != 'T' || ts[13] != ':' || ts[16] != ':')
        return std::nullopt;
    if (ts.size() > 20)
    {
        if (ts[19] != '.' || !IsDigits(ts.substr(20, ts.size() - 21)))
            return std::nullopt;
    }

    bool ok = true;
    const int year = ParseIntRange(ts.substr(0, 4), 1970, 2100, ok);
    const int month = ParseIntRange(ts.substr(5, 2), 1, 12, ok);
    const int day = ParseIntRange(ts.substr(8, 2), 1, 31, ok);
    const int hour = ParseIntRange(ts.substr(11, 2), 0, 23, ok);
    const int minute = ParseIntRange(ts.substr(14, 2), 0, 59, ok);
    const int second = ParseIntRange(ts.substr(17, 2), 0, 59, ok);
    if (!ok)
        return std::nullopt;

    const std::int64_t days = DaysFromCivil(year, static_cast<unsigned>(month), static_cast<unsigned>(day));
    return days * 86400LL + hour * 3600LL + minute * 60LL + second;
}

bool IsValidEndpointHostOrPlaceholder(std::string_view host)
{
    if (host.empty() || host.size() > 253 || IsIpv4Literal(host))
        return false;

    if (host.front() == '<' && host.back() == '>')
    {
        if (host.size() < 4 || host.size() > 51)
            return false;
        const std::string_view inner = host.substr(1, host.size() - 2);
        const auto first = static_cast<unsigned char>(inner.front());
        if (!(first >= 'a' && first <= 'z'))
            return false;
        return std::all_of(inner.begin(), inner.end(), [](unsigned char ch) {
            return (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-';
        });
    }

    std::size_t pos = 0;
    std::string_view lastLabel;
    while (pos <= host.size())
    {
        const std::size_t dot = host.find('.', pos);
        const std::string_view label = (dot == std::string_view::npos) ? host.substr(pos) : host.substr(pos, dot - pos);
        if (label.empty() || label.size() > 63 || label.front() == '-' || label.back() == '-')
            return false;
        const bool labelValid = std::all_of(label.begin(), label.end(), [](unsigned char ch) {
            return (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-';
        });
        if (!labelValid)
            return false;
        lastLabel = label;
        if (dot == std::string_view::npos)
            break;
        pos = dot + 1;
    }

    return !lastLabel.empty() && static_cast<unsigned char>(lastLabel.front()) >= 'a' &&
           static_cast<unsigned char>(lastLabel.front()) <= 'z';
}

std::optional<CrossHostVenuePolicy> ParseCrossHostVenuePolicyJson(std::string_view jsonText, std::string* errorOut)
{
    json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        if (errorOut)
            *errorOut = "invalid_json";
        return std::nullopt;
    }

    if (!parsed.contains("schemaVersion") || !parsed["schemaVersion"].is_number_integer() ||
        parsed["schemaVersion"].get<int>() != 1)
    {
        if (errorOut)
            *errorOut = "invalid_schema_version";
        return std::nullopt;
    }

    if (!parsed.contains("hubMasterGateState") || !parsed["hubMasterGateState"].is_string())
    {
        if (errorOut)
            *errorOut = "missing_master_gate_state";
        return std::nullopt;
    }
    const auto gateState = ParseGateState(parsed["hubMasterGateState"].get<std::string>());
    if (!gateState)
    {
        if (errorOut)
            *errorOut = "invalid_master_gate_state";
        return std::nullopt;
    }

    CrossHostVenuePolicy policy;
    policy.schemaVersion = 1;
    policy.enabled = parsed.value("enabled", false);
    policy.hubMasterGateState = *gateState;
    policy.hostOptInEnabled = parsed.value("hostOptInEnabled", false);
    policy.adminPanelEnabled = parsed.value("adminPanelEnabled", false);
    policy.clientMenuVisible = parsed.value("clientMenuVisible", false);
    policy.revision = parsed.value("revision", static_cast<std::int64_t>(0));

    if (const auto rmIt = parsed.find("rulesMode"); rmIt != parsed.end() && rmIt->is_string())
    {
        const std::string rm = rmIt->get<std::string>();
        if (rm == "equalized")
            policy.rulesMode = CrossHostRulesMode::Equalized;
        else if (rm == "capped_open")
            policy.rulesMode = CrossHostRulesMode::CappedOpen;
        else
        {
            if (errorOut)
                *errorOut = "invalid_rules_mode";
            return std::nullopt;
        }
    }

    if (const auto envIt = parsed.find("hubSignedGateEnvelope"); envIt != parsed.end() && envIt->is_object())
    {
        const json& e = *envIt;
        const auto envState = ParseGateState(e.value("gateState", std::string()));
        if (!envState)
        {
            if (errorOut)
                *errorOut = "invalid_envelope_gate_state";
            return std::nullopt;
        }
        HubSignedGateEnvelope env;
        env.domain = e.value("domain", std::string());
        env.gateState = *envState;
        env.kid = e.value("kid", std::string());
        env.issuedAtUtc = e.value("issuedAtUtc", std::string());
        env.expiresAtUtc = e.value("expiresAtUtc", std::string());
        env.signature = e.value("signature", std::string());
        if (e.contains("pilotHostTags") && e["pilotHostTags"].is_array())
        {
            for (const auto& t : e["pilotHostTags"])
            {
                if (!t.is_string() || !IsValidHostTag(t.get<std::string>()))
                {
                    if (errorOut)
                        *errorOut = "invalid_pilot_host_tag";
                    return std::nullopt;
                }
                env.pilotHostTags.push_back(t.get<std::string>());
            }
        }
        policy.hubSignedGateEnvelope = std::move(env);
    }

    if (const auto venuesIt = parsed.find("venues"); venuesIt != parsed.end() && venuesIt->is_array())
    {
        for (const auto& v : *venuesIt)
        {
            if (!v.is_object())
            {
                if (errorOut)
                    *errorOut = "invalid_venue_entry";
                return std::nullopt;
            }
            CrossHostVenueInfo venue;
            venue.venueId = v.value("venueId", std::string());
            const std::string vtype = v.value("venueType", std::string());
            venue.displayName = v.value("displayName", std::string());
            venue.regionCode = v.value("regionCode", std::string());
            venue.endpointHostPlaceholder = v.value("endpointHostPlaceholder", std::string());
            venue.port = v.value("port", 0);
            venue.venuePublicKeyFingerprint = v.value("venuePublicKeyFingerprint", std::string());
            venue.venueKeyDomain = v.value("venueKeyDomain", std::string());
            venue.requiredVerificationTier = v.value("requiredVerificationTier", std::string());
            venue.active = v.value("active", false);
            venue.maxConcurrentMatches = v.value("maxConcurrentMatches", 1);

            if (!IsValidSafeSlug(venue.venueId) || !IsValidEndpointHostOrPlaceholder(venue.endpointHostPlaceholder) ||
                venue.port < kMinVenuePort || venue.port > kMaxVenuePort ||
                venue.venueKeyDomain != kCrossHostVenueDomain || !IsValidLowerSha256(venue.venuePublicKeyFingerprint))
            {
                if (errorOut)
                    *errorOut = "invalid_venue_security_fields";
                return std::nullopt;
            }

            if (vtype == "dedicated_hub_linux_vps")
            {
                venue.venueType = CrossHostVenueType::DedicatedHubLinuxVps;
                if (venue.requiredVerificationTier != "hub-managed")
                {
                    if (errorOut)
                        *errorOut = "dedicated_venue_requires_hub_managed";
                    return std::nullopt;
                }
            }
            else if (vtype == "verified_host_venue")
            {
                venue.venueType = CrossHostVenueType::VerifiedHostVenue;
                if (venue.requiredVerificationTier != "owner-verified")
                {
                    if (errorOut)
                        *errorOut = "community_venue_requires_owner_verified";
                    return std::nullopt;
                }
            }
            else
            {
                if (errorOut)
                    *errorOut = "invalid_venue_type";
                return std::nullopt;
            }
            policy.venues.push_back(std::move(venue));
        }
    }

    if (const auto capIt = parsed.find("cappedOpenConfig"); capIt != parsed.end() && capIt->is_object())
    {
        const json& c = *capIt;
        CappedOpenStatCap cap;
        cap.maxLevel = c.value("maxLevel", 0);
        cap.maxMasterLevel = c.value("maxMasterLevel", 0);
        cap.maxStatPerAttribute = c.value("maxStatPerAttribute", 0);
        cap.maxTotalStats = c.value("maxTotalStats", 0);
        cap.maxItemLevel = c.value("maxItemLevel", 0);
        cap.maxExcellentOptions = c.value("maxExcellentOptions", 0);
        cap.maxWingTier = c.value("maxWingTier", 0);
        cap.maxSocketLevel = c.value("maxSocketLevel", 0);
        cap.capId = c.value("capId", std::string());
        cap.capDomain = c.value("capDomain", std::string());
        cap.capKid = c.value("capKid", std::string());
        cap.capIssuedAtUtc = c.value("capIssuedAtUtc", std::string());
        cap.capExpiresAtUtc = c.value("capExpiresAtUtc", std::string());
        cap.capSignature = c.value("capSignature", std::string());
        policy.cappedOpenConfig = std::move(cap);
    }

    return policy;
}

CrossHostClientDecision EvaluateCrossHostClientGate(const CrossHostVenuePolicy& policy,
                                                      std::string_view currentHostTag,
                                                      bool hubEnvelopeSignatureVerified,
                                                      bool capSignatureVerified,
                                                      std::int64_t nowUtcSeconds,
                                                      const CrossHostPlayerConsentState& consent)
{
    const bool consentOk = consent.IsAcceptedForVersion(kCurrentPlayerDisclaimerVersion);

    if (policy.schemaVersion != 1)
    {
        return Refuse("invalid_schema_version",
                      "Cross-Host Arena is disabled (invalid policy schema version).",
                      "Đấu trường liên server đang tắt (phiên bản chính sách không hợp lệ).",
                      false, !consentOk);
    }

    if (!policy.enabled || policy.hubMasterGateState == HubMasterGateState::Off)
    {
        return Refuse("hub_master_gate_off",
                      "Cross-Host Arena is disabled by the Hub.",
                      "Đấu trường liên server hiện đang tắt từ hệ thống Hub.",
                      false, !consentOk);
    }

    if (!policy.hubSignedGateEnvelope.has_value() || !hubEnvelopeSignatureVerified)
    {
        return Refuse("hub_gate_signature_invalid",
                      "Cross-Host Arena is disabled until Hub gate signature verifies.",
                      "Đấu trường liên server bị khóa vì chữ ký xác thực Hub không hợp lệ.",
                      false, !consentOk);
    }

    const HubSignedGateEnvelope& env = *policy.hubSignedGateEnvelope;
    if (env.domain != kCrossHostGateDomain || !IsValidKeyId(env.kid) || !IsValidBase64UrlSig(env.signature) ||
        env.gateState != policy.hubMasterGateState)
    {
        return Refuse("hub_gate_envelope_invalid",
                      "Cross-Host Arena is disabled (invalid Hub gate envelope).",
                      "Đấu trường liên server bị khóa (gói xác thực Hub không hợp lệ).",
                      false, !consentOk);
    }

    const auto issuedSec = ParseUtcIsoSeconds(env.issuedAtUtc);
    const auto expiresSec = ParseUtcIsoSeconds(env.expiresAtUtc);
    if (!issuedSec || !expiresSec || *expiresSec <= *issuedSec ||
        nowUtcSeconds + kMaxIssuedClockSkewSeconds < *issuedSec || nowUtcSeconds >= *expiresSec)
    {
        return Refuse("hub_gate_envelope_expired",
                      "Cross-Host Arena authorization expired; reconnect to Hub.",
                      "Quyền mở Đấu trường liên server đã hết hạn; vui lòng kết nối lại Hub.",
                      false, !consentOk);
    }

    if (policy.hubMasterGateState == HubMasterGateState::Pilot)
    {
        const bool listed = std::find(env.pilotHostTags.begin(), env.pilotHostTags.end(), currentHostTag) !=
                            env.pilotHostTags.end();
        if (!listed)
        {
            return Refuse("host_not_in_pilot_allowlist",
                          "Cross-Host Arena pilot is not enabled for this server.",
                          "Đấu trường liên server thử nghiệm chưa mở cho máy chủ này.",
                          false, !consentOk);
        }
    }

    if (!policy.hostOptInEnabled)
    {
        return Refuse("host_opt_out",
                      "This server host has disabled Cross-Host Arena.",
                      "Chủ máy chủ hiện đang tắt Đấu trường liên server.",
                      false, !consentOk);
    }

    if (!policy.adminPanelEnabled || !policy.clientMenuVisible)
    {
        return Refuse("client_menu_hidden",
                      "Cross-Host Arena menu is disabled for this client.",
                      "Menu Đấu trường liên server hiện đang ẩn cho máy khách này.",
                      false, !consentOk);
    }

    if (policy.rulesMode == CrossHostRulesMode::CappedOpen)
    {
        if (!policy.cappedOpenConfig.has_value() || !capSignatureVerified)
        {
            return Refuse("capped_open_signature_missing",
                          "Capped-Open rules require a valid Hub-signed Stat Cap.",
                          "Chế độ Capped-Open yêu cầu giới hạn chỉ số có chữ ký Hub hợp lệ.",
                          false, !consentOk);
        }
        const CappedOpenStatCap& cap = *policy.cappedOpenConfig;
        const auto capIssued = ParseUtcIsoSeconds(cap.capIssuedAtUtc);
        const auto capExpires = ParseUtcIsoSeconds(cap.capExpiresAtUtc);
        if (cap.capDomain != kCrossHostStatCapDomain || !IsValidSafeSlug(cap.capId) || !IsValidKeyId(cap.capKid) ||
            !IsValidBase64UrlSig(cap.capSignature) || !capIssued || !capExpires || *capExpires <= *capIssued ||
            nowUtcSeconds >= *capExpires)
        {
            return Refuse("capped_open_cap_invalid",
                          "Cross-Host Stat Cap expired or invalid.",
                          "Giới hạn chỉ số liên server đã hết hạn hoặc không hợp lệ.",
                          false, !consentOk);
        }
    }

    if (!consentOk)
    {
        CrossHostClientDecision out;
        out.menuVisible = true;
        out.canJoin = false;
        out.requiresDisclaimerAcceptance = true;
        out.reasonCode = "player_disclaimer_required";
        out.bannerEn = "Accept the Cross-Host Arena notice before entering a match.";
        out.bannerVi = "Vui lòng đọc và đồng ý thông báo Đấu trường liên server trước khi tham gia.";
        return out;
    }

    CrossHostClientDecision ready;
    ready.menuVisible = true;
    ready.canJoin = true;
    ready.requiresDisclaimerAcceptance = false;
    ready.reasonCode = "allowed";
    ready.bannerEn = "Cross-Host Arena exhibition ready (read-only clone, no origin changes).";
    ready.bannerVi = "Đấu trường liên server đã sẵn sàng (bản sao chỉ đọc, không thay đổi dữ liệu gốc).";
    return ready;
}

bool AcceptCrossHostDisclaimer(CrossHostPlayerConsentState& state, std::string_view acceptedAtUtc)
{
    if (!ParseUtcIsoSeconds(acceptedAtUtc).has_value())
        return false;

    state.accepted = true;
    state.consentVersion = kCurrentPlayerDisclaimerVersion;
    state.acceptedAtUtc = std::string(acceptedAtUtc);
    return true;
}

void ResetCrossHostDisclaimerConsent(CrossHostPlayerConsentState& state)
{
    state.accepted = false;
    state.consentVersion = 0;
    state.acceptedAtUtc.clear();
}

CrossHostDisclaimerText GetCrossHostPlayerDisclaimer()
{
    return {
        kCurrentPlayerDisclaimerVersion,
        "Cross-Host Exhibition Arena Notice",
        "Thông báo Đấu trường Giao lưu Liên Server",
        "Matches run on a temporary read-only character copy at an isolated exhibition venue. "
        "No items, Zen, Coins, XP, or stats ever move back to your home server, and leaderboards are display-only.",
        "Trận đấu chạy trên bản sao nhân vật tạm thời chỉ đọc tại đấu trường độc lập. "
        "Không có vật phẩm, Zen, Coin, kinh nghiệm hay chỉ số nào được chuyển về máy chủ gốc, và bảng xếp hạng chỉ để hiển thị.",
        "I Understand & Continue",
        "Tôi đã hiểu & Tiếp tục",
    };
}

std::string SerializeConsentStateJson(const CrossHostPlayerConsentState& state)
{
    json obj = {
        {"accepted", state.accepted},
        {"consentVersion", state.consentVersion},
        {"acceptedAtUtc", state.acceptedAtUtc},
    };
    return obj.dump();
}

CrossHostPlayerConsentState ParseConsentStateJson(std::string_view jsonText)
{
    CrossHostPlayerConsentState state;
    json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
        return state;

    const bool accepted = parsed.value("accepted", false);
    const int version = parsed.value("consentVersion", 0);
    const std::string acceptedAt = parsed.value("acceptedAtUtc", std::string());
    if (!accepted || version < 1 || !ParseUtcIsoSeconds(acceptedAt).has_value())
        return state;

    state.accepted = true;
    state.consentVersion = version;
    state.acceptedAtUtc = acceptedAt;
    return state;
}
} // namespace GameLogic::CrossHost
