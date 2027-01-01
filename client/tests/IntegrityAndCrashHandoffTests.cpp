// Acceptance tests for ITL-AN-01 (ITL-T01, ITL-T02, ITL-T05, ITL-T06, ITL-T07).

#include "Diagnostics/CrashTelemetryHandoff.h"

#include "json.hpp"

#include <doctest.h>

#include <atomic>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>
#include <utility>
#include <vector>

namespace
{

std::string ReadWholeFile(const std::filesystem::path& path)
{
    std::ifstream in(path, std::ios::binary);
    REQUIRE(in.is_open());
    std::ostringstream oss;
    oss << in.rdbuf();
    return oss.str();
}

struct ScopedTempDir
{
    std::filesystem::path path;

    explicit ScopedTempDir(std::string_view prefix)
    {
        const auto stamp = std::to_string(
            std::chrono::steady_clock::now().time_since_epoch().count());
        path = std::filesystem::temp_directory_path() / (std::string(prefix) + "-" + stamp);
        std::filesystem::create_directories(path);
    }

    ~ScopedTempDir()
    {
        std::error_code ec;
        std::filesystem::remove_all(path, ec);
    }
};

std::filesystem::path ResolveRepoRootFromSource()
{
    // client/tests/IntegrityAndCrashHandoffTests.cpp -> client -> repo root
    return std::filesystem::path(__FILE__).parent_path().parent_path().parent_path();
}

} // namespace

TEST_CASE("ITL-T01 client resource metadata and ClientLibrary carry proprietary copyright and zero code host links [itl]")
{
    const auto canonical = Diagnostics::CanonicalClientCopyrightMetadata();
    const auto digests = Diagnostics::ComputeCopyrightMetadataDigests(canonical);
    const std::string forbiddenHost = std::string("git") + "hub.com";

    CHECK(!digests.copyrightBanner.empty());
    CHECK(digests.copyrightBanner.find(forbiddenHost) == std::string::npos);
    CHECK(digests.copyrightBannerSha256.size() == 64);
    CHECK(digests.releaseMetadataSha256.size() == 64);

    const auto repoRoot = ResolveRepoRootFromSource();
    const std::string resourceRc =
        ReadWholeFile(repoRoot / "client" / "src" / "source" / "App" / "Platform" / "Windows" / "resource.rc");
    CHECK(resourceRc.find("HNMO Developments (HenryN)") != std::string::npos);
    CHECK(resourceRc.find("Proprietary and confidential. All rights reserved.") != std::string::npos);
    CHECK(resourceRc.find("HNMO-Rights") != std::string::npos);
    CHECK(resourceRc.find(forbiddenHost) == std::string::npos);
    CHECK(resourceRc.find("\"OriginalFilename\", L\"HNMO-game.exe\\0\"") != std::string::npos);

    const std::string clientLibCsproj =
        ReadWholeFile(repoRoot / "client" / "ClientLibrary" / "HNMO.Client.Library.csproj");
    CHECK(clientLibCsproj.find("<Company>HNMO Developments (HenryN)</Company>") != std::string::npos);
    CHECK(clientLibCsproj.find("<Copyright>Copyright (c) 2026 HNMO Developments (HenryN)") != std::string::npos);
    CHECK(clientLibCsproj.find("Include=\"HNMO-Rights\"") != std::string::npos);
    CHECK(clientLibCsproj.find(forbiddenHost) == std::string::npos);

#ifdef _WIN32
    // When built alongside Main.exe in the CMake build tree, verify live PE VERSIONINFO strings match.
    const std::filesystem::path candidateMainExe =
        repoRoot / "client" / "out" / "build" / "windows-x64" / "src" / "Release" / "Main.exe";
    if (std::filesystem::exists(candidateMainExe))
    {
        const auto peMeta = Diagnostics::ReadExecutableCopyrightMetadata(candidateMainExe);
        const auto peSeal = Diagnostics::VerifyCopyrightMetadataSeal(
            peMeta, digests.copyrightBannerSha256, digests.releaseMetadataSha256);
        CHECK(peSeal.ok);
    }
#endif
}

