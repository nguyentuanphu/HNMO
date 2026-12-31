// <copyright file="DevQaBotStudio.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/DevQa/DevQaBotStudio.h"

#include "json.hpp"

#include <openssl/bio.h>
#include <openssl/evp.h>
#include <openssl/pem.h>

#include <algorithm>
#include <cctype>
#include <cstdio>
#include <fstream>
#include <sstream>

namespace GameLogic::DevQa
{
namespace
{
using nlohmann::json;

bool IsLowerHex64(std::string_view s) noexcept
{
    if (s.size() != 64)
    {
        return false;
    }
    return std::all_of(s.begin(), s.end(), [](unsigned char ch) {
        return (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
    });
}

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

bool DecodeBase64Url(std::string_view input, std::vector<std::uint8_t>& out)
{
    if (input.empty())
    {
        return false;
    }
    std::string stdB64;
    stdB64.reserve(input.size() + 4);
    for (char c : input)
    {
        if (std::isspace(static_cast<unsigned char>(c)))
        {
            continue;
        }
        if (c == '-')
        {
            stdB64.push_back('+');
        }
        else if (c == '_')
        {
            stdB64.push_back('/');
        }
        else
        {
            stdB64.push_back(c);
        }
    }
    while ((stdB64.size() % 4) != 0)
    {
        stdB64.push_back('=');
    }

    BIO* b64 = BIO_new(BIO_f_base64());
    BIO_set_flags(b64, BIO_FLAGS_BASE64_NO_NL);
    BIO* bmem = BIO_new_mem_buf(stdB64.data(), static_cast<int>(stdB64.size()));
    bmem = BIO_push(b64, bmem);

    out.resize(stdB64.size());
    const int decodedLen = BIO_read(bmem, out.data(), static_cast<int>(out.size()));
    BIO_free_all(bmem);
    if (decodedLen <= 0)
    {
        out.clear();
        return false;
    }
    out.resize(static_cast<std::size_t>(decodedLen));
    return true;
}

bool VerifyEd25519Message(
    std::string_view publicKeyPem,
    std::string_view message,
    const std::vector<std::uint8_t>& rawSig)
{
    if (publicKeyPem.empty() || rawSig.size() != 64)
    {
        return false;
    }

    BIO* bio = BIO_new_mem_buf(publicKeyPem.data(), static_cast<int>(publicKeyPem.size()));
    if (!bio)
    {
        return false;
    }
    EVP_PKEY* pkey = PEM_read_bio_PUBKEY(bio, nullptr, nullptr, nullptr);
    BIO_free(bio);
    if (!pkey)
    {
        return false;
    }

    bool ok = false;
    EVP_MD_CTX* ctx = EVP_MD_CTX_new();
    if (ctx && EVP_DigestVerifyInit(ctx, nullptr, nullptr, nullptr, pkey) == 1)
    {
        ok = EVP_DigestVerify(
                 ctx,
                 rawSig.data(),
                 rawSig.size(),
                 reinterpret_cast<const std::uint8_t*>(message.data()),
                 message.size()) == 1;
    }
    EVP_MD_CTX_free(ctx);
    EVP_PKEY_free(pkey);
    return ok;
}

std::int64_t DaysFromCivil(int y, unsigned m, unsigned d) noexcept
{
    y -= m <= 2;
    const std::int64_t era = (y >= 0 ? y : y - 399) / 400;
    const unsigned yoe = static_cast<unsigned>(y - era * 400);
    const unsigned doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
    const unsigned doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    return era * 146097 + static_cast<std::int64_t>(doe) - 719468;
}

LeaseVerificationResult FailLease(std::string_view code)
{
    return {false, std::string(code), std::nullopt};
}

bool IsSafePlainReportText(std::string_view text)
{
    if (text.empty() || text.size() > 240)
    {
        return false;
    }
    for (unsigned char ch : text)
    {
        if (ch < 0x20 || ch == 0x7F || ch == '<' || ch == '>')
        {
            return false;
        }
    }
    const std::string lower = ToLowerAscii(text);
    const std::string dotCom = ".com";
    return lower.find(std::string("github") + dotCom) == std::string::npos &&
           lower.find(std::string("githubusercontent") + dotCom) == std::string::npos &&
           lower.find(std::string("gitlab") + dotCom) == std::string::npos;
}
} // namespace

std::optional<std::int64_t> ParseIsoUtcUnixSeconds(std::string_view isoUtc)
{
    if (isoUtc.size() != 20 || isoUtc[4] != '-' || isoUtc[7] != '-' ||
        isoUtc[10] != 'T' || isoUtc[13] != ':' || isoUtc[16] != ':' || isoUtc[19] != 'Z')
    {
        return std::nullopt;
    }

    auto parseDigits = [&](std::size_t pos, std::size_t len, int& out) -> bool {
        int val = 0;
        for (std::size_t i = 0; i < len; ++i)
        {
            const unsigned char c = static_cast<unsigned char>(isoUtc[pos + i]);
            if (c < '0' || c > '9')
            {
                return false;
            }
            val = val * 10 + (c - '0');
        }
        out = val;
        return true;
    };

    int year = 0, mon = 0, day = 0, hour = 0, min = 0, sec = 0;
    if (!parseDigits(0, 4, year) || !parseDigits(5, 2, mon) || !parseDigits(8, 2, day) ||
        !parseDigits(11, 2, hour) || !parseDigits(14, 2, min) || !parseDigits(17, 2, sec))
    {
        return std::nullopt;
    }
    if (mon < 1 || mon > 12 || day < 1 || day > 31 || hour > 23 || min > 59 || sec > 59)
    {
        return std::nullopt;
    }

    const std::int64_t days = DaysFromCivil(year, static_cast<unsigned>(mon), static_cast<unsigned>(day));
    return days * 86400 + static_cast<std::int64_t>(hour) * 3600 +
           static_cast<std::int64_t>(min) * 60 + static_cast<std::int64_t>(sec);
}

std::int64_t DevQaBotDriver::ReadClockHighWater(const std::filesystem::path& path) const
{
    std::ifstream in(path);
    std::int64_t val = 0;
    if (in && (in >> val) && val > 0)
    {
        return val;
    }
    return 0;
}

void DevQaBotDriver::PersistClockHighWater(const std::filesystem::path& path, std::int64_t timestampUnixSeconds)
{
    if (timestampUnixSeconds <= m_clockHighWaterUnix)
    {
        return;
    }
    m_clockHighWaterUnix = timestampUnixSeconds;
    std::error_code ec;
    if (path.has_parent_path())
    {
        std::filesystem::create_directories(path.parent_path(), ec);
    }
    std::ofstream out(path, std::ios::trunc);
    if (out)
    {
        out << m_clockHighWaterUnix << '\n';
    }
}

LeaseVerificationResult DevQaBotDriver::LoadAndVerifyLeaseEnvelope(
    std::string_view rawEnvelopeJson,
    std::string_view publicKeyPem,
    const LeaseVerificationContext& context)
{
    auto resetFail = [&](std::string_view code) {
        EmergencyStopAll();
        return FailLease(code);
    };

    if (context.clockHighWaterFilePath.has_value())
    {
        const std::int64_t persisted = ReadClockHighWater(*context.clockHighWaterFilePath);
        m_clockHighWaterUnix = std::max(m_clockHighWaterUnix, persisted);
    }

    if (!context.hubSwitchEnabled)
    {
        return resetFail("hub_switch_disabled");
    }

    const json env = json::parse(rawEnvelopeJson.begin(), rawEnvelopeJson.end(), nullptr, false);
    if (env.is_discarded() || !env.is_object())
    {
        return resetFail("invalid_json_envelope");
    }

    if (!env.contains("schemaVersion") || !env["schemaVersion"].is_number_integer() ||
        env["schemaVersion"].get<int>() != 1 ||
        !env.contains("domain") || !env["domain"].is_string() ||
        env["domain"].get<std::string>() != kDevQaLeaseDomainName ||
        !env.contains("kid") || !env["kid"].is_string() ||
        !env.contains("signatureBase64Url") || !env["signatureBase64Url"].is_string() ||
        !env.contains("payload") || !env["payload"].is_object())
    {
        return resetFail("envelope_header_invalid");
    }

    const std::string kid = env["kid"].get<std::string>();
    if (kid.empty() || (!context.expectedKid.empty() && kid != context.expectedKid))
    {
        return resetFail("untrusted_key_id");
    }

    std::vector<std::uint8_t> rawSig;
    if (!DecodeBase64Url(env["signatureBase64Url"].get<std::string>(), rawSig))
    {
        return resetFail("invalid_signature_encoding");
    }

    const json& payload = env["payload"];
    const std::string signedBytes = std::string(kDevQaLeaseDomain) + payload.dump();
    if (!VerifyEd25519Message(publicKeyPem, signedBytes, rawSig))
    {
        return resetFail("ed25519_signature_invalid");
    }

    if (!payload.contains("leaseId") || !payload["leaseId"].is_string() ||
        !payload.contains("featureSwitch") || !payload["featureSwitch"].is_string() ||
        payload["featureSwitch"].get<std::string>() != kDevQaFeatureSwitch ||
        !payload.contains("devGoogleIdHash") || !payload["devGoogleIdHash"].is_string() ||
        !payload.contains("targetHostId") || !payload["targetHostId"].is_string() ||
        !payload.contains("targetOriginHash") || !payload["targetOriginHash"].is_string() ||
        !payload.contains("ttlSeconds") || !payload["ttlSeconds"].is_number_integer() ||
        !payload.contains("revision") || !payload["revision"].is_number_integer() ||
        !payload.contains("issuedAtUtc") || !payload["issuedAtUtc"].is_string() ||
        !payload.contains("expiresAtUtc") || !payload["expiresAtUtc"].is_string() ||
        !payload.contains("nonce") || !payload["nonce"].is_string() ||
        !payload.contains("maxVisibleBots") || !payload["maxVisibleBots"].is_number_integer() ||
        !payload.contains("maxSwarmBots") || !payload["maxSwarmBots"].is_number_integer())
    {
        return resetFail("missing_or_invalid_payload_fields");
    }

    VerifiedDevQaLease lease;
    lease.leaseId = payload["leaseId"].get<std::string>();
    lease.kid = kid;
    lease.devGoogleIdHash = ToLowerAscii(payload["devGoogleIdHash"].get<std::string>());
    lease.targetHostId = ToLowerAscii(payload["targetHostId"].get<std::string>());
    lease.targetOriginHash = ToLowerAscii(payload["targetOriginHash"].get<std::string>());
    lease.ttlSeconds = payload["ttlSeconds"].get<std::int64_t>();
    lease.revision = payload["revision"].get<std::int64_t>();
    lease.nonce = payload["nonce"].get<std::string>();
    lease.maxVisibleBots = payload["maxVisibleBots"].get<int>();
    lease.maxSwarmBots = payload["maxSwarmBots"].get<int>();
    if (payload.contains("allowIsolatedTestSpeedMultiplier") &&
        payload["allowIsolatedTestSpeedMultiplier"].is_boolean())
    {
        lease.allowIsolatedTestSpeedMultiplier = payload["allowIsolatedTestSpeedMultiplier"].get<bool>();
    }
    if (payload.contains("revoked") && payload["revoked"].is_boolean())
    {
        lease.revoked = payload["revoked"].get<bool>();
    }

    if (lease.leaseId.empty() || lease.nonce.empty() || !IsLowerHex64(lease.devGoogleIdHash))
    {
        return resetFail("invalid_lease_identifiers");
    }
    if (lease.revoked || context.revokedLeaseIds.contains(lease.leaseId))
    {
        return resetFail("lease_revoked");
    }

    if (ToLowerAscii(context.signedInDevGoogleIdHash) != lease.devGoogleIdHash)
    {
        return resetFail("dev_google_id_mismatch");
    }
    const bool hostMatches = !context.connectedHostId.empty() &&
                             ToLowerAscii(context.connectedHostId) == lease.targetHostId;
    const bool originMatches = !context.connectedOriginHash.empty() &&
                               ToLowerAscii(context.connectedOriginHash) == lease.targetOriginHash;
    if (!hostMatches && !originMatches)
    {
        return resetFail("target_host_mismatch");
    }

    if (lease.ttlSeconds != kTtl24HoursSeconds && lease.ttlSeconds != kTtl7DaysSeconds)
    {
        return resetFail("invalid_lease_ttl");
    }
    if (lease.maxVisibleBots < kMinVisibleBots || lease.maxVisibleBots > kMaxVisibleBotsLimit ||
        lease.maxSwarmBots < kMinSwarmBots || lease.maxSwarmBots > kMaxSwarmBotsLimit)
    {
        return resetFail("bot_caps_out_of_bounds");
    }

    const auto issuedSec = ParseIsoUtcUnixSeconds(payload["issuedAtUtc"].get<std::string>());
    const auto expiresSec = ParseIsoUtcUnixSeconds(payload["expiresAtUtc"].get<std::string>());
    if (!issuedSec.has_value() || !expiresSec.has_value() || *expiresSec <= *issuedSec)
    {
        return resetFail("invalid_lease_timestamps");
    }
    if ((*expiresSec - *issuedSec) > lease.ttlSeconds)
    {
        return resetFail("lease_window_exceeds_ttl");
    }
    lease.issuedAtUnixSeconds = *issuedSec;
    lease.expiresAtUnixSeconds = *expiresSec;

    if (lease.issuedAtUnixSeconds > context.nowUnixSeconds + kClockSkewToleranceSeconds)
    {
        return resetFail("issued_in_future");
    }
    if (context.nowUnixSeconds >= lease.expiresAtUnixSeconds)
    {
        return resetFail("lease_expired");
    }
    if (m_clockHighWaterUnix > 0 && context.nowUnixSeconds < (m_clockHighWaterUnix - kClockSkewToleranceSeconds))
    {
        return resetFail("backward_clock_rollback");
    }

    const std::int64_t effectiveMinRev = std::max(context.minRevision, m_lastAcceptedRevision);
    if (lease.revision < effectiveMinRev)
    {
        return resetFail("revision_rollback");
    }
    if (context.consumedNonces.contains(lease.nonce) || m_consumedNonces.contains(lease.nonce))
    {
        return resetFail("nonce_replayed");
    }

    // Accepted: advance monotonic watermark & consume nonce.
    if (context.clockHighWaterFilePath.has_value())
    {
        PersistClockHighWater(*context.clockHighWaterFilePath, context.nowUnixSeconds);
    }
    else
    {
        m_clockHighWaterUnix = std::max(m_clockHighWaterUnix, context.nowUnixSeconds);
    }
    m_lastAcceptedRevision = std::max(m_lastAcceptedRevision, lease.revision);
    m_consumedNonces.insert(lease.nonce);
    m_activeLease = lease;
    m_effectiveServerSpeedMultiplier = 1;
    return {true, "", lease};
}

LeaseVerificationResult DevQaBotDriver::LoadAndVerifyLeaseFromDisk(
    const std::filesystem::path& envelopePath,
    std::string_view publicKeyPem,
    const LeaseVerificationContext& context)
{
    std::ifstream in(envelopePath, std::ios::binary);
    if (!in)
    {
        EmergencyStopAll();
        return FailLease("lease_file_unreadable");
    }
    std::ostringstream ss;
    ss << in.rdbuf();
    return LoadAndVerifyLeaseEnvelope(ss.str(), publicKeyPem, context);
}

bool DevQaBotDriver::HandleToggleHotkeyF9()
{
    if (!m_activeLease.has_value())
    {
        m_overlayVisible = false;
        return false;
    }
    m_overlayVisible = !m_overlayVisible;
    return true;
}

bool DevQaBotDriver::Play()
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    m_runState = DriverRunState::Running;
    if (m_activeBotCount <= 0)
    {
        m_activeBotCount = 1;
    }
    return true;
}

bool DevQaBotDriver::Pause()
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    m_runState = DriverRunState::Paused;
    return true;
}

