#include <doctest/doctest.h>

#include "Core/Utilities/BugReportContextCollector.h"

#include <array>
#include <string>
#include <string_view>

using Core::Utilities::BugReportContextInput;
using Core::Utilities::CollectRedactedBugReportContext;
using Core::Utilities::RedactSensitiveDiagnostics;

TEST_CASE("BugReportContextCollector redacts Windows and POSIX user profile paths")
{
    const std::string raw =
        std::string("Crash loading C:") + "\\Users\\testplayer\\AppData\\Local\\HNMO\\client.log and /home"
        + "/alice/mu/data.txt";
    const std::string redacted = RedactSensitiveDiagnostics(raw);

    CHECK(redacted.find("testplayer") == std::string::npos);
    CHECK(redacted.find("alice") == std::string::npos);
    CHECK(redacted.find("[REDACTED_PATH]") != std::string::npos);
}

TEST_CASE("BugReportContextCollector redacts emails and bearer/query tokens")
{
    const std::string raw =
        "user=player.one@example.com Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.abc.xyz token=secret123 api_key=key999";
    const std::string redacted = RedactSensitiveDiagnostics(raw);

    CHECK(redacted.find("player.one@example.com") == std::string::npos);
    CHECK(redacted.find("eyJhbGciOiJIUzI1NiJ9") == std::string::npos);
    CHECK(redacted.find("secret123") == std::string::npos);
    CHECK(redacted.find("key999") == std::string::npos);
    CHECK(redacted.find("[REDACTED_EMAIL]") != std::string::npos);
    CHECK(redacted.find("[REDACTED_TOKEN]") != std::string::npos);
}

TEST_CASE("BugReportContextCollector formats version, resolution, FPS cap, language, and error codes")
{
    const std::string err0 = std::string("E_BMD_TRUNCATED(C:") + "\\Users\\player\\game.bmd)";
    const std::array<std::string_view, 2> errors{
        err0,
        "E_NET_TIMEOUT(token=abcd1234)",
    };
    const BugReportContextInput input{
        "1.0.9",
        1920,
        1080,
        60,
        "vi",
        errors,
    };

    const std::string collected = CollectRedactedBugReportContext(input, 512);
    CHECK(collected.find("version 1.0.9") != std::string::npos);
    CHECK(collected.find("window 1920x1080") != std::string::npos);
    CHECK(collected.find("fps_cap 60") != std::string::npos);
    CHECK(collected.find("language vi") != std::string::npos);
    CHECK(collected.find("E_BMD_TRUNCATED([REDACTED_PATH])") != std::string::npos);
    CHECK(collected.find("bob") == std::string::npos);
    CHECK(collected.find("abcd1234") == std::string::npos);
}

TEST_CASE("BugReportContextCollector enforces strict maxBytes bound")
{
    const std::array<std::string_view, 4> errors{"ERR_001", "ERR_002", "ERR_003", "ERR_004"};
    const BugReportContextInput input{"1.0.9-nightly", 3440, 1440, 144, "en", errors};

    const std::string bounded = CollectRedactedBugReportContext(input, 48);
    CHECK(bounded.size() <= 48);
    CHECK(CollectRedactedBugReportContext(input, 0).empty());
}
