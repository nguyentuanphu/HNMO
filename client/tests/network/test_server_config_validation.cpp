// Flow Code: VS1-NET-CONFIG-SERVER
// Story:     3.4.2 - Server Connection Configuration
// AC:        AC-4, AC-5, AC-STD-2, AC-STD-11
//
// doctest unit tests for GameConfig validation helpers.
// Tests validate boundary and edge-case behaviour required by AC-4 and AC-5.
// These tests do NOT require config.ini at test time — they call the free
// functions ValidateServerPort() and ValidateServerIP() directly.
//
// Run: ctest --test-dir build -R "3.4.2"

#include "doctest.h"
#include <chrono>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <optional>
#include <string>

#include "Data/GameConfig/GameConfigConstants.h"
#include "Data/GameConfig/GameConfigValidation.h"

// =============================================================================
// AC-4: ValidateServerPort — boundary and invalid-value behaviour
// =============================================================================

TEST_CASE("AC-4: ValidateServerPort rejects invalid port values [network][server-config][ac-4]")
{
    SUBCASE("AC-4: Port 0 is invalid — returns default 44405")
    {
        // GIVEN: port value of 0 (at or below valid range)
        int value = 0;
        int defaultPort = 44405;

        // WHEN: validating the port
        int result = GameConfigValidation::ValidateServerPort(value, defaultPort);

        // THEN: default is substituted
        REQUIRE(result == 44405);
    }

    SUBCASE("AC-4: Port 65536 is invalid — returns default 44405")
    {
        // GIVEN: port value above valid range
        int value = 65536;
        int defaultPort = 44405;

        // WHEN: validating the port
        int result = GameConfigValidation::ValidateServerPort(value, defaultPort);

        // THEN: default is substituted
        REQUIRE(result == 44405);
    }

    SUBCASE("AC-4: Port 65535 is valid — returns 65535")
    {
        // GIVEN: maximum valid port
        int value = 65535;
        int defaultPort = 44405;

        // WHEN: validating the port
        int result = GameConfigValidation::ValidateServerPort(value, defaultPort);

        // THEN: the value is preserved
        REQUIRE(result == 65535);
    }

    SUBCASE("AC-4: Port 44405 (normal HNMO default) is valid — returns 44405")
    {
        // GIVEN: the HNMO default port
        int value = 44405;
        int defaultPort = 44405;

        // WHEN: validating the port
        int result = GameConfigValidation::ValidateServerPort(value, defaultPort);

        // THEN: the value is preserved
        REQUIRE(result == 44405);
    }

    SUBCASE("AC-4: Port 1 is valid (minimum valid port) — returns 1")
    {
        // GIVEN: the minimum valid port (immediately above the 0 boundary)
        int value = 1;
        int defaultPort = 44405;

        // WHEN: validating the port
        int result = GameConfigValidation::ValidateServerPort(value, defaultPort);

        // THEN: the value is preserved (1 is valid per AC-4: rejects <= 0 or > 65535)
        REQUIRE(result == 1);
    }

    SUBCASE("AC-4: Negative port is invalid — returns default")
    {
        // GIVEN: a negative port value
        int value = -1;
        int defaultPort = 44405;

        // WHEN: validating the port
        int result = GameConfigValidation::ValidateServerPort(value, defaultPort);

        // THEN: default is substituted
        REQUIRE(result == 44405);
    }
}

// =============================================================================
// AC-5: ValidateServerIP — empty / whitespace-only / valid-value behaviour
// =============================================================================

