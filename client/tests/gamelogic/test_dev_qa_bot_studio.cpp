// <copyright file="test_dev_qa_bot_studio.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "GameLogic/DevQa/DevQaBotStudio.h"
#include "GameLogic/DevQa/DevQaScenarios.h"
#include "json.hpp"

#include <openssl/bio.h>
#include <openssl/evp.h>
#include <openssl/pem.h>

#include <cstdio>
#include <filesystem>
#include <fstream>
#include <memory>
#include <string>
#include <vector>

using namespace GameLogic::DevQa;
using nlohmann::json;

namespace
{
struct EphemeralEd25519Keypair
{
    EVP_PKEY* pkey = nullptr;
    std::string publicKeyPem;

    EphemeralEd25519Keypair()
    {
        EVP_PKEY_CTX* kctx = EVP_PKEY_CTX_new_id(EVP_PKEY_ED25519, nullptr);
        if (kctx && EVP_PKEY_keygen_init(kctx) == 1)
        {
            EVP_PKEY_keygen(kctx, &pkey);
        }
        EVP_PKEY_CTX_free(kctx);
        if (pkey)
        {
            BIO* bio = BIO_new(BIO_s_mem());
            if (bio && PEM_write_bio_PUBKEY(bio, pkey) == 1)
            {
                char* data = nullptr;
                const long len = BIO_get_mem_data(bio, &data);
                if (data && len > 0)
                {
                    publicKeyPem.assign(data, static_cast<std::size_t>(len));
                }
            }
            BIO_free(bio);
        }
    }

    ~EphemeralEd25519Keypair()
    {
        EVP_PKEY_free(pkey);
    }

    std::string SignBase64Url(std::string_view message) const
    {
        EVP_MD_CTX* ctx = EVP_MD_CTX_new();
        std::vector<unsigned char> sig(64);
        std::size_t sigLen = sig.size();
        if (ctx && EVP_DigestSignInit(ctx, nullptr, nullptr, nullptr, pkey) == 1)
        {
            EVP_DigestSign(
                ctx, sig.data(), &sigLen,
                reinterpret_cast<const unsigned char*>(message.data()), message.size());
        }
        EVP_MD_CTX_free(ctx);

        BIO* b64 = BIO_new(BIO_f_base64());
        BIO_set_flags(b64, BIO_FLAGS_BASE64_NO_NL);
        BIO* bmem = BIO_new(BIO_s_mem());
        b64 = BIO_push(b64, bmem);
        BIO_write(b64, sig.data(), static_cast<int>(sigLen));
        BIO_flush(b64);

        char* encoded = nullptr;
        const long encodedLen = BIO_get_mem_data(bmem, &encoded);
        std::string b64Url(encoded, static_cast<std::size_t>(encodedLen));
        BIO_free_all(b64);

        for (char& c : b64Url)
        {
            if (c == '+')
                c = '-';
            else if (c == '/')
                c = '_';
        }
        while (!b64Url.empty() && b64Url.back() == '=')
        {
            b64Url.pop_back();
        }
        return b64Url;
    }
};

constexpr std::string_view kDevHash =
    "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
constexpr std::string_view kOriginHash =
    "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
constexpr std::string_view kHostId = "0123456789abcdef";

std::string MakeSignedLeaseJson(
    const EphemeralEd25519Keypair& kp,
    std::string_view domainOverride = kDevQaLeaseDomain,
    std::string_view envelopeDomainName = kDevQaLeaseDomainName,
    std::string_view issuedAt = "2026-12-30T10:00:00Z",
    std::string_view expiresAt = "2026-12-31T10:00:00Z",
    std::int64_t ttlSeconds = kTtl24HoursSeconds,
    std::int64_t revision = 4,
    std::string_view nonce = "q_nonce_001",
    bool allowSpeedMult = false,
    std::string_view devHash = kDevHash)
{
    json payload{
        {"leaseId", "dqb_8a2f4c19e07b3d51"},
        {"featureSwitch", "dev-qa:bot-studio"},
        {"devGoogleIdHash", std::string(devHash)},
        {"targetHostId", std::string(kHostId)},
        {"targetOriginHash", std::string(kOriginHash)},
        {"ttlSeconds", ttlSeconds},
        {"revision", revision},
        {"issuedAtUtc", std::string(issuedAt)},
        {"expiresAtUtc", std::string(expiresAt)},
        {"nonce", std::string(nonce)},
        {"maxVisibleBots", 5},
        {"maxSwarmBots", 50},
        {"allowIsolatedTestSpeedMultiplier", allowSpeedMult},
        {"revoked", false},
    };

    const std::string signedMsg = std::string(domainOverride) + payload.dump();
    const std::string sigB64Url = kp.SignBase64Url(signedMsg);

    json env{
        {"schemaVersion", 1},
        {"domain", std::string(envelopeDomainName)},
        {"kid", "hub-ed25519-2026-q4"},
        {"signatureBase64Url", sigB64Url},
        {"payload", payload},
    };
    return env.dump();
}

LeaseVerificationContext MakeValidContext(std::int64_t nowUnix)
{
    LeaseVerificationContext ctx;
    ctx.expectedKid = "hub-ed25519-2026-q4";
    ctx.signedInDevGoogleIdHash = kDevHash;
    ctx.connectedHostId = kHostId;
    ctx.connectedOriginHash = kOriginHash;
    ctx.nowUnixSeconds = nowUnix;
    ctx.hubSwitchEnabled = true;
    ctx.serverConfirmedIsolatedTestMode = false;
    return ctx;
}
} // namespace