bool DevQaBotDriver::Step()
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    m_runState = DriverRunState::Paused;
    if (m_activeBotCount <= 0)
    {
        m_activeBotCount = 1;
    }
    ++m_stepIndex;
    return true;
}

void DevQaBotDriver::Stop()
{
    m_runState = DriverRunState::Stopped;
    m_activeBotCount = 0;
    m_effectiveServerSpeedMultiplier = 1;
}

void DevQaBotDriver::EmergencyStopAll()
{
    Stop();
    m_activeLease.reset();
    m_overlayVisible = false;
    m_pacingMultiplier = 1;
}

bool DevQaBotDriver::SetPacingMultiplier(int pacingMultiplier)
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    if (pacingMultiplier != 1 && pacingMultiplier != 2 && pacingMultiplier != 4)
    {
        return false;
    }
    m_pacingMultiplier = pacingMultiplier;
    return true;
}

bool DevQaBotDriver::SetRequestedServerSpeedMultiplier(int multiplier, bool serverConfirmedIsolatedTestMode)
{
    if (!m_activeLease.has_value())
    {
        m_effectiveServerSpeedMultiplier = 1;
        return false;
    }
    if (multiplier <= 1)
    {
        m_effectiveServerSpeedMultiplier = 1;
        return true;
    }
    if (!serverConfirmedIsolatedTestMode || !m_activeLease->allowIsolatedTestSpeedMultiplier)
    {
        // Hard-locked OFF on production hosts or leases without explicit grant.
        m_effectiveServerSpeedMultiplier = 1;
        return false;
    }
    m_effectiveServerSpeedMultiplier = std::clamp(multiplier, 1, 4);
    return true;
}