TEST_CASE("ITL-T02 tampered copyright digest fails closed with EN/VI message and emits security_anomaly [itl]")
{
    ScopedTempDir tmp("hnmo-itl-t02");
    std::vector<std::string> transmitted;
    Diagnostics::CrashTelemetryHandoff handoff(
        tmp.path,
        "1.1.0-canary.1",
        "a1b2c3d4e5f60718",
        true,
        4000,
        [&](std::string_view payload, std::uint32_t)
        {
            transmitted.emplace_back(payload);
            return true;
        },
        [](std::string_view) -> std::optional<std::string> { return std::nullopt; });

    auto canonical = Diagnostics::CanonicalClientCopyrightMetadata();
    const auto expectedDigests = Diagnostics::ComputeCopyrightMetadataDigests(canonical);

    auto validResult = Diagnostics::VerifyCopyrightMetadataSeal(
        canonical, expectedDigests.copyrightBannerSha256, expectedDigests.releaseMetadataSha256, &handoff);
    CHECK(validResult.ok);
    CHECK(transmitted.empty());

    // Simulate 1-byte tamper in LegalCopyright metadata.
    auto tampered = canonical;
    tampered.legalCopyright.back() = '!';
    auto tamperedResult = Diagnostics::VerifyCopyrightMetadataSeal(
        tampered, expectedDigests.copyrightBannerSha256, expectedDigests.releaseMetadataSha256, &handoff);
    CHECK(!tamperedResult.ok);
    CHECK(tamperedResult.code == "COPYRIGHT_METADATA_TAMPER");
    CHECK(tamperedResult.message.find("modified") != std::string::npos);
    CHECK(tamperedResult.message.find("chỉnh sửa") != std::string::npos);
    REQUIRE(transmitted.size() == 1);
    CHECK(transmitted[0].find("\"category\":\"security_anomaly\"") != std::string::npos);

    // Simulate forbidden host insertion into copyright banner.
    auto withHost = canonical;
    withHost.legalCopyright = "Copyright (c) " + std::string("git") + "hub.com/invalid";
    auto hostResult = Diagnostics::VerifyCopyrightMetadataSeal(
        withHost, expectedDigests.copyrightBannerSha256, expectedDigests.releaseMetadataSha256, &handoff);
    CHECK(!hostResult.ok);
    CHECK(hostResult.code == "COPYRIGHT_BANNER_MISSING_OR_INVALID");
    CHECK(transmitted.size() == 2);
}

TEST_CASE("ITL-T05 crash handoff, f3 03 timeout, NPC stuck, and >2s stall emit valid incidents [itl]")
{
    ScopedTempDir tmp("hnmo-itl-t05");
    std::vector<std::string> transmitted;
    Diagnostics::CrashTelemetryHandoff handoff(
        tmp.path,
        "1.1.0-canary.1",
        "0123456789abcdef",
        true,
        4000,
        [&](std::string_view payload, std::uint32_t)
        {
            transmitted.emplace_back(payload);
            return true;
        },
        [](std::string_view) -> std::optional<std::string> { return std::nullopt; });

    CHECK(handoff.RecordCrashHandoff(0xC0000409u, "MainScene", "stack buffer overrun 0xc0000409", "s6"));
    const std::string errLog = ReadWholeFile(tmp.path / "HNMO-error.log");
    CHECK(errLog.find("[ITL-CRASH-HANDOFF]") != std::string::npos);
    CHECK(errLog.find("EXIT_0XC0000409") != std::string::npos);
    CHECK(handoff.PendingHandoffCount() == 1);

    Diagnostics::ClientIncidentWatchdog watchdog(handoff);
    watchdog.BeginSelectCharacter(1000);
    CHECK(!watchdog.PollTimeouts(5000, "s6"));
    CHECK(watchdog.PollTimeouts(12000, "s6"));
    // Duplicate polls for the same pending attempt must not emit again.
    CHECK(!watchdog.PollTimeouts(25000, "s6"));

    watchdog.BeginNpcDialogWait(20000);
    CHECK(!watchdog.PollTimeouts(25000, "s6"));
    CHECK(watchdog.PollTimeouts(32000, "s6"));

    CHECK(!watchdog.RecordFrameDeltaMs(40000, 1500, true, "s6"));
    CHECK(watchdog.RecordFrameDeltaMs(45000, 2450, true, "s6"));

    REQUIRE(transmitted.size() == 4);
    const auto p0 = nlohmann::json::parse(transmitted[0]);
    CHECK(p0["category"] == "crash");
    CHECK(p0["severity"] == "P0");
    CHECK(p0["code"] == "EXIT_0XC0000409");
    CHECK(p0["component"] == "desktop-client");
    CHECK(p0["errorFingerprint"].get<std::string>().size() == 64);

    const auto p1 = nlohmann::json::parse(transmitted[1]);
    CHECK(p1["category"] == "network_protocol");
    CHECK(p1["code"] == "F3_03_SELECT_CHARACTER_TIMEOUT");

    const auto p2 = nlohmann::json::parse(transmitted[2]);
    CHECK(p2["category"] == "gameplay_bug");
    CHECK(p2["code"] == "NPC_DIALOG_STUCK");

    const auto p3 = nlohmann::json::parse(transmitted[3]);
    CHECK(p3["category"] == "gameplay_bug");
    CHECK(p3["code"] == "CLIENT_TICK_STALL_OVER_2S");
}