TEST_CASE("AC-5: ValidateServerIP rejects empty and whitespace-only values [network][server-config][ac-5]")
{
    SUBCASE("AC-5: Empty string — returns default 'localhost'")
    {
        // GIVEN: an empty ServerIP string
        std::wstring value = L"";
        std::wstring defaultIP = L"localhost";

        // WHEN: validating the IP
        std::wstring result = GameConfigValidation::ValidateServerIP(value, defaultIP);

        // THEN: default is substituted
        REQUIRE(result == L"localhost");
    }

    SUBCASE("AC-5: Whitespace-only string — returns default 'localhost'")
    {
        // GIVEN: a whitespace-only ServerIP string
        std::wstring value = L"   ";
        std::wstring defaultIP = L"localhost";

        // WHEN: validating the IP
        std::wstring result = GameConfigValidation::ValidateServerIP(value, defaultIP);

        // THEN: default is substituted (whitespace trimmed → empty)
        REQUIRE(result == L"localhost");
    }

    SUBCASE("AC-5: Mixed whitespace (tabs and spaces) — returns default")
    {
        // GIVEN: a tab+space-only string
        std::wstring value = L"\t  \t";
        std::wstring defaultIP = L"localhost";

        // WHEN: validating the IP
        std::wstring result = GameConfigValidation::ValidateServerIP(value, defaultIP);

        // THEN: default is substituted
        REQUIRE(result == L"localhost");
    }

    SUBCASE("AC-5: Valid IP address — returns trimmed value unchanged")
    {
        // GIVEN: a valid IPv4 address
        std::wstring value = L"192.168.1.1";
        std::wstring defaultIP = L"localhost";

        // WHEN: validating the IP
        std::wstring result = GameConfigValidation::ValidateServerIP(value, defaultIP);

        // THEN: the value is preserved
        REQUIRE(result == L"192.168.1.1");
    }

    SUBCASE("AC-5: Hostname with surrounding whitespace — returns trimmed hostname")
    {
        // GIVEN: a hostname with leading/trailing whitespace
        std::wstring value = L"  game.server.example.com  ";
        std::wstring defaultIP = L"localhost";

        // WHEN: validating the IP
        std::wstring result = GameConfigValidation::ValidateServerIP(value, defaultIP);

        // THEN: whitespace is trimmed and value is preserved
        REQUIRE(result == L"game.server.example.com");
    }

    SUBCASE("AC-5: 'localhost' value — returns 'localhost' unchanged")
    {
        // GIVEN: the literal default hostname
        std::wstring value = L"localhost";
        std::wstring defaultIP = L"localhost";

        // WHEN: validating the IP
        std::wstring result = GameConfigValidation::ValidateServerIP(value, defaultIP);

        // THEN: the value is preserved
        REQUIRE(result == L"localhost");
    }
}

TEST_CASE("the config file is the one beside the executable unless MU_CONFIG_PATH names another [network][server-config]")
{
    const std::filesystem::path directory = std::filesystem::path("game") / "client";
    CHECK(GameConfigValidation::ResolveConfigPath(directory, nullptr) == directory / "config.ini");
    CHECK(GameConfigValidation::ResolveConfigPath(directory, "") == directory / "config.ini");
    CHECK(GameConfigValidation::ResolveConfigPath(directory, "runs/viewer-config.ini") ==
          std::filesystem::path("runs/viewer-config.ini"));
}

TEST_CASE("ResolveUserConfigPath targets HNMO/config.ini and constants are wired [network][server-config]")
{
    CHECK(std::string(CfgFiles::CfgEnvHnmoConfigPath) == "HNMO_CONFIG_PATH");
    CHECK(std::string(CfgFiles::CfgEnvHnmoRealm) == "HNMO_REALM");

    const std::filesystem::path userPath = GameConfigValidation::ResolveUserConfigPath();
    if (!userPath.empty())
    {
        CHECK(userPath.filename() == std::filesystem::path(CfgFiles::CfgFileName));
        CHECK(userPath.parent_path().filename() == std::filesystem::path("HNMO"));
    }
}

TEST_CASE("ResolvePlayerConfigPath honors HNMO_CONFIG_PATH then MU_CONFIG_PATH then user path then legacy [network][server-config]")
{
    const auto tempRoot = std::filesystem::temp_directory_path() / "hnmo_cfg_resolve_test";
    const std::filesystem::path exeDir = std::filesystem::path("game") / "client";
    const std::filesystem::path userPath = tempRoot / "user" / "HNMO" / "config.ini";
    const std::filesystem::path hnmoOverride = tempRoot / "override" / "hnmo.ini";
    const std::filesystem::path muOverride = tempRoot / "override" / "mu.ini";

    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, hnmoOverride, muOverride, userPath) == hnmoOverride);
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, std::filesystem::path("   "), muOverride, userPath) == muOverride);
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, std::filesystem::path(), std::filesystem::path(), userPath) == userPath);
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, nullptr, "", {}) == exeDir / "config.ini");

    // Relative, non-.ini, and control-character overrides are rejected in favor of lower-precedence paths.
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, "override/hnmo.ini", "override/mu.ini", userPath) == userPath);
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, tempRoot / "override" / "not-ini.txt", muOverride, userPath) == muOverride);
    std::filesystem::path badPath = tempRoot / "override" / "bad.ini";
    badPath += std::filesystem::path::value_type('\n');
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, badPath, muOverride, userPath) == muOverride);