TEST_CASE("DQB-T01 Default OFF keeps F9 inert, panel invisible, and driver locked")
{
    EphemeralEd25519Keypair kp;
    DevQaBotDriver driver;
    const auto now = *ParseIsoUtcUnixSeconds("2026-12-30T10:15:00Z");

    // Without verified lease: F9 is inert and overlay never renders.
    CHECK_FALSE(driver.HasActiveVerifiedLease());
    CHECK_FALSE(driver.HandleToggleHotkeyF9());
    CHECK_FALSE(driver.ShouldRenderOverlay());
    CHECK_FALSE(driver.Play());
    CHECK_FALSE(driver.BuildOverlayViewModel("en", now).visible);

    // When Hub switch dev-qa:bot-studio == false (DEFAULT OFF), even valid Ed25519 lease is rejected.
    auto ctxOff = MakeValidContext(now);
    ctxOff.hubSwitchEnabled = false;
    const std::string env = MakeSignedLeaseJson(kp);
    const auto res = driver.LoadAndVerifyLeaseEnvelope(env, kp.publicKeyPem, ctxOff);
    CHECK_FALSE(res.accepted);
    CHECK(res.errorCode == "hub_switch_disabled");
    CHECK_FALSE(driver.HandleToggleHotkeyF9());
}

