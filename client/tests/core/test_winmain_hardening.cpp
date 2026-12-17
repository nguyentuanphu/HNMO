#include "stdafx.h"

#include "doctest.h"

#include "App/Platform/Windows/Winmain.h"
#include "Core/Platform/ServerPort.h"
#include "Core/Platform/WindowTitle.h"
#include "Network/Server/WSclient.h"

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <string>

#ifndef _WIN32
#include <stdlib.h>
#endif

extern BOOL g_bGameServerConnected;

TEST_CASE("GetFileNameOfFilePath handles null, empty, quoted, and oversized paths [core][winmain]")
{
    wchar_t out[MAX_PATH] = {};

    CHECK(GetFileNameOfFilePath(out, nullptr) == FALSE);
    CHECK(out[0] == L'\0');
    CHECK(GetFileNameOfFilePath(nullptr, L"Main.exe") == FALSE);
    CHECK(GetFileNameOfFilePath(out, L"Main.exe", 0) == FALSE);

    out[0] = L'x';
    CHECK(GetFileNameOfFilePath(out, L"") == TRUE);
    CHECK(out[0] == L'\0');

    CHECK(GetFileNameOfFilePath(out, L"\"C:\\Program Files\\HNMO\\Main.exe\" --enable-taskpool") == TRUE);
    CHECK(std::wstring(out) == L"Main.exe");

    CHECK(GetFileNameOfFilePath(out, L"Main.exe /u 127.0.0.1") == TRUE);
    CHECK(std::wstring(out) == L"Main.exe");

    CHECK(GetFileNameOfFilePath(out, L"C:\\HNMO\\") == TRUE);
    CHECK(std::wstring(out).empty());

    std::array<wchar_t, 12> guarded{};
    guarded.fill(L'#');
    CHECK(GetFileNameOfFilePath(guarded.data(), L"C:\\dir\\VeryLongExecutableName.exe", 8) == FALSE);
    CHECK(guarded[0] == L'\0');
    for (std::size_t i = 8; i < guarded.size(); ++i)
    {
        CHECK(guarded[i] == L'#');
    }
}

TEST_CASE("GenerateCheckSum avoids underflow on null or short buffers [core][winmain]")
{
    constexpr WORD kKey = 0x1234;
    const DWORD emptyHash = static_cast<DWORD>(kKey) << 9;

    CHECK(GenerateCheckSum(nullptr, 16, kKey) == emptyHash);

    const std::array<BYTE, 3> tinyBuffer = {0x11, 0x22, 0x33};
    CHECK(GenerateCheckSum(tinyBuffer.data(), 0, kKey) == emptyHash);
    CHECK(GenerateCheckSum(tinyBuffer.data(), 1, kKey) == emptyHash);
    CHECK(GenerateCheckSum(tinyBuffer.data(), 2, kKey) == emptyHash);
    CHECK(GenerateCheckSum(tinyBuffer.data(), 3, kKey) == emptyHash);

    const std::array<BYTE, 8> twoWords = {1, 2, 3, 4, 5, 6, 7, 8};
    const DWORD oneWordHash = GenerateCheckSum(twoWords.data(), 4, kKey);
    const DWORD sevenByteHash = GenerateCheckSum(twoWords.data(), 7, kKey);
    const DWORD twoWordHash = GenerateCheckSum(twoWords.data(), 8, kKey);

    CHECK(oneWordHash != emptyHash);
    CHECK(sevenByteHash == oneWordHash);
    CHECK(twoWordHash != oneWordHash);
}

TEST_CASE("GetConnectServerInfo rejects null arguments and parses valid options [core][winmain]")
{
    wchar_t url[Core::Platform::MaxServerHostLength + 1] = {};
    WORD port = 0;

    CHECK(GetConnectServerInfo(nullptr, url, &port) == FALSE);
    CHECK(GetConnectServerInfo(L"/u127.0.0.1 /p44405", nullptr, &port) == FALSE);
    CHECK(GetConnectServerInfo(L"/u127.0.0.1 /p44405", url, nullptr) == FALSE);

    CHECK(GetConnectServerInfo(L"Main.exe /u127.0.0.1 /p44405", url, &port) == TRUE);
    CHECK(std::wstring(url) == L"127.0.0.1");
    CHECK(port == 44405);

    const std::wstring hugeHost(Core::Platform::MaxServerHostLength + 10, L'a');
    const std::wstring oversizedCmd = L"/u" + hugeHost + L" /p44405";
    CHECK(GetConnectServerInfo(oversizedCmd.c_str(), url, &port) == FALSE);
}