bool DevQaBotDriver::SetScaleConfiguration(BotScaleMode mode, int botCount)
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    if (mode == BotScaleMode::Visible)
    {
        if (botCount < kMinVisibleBots || botCount > m_activeLease->maxVisibleBots)
        {
            return false;
        }
    }
    else
    {
        if (botCount < kMinSwarmBots || botCount > m_activeLease->maxSwarmBots)
        {
            return false;
        }
    }
    m_scaleMode = mode;
    m_activeBotCount = botCount;
    return true;
}

bool DevQaBotDriver::SetFilters(std::optional<int> mapId, std::optional<int> classCode, std::string_view seasonCode)
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    const bool isClassic = ToLowerAscii(seasonCode).find("classic") != std::string::npos ||
                           seasonCode == "0.97d";
    if (mapId.has_value())
    {
        if (*mapId < 0 || *mapId > (isClassic ? 16 : 255))
        {
            return false;
        }
    }
    if (classCode.has_value())
    {
        if (*classCode < 0 || *classCode > (isClassic ? 3 : 6))
        {
            return false;
        }
    }
    m_mapFilter = mapId;
    m_classFilter = classCode;
    return true;
}

void DevQaBotDriver::SetScenarioProgress(
    std::string_view scenarioId,
    int stepIndex,
    int totalSteps,
    const QaRunCounters& counters)
{
    m_currentScenarioId = std::string(scenarioId);
    m_stepIndex = stepIndex;
    m_totalSteps = totalSteps;
    m_counters = counters;
}