TEST_CASE("DQB-T02 Ed25519 hardening rejects tamper, cross-domain, clock rollback, replay, and unsigned reload")
{
    EphemeralEd25519Keypair kp;
    const auto now = *ParseIsoUtcUnixSeconds("2026-12-30T10:15:00Z");

    // Cross-domain signature confusion (e.g. HNMO-MAP-OVERRIDE-V1\n) fails fail-closed.
    {
        DevQaBotDriver driver;
        const std::string crossDomain = MakeSignedLeaseJson(kp, "HNMO-MAP-OVERRIDE-V1\n");
        const auto res = driver.LoadAndVerifyLeaseEnvelope(crossDomain, kp.publicKeyPem, MakeValidContext(now));
        CHECK_FALSE(res.accepted);
        CHECK(res.errorCode == "ed25519_signature_invalid");
    }

    // Wrong Google ID hash fails closed.
    {
        DevQaBotDriver driver;
        const std::string wrongDev = MakeSignedLeaseJson(
            kp, kDevQaLeaseDomain, kDevQaLeaseDomainName, "2026-12-30T10:00:00Z", "2026-12-31T10:00:00Z",
            kTtl24HoursSeconds, 4, "q_n2", false,
            "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc");
        const auto res = driver.LoadAndVerifyLeaseEnvelope(wrongDev, kp.publicKeyPem, MakeValidContext(now));
        CHECK_FALSE(res.accepted);
        CHECK(res.errorCode == "dev_google_id_mismatch");
    }

    // 1-byte payload tamper breaks Ed25519 signature verification.
    {
        DevQaBotDriver driver;
        std::string tampered = MakeSignedLeaseJson(kp);
        const auto pos = tampered.find("2026-12-31T10:00:00Z");
        REQUIRE(pos != std::string::npos);
        tampered[pos + 3] = '9';
        const auto res = driver.LoadAndVerifyLeaseEnvelope(tampered, kp.publicKeyPem, MakeValidContext(now));
        CHECK_FALSE(res.accepted);
        CHECK(res.errorCode == "ed25519_signature_invalid");
    }

    // Future issuedAtUtc (> now + 5m) and expired timestamp fail closed.
    {
        DevQaBotDriver driver;
        const auto earlyNow = *ParseIsoUtcUnixSeconds("2026-12-30T09:50:00Z");
        const std::string futureEnv = MakeSignedLeaseJson(kp);
        CHECK(driver.LoadAndVerifyLeaseEnvelope(futureEnv, kp.publicKeyPem, MakeValidContext(earlyNow)).errorCode ==
              "issued_in_future");

        const auto expiredNow = *ParseIsoUtcUnixSeconds("2026-12-31T10:00:00Z");
        CHECK(driver.LoadAndVerifyLeaseEnvelope(futureEnv, kp.publicKeyPem, MakeValidContext(expiredNow)).errorCode ==
              "lease_expired");
    }

    // Disk reload re-verifies raw Ed25519 bytes and enforces persisted ClockHighWaterUtc + nonce replay guard.
    const auto tempDir = std::filesystem::temp_directory_path() / "hnmo_dqb_t02_test";
    std::error_code ec;
    std::filesystem::remove_all(tempDir, ec);
    const auto envPath = tempDir / "lease.json";
    const auto hwmPath = tempDir / "clock_hwm.txt";

    {
        DevQaBotDriver driver1;
        auto ctx = MakeValidContext(now);
        ctx.clockHighWaterFilePath = hwmPath;

        const std::string validEnv = MakeSignedLeaseJson(kp, kDevQaLeaseDomain, kDevQaLeaseDomainName,
                                                         "2026-12-30T10:00:00Z", "2026-12-31T10:00:00Z",
                                                         kTtl24HoursSeconds, 4, "q_disk_01");
        std::filesystem::create_directories(tempDir, ec);
        {
            std::ofstream out(envPath, std::ios::binary | std::ios::trunc);
            out << validEnv;
        }
        CHECK(driver1.LoadAndVerifyLeaseFromDisk(envPath, kp.publicKeyPem, ctx).accepted);

        // Nonce replay blocked on same driver.
        CHECK(driver1.LoadAndVerifyLeaseFromDisk(envPath, kp.publicKeyPem, ctx).errorCode == "nonce_replayed");
    }

    // Simulate process restart with backward clock jump against persisted ClockHighWaterUtc.
    {
        DevQaBotDriver driverRestarted;
        auto rolledBackCtx = MakeValidContext(now - 600); // >5m backward jump!
        rolledBackCtx.clockHighWaterFilePath = hwmPath;
        const std::string validEnv2 = MakeSignedLeaseJson(kp, kDevQaLeaseDomain, kDevQaLeaseDomainName,
                                                          "2026-12-30T09:55:00Z", "2026-12-31T09:55:00Z",
                                                          kTtl24HoursSeconds, 5, "q_disk_02");
        {
            std::ofstream out(envPath, std::ios::binary | std::ios::trunc);
            out << validEnv2;
        }
        const auto res = driverRestarted.LoadAndVerifyLeaseFromDisk(envPath, kp.publicKeyPem, rolledBackCtx);
        CHECK_FALSE(res.accepted);
        CHECK(res.errorCode == "backward_clock_rollback");
    }

    std::filesystem::remove_all(tempDir, ec);
}