#ifdef _WIN32
    const std::filesystem::path unicodeOverride = tempRoot / L"ng\u01b0\u1eddi_d\u00f9ng" / L"config.INI";
    CHECK(GameConfigValidation::ResolvePlayerConfigPath(
              exeDir, unicodeOverride, muOverride, userPath) == unicodeOverride);
#endif
}

TEST_CASE("MigrateLegacyConfigIfNeeded copies once and never overwrites an existing user config [network][server-config]")
{
    const auto suffix = std::to_string(std::chrono::steady_clock::now().time_since_epoch().count());
    const std::filesystem::path tempRoot = std::filesystem::temp_directory_path() / ("hnmo_cfg_mig_" + suffix);
    std::error_code ec;
    std::filesystem::remove_all(tempRoot, ec);
    std::filesystem::create_directories(tempRoot / "legacy");

    const std::filesystem::path legacyFile = tempRoot / "legacy" / "config.ini";
    const std::filesystem::path userFile = tempRoot / "user" / "HNMO" / "config.ini";

    {
        std::ofstream out(legacyFile);
        out << "[Window]\nWidth=1280\n";
    }

    CHECK(GameConfigValidation::MigrateLegacyConfigIfNeeded(legacyFile, userFile));
    CHECK(std::filesystem::is_regular_file(userFile));

    // No sibling temp files should remain after atomic publish.
    for (const auto& entry : std::filesystem::directory_iterator(userFile.parent_path()))
    {
        CHECK(entry.path().extension() != ".tmp");
    }

    // Mutate user config and verify a second migration attempt does NOT overwrite it.
    {
        std::ofstream out(userFile, std::ios::trunc);
        out << "[Window]\nWidth=1920\n";
    }
    CHECK_FALSE(GameConfigValidation::MigrateLegacyConfigIfNeeded(legacyFile, userFile));

    std::string content;
    {
        std::ifstream in(userFile);
        content.assign(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
    }
    CHECK(content.find("Width=1920") != std::string::npos);

    // Missing legacy source is a safe no-op.
    const std::filesystem::path absentUser = tempRoot / "absent" / "HNMO" / "config.ini";
    CHECK_FALSE(GameConfigValidation::MigrateLegacyConfigIfNeeded(tempRoot / "missing.ini", absentUser));
    CHECK_FALSE(std::filesystem::exists(absentUser));

    // Oversized legacy file (> 256 KiB) is refused.
    const std::filesystem::path hugeLegacy = tempRoot / "legacy" / "huge.ini";
    {
        std::ofstream out(hugeLegacy, std::ios::binary | std::ios::trunc);
        const std::string chunk(1024, 'x');
        for (int i = 0; i < 257; ++i)
        {
            out.write(chunk.data(), static_cast<std::streamsize>(chunk.size()));
        }
    }
    const std::filesystem::path hugeTarget = tempRoot / "huge_user" / "HNMO" / "config.ini";
    CHECK_FALSE(GameConfigValidation::MigrateLegacyConfigIfNeeded(hugeLegacy, hugeTarget));
    CHECK_FALSE(std::filesystem::exists(hugeTarget));

    // Symlink source is refused (when the OS permits creating symlinks without elevation).
    const std::filesystem::path symlinkLegacy = tempRoot / "legacy" / "link.ini";
    std::error_code linkEc;
    std::filesystem::create_symlink(legacyFile, symlinkLegacy, linkEc);
    if (!linkEc)
    {
        const std::filesystem::path symlinkTarget = tempRoot / "link_user" / "HNMO" / "config.ini";
        CHECK_FALSE(GameConfigValidation::MigrateLegacyConfigIfNeeded(symlinkLegacy, symlinkTarget));
        CHECK_FALSE(std::filesystem::exists(symlinkTarget));
    }

    // Dangling symlink destination is refused and never followed/overwritten.
    const std::filesystem::path danglingDest = tempRoot / "dangling" / "HNMO" / "config.ini";
    std::filesystem::create_directories(danglingDest.parent_path(), ec);
    std::error_code destLinkEc;
    std::filesystem::create_symlink(tempRoot / "does_not_exist.ini", danglingDest, destLinkEc);
    if (!destLinkEc)
    {
        CHECK_FALSE(GameConfigValidation::MigrateLegacyConfigIfNeeded(legacyFile, danglingDest));
        CHECK_FALSE(std::filesystem::exists(tempRoot / "does_not_exist.ini"));
    }

    std::filesystem::remove_all(tempRoot, ec);
}

namespace
{
struct TempFolder
{
    std::filesystem::path root;
    explicit TempFolder(const char* name)
        : root(std::filesystem::temp_directory_path() /
               (name + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count())))
    {
        std::filesystem::create_directories(root);
    }
    ~TempFolder()
    {
        std::error_code ignored;
        std::filesystem::remove_all(root, ignored);
    }
};

void WriteText(const std::filesystem::path& path, const std::string& text)
{
    std::filesystem::create_directories(path.parent_path());
    std::ofstream(path, std::ios::binary | std::ios::trunc) << text;
}

std::string ReadText(const std::filesystem::path& path)
{
    std::ifstream in(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>()};
}
} // namespace

