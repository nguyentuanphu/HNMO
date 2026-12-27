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
#include <array>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <string>
#include <string_view>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <cstdlib>
#include <sys/stat.h>
#endif

#include "Data/GameConfig/ClientConfigPath.h"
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

TEST_CASE("the id of a computer is a random UUID and nothing else is taken for one [network][server-config]")
{
    const std::wstring first = GameConfigValidation::CreateDeviceId();
    const std::wstring second = GameConfigValidation::CreateDeviceId();
    CHECK(first != second);
    for (const std::wstring& id : {first, second})
    {
        CHECK(GameConfigValidation::IsDeviceId(id));
        CHECK(id.size() == 36);
        CHECK(id[14] == L'4');
        CHECK(std::wstring(L"89ab").find(id[19]) != std::wstring::npos);
    }

    CHECK(GameConfigValidation::IsDeviceId(L"0F8FAD5B-D9CB-469F-A165-70867728950E"));
    CHECK_FALSE(GameConfigValidation::IsDeviceId(L""));
    CHECK_FALSE(GameConfigValidation::IsDeviceId(L"00000000-0000-0000-0000-000000000000"));
    CHECK_FALSE(GameConfigValidation::IsDeviceId(L"0f8fad5b-d9cb-469f-a165-70867728950"));
    CHECK_FALSE(GameConfigValidation::IsDeviceId(L"0f8fad5b-d9cb-469f-a165-70867728950g"));
    CHECK_FALSE(GameConfigValidation::IsDeviceId(L"0f8fad5bxd9cb-469f-a165-70867728950e"));
    CHECK_FALSE(GameConfigValidation::IsDeviceId(first + L" "));
}

TEST_CASE("the config file is the one beside the executable unless MU_CONFIG_PATH names another [network][server-config]")
{
    const std::filesystem::path directory = std::filesystem::path("game") / "client";
    CHECK(GameConfigValidation::ResolveConfigPath(directory, nullptr) == directory / "config.ini");
    CHECK(GameConfigValidation::ResolveConfigPath(directory, "") == directory / "config.ini");
    CHECK(GameConfigValidation::ResolveConfigPath(directory, "runs/viewer-config.ini") ==
          std::filesystem::path("runs/viewer-config.ini"));
}

namespace
{
struct ScopedTempDir
{
    std::filesystem::path path;

    ScopedTempDir()
    {
        const auto stamp = std::chrono::steady_clock::now().time_since_epoch().count();
        path = std::filesystem::temp_directory_path() / ("hnmo-client-cfg-test-" + std::to_string(stamp));
        std::filesystem::create_directories(path);
    }

    ~ScopedTempDir()
    {
        std::error_code ec;
        for (const auto& entry : std::filesystem::recursive_directory_iterator(path, ec))
        {
            std::filesystem::permissions(entry.path(), std::filesystem::perms::owner_write,
                                         std::filesystem::perm_options::add, ec);
        }
        std::filesystem::remove_all(path, ec);
    }
};

std::string ReadBinary(const std::filesystem::path& file)
{
    std::ifstream in(file, std::ios::binary);
    return std::string(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
}

void WriteBinary(const std::filesystem::path& file, const std::string& content)
{
    std::filesystem::create_directories(file.parent_path());
    std::ofstream out(file, std::ios::binary | std::ios::trunc);
    out.write(content.data(), static_cast<std::streamsize>(content.size()));
}

std::string EncodeUtf16(std::u16string_view text, bool bigEndian)
{
    std::string out;
    out.reserve(2 + text.size() * 2);
    if (bigEndian)
    {
        out.push_back(static_cast<char>(0xFE));
        out.push_back(static_cast<char>(0xFF));
    }
    else
    {
        out.push_back(static_cast<char>(0xFF));
        out.push_back(static_cast<char>(0xFE));
    }
    for (char16_t unit : text)
    {
        const unsigned char hi = static_cast<unsigned char>((unit >> 8) & 0xFFu);
        const unsigned char lo = static_cast<unsigned char>(unit & 0xFFu);
        if (bigEndian)
        {
            out.push_back(static_cast<char>(hi));
            out.push_back(static_cast<char>(lo));
        }
        else
        {
            out.push_back(static_cast<char>(lo));
            out.push_back(static_cast<char>(hi));
        }
    }
    return out;
}

#ifndef _WIN32
struct ScopedEnvVar
{
    const char* name;
    bool hadValue = false;
    std::string oldValue;

    explicit ScopedEnvVar(const char* envName) : name(envName)
    {
        if (const char* current = std::getenv(name); current != nullptr)
        {
            hadValue = true;
            oldValue = current;
        }
    }

    void Unset() const
    {
        ::unsetenv(name);
    }

    ~ScopedEnvVar()
    {
        if (hadValue)
        {
            ::setenv(name, oldValue.c_str(), 1);
        }
        else
        {
            ::unsetenv(name);
        }
    }
};
#endif
} // namespace

TEST_CASE("ResolveAndMigrateClientConfigPath migrates legacy config.ini safely to user client.ini [network][server-config]")
{
    const ScopedTempDir temp;
    const std::filesystem::path workDir = temp.path / "install";
    const std::filesystem::path exeDir = workDir / "game";
    const std::filesystem::path userDir = temp.path / "appdata" / "HNMO";

    SUBCASE("override path bypasses migration completely")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::filesystem::path overrideFile = temp.path / "custom.ini";
        WriteBinary(legacy, "[Window]\r\nWidth=1024\r\n");

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(
            workDir, exeDir, overrideFile.string().c_str(), userDir);
        CHECK(res.path == overrideFile);
        CHECK_FALSE(res.migrated);
        CHECK_FALSE(res.usedLegacyFallback);
        CHECK(std::filesystem::exists(legacy));
        CHECK_FALSE(std::filesystem::exists(userDir / "client.ini"));
    }