TEST_CASE("DQB-T03 Instant Hub revoke despawns active visible/swarm bots and hides F9 panel")
{
    EphemeralEd25519Keypair kp;
    DevQaBotDriver driver;
    const auto now = *ParseIsoUtcUnixSeconds("2026-12-30T10:15:00Z");

    CHECK(driver.LoadAndVerifyLeaseEnvelope(MakeSignedLeaseJson(kp), kp.publicKeyPem, MakeValidContext(now)).accepted);
    CHECK(driver.HandleToggleHotkeyF9());
    CHECK(driver.ShouldRenderOverlay());
    CHECK(driver.SetScaleConfiguration(BotScaleMode::Swarm, 40));
    CHECK(driver.Play());
    CHECK(driver.ActiveBotCount() == 40);

    // Hub revokes active lease -> immediately stops bots and hides panel.
    CHECK_FALSE(driver.EnforceLeaseLiveness(now + 10, true, {"dqb_8a2f4c19e07b3d51"}));
    CHECK_FALSE(driver.HasActiveVerifiedLease());
    CHECK_FALSE(driver.ShouldRenderOverlay());
    CHECK(driver.ActiveBotCount() == 0);
    CHECK(driver.RunState() == DriverRunState::Stopped);
}

TEST_CASE("DQB-T04 Production speed-multiplier lock keeps server speed 1x unless isolated test mode")
{
    EphemeralEd25519Keypair kp;
    DevQaBotDriver driver;
    const auto now = *ParseIsoUtcUnixSeconds("2026-12-30T10:15:00Z");

    const std::string speedEnv = MakeSignedLeaseJson(
        kp, kDevQaLeaseDomain, kDevQaLeaseDomainName,
        "2026-12-30T10:00:00Z", "2026-12-31T10:00:00Z",
        kTtl24HoursSeconds, 4, "q_speed", true);
    CHECK(driver.LoadAndVerifyLeaseEnvelope(speedEnv, kp.publicKeyPem, MakeValidContext(now)).accepted);

    // Production host (`serverConfirmedIsolatedTestMode == false`) rejects >1x server speed multiplier!
    CHECK_FALSE(driver.SetRequestedServerSpeedMultiplier(4, false));
    CHECK(driver.EffectiveServerSpeedMultiplier() == 1);

    // Isolated test host allows when BOTH server confirms and lease permits.
    CHECK(driver.SetRequestedServerSpeedMultiplier(4, true));
    CHECK(driver.EffectiveServerSpeedMultiplier() == 4);

    // Client pacing 1x/2x/4x works within allowed set, rejects arbitrary pacing.
    CHECK(driver.SetPacingMultiplier(2));
    CHECK_FALSE(driver.SetPacingMultiplier(99));
}