TEST_CASE("ITL-T06 strict redaction strips PII, paths, secrets, giftcodes, and revenue under 64 KB [itl]")
{
    ScopedTempDir tmp("hnmo-itl-t06");
    Diagnostics::CrashTelemetryHandoff handoff(
        tmp.path,
        "1.1.0-canary.1",
        "0123456789abcdef",
        true,
        4000,
        nullptr,
        [](std::string_view) -> std::optional<std::string> { return std::nullopt; });

    const std::string fakeWinPath = std::string("C:") + R"(\SampleGame\Bin\Main.exe)";
    const std::string fakeMacUser = std::string("/Users/") + "tester";
    const std::string rawSummary =
        "Fault at " + fakeWinPath + " for player_secret@domain.invalid ip=198.51.100.42 password=letmein token=abc123 giftcode=GIFT-999 cashShopRevenue=5000";
    const std::map<std::string, std::string> rawContext{
        {"mapId", "0"},
        {"password", "super-secret"},
        {"ticket", "tkt-secret"},
        {"giftcode", "PROMO-777"},
        {"cashShopRevenue", "99999"},
        {"note", "opened " + fakeMacUser + "/docs/note.txt with token=xyz"},
    };

    const std::string jsonText = handoff.BuildRedactedIncidentJson(
        Diagnostics::IncidentCategory::Crash,
        "P0",
        "CRASH_TEST",
        rawSummary,
        rawContext,
        "s6");

    CHECK(jsonText.size() <= Diagnostics::kMaxTelemetryPayloadBytes);
    CHECK(jsonText.find("letmein") == std::string::npos);
    CHECK(jsonText.find("super-secret") == std::string::npos);
    CHECK(jsonText.find("tkt-secret") == std::string::npos);
    CHECK(jsonText.find("GIFT-999") == std::string::npos);
    CHECK(jsonText.find("PROMO-777") == std::string::npos);
    CHECK(jsonText.find("99999") == std::string::npos);
    CHECK(jsonText.find("5000") == std::string::npos);
    CHECK(jsonText.find("player_secret@domain.invalid") == std::string::npos);
    CHECK(jsonText.find("198.51.100.42") == std::string::npos);
    CHECK(jsonText.find("SampleGame") == std::string::npos);
    CHECK(jsonText.find(fakeMacUser) == std::string::npos);

    const std::string oversized(90000, 'x');
    const std::string bounded = handoff.BuildRedactedIncidentJson(
        Diagnostics::IncidentCategory::GameplayBug,
        "P1",
        "OVERSIZED",
        oversized);
    CHECK(bounded.size() <= Diagnostics::kMaxTelemetryPayloadBytes);
}