    SUBCASE("first start creates missing dir, copies bytes identically, and preserves legacy config.ini")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::string payload = "[Window]\r\nWidth=1600\r\nHeight=900\r\n[LOGIN]\r\nLanguage=Eng\r\n";
        WriteBinary(legacy, payload);

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(res.path == userDir / "client.ini");
        CHECK(res.migrated);
        CHECK_FALSE(res.usedLegacyFallback);
        CHECK(res.warning.empty());
        CHECK(std::filesystem::exists(userDir / "client.ini"));
        CHECK(ReadBinary(userDir / "client.ini") == payload);
        CHECK(std::filesystem::exists(legacy));
        CHECK(ReadBinary(legacy) == payload);
    }

    SUBCASE("preserves legacy config.ini for 1.0.7 rollback and never re-migrates on second boot")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::string legacyPayload = "[Window]\r\nWidth=1600\r\nHeight=900\r\n[UI]\r\nLocale=vi\r\n";
        WriteBinary(legacy, legacyPayload);

        const auto first = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        REQUIRE(first.migrated);
        REQUIRE(first.warning.empty());

        const std::string updatedUser = "[Window]\r\nWidth=1920\r\nHeight=1080\r\n[UI]\r\nLocale=en\r\n";
        WriteBinary(first.path, updatedUser);

        const auto second = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(second.path == first.path);
        CHECK_FALSE(second.migrated);
        CHECK_FALSE(second.usedLegacyFallback);
        CHECK(second.warning.empty());
        CHECK(ReadBinary(second.path) == updatedUser);
        CHECK(std::filesystem::exists(legacy));
        CHECK(ReadBinary(legacy) == legacyPayload);
    }

    SUBCASE("falls back to distinct exeDir legacy config.ini when working dir has none")
    {
        const std::filesystem::path exeLegacy = exeDir / "config.ini";
        const std::string payload = "[UI]\nLocale=vi\n";
        WriteBinary(exeLegacy, payload);

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(res.path == userDir / "client.ini");
        CHECK(res.migrated);
        CHECK(ReadBinary(userDir / "client.ini") == payload);
        CHECK(std::filesystem::exists(exeLegacy));
    }

    SUBCASE("never overwrites an existing user client.ini")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::filesystem::path target = userDir / "client.ini";
        const std::string existing = "[UI]\nLocale=vi\n";
        WriteBinary(legacy, "[UI]\nLocale=en\n");
        WriteBinary(target, existing);

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(res.path == target);
        CHECK_FALSE(res.migrated);
        CHECK(ReadBinary(target) == existing);
        CHECK(std::filesystem::exists(legacy));
    }

    SUBCASE("falls back to legacy path when user config directory cannot be created")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::filesystem::path blockerFile = temp.path / "not-a-directory";
        WriteBinary(legacy, "[Window]\nWidth=1280\n");
        WriteBinary(blockerFile, "file");

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, blockerFile);
        CHECK(res.path == legacy);
        CHECK_FALSE(res.migrated);
        CHECK(res.usedLegacyFallback);
        CHECK_FALSE(res.warning.empty());
        CHECK(std::filesystem::exists(legacy));
    }

    SUBCASE("non-deletable legacy config.ini migrates cleanly without warning and preserves legacy")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::string payload = "[Window]\nWidth=1440\nHeight=900\n";
        WriteBinary(legacy, payload);