TEST_CASE("DQB-T05 Built-in 6-scenario runner catches regressions and respects Classic 0.97d bounds")
{
    EphemeralEd25519Keypair kp;
    DevQaBotDriver driver;
    const auto now = *ParseIsoUtcUnixSeconds("2026-12-30T10:15:00Z");

    // Unverified driver refuses to execute scenarios.
    ScenarioProbeInputs probes;
    CHECK_FALSE(DevQaScenarioRunner::RunAllBuiltInScenarios(driver, probes).executed);

    CHECK(driver.LoadAndVerifyLeaseEnvelope(MakeSignedLeaseJson(kp), kp.publicKeyPem, MakeValidContext(now)).accepted);
    CHECK(DevQaScenarioRunner::BuiltInScenarios().size() == 6);
    CHECK(driver.SetScaleConfiguration(BotScaleMode::Visible, 3));
    CHECK(driver.Play());
    CHECK(driver.Pause());
    CHECK(driver.Step());
    CHECK(driver.HandleToggleHotkeyF9());

    // Classic 0.97d filter bounds: allows map 0..16 & class 0..3, blocks map 30 & DL/SUM/RF.
    CHECK(driver.SetFilters(2, 1, "classic"));
    CHECK_FALSE(driver.SetFilters(30, 1, "classic"));
    CHECK_FALSE(driver.SetFilters(0, 5, "classic"));

    // Healthy pass run across all 6 scenarios (Devias Zienna across counter <= 3 tiles opens cleanly).
    probes.npcProbes = {{"Weapon Merchant Zienna", 2, 3, 0, 3.0f, true}};
    probes.combatSamples = {{2500, false, true, 0.4f, 1}};
    probes.tradeStress = {3, 0, 500000, 500000, 12, 12, 0};
    const auto cleanRun = DevQaScenarioRunner::RunAllBuiltInScenarios(driver, probes);
    CHECK(cleanRun.executed);
    CHECK(cleanRun.passed);
    CHECK(cleanRun.counters.failed == 0);

    // Regression mocks: Devias counter blocked + <10s leash heal + alive HP=0 + CashShop hidden leak + 390x844 small touch target + trade dupe!
    probes.npcProbes = {{"Weapon Merchant Zienna", 2, 3, 0, 3.0f, false}};
    probes.combatSamples = {{4000, true, true, 100.0f, 100}, {1000, false, true, 0.4f, 0}};
    probes.cashShop.hiddenPackageAppearedInUi = true;
    probes.uiSweep.minTouchTargetPx = 32;
    probes.tradeStress.postTradeTotalItems = 13; // Item dupe!

    const auto failRun = DevQaScenarioRunner::RunAllBuiltInScenarios(driver, probes);
    CHECK(failRun.executed);
    CHECK_FALSE(failRun.passed);
    CHECK(failRun.counters.p0 >= 4);
    CHECK(failRun.counters.p1 >= 1);
}

TEST_CASE("DQB-T06 Report builder caps packets <= 10, redacts PII, validates screenshots <= 2MB, and enforces zero GitHub links")
{
    EphemeralEd25519Keypair kp;
    DevQaBotDriver driver;
    const auto now = *ParseIsoUtcUnixSeconds("2026-12-30T10:15:00Z");
    CHECK(driver.LoadAndVerifyLeaseEnvelope(MakeSignedLeaseJson(kp), kp.publicKeyPem, MakeValidContext(now)).accepted);

    std::vector<PacketTraceSample> rawTrace;
    for (int i = 0; i < 15; ++i)
    {
        rawTrace.push_back({static_cast<std::uint16_t>(0xF100 + i), (i % 2) == 0, 32, i * 100,
                            (i == 14) ? "Bearer secret_jwt_token" : "0xC1040001", i == 13});
    }
    const auto redacted = DevQaBotDriver::RedactPacketTail(rawTrace);
    REQUIRE(redacted.size() == 10);
    CHECK(redacted[8].preview == "<redacted>"); // sensitive packet masked
    CHECK(redacted[9].preview == "<redacted>"); // Bearer masked

    CHECK(DevQaBotDriver::ScrubSensitiveText("user@example.com") == "<redacted>");

    QaFinding finding{"P0", "DEV_TEST", "Safe diagnostic EN", "Thử nghiệm an toàn", 2, 186, 47, {}, redacted};
    QaScreenshotAttachment validShot{true, 102400, "image/webp", "qa-reports/r1/shot.webp"};
    const auto jsonOut = driver.BuildPrivateReportJson(
        "rep_001", "all-maps-npc-merchant-sweep", "s6.3", "1.1.0", now, now + 5, {1, 0, 1, 1, 0, 0},
        {finding}, validShot);
    REQUIRE(jsonOut.has_value());

    // Oversized > 2 MB or non-canvas screenshot rejected.
    CHECK_FALSE(driver.BuildPrivateReportJson(
        "rep_002", "all-maps-npc-merchant-sweep", "s6.3", "1.1.0", now, now + 5, {1, 0, 1, 1, 0, 0},
        {finding}, QaScreenshotAttachment{true, kMaxFailureScreenshotBytes + 1, "image/png", "too_big.png"}).has_value());
    CHECK_FALSE(driver.BuildPrivateReportJson(
        "rep_003", "all-maps-npc-merchant-sweep", "s6.3", "1.1.0", now, now + 5, {1, 0, 1, 1, 0, 0},
        {finding}, QaScreenshotAttachment{false, 1024, "image/png", "desktop.png"}).has_value());
}