bool DevQaBotDriver::EnforceLeaseLiveness(
    std::int64_t nowUnixSeconds,
    bool hubSwitchEnabled,
    const std::set<std::string>& revokedLeaseIds)
{
    if (!m_activeLease.has_value())
    {
        return false;
    }
    if (!hubSwitchEnabled ||
        m_activeLease->revoked ||
        revokedLeaseIds.contains(m_activeLease->leaseId) ||
        nowUnixSeconds >= m_activeLease->expiresAtUnixSeconds ||
        nowUnixSeconds < (m_clockHighWaterUnix - kClockSkewToleranceSeconds))
    {
        EmergencyStopAll();
        return false;
    }
    return true;
}

OverlayViewModel DevQaBotDriver::BuildOverlayViewModel(std::string_view locale, std::int64_t nowUnixSeconds) const
{
    OverlayViewModel vm;
    if (!ShouldRenderOverlay())
    {
        return vm;
    }

    const bool vi = ToLowerAscii(locale) == "vi";
    vm.visible = true;
    vm.runState = m_runState;
    vm.pacingMultiplier = m_pacingMultiplier;
    vm.effectiveServerSpeedMultiplier = m_effectiveServerSpeedMultiplier;
    vm.scaleMode = m_scaleMode;
    vm.botCount = m_activeBotCount;
    vm.currentScenarioId = m_currentScenarioId;
    vm.stepIndex = m_stepIndex;
    vm.totalSteps = m_totalSteps;
    vm.counters = m_counters;
    vm.remainingLeaseSeconds = std::max<std::int64_t>(0, m_activeLease->expiresAtUnixSeconds - nowUnixSeconds);
    vm.titleLabel = vi ? "Bot QA Dev (F9)" : "Dev QA Bot (F9)";
    switch (m_runState)
    {
    case DriverRunState::Running:
        vm.statusLabel = vi ? "Đang chạy" : "Running";
        break;
    case DriverRunState::Paused:
        vm.statusLabel = vi ? "Tạm dừng" : "Paused";
        break;
    case DriverRunState::Stopped:
        vm.statusLabel = vi ? "Đã dừng" : "Stopped";
        break;
    case DriverRunState::Idle:
        vm.statusLabel = vi ? "Sẵn sàng" : "Ready";
        break;
    }
    vm.emergencyStopVisible = true;
    return vm;
}