#ifdef _WIN32
        // Hold a read handle without FILE_SHARE_DELETE; migration reads without deleting so it succeeds cleanly.
        HANDLE hold = CreateFileW(legacy.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                                  FILE_ATTRIBUTE_NORMAL, nullptr);
        REQUIRE(hold != INVALID_HANDLE_VALUE);
        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CloseHandle(hold);
        CHECK(res.warning.empty());
        CHECK(std::filesystem::exists(legacy));
#else
        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(std::filesystem::exists(legacy));
#endif
        CHECK(res.path == userDir / "client.ini");
        CHECK(res.migrated);
        CHECK_FALSE(res.usedLegacyFallback);
        CHECK(ReadBinary(userDir / "client.ini") == payload);
    }

    SUBCASE("fresh install with no legacy config.ini returns user client.ini path")
    {
        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(res.path == userDir / "client.ini");
        CHECK_FALSE(res.migrated);
        CHECK_FALSE(res.usedLegacyFallback);
        CHECK(std::filesystem::is_directory(userDir));
        CHECK_FALSE(std::filesystem::exists(userDir / "client.ini"));
    }

    SUBCASE("strips plaintext login credentials and blanks non-hex encrypted values during migration")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        const std::string bom("\xEF\xBB\xBF", 3);
        const std::string payload =
            bom +
            "[Window]\r\nWidth=1600\r\nHeight=900\r\n"
            "[LOGIN] # legacy\r\nRememberMe=1\r\nSavePassword=1\r\nUsername=hero\r\nPassword=hunter2\r\n"
            "ID=old\r\nPW=secret\r\nUser=u\r\nPass=p\r\nPwd=x\r\n"
            "EncryptedPassword=plaintext123\r\nEncryptedPassword=0a0b0c0d\r\nEncryptedUsername=01020304\r\n"
            "[UI]\r\nLocale=vi\r\n[Render]\r\nVSync=1\r\n[Other] ; trailing\r\nID=42\r\n";
        WriteBinary(legacy, payload);

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(res.path == userDir / "client.ini");
        CHECK(res.migrated);
        CHECK(std::filesystem::exists(legacy));

        const std::string migrated = ReadBinary(userDir / "client.ini");
        CHECK(migrated.starts_with(bom));
        CHECK(migrated.find("Username=hero") == std::string::npos);
        CHECK(migrated.find("Password=hunter2") == std::string::npos);
        CHECK(migrated.find("ID=old") == std::string::npos);
        CHECK(migrated.find("PW=secret") == std::string::npos);
        CHECK(migrated.find("User=u") == std::string::npos);
        CHECK(migrated.find("Pass=p") == std::string::npos);
        CHECK(migrated.find("Pwd=x") == std::string::npos);
        CHECK(migrated.find("plaintext123") == std::string::npos);
        CHECK(migrated.find("[LOGIN] # legacy\r\n") != std::string::npos);
        CHECK(migrated.find("EncryptedPassword=\r\n") != std::string::npos);
#ifdef _WIN32
        CHECK(migrated.find("EncryptedPassword=0a0b0c0d\r\n") != std::string::npos);
        CHECK(migrated.find("EncryptedUsername=01020304\r\n") != std::string::npos);
        CHECK(migrated.find("SavePassword=1\r\n") != std::string::npos);
#else
        CHECK(migrated.find("0a0b0c0d") == std::string::npos);
        CHECK(migrated.find("01020304") == std::string::npos);
        CHECK(migrated.find("EncryptedUsername=\r\n") != std::string::npos);
        CHECK(migrated.find("SavePassword=0\r\n") != std::string::npos);
