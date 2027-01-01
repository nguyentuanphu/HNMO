// <copyright file="test_hang_watchdog.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "App/HangWatchdog.h"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>

using namespace App;

namespace
{
std::filesystem::path MakeTempReportPath()
{
    const auto stamp = std::chrono::steady_clock::now().time_since_epoch().count();
    return std::filesystem::temp_directory_path() / ("hnmo_hang_test_" + std::to_string(stamp) + ".txt");
}

std::string ReadAllText(const std::filesystem::path& path)
{
    std::ifstream in(path, std::ios::in | std::ios::binary);
    std::ostringstream ss;
    ss << in.rdbuf();
    return ss.str();
}
} // namespace

TEST_CASE("HangWatchdog redacts passwords, tokens, emails, accounts, and character names")
{
    const std::string line =
        "login password=MySecret123 token=abc999 email=player@example.com account=myacc char=HeroName";
    const std::string clean = SanitizeHangReportLine(line);
    CHECK(clean.find("MySecret123") == std::string::npos);
    CHECK(clean.find("abc999") == std::string::npos);
    CHECK(clean.find("player@example.com") == std::string::npos);
    CHECK(clean.find("myacc") == std::string::npos);
    CHECK(clean.find("HeroName") == std::string::npos);
    CHECK(clean.find("[redacted]") != std::string::npos);

    const std::string bareEmail = SanitizeHangReportLine("contact support@example.org");
    CHECK(bareEmail.find("support@example.org") == std::string::npos);
    CHECK(bareEmail.find("[redacted-email]") != std::string::npos);
}

TEST_CASE("HangWatchdog writes one redacted report on stall and rotates it on next startup")
{
    const std::filesystem::path reportPath = MakeTempReportPath();
    std::filesystem::path rotatedPath = reportPath;
    rotatedPath += ".last";
    std::error_code ec;
    std::filesystem::remove(reportPath, ec);
    std::filesystem::remove(rotatedPath, ec);

    HangWatchdog watchdog;
    watchdog.Start(reportPath, 5000);
    watchdog.RecordHeartbeat("RenderScene", 10000);
    watchdog.RecordBreadcrumb("phase=map_load password=secretpass user=testacct");
    watchdog.RecordBreadcrumb("phase=draw_frame");

    // Below threshold -> no report.
    CHECK_FALSE(watchdog.CheckOnce(14999));
    CHECK_FALSE(std::filesystem::exists(reportPath));

    // At/above threshold -> writes one report.
    CHECK(watchdog.CheckOnce(15000));
    CHECK(std::filesystem::exists(reportPath));
    CHECK(watchdog.DidReportCurrentStall());

    // Duplicate check during same stall does not rewrite.
    CHECK_FALSE(watchdog.CheckOnce(18000));

    const std::string body = ReadAllText(reportPath);
    CHECK(body.find("OfferLowerGraphics=1") != std::string::npos);
    CHECK(body.find("Phase=RenderScene") != std::string::npos);
    CHECK(body.find("secretpass") == std::string::npos);
    CHECK(body.find("testacct") == std::string::npos);
    CHECK(body.find("phase=draw_frame") != std::string::npos);

    // Next startup consumes and rotates the report once.
    CHECK(ConsumePendingHangReport(reportPath));
    CHECK_FALSE(std::filesystem::exists(reportPath));
    CHECK(std::filesystem::exists(rotatedPath));
    CHECK_FALSE(ConsumePendingHangReport(reportPath));

    // Sleep/wake clock jump between watchdog ticks does not trigger a false hang.
    watchdog.RecordHeartbeat("RenderScene", 20000);
    CHECK_FALSE(watchdog.CheckOnce(45000, 21000));
    CHECK_FALSE(watchdog.DidReportCurrentStall());

    // Pausing (e.g. window drag) suppresses stall reporting and resets heartbeat on resume.
    watchdog.RecordHeartbeat("RenderScene", 50000);
    watchdog.SetPaused(true, 51000);
    CHECK_FALSE(watchdog.CheckOnce(70000, 69000));
    watchdog.SetPaused(false, 70000);
    CHECK_FALSE(watchdog.CheckOnce(72000, 71000));

    watchdog.Stop();
    std::filesystem::remove(reportPath, ec);
    std::filesystem::remove(rotatedPath, ec);
}

TEST_CASE("HangWatchdog stays quiet before first frame so modal prompts and unpack cannot loop")
{
    const std::filesystem::path reportPath = MakeTempReportPath();
    std::error_code ec;
    std::filesystem::remove(reportPath, ec);

    HangWatchdog watchdog;
    watchdog.Start(reportPath, 5000, /*startPaused=*/true);
    CHECK(watchdog.IsWaitingForFirstFrame());

    // Simulate reading the recovery dialog or unpacking files for > 20 seconds before frame 1.
    CHECK_FALSE(watchdog.CheckOnce(10000, 9000));
    CHECK_FALSE(watchdog.CheckOnce(25000, 24000));
    CHECK_FALSE(watchdog.CheckOnce(40000, 39000));
    CHECK_FALSE(std::filesystem::exists(reportPath));

    // Once SDL_AppIterate marks the first frame, real stalls report normally.
    watchdog.MarkFirstFrame(40000);
    CHECK_FALSE(watchdog.IsWaitingForFirstFrame());
    CHECK_FALSE(watchdog.CheckOnce(44999, 44000));
    CHECK(watchdog.CheckOnce(45000, 44000));
    CHECK(std::filesystem::exists(reportPath));

    watchdog.Stop();
    std::filesystem::remove(reportPath, ec);
}
