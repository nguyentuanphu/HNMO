#include <doctest.h>

#include "App/StartupCrashGuard.h"
#include "Core/Text/Utf8Path.h"

#include <array>
#include <cstdlib>
#include <exception>
#include <filesystem>
#include <stdexcept>
#include <string>

#ifdef _WIN32
#include <crtdbg.h>
#endif

TEST_CASE("RunGuardedStartupStep catches std::exception and non-std throws with phase diagnostics")
{
    std::string recordedPhase;
    std::string recordedDetail;
    const auto recorder = [&](std::string_view phase, std::string_view detail)
    {
        recordedPhase = std::string(phase);
        recordedDetail = std::string(detail);
    };

    CHECK(App::RunGuardedStartupStep("SDL_AppInit", []() { return true; }, recorder));
    CHECK(recordedPhase.empty());
    CHECK(recordedDetail.empty());

    const bool stdCaught = App::RunGuardedStartupStep(
        "PrepareSceneBeforeFrame",
        []() -> bool { throw std::runtime_error("corrupt ui manifest"); },
        recorder);
    CHECK_FALSE(stdCaught);
    CHECK(recordedPhase == "PrepareSceneBeforeFrame");
    CHECK(recordedDetail == "corrupt ui manifest");

    recordedPhase.clear();
    recordedDetail.clear();
    const bool unknownCaught = App::RunGuardedVoidStep(
        "CreateLogInScene",
        []() { throw 404; },
        recorder);
    CHECK_FALSE(unknownCaught);
    CHECK(recordedPhase == "CreateLogInScene");
    CHECK_FALSE(recordedDetail.empty());
}

TEST_CASE("ParseMacroLines bounds oversized macro tokens and ignores extra entries")
{
    wchar_t macros[10][256]{};
    const std::wstring oversizedFirst(600, L'A');
    const std::wstring input = oversizedFirst + L"\n/post hello\n" + std::wstring(400, L'Z') +
                               L"\n4\n5\n6\n7\n8\n9\n10\n11_ignored\n12_ignored\n";

    const std::size_t parsed = App::ParseMacroLines(input, macros, 10);
    CHECK(parsed == 10);
    CHECK(std::wstring(macros[0]).size() == 255);
    CHECK(macros[0][255] == L'\0');
    CHECK(std::wstring(macros[1]) == L"/post");
    CHECK(std::wstring(macros[2]) == L"hello");
    CHECK(std::wstring(macros[3]).size() == 255);
    CHECK(std::wstring(macros[9]) == L"9");

    CHECK(App::ParseMacroLines(L"one two", nullptr, 10) == 0);
    CHECK(App::ParseMacroLines(L"one two", macros, 0) == 0);
}

TEST_CASE("SafePathToUtf8 handles empty, ASCII, and accented Vietnamese Windows paths without throwing")
{
    CHECK(App::SafePathToUtf8(std::filesystem::path{}).empty());

    const std::filesystem::path asciiPath =
        std::filesystem::path("logs") / "hnmo" / "HNMO-error.log";
    CHECK(App::SafePathToUtf8(asciiPath).find("HNMO-error.log") != std::string::npos);

    const std::filesystem::path viPath =
        std::filesystem::path("profiles") / L"Nguy\u1EC5n V\u0103n A" / "HNMO" / "HNMO-error.log";
    const std::string utf8 = App::SafePathToUtf8(viPath);
    CHECK_FALSE(utf8.empty());
    CHECK(utf8.find("HNMO-error.log") != std::string::npos);
    CHECK(utf8.find("Nguy") != std::string::npos);
}

TEST_CASE("Startup failure messages provide EN and VI repair instructions with failing phase")
{
    CHECK(App::FormatStartupFailureTitle("en").find("Startup Error") != std::string::npos);
    CHECK(App::FormatStartupFailureTitle("vi").find("khởi động") != std::string::npos);

    const std::string enMsg = App::FormatStartupFailureMessage("en", "BundledFonts", "font load failed");
    CHECK(enMsg.find("BundledFonts") != std::string::npos);
    CHECK(enMsg.find("font load failed") != std::string::npos);
    CHECK(enMsg.find("Repair files") != std::string::npos);
    CHECK(enMsg.find("MuError.log") != std::string::npos);

    const std::string viMsg = App::FormatStartupFailureMessage("vi", "CreateLogInScene", "theme parse failed");
    CHECK(viMsg.find("CreateLogInScene") != std::string::npos);
    CHECK(viMsg.find("theme parse failed") != std::string::npos);
    CHECK(viMsg.find("Sửa lỗi tệp game") != std::string::npos);
    CHECK(viMsg.find("MuError.log") != std::string::npos);
}

TEST_CASE("ScopedStartupCrashHandlers installs and cleanly restores terminate and CRT handlers")
{
    const auto originalTerminate = std::get_terminate();
#ifdef _WIN32
    const auto originalInvalidParam = _get_invalid_parameter_handler();
    const auto originalPurecall = _get_purecall_handler();
#endif

    App::SetActiveStartupPhase("PhaseBeforeScope");
    CHECK(App::GetActiveStartupPhase() == "PhaseBeforeScope");

    const std::string longPhase(300, 'x');
    App::SetActiveStartupPhase(longPhase);
    CHECK(App::GetActiveStartupPhase().size() < 128);

    {
        App::ScopedStartupCrashHandlers guard([](std::string_view, std::string_view, std::string_view) {});
        CHECK(std::get_terminate() != originalTerminate);
#ifdef _WIN32
        CHECK(_get_invalid_parameter_handler() != originalInvalidParam);
        CHECK(_get_purecall_handler() != originalPurecall);
#endif
    }

    CHECK(std::get_terminate() == originalTerminate);
#ifdef _WIN32
    CHECK(_get_invalid_parameter_handler() == originalInvalidParam);
    CHECK(_get_purecall_handler() == originalPurecall);
#endif
}

TEST_CASE("UTF-8 shader and font path helpers preserve accented Vietnamese Windows paths and init phases")
{
    const std::filesystem::path viRoot =
        std::filesystem::path(L"Th\u1EED nghi\u1EC7m Vi\u1EC7t") / "shaders" / "basic_textured.vert.spv";
    const std::string utf8 = App::SafePathToUtf8(viRoot);
    CHECK_FALSE(utf8.empty());
    CHECK(utf8.find("basic_textured.vert.spv") != std::string::npos);

    const std::filesystem::path roundTripped = Core::Text::PathFromUtf8(utf8);
    CHECK(roundTripped.wstring() == viRoot.wstring());

    std::error_code missingEc;
    CHECK_FALSE(std::filesystem::exists(
        Core::Text::PathFromUtf8("nonexistent_drive_or_dir") / "basic_textured.vert.spv", missingEc));

    App::SetActiveStartupPhase("InitSDLGpuRenderer");
    CHECK(App::GetActiveStartupPhase() == "InitSDLGpuRenderer");
    App::SetActiveStartupPhase("RmlUiRuntime");
    CHECK(App::GetActiveStartupPhase() == "RmlUiRuntime");
}