TEST_CASE("ITL-T06 a report never throws on long Vietnamese texts or bytes which are not UTF-8 [itl]")
{
    ScopedTempDir tmp("hnmo-itl-utf8");
    std::vector<std::string> transmitted;
    Diagnostics::CrashTelemetryHandoff handoff(
        tmp.path,
        "1.1.0-canary.1",
        "0123456789abcdef",
        true,
        4000,
        [&](std::string_view payload, std::uint32_t)
        {
            transmitted.emplace_back(payload);
            return true;
        },
        [](std::string_view) -> std::optional<std::string> { return std::nullopt; });

    std::string longText;
    while (longText.size() < 3000)
    {
        longText += "Không đọc được tệp bản đồ. ";
    }

    // Each shift cuts the text at another byte of a character.
    for (std::size_t shift = 0; shift < 4; ++shift)
    {
        CAPTURE(shift);
        const std::string detail = std::string(shift, 'x') + longText;
        CHECK(handoff.RecordCrashHandoff(0xC0000409u, "render", detail));
        CHECK(handoff.RecordIncident(
            Diagnostics::IncidentCategory::Crash, "P0", "LONG", "short", {{"note", detail}}));
    }
    CHECK(handoff.RecordCrashHandoff(0xC0000409u, "render", "can't open \xC0\xAF map.att"));
    REQUIRE(transmitted.size() == 9);
    for (std::size_t i = 0; i < transmitted.size(); ++i)
    {
        const auto payload = nlohmann::json::parse(transmitted[i]);
        // Cut between two characters, so no replacement character is needed.
        if (i < 8)
        {
            CHECK(transmitted[i].find("\xEF\xBF\xBD") == std::string::npos);
        }
        CHECK(!payload["summaryRedacted"].get<std::string>().empty());
    }
    CHECK(transmitted[8].find("map.att") != std::string::npos);
}

TEST_CASE("ITL-T06 a transport or folder which fails does not throw into the crash handler [itl]")
{
    ScopedTempDir tmp("hnmo-itl-fail");
    std::ofstream(tmp.path / "file") << "x";
    Diagnostics::CrashTelemetryHandoff handoff(
        tmp.path / "file",
        "1.1.0-canary.1",
        "0123456789abcdef",
        true,
        4000,
        nullptr,
        [](std::string_view) -> std::optional<std::string> { throw 42; });
    CHECK_NOTHROW(CHECK(!handoff.RecordCrashHandoff(0xC0000409u, "render", "boom")));
    CHECK_NOTHROW(CHECK(!handoff.RecordIncident(Diagnostics::IncidentCategory::Crash, "P0", "C", "boom")));
}

TEST_CASE("ITL-T06 names of people and computers are removed, the place of the fault stays [itl]")
{
    const std::string users = std::string("C:") + R"(\Users\)";
    const std::string home = std::string("/ho") + "me/";
    const std::vector<std::pair<std::string, std::vector<std::string>>> secrets{
        {"Failed to load " + users + R"(Nam Anh\HNMO\Data\a.bmd)", {"Nam", "Anh"}},
        {"Failed to load " + std::string("c:") + "/users/Nam Anh/a.bmd", {"Nam", "Anh"}},
        {"Folder " + users + "Nam Anh", {"Nam", "Anh"}},
        {"Folder " + users + "Trần Văn", {"Trần", "Văn"}},
        {"Folder " + home + "nam anh/x/y.map", {"nam", "anh"}},
        {R"(Share \\FAMILYPC\Nam Anh\a.bmd)", {"FAMILYPC", "Nam", "Anh"}},
        {"Login failed for user NamAnh", {"NamAnh"}},
        {"Login failed for user Nam Anh again", {"Nam", "Anh"}},
        {"Login failed for user 'nam anh' again", {"nam", "anh"}},
        {"username: Nam Anh", {"Nam", "Anh"}},
        {"character=NamKnight", {"NamKnight"}},
        {R"({"password":"hunter 2","user":"namanh"})", {"hunter", "2", "namanh"}},
        {R"(password="hunter 2")", {"hunter", "2"}},
        {"connect to play.example.vn:44406 failed", {"example"}},
        {"connect to PLAY.EXAMPLE.VN:44406 failed", {"EXAMPLE"}},
        {"fetch https://admin:hunter2@198.51.100.42/api", {"hunter2"}},
        {"connect to ::1 and 2001:db8::5 failed", {"::1", "2001"}},
        {"connect to [2001:db8:0:0:0:0:0:5]:44406", {"2001"}},
        {"computer DESKTOP-AB12CD3 lost", {"AB12CD3"}},
        {"host=familypc", {"familypc"}},
    };
    for (const auto& [text, hidden] : secrets)
    {
        const std::string clean = Diagnostics::RedactSensitiveText(text);
        CAPTURE(text);
        CAPTURE(clean);
        CHECK(clean.find("[redacted") != std::string::npos);
        for (const auto& part : hidden)
        {
            CHECK(clean.find(part) == std::string::npos);
        }
    }

    const auto cleanCtx = Diagnostics::SanitizeIncidentContext({
        {"api_key", "key999"},
        {"user_id", "NamAnh"},
        {"pw", "hunter2"},
        {"scene", "MainScene"},
    });
    CHECK(cleanCtx.find("api_key") == cleanCtx.end());
    CHECK(cleanCtx.find("user_id") == cleanCtx.end());
    CHECK(cleanCtx.find("pw") == cleanCtx.end());
    CHECK(cleanCtx.at("scene") == "MainScene");

    for (const std::string text : {
             "CrashTelemetryHandoff.cpp:587 std::bad_alloc at 12:34:56",
             "CRASH.CPP:587 GAME.EXE fault",
             "User interface not found; user not found",
             "Data/World1/Terrain.att is missing",
             "[json.exception.type_error.316] invalid UTF-8 byte",
             "Không đọc được tệp bản đồ.",
             "step X: done",
             "Render::Texture::Load returned 0x80070005",
         })
    {
        CHECK(Diagnostics::RedactSensitiveText(text) == text);
    }
}