TEST_CASE("CheckHack returns safely when disconnected or client state is null [core][winmain]")
{
    const BOOL savedConnected = g_bGameServerConnected;
    auto* const savedSocket = SocketClient;
    auto* const savedAttr = CharacterAttribute;

    g_bGameServerConnected = FALSE;
    SocketClient = nullptr;
    CharacterAttribute = nullptr;
    CheckHack();

    g_bGameServerConnected = TRUE;
    CheckHack();

    CharacterAttribute = savedAttr;
    CheckHack();

    g_bGameServerConnected = savedConnected;
    SocketClient = savedSocket;
    CharacterAttribute = savedAttr;
}

TEST_CASE("Destroy and CPU_AVG expose atomic state cleanly [core][winmain]")
{
    const bool savedDestroy = Destroy.load(std::memory_order_relaxed);
    const double savedCpu = CPU_AVG.load(std::memory_order_relaxed);

    Destroy.store(true, std::memory_order_relaxed);
    CHECK(Destroy.load(std::memory_order_relaxed) == true);
    Destroy.store(false, std::memory_order_relaxed);
    CHECK(Destroy.load(std::memory_order_relaxed) == false);

    CPU_AVG.store(42.5, std::memory_order_relaxed);
    CHECK(CPU_AVG.load(std::memory_order_relaxed) == doctest::Approx(42.5));

    Destroy.store(savedDestroy, std::memory_order_relaxed);
    CPU_AVG.store(savedCpu, std::memory_order_relaxed);
}

TEST_CASE("TryApplyWorkingDirectory rejects invalid directories and updates CWD cleanly [core][winmain]")
{
    const auto savedCwd = std::filesystem::current_path();
    struct RestoreCwd
    {
        std::filesystem::path prev;
        ~RestoreCwd()
        {
            std::error_code ec;
            std::filesystem::current_path(prev, ec);
        }
    } restore{savedCwd};

    const auto missingDir = std::filesystem::temp_directory_path() / "hnmo_missing_cwd_nc4_nonexistent";
    std::filesystem::remove_all(missingDir);
    const WorkingDirectoryResult missingResult = TryApplyWorkingDirectory(missingDir);
    CHECK_FALSE(missingResult.ok);
    CHECK(static_cast<bool>(missingResult.error));
    CHECK(missingResult.resolvedDir == missingDir);
    CHECK(std::filesystem::current_path() == savedCwd);

    const WorkingDirectoryResult emptyResult = TryApplyWorkingDirectory(std::filesystem::path{});
    CHECK_FALSE(emptyResult.ok);
    CHECK(static_cast<bool>(emptyResult.error));
    CHECK(std::filesystem::current_path() == savedCwd);

    const auto validBase = std::filesystem::temp_directory_path() / "hnmo_valid_cwd_nc4";
    std::filesystem::remove_all(validBase);
    std::filesystem::create_directories(validBase / "game");
    const WorkingDirectoryResult validResult = TryApplyWorkingDirectory(validBase / "game");
    CHECK(validResult.ok);
    CHECK_FALSE(static_cast<bool>(validResult.error));
    CHECK(std::filesystem::weakly_canonical(std::filesystem::current_path()) ==
          std::filesystem::weakly_canonical(validBase / "game"));

    std::filesystem::current_path(savedCwd);
    std::filesystem::remove_all(validBase);
}

TEST_CASE("Desktop SDL window title resolves configured host name with neutral fallback [core][winmain][u4]")
{
    struct ScopedHostNameEnv
    {
        std::string previous;
        ScopedHostNameEnv()
        {
            const char* raw = std::getenv(Core::Platform::kHostNameEnvVar);
            if (raw != nullptr)
                previous = raw;
        }
        ~ScopedHostNameEnv()
        {
            SetValue(previous.empty() ? nullptr : previous.c_str());
        }
        static void SetValue(const char* value)
        {
#ifdef _WIN32
            _putenv_s(Core::Platform::kHostNameEnvVar, value != nullptr ? value : "");
#else
            if (value == nullptr || value[0] == '\0')
                ::unsetenv(Core::Platform::kHostNameEnvVar);
            else
                ::setenv(Core::Platform::kHostNameEnvVar, value, 1);
#endif
        }
    } scopedEnv;

    ScopedHostNameEnv::SetValue(nullptr);
    CHECK(Core::Platform::ResolveInitialWindowTitle() == "MU Online");
    CHECK(Core::Platform::ResolveInitialWindowTitle() != "HNMO");

    ScopedHostNameEnv::SetValue(" \r\n\t ");
    CHECK(Core::Platform::ResolveInitialWindowTitle() == "MU Online");

    ScopedHostNameEnv::SetValue("  Valhalla\tMU\r\n");
    CHECK(Core::Platform::ResolveInitialWindowTitle() == "Valhalla MU");

    // Multi-byte UTF-8 boundary check: 127 ASCII bytes + 2-byte UTF-8 character ('é' = C3 A9) must trim cleanly.
    const std::string boundaryHost = std::string(127, 'A') + "\xC3\xA9" + "Z";
    const std::string sanitizedBoundary = Core::Platform::SanitizeHostNameTitle(boundaryHost);
    CHECK(sanitizedBoundary.size() == 127);

    CHECK(Core::Platform::ParseLauncherInfoHostName(R"({"name":"  Aurora Realm  ","status":"online"})") ==
          std::optional<std::string>("Aurora Realm"));
    CHECK_FALSE(Core::Platform::ParseLauncherInfoHostName(R"({"name":"   ","status":"online"})").has_value());
    CHECK_FALSE(Core::Platform::ParseLauncherInfoHostName(R"({"status":"online"})").has_value());
    CHECK_FALSE(Core::Platform::ParseLauncherInfoHostName("not-json").has_value());
}