TEST_CASE("PreparePlayerConfig takes an old install over and then uses the player's file [network][server-config]")
{
    // The user name is outside ASCII.
    const TempFolder temp("hnmo_cfg_prepare_");
    const auto legacy = temp.root / "game" / "config.ini";
    const auto user = temp.root / std::filesystem::path(L"Nguy\u1ec5n V\u0103n \u0110\u1ea1t") / "HNMO" / "config.ini";
    CHECK(GameConfigValidation::PreparePlayerConfig(legacy, user) == user);
    CHECK_FALSE(std::filesystem::exists(user));

    WriteText(legacy, "[Window]\nWidth=1600\n");
    CHECK(GameConfigValidation::PreparePlayerConfig(legacy, user) == user);
    CHECK(ReadText(user) == "[Window]\nWidth=1600\n");

    WriteText(legacy, "[Window]\nWidth=800\n");
    CHECK(GameConfigValidation::PreparePlayerConfig(legacy, user) == user);
    CHECK(ReadText(user) == "[Window]\nWidth=1600\n");
}

TEST_CASE("PreparePlayerConfig keeps an old install's settings when they can't be copied [network][server-config]")
{
    const TempFolder temp("hnmo_cfg_nocopy_");
    const auto legacy = temp.root / "game" / "config.ini";
    WriteText(legacy, "[Window]\nWidth=1600\n");
    // A file where the user folder should be: nothing can be created below it, for any user.
    WriteText(temp.root / "blocked", "x");
    const auto user = temp.root / "blocked" / "HNMO" / "config.ini";
    CHECK(GameConfigValidation::PreparePlayerConfig(legacy, user) == legacy);

    // Without old settings, or with a file far too large to be one, the player's path stays.
    CHECK(GameConfigValidation::PreparePlayerConfig(temp.root / "none.ini", user) == user);
    WriteText(legacy, std::string(256 * 1024 + 1, 'x'));
    CHECK(GameConfigValidation::PreparePlayerConfig(legacy, user) == user);
}

#ifndef _WIN32
TEST_CASE("ResolveUserConfigPath follows the user's folders outside Windows [network][server-config]")
{
    const auto keep = [](const char* name) {
        const char* value = std::getenv(name);
        return value != nullptr ? std::optional<std::string>(value) : std::nullopt;
    };
    const auto put = [](const char* name, const std::optional<std::string>& value) {
        value ? ::setenv(name, value->c_str(), 1) : ::unsetenv(name);
    };
    const auto home = keep("HOME");
    const auto xdg = keep("XDG_CONFIG_HOME");

    put("HOME", "/home/\u0111\u1ea1t");
    put("XDG_CONFIG_HOME", std::nullopt);
#ifdef __APPLE__
    CHECK(GameConfigValidation::ResolveUserConfigPath() ==
          std::filesystem::path("/home/\u0111\u1ea1t/Library/Application Support/HNMO/config.ini"));
#else
    CHECK(GameConfigValidation::ResolveUserConfigPath() ==
          std::filesystem::path("/home/\u0111\u1ea1t/.config/HNMO/config.ini"));
    put("XDG_CONFIG_HOME", "/cfg");
    CHECK(GameConfigValidation::ResolveUserConfigPath() == std::filesystem::path("/cfg/HNMO/config.ini"));
    put("XDG_CONFIG_HOME", "relative");
    CHECK(GameConfigValidation::ResolveUserConfigPath() ==
          std::filesystem::path("/home/\u0111\u1ea1t/.config/HNMO/config.ini"));
#endif
    put("HOME", "relative");
    CHECK(GameConfigValidation::ResolveUserConfigPath().empty());

    put("HOME", home);
    put("XDG_CONFIG_HOME", xdg);
}
#endif