#endif
        CHECK(migrated.find("RememberMe=1\r\n") != std::string::npos);
        CHECK(migrated.find("[Window]\r\nWidth=1600\r\nHeight=900\r\n") != std::string::npos);
        CHECK(migrated.find("[UI]\r\nLocale=vi\r\n") != std::string::npos);
        CHECK(migrated.find("[Render]\r\nVSync=1\r\n") != std::string::npos);
        CHECK(migrated.find("[Other] ; trailing\r\nID=42\r\n") != std::string::npos);
    }

    SUBCASE("decodes UTF-16LE and UTF-16BE legacy config.ini to UTF-8 without BOM and strips login credentials")
    {
        const std::u16string text =
            u"[Window]\r\nWidth=1600\r\n; Vi\u1EC7t\r\n"
            u"[LOGIN]\r\nRememberMe=1\r\nSavePassword=1\r\nUsername=hero\r\nPassword=hunter2\r\n"
            u"ID=old\r\nPW=secret\r\nEncryptedPassword=plaintext123\r\nEncryptedUsername=01020304\r\n"
            u"[UI]\r\nLocale=vi\r\n[Other]\r\nID=42\r\n";

        for (bool bigEndian : {false, true})
        {
            const std::filesystem::path caseWorkDir = temp.path / (bigEndian ? "u16be" : "u16le");
            const std::filesystem::path caseUserDir = temp.path / (bigEndian ? "user-u16be" : "user-u16le");
            const std::filesystem::path legacy = caseWorkDir / "config.ini";
            WriteBinary(legacy, EncodeUtf16(text, bigEndian));

            const auto res =
                Data::Config::ResolveAndMigrateClientConfigPath(caseWorkDir, caseWorkDir, nullptr, caseUserDir);
            CHECK(res.path == caseUserDir / "client.ini");
            CHECK(res.migrated);
            CHECK_FALSE(res.usedLegacyFallback);
            CHECK(std::filesystem::exists(legacy));

            const std::string migrated = ReadBinary(caseUserDir / "client.ini");
            CHECK_FALSE(migrated.starts_with(std::string("\xFF\xFE", 2)));
            CHECK_FALSE(migrated.starts_with(std::string("\xFE\xFF", 2)));
            CHECK_FALSE(migrated.starts_with(std::string("\xEF\xBB\xBF", 3)));
            CHECK(migrated.find("Username=hero") == std::string::npos);
            CHECK(migrated.find("Password=hunter2") == std::string::npos);
            CHECK(migrated.find("ID=old") == std::string::npos);
            CHECK(migrated.find("PW=secret") == std::string::npos);
            CHECK(migrated.find("plaintext123") == std::string::npos);
            CHECK(migrated.find("Vi\xE1\xBB\x87t") != std::string::npos);
            CHECK(migrated.find("[Window]\r\nWidth=1600\r\n") != std::string::npos);
            CHECK(migrated.find("[UI]\r\nLocale=vi\r\n") != std::string::npos);
            CHECK(migrated.find("[Other]\r\nID=42\r\n") != std::string::npos);
#ifdef _WIN32
            CHECK(migrated.find("EncryptedUsername=01020304\r\n") != std::string::npos);
#else
            CHECK(migrated.find("01020304") == std::string::npos);
            CHECK(migrated.find("SavePassword=0\r\n") != std::string::npos);
#endif
        }
    }

    SUBCASE("refuses malformed odd-length UTF-16 legacy config.ini without copying raw bytes")
    {
        for (bool bigEndian : {false, true})
        {
            const std::filesystem::path caseWorkDir = temp.path / (bigEndian ? "odd-be" : "odd-le");
            const std::filesystem::path caseUserDir = temp.path / (bigEndian ? "user-odd-be" : "user-odd-le");
            const std::filesystem::path legacy = caseWorkDir / "config.ini";
            std::string odd = EncodeUtf16(u"[LOGIN]\r\nPW=secret\r\n", bigEndian);
            odd.push_back('x');
            WriteBinary(legacy, odd);

            const auto res =
                Data::Config::ResolveAndMigrateClientConfigPath(caseWorkDir, caseWorkDir, nullptr, caseUserDir);
            CHECK(res.path == legacy);
            CHECK_FALSE(res.migrated);
            CHECK(res.usedLegacyFallback);
            CHECK_FALSE(res.warning.empty());
            CHECK_FALSE(std::filesystem::exists(caseUserDir / "client.ini"));
            CHECK(std::filesystem::exists(legacy));
        }
    }