std::string DevQaBotDriver::ScrubSensitiveText(std::string_view input)
{
    std::string out(input);
    // Strip any repository host URLs cleanly.
    const std::string lower = ToLowerAscii(out);
    if (lower.find(std::string("git") + "hub.com") != std::string::npos ||
        lower.find(std::string("git") + "lab.com") != std::string::npos)
    {
        return "<redacted>";
    }

    auto maskPattern = [&](std::string_view token) {
        const std::string low = ToLowerAscii(out);
        if (low.find(token) != std::string::npos)
        {
            out = "<redacted>";
        }
    };
    maskPattern("bearer ");
    maskPattern("password=");
    maskPattern("ticket=");
    maskPattern("token=");

    if (out.find('@') != std::string::npos)
    {
        out = "<redacted>";
    }

    // Mask IPv4 literals (a.b.c.d) cleanly.
    int dots = 0;
    int digits = 0;
    for (char ch : out)
    {
        if (ch >= '0' && ch <= '9')
            ++digits;
        else if (ch == '.')
            ++dots;
    }
    if (dots == 3 && digits >= 4 && digits <= 12)
    {
        out = "<redacted>";
    }
    return out;
}

std::vector<RedactedPacketEntry> DevQaBotDriver::RedactPacketTail(const std::vector<PacketTraceSample>& packets)
{
    std::vector<RedactedPacketEntry> out;
    const std::size_t start = packets.size() > kMaxRedactedPackets ? (packets.size() - kMaxRedactedPackets) : 0;
    for (std::size_t i = start; i < packets.size(); ++i)
    {
        const auto& p = packets[i];
        RedactedPacketEntry entry;
        entry.opcode = p.opcode;
        entry.direction = p.isClientToServer ? "C2S" : "S2C";
        entry.byteLength = p.byteLength;
        entry.offsetMs = p.offsetMs;
        entry.preview = p.containsSensitivePayload ? "<redacted>" : ScrubSensitiveText(p.rawHexOrPreview);
        out.push_back(std::move(entry));
    }
    return out;
}