TEST_CASE("Window title decodes wide host name env var and strips bidi format characters [core][winmain][u4]")
{
    struct ScopedWideHostNameEnv
    {
#ifdef _WIN32
        std::wstring previous;
        bool hadValue = false;
        ScopedWideHostNameEnv()
        {
            if (const wchar_t* raw = _wgetenv(L"HNMO_HOST_NAME"); raw != nullptr)
            {
                previous = raw;
                hadValue = true;
            }
        }
        ~ScopedWideHostNameEnv()
        {
            SetWide(hadValue ? previous.c_str() : nullptr);
        }
        static void SetWide(const wchar_t* value)
        {
            _wputenv_s(L"HNMO_HOST_NAME", value != nullptr ? value : L"");
        }
#else
        std::string previous;
        bool hadValue = false;
        ScopedWideHostNameEnv()
        {
            if (const char* raw = std::getenv(Core::Platform::kHostNameEnvVar); raw != nullptr)
            {
                previous = raw;
                hadValue = true;
            }
        }
        ~ScopedWideHostNameEnv()
        {
            SetNarrow(hadValue ? previous.c_str() : nullptr);
        }
        static void SetNarrow(const char* value)
        {
            if (value == nullptr || value[0] == '\0')
                ::unsetenv(Core::Platform::kHostNameEnvVar);
            else
                ::setenv(Core::Platform::kHostNameEnvVar, value, 1);
        }
#endif
    } scopedEnv;

#ifdef _WIN32
    ScopedWideHostNameEnv::SetWide(L"M\u00E1y ch\u1EE7 Vi\u1EC7t");
#else
    ScopedWideHostNameEnv::SetNarrow("M\xC3\xA1y ch\xE1\xBB\xA7 Vi\xE1\xBB\x87t");
#endif
    CHECK(Core::Platform::ResolveInitialWindowTitle() == "M\xC3\xA1y ch\xE1\xBB\xA7 Vi\xE1\xBB\x87t");

    // Strip bidi embeddings/overrides/isolates (U+202A..U+202E and U+2066..U+2069).
    CHECK(Core::Platform::SanitizeHostNameTitle("Val\xE2\x80\xAEhalla") == "Valhalla");
    CHECK(Core::Platform::SanitizeHostNameTitle(
              "\xE2\x80\xAA\xE2\x80\xAB\xE2\x80\xAC\xE2\x80\xAD\xE2\x80\xAE"
              "Realm\xE2\x81\xA6\xE2\x81\xA7\xE2\x81\xA8\xE2\x81\xA9 MU") == "Realm MU");
    CHECK(Core::Platform::SanitizeHostNameTitle("\xE2\x80\xAE \r\n\t \xE2\x81\xA6").empty());
    CHECK(Core::Platform::ParseLauncherInfoHostName(
              "{\"name\":\"\xE2\x80\xAE" "M\xC3\xA1y ch\xE1\xBB\xA7 Vi\xE1\xBB\x87t\xE2\x80\xAC\"}") ==
          std::optional<std::string>("M\xC3\xA1y ch\xE1\xBB\xA7 Vi\xE1\xBB\x87t"));

    // 4-byte astral emoji straddling the 128-byte UTF-8 cap must truncate cleanly before lead byte.
    const std::string emojiBoundary = std::string(126, 'A') + "\xF0\x9F\x8F\xB0" + "Z";
    CHECK(Core::Platform::SanitizeHostNameTitle(emojiBoundary) == std::string(126, 'A'));
}