#ifndef _WIN32
    SUBCASE("POSIX creates user config dir with 0700 and client.ini with 0600, and refuses unset HOME")
    {
        const std::filesystem::path legacy = workDir / "config.ini";
        WriteBinary(legacy, "[Window]\nWidth=1024\n");

        const auto res = Data::Config::ResolveAndMigrateClientConfigPath(workDir, exeDir, nullptr, userDir);
        CHECK(res.migrated);
        struct stat dirStat
        {};
        REQUIRE(::lstat(userDir.c_str(), &dirStat) == 0);
        CHECK((dirStat.st_mode & 0777) == 0700);
        struct stat fileStat
        {};
        REQUIRE(::lstat((userDir / "client.ini").c_str(), &fileStat) == 0);
        CHECK((fileStat.st_mode & 0777) == 0600);

        const ScopedEnvVar savedHome("HOME");
        const ScopedEnvVar savedXdg("XDG_CONFIG_HOME");
        savedHome.Unset();
        savedXdg.Unset();
        CHECK(Data::Config::GetUserConfigDirectory().empty());

        const std::filesystem::path unsetWorkDir = temp.path / "unset-home";
        const std::filesystem::path unsetLegacy = unsetWorkDir / "config.ini";
        WriteBinary(unsetLegacy, "[Window]\nWidth=1024\n");
        const auto refused = Data::Config::ResolveAndMigrateClientConfigPath(unsetWorkDir, unsetWorkDir, nullptr);
        CHECK(refused.path == unsetLegacy);
        CHECK_FALSE(refused.migrated);
        CHECK(refused.usedLegacyFallback);
        CHECK_FALSE(refused.warning.empty());
        CHECK(std::filesystem::exists(unsetLegacy));
    }
#endif

    SUBCASE("refuses UTF-32 BOM legacy config.ini without copying raw bytes")
    {
        const std::array<std::string, 2> utf32Payloads{
            std::string("\xFF\xFE\x00\x00[\x00\x00\x00", 8),
            std::string("\x00\x00\xFE\xFF\x00\x00\x00[", 8),
        };
        for (std::size_t i = 0; i < utf32Payloads.size(); ++i)
        {
            const std::filesystem::path caseWorkDir = temp.path / (i == 0 ? "u32-le" : "u32-be");
            const std::filesystem::path caseUserDir = temp.path / (i == 0 ? "user-u32-le" : "user-u32-be");
            const std::filesystem::path legacy = caseWorkDir / "config.ini";
            WriteBinary(legacy, utf32Payloads[i]);

            const auto res =
                Data::Config::ResolveAndMigrateClientConfigPath(caseWorkDir, caseWorkDir, nullptr, caseUserDir);
            CHECK(res.path == legacy);
            CHECK_FALSE(res.migrated);
            CHECK(res.usedLegacyFallback);
            CHECK_FALSE(res.warning.empty());
            CHECK_FALSE(std::filesystem::exists(caseUserDir / "client.ini"));
            CHECK(std::filesystem::exists(legacy));
        }
    }

    SUBCASE("handles UTF-16LE surrogate pair and lone high surrogate cleanly")
    {
        std::u16string text;
        text += u"; ";
        text.push_back(static_cast<char16_t>(0xD83Du));
        text.push_back(static_cast<char16_t>(0xDE00u));
        text += u" ";
        text.push_back(static_cast<char16_t>(0xD800u));
        text += u"\r\n[LOGIN]\r\nPW=secret\r\n[UI]\r\nLocale=vi\r\n";

        const std::filesystem::path caseWorkDir = temp.path / "u16-surr";
        const std::filesystem::path caseUserDir = temp.path / "user-u16-surr";
        const std::filesystem::path legacy = caseWorkDir / "config.ini";
        WriteBinary(legacy, EncodeUtf16(text, false));

        const auto res =
            Data::Config::ResolveAndMigrateClientConfigPath(caseWorkDir, caseWorkDir, nullptr, caseUserDir);
        CHECK(res.migrated);
        CHECK_FALSE(res.usedLegacyFallback);
        const std::string migrated = ReadBinary(caseUserDir / "client.ini");
        CHECK(migrated.find("\xF0\x9F\x98\x80") != std::string::npos);
        CHECK(migrated.find("\xEF\xBF\xBD") != std::string::npos);
        CHECK(migrated.find("PW=secret") == std::string::npos);
        CHECK(migrated.find("[UI]\r\nLocale=vi\r\n") != std::string::npos);
        CHECK(std::filesystem::exists(legacy));
    }

    CHECK(Data::Config::GetUserConfigFilePath(userDir) == userDir / "client.ini");
#ifdef _WIN32
    CHECK_FALSE(Data::Config::GetUserConfigDirectory().empty());
#endif
}