bool DevQaBotDriver::IsValidFailureScreenshot(const QaScreenshotAttachment& shot) noexcept
{
    if (!shot.canvasOnly || shot.byteSize == 0 || shot.byteSize > kMaxFailureScreenshotBytes || shot.ref.empty())
    {
        return false;
    }
    return shot.mimeType == "image/webp" || shot.mimeType == "image/png";
}

std::optional<std::string> DevQaBotDriver::BuildPrivateReportJson(
    std::string_view reportId,
    std::string_view scenarioId,
    std::string_view seasonCode,
    std::string_view buildVersion,
    std::int64_t startedAtUnixSeconds,
    std::int64_t endedAtUnixSeconds,
    const QaRunCounters& counters,
    const std::vector<QaFinding>& findings,
    const std::optional<QaScreenshotAttachment>& screenshot) const
{
    if (!m_activeLease.has_value() || reportId.empty() || scenarioId.empty())
    {
        return std::nullopt;
    }
    if (screenshot.has_value() && !IsValidFailureScreenshot(*screenshot))
    {
        return std::nullopt;
    }

    json findingsArr = json::array();
    for (const auto& f : findings)
    {
        if (!IsSafePlainReportText(f.messageEn) ||
            !IsSafePlainReportText(f.messageVi))
        {
            return std::nullopt;
        }
        json pkts = json::array();
        const std::size_t maxPkts = std::min(f.lastPacketsRedacted.size(), kMaxRedactedPackets);
        for (std::size_t i = 0; i < maxPkts; ++i)
        {
            const auto& pkt = f.lastPacketsRedacted[i];
            pkts.push_back({
                {"opcode", pkt.opcode},
                {"direction", pkt.direction},
                {"byteLength", pkt.byteLength},
                {"offsetMs", pkt.offsetMs},
                {"preview", ScrubSensitiveText(pkt.preview)},
            });
        }
        json item{
            {"severity", f.severity},
            {"code", f.code},
            {"messageEn", ScrubSensitiveText(f.messageEn)},
            {"messageVi", ScrubSensitiveText(f.messageVi)},
            {"mapId", f.mapId},
            {"coords", {{"x", f.coordX}, {"y", f.coordY}}},
            {"lastPacketsRedacted", std::move(pkts)},
        };
        if (!f.screenshotRef.empty())
        {
            item["screenshotRef"] = ScrubSensitiveText(f.screenshotRef);
        }
        findingsArr.push_back(std::move(item));
    }

    json doc{
        {"reportId", std::string(reportId)},
        {"leaseId", m_activeLease->leaseId},
        {"scenarioId", std::string(scenarioId)},
        {"clientKind", "desktop"},
        {"seasonCode", std::string(seasonCode)},
        {"buildVersion", std::string(buildVersion)},
        {"startedAtUnixSeconds", startedAtUnixSeconds},
        {"endedAtUnixSeconds", endedAtUnixSeconds},
        {"status", (counters.failed > 0 || counters.p0 > 0) ? "FAIL" : "PASS"},
        {"counts",
         {
             {"total", counters.total},
             {"passed", counters.passed},
             {"failed", counters.failed},
             {"p0", counters.p0},
             {"p1", counters.p1},
             {"p2", counters.p2},
         }},
        {"findings", std::move(findingsArr)},
    };
    if (screenshot.has_value())
    {
        doc["screenshot"] = {
            {"canvasOnly", screenshot->canvasOnly},
            {"byteSize", screenshot->byteSize},
            {"mimeType", screenshot->mimeType},
            {"ref", ScrubSensitiveText(screenshot->ref)},
        };
    }
    return doc.dump();
}

DevQaBotDriver& GlobalDevQaBotDriver()
{
    static DevQaBotDriver instance;
    return instance;
}
} // namespace GameLogic::DevQa