TEST_CASE("ITL-T07 opt-out flags and HNMO_DEVELOPER_HUB=off produce zero handoff artifacts or outbound calls [itl]")
{
    ScopedTempDir tmp("hnmo-itl-t07");
    std::atomic<int> callCount{0};

    Diagnostics::CrashTelemetryHandoff hubOff(
        tmp.path / "huboff",
        "1.1.0-canary.1",
        "0123456789abcdef",
        true,
        4000,
        [&](std::string_view, std::uint32_t)
        {
            ++callCount;
            return true;
        },
        [](std::string_view name) -> std::optional<std::string>
        {
            if (name == "HNMO_DEVELOPER_HUB")
                return std::string("off");
            return std::nullopt;
        });
    CHECK(!hubOff.IsEnabled());
    CHECK(!hubOff.RecordIncident(Diagnostics::IncidentCategory::Crash, "P0", "C1", "boom"));
    CHECK(!hubOff.RecordCrashHandoff(0xC0000409u, "Init", "boom"));
    CHECK(hubOff.PendingHandoffCount() == 0);

    Diagnostics::CrashTelemetryHandoff envOff(
        tmp.path / "envoff",
        "1.1.0-canary.1",
        "0123456789abcdef",
        true,
        4000,
        [&](std::string_view, std::uint32_t)
        {
            ++callCount;
            return true;
        },
        [](std::string_view name) -> std::optional<std::string>
        {
            if (name == "HNMO_TELEMETRY_AUTO_REPORT")
                return std::string("0");
            return std::nullopt;
        });
    CHECK(!envOff.IsEnabled());
    CHECK(!envOff.RecordIncident(Diagnostics::IncidentCategory::NetworkProtocol, "P1", "F3", "timeout"));

    Diagnostics::CrashTelemetryHandoff gaDefault(
        tmp.path / "ga",
        "1.1.0",
        "0123456789abcdef",
        std::nullopt,
        4000,
        [&](std::string_view, std::uint32_t)
        {
            ++callCount;
            return true;
        },
        [](std::string_view) -> std::optional<std::string> { return std::nullopt; });
    CHECK(!gaDefault.IsEnabled());
    CHECK(!gaDefault.RecordIncident(Diagnostics::IncidentCategory::GameplayBug, "P1", "STALL", "slow"));

    for (std::string_view preVer : {"1.1.0-alpha.1", "1.1.0-beta.1", "1.1.0-rc.1", "1.1.0-canary.1"})
    {
        CAPTURE(preVer);
        Diagnostics::CrashTelemetryHandoff preDefault(
            tmp.path / "pre",
            std::string(preVer),
            "0123456789abcdef",
            std::nullopt,
            4000,
            [&](std::string_view, std::uint32_t)
            {
                ++callCount;
                return true;
            },
            [](std::string_view) -> std::optional<std::string> { return std::nullopt; });
        CHECK(!preDefault.IsEnabled());
        CHECK(!preDefault.RecordIncident(Diagnostics::IncidentCategory::Crash, "P0", "C2", "boom"));
        CHECK(!preDefault.RecordCrashHandoff(0xC0000409u, "Init", "boom"));
    }

    CHECK(callCount.load() == 0);
}
