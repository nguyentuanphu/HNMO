#include "ClientConfigPath.h"

#include "GameConfigConstants.h"
#include "Core/Text/Utf8Path.h"

#include <array>
#include <cstddef>
#include <cstdlib>
#include <cwctype>
#include <fstream>
#include <iterator>
#include <string>
#include <string_view>
#include <system_error>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <cerrno>
#include <cstring>
#include <unistd.h>
#endif

namespace Data::Config
{
namespace
{
std::string PathForLog(const std::filesystem::path& path)
{
    const std::u8string u8 = path.generic_u8string();
    return std::string(reinterpret_cast<const char*>(u8.data()), u8.size());
}

unsigned long CurrentProcessId()
{
#ifdef _WIN32
    return static_cast<unsigned long>(GetCurrentProcessId());
#else
    return static_cast<unsigned long>(getpid());
#endif
}

std::filesystem::path NormalizeDir(const std::filesystem::path& dir)
{
    if (dir.empty())
    {
        return {};
    }
    std::filesystem::path normalized = dir.lexically_normal();
    while (!normalized.has_filename() && normalized.has_parent_path() && normalized != normalized.parent_path())
    {
        normalized = normalized.parent_path();
    }
    return normalized;
}

bool PathsEqual(const std::filesystem::path& left, const std::filesystem::path& right)
{
#ifdef _WIN32
    const std::wstring lw = left.lexically_normal().wstring();
    const std::wstring rw = right.lexically_normal().wstring();
    if (lw.size() != rw.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < lw.size(); ++i)
    {
        if (std::towlower(lw[i]) != std::towlower(rw[i]))
        {
            return false;
        }
    }
    return true;
#else
    return left.lexically_normal().native() == right.lexically_normal().native();
#endif
}

bool ReadAllBytes(const std::filesystem::path& file, std::string& outBytes)
{
    std::ifstream in(file, std::ios::binary);
    if (!in)
    {
        return false;
    }
    outBytes.assign(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
    return !in.bad();
}

bool WriteAllBytes(const std::filesystem::path& file, const std::string& bytes)
{
    std::ofstream out(file, std::ios::binary | std::ios::trunc);
    if (!out)
    {
        return false;
    }
    if (!bytes.empty())
    {
        out.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    }
    out.flush();
    out.close();
    return static_cast<bool>(out);
}

bool IsAsciiSpace(char ch)
{
    return ch == ' ' || ch == '\t';
}

std::string_view TrimAscii(std::string_view text)
{
    while (!text.empty() && IsAsciiSpace(text.front()))
    {
        text.remove_prefix(1);
    }
    while (!text.empty() && IsAsciiSpace(text.back()))
    {
        text.remove_suffix(1);
    }
    return text;
}

char ToLowerAscii(char ch)
{
    return (ch >= 'A' && ch <= 'Z') ? static_cast<char>(ch - 'A' + 'a') : ch;
}

bool EqualsIgnoreCaseAscii(std::string_view left, std::string_view right)
{
    if (left.size() != right.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < left.size(); ++i)
    {
        if (ToLowerAscii(left[i]) != ToLowerAscii(right[i]))
        {
            return false;
        }
    }
    return true;
}

#ifdef _WIN32
bool IsValidEvenHex(std::string_view value)
{
    if (value.size() < 2 || (value.size() % 2) != 0)
    {
        return false;
    }
    for (char ch : value)
    {
        const bool isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
        if (!isHex)
        {
            return false;
        }
    }
    return true;
}
#endif

bool IsPlaintextLoginKey(std::string_view key)
{
    static constexpr std::array<std::string_view, 7> kPlaintextKeys{
        "username", "password", "id", "pw", "user", "pass", "pwd",
    };
    for (std::string_view candidate : kPlaintextKeys)
    {
        if (EqualsIgnoreCaseAscii(key, candidate))
        {
            return true;
        }
    }
    return false;
}

bool IsEncryptedLoginKey(std::string_view key)
{
    return EqualsIgnoreCaseAscii(key, "encryptedusername") || EqualsIgnoreCaseAscii(key, "encryptedpassword");
}

bool TryParseSectionHeader(std::string_view trimmedLine, std::string_view& outSectionName)
{
    if (trimmedLine.size() < 2 || trimmedLine.front() != '[')
    {
        return false;
    }
    const std::size_t closeBracket = trimmedLine.find(']', 1);
    if (closeBracket == std::string_view::npos)
    {
        return false;
    }
    const std::string_view trailing = TrimAscii(trimmedLine.substr(closeBracket + 1));
    if (!trailing.empty() && trailing.front() != ';' && trailing.front() != '#')
    {
        return false;
    }
    outSectionName = TrimAscii(trimmedLine.substr(1, closeBracket - 1));
    return true;
}

std::string SanitizeLegacyConfigBytes(const std::string& rawBytes)
{
    constexpr std::string_view kUtf8Bom("\xEF\xBB\xBF", 3);
    std::string sanitized;
    sanitized.reserve(rawBytes.size());

    bool modified = false;
    bool inLoginSection = false;
    std::size_t pos = 0;
    bool isFirstLine = true;

    while (pos < rawBytes.size())
    {
        const std::size_t lineStart = pos;
        std::size_t lineEnd = pos;
        while (lineEnd < rawBytes.size() && rawBytes[lineEnd] != '\r' && rawBytes[lineEnd] != '\n')
        {
            ++lineEnd;
        }

        std::size_t nextPos = lineEnd;
        if (nextPos < rawBytes.size())
        {
            if (rawBytes[nextPos] == '\r' && nextPos + 1 < rawBytes.size() && rawBytes[nextPos + 1] == '\n')
            {
                nextPos += 2;
            }
            else
            {
                ++nextPos;
            }
        }

        std::string_view fullLine(rawBytes.data() + lineStart, lineEnd - lineStart);
        std::string_view lineEnding(rawBytes.data() + lineEnd, nextPos - lineEnd);
        std::string_view content = fullLine;
        if (isFirstLine && content.starts_with(kUtf8Bom))
        {
            content.remove_prefix(kUtf8Bom.size());
        }
        isFirstLine = false;

        const std::string_view trimmed = TrimAscii(content);
        std::string_view sectionName;
        if (TryParseSectionHeader(trimmed, sectionName))
        {
            inLoginSection = EqualsIgnoreCaseAscii(sectionName, "LOGIN");
            sanitized.append(fullLine);
            sanitized.append(lineEnding);
            pos = nextPos;
            continue;
        }

        if (inLoginSection && !trimmed.empty() && trimmed.front() != ';' && trimmed.front() != '#')
        {
            const std::size_t eq = content.find('=');
            if (eq != std::string_view::npos && eq > 0)
            {
                const std::string_view key = TrimAscii(content.substr(0, eq));
                const std::string_view value = TrimAscii(content.substr(eq + 1));
                if (IsPlaintextLoginKey(key))
                {
                    modified = true;
                    pos = nextPos;
                    continue;
                }

                if (IsEncryptedLoginKey(key))
                {
#ifndef _WIN32
                    const bool shouldBlank = !value.empty();
#else
                    const bool shouldBlank = !value.empty() && !IsValidEvenHex(value);
#endif
                    if (shouldBlank)
                    {
                        const std::size_t bomOffset = static_cast<std::size_t>(content.data() - fullLine.data());
                        sanitized.append(fullLine.substr(0, bomOffset + eq + 1));
                        sanitized.append(lineEnding);
                        modified = true;
                        pos = nextPos;
                        continue;
                    }
                }
#ifndef _WIN32
                if (EqualsIgnoreCaseAscii(key, "savepassword") && !value.empty() && value != "0")
                {
                    const std::size_t bomOffset = static_cast<std::size_t>(content.data() - fullLine.data());
                    sanitized.append(fullLine.substr(0, bomOffset + eq + 1));
                    sanitized.push_back('0');
                    sanitized.append(lineEnding);
                    modified = true;
                    pos = nextPos;
                    continue;
                }
#endif
            }
        }

        sanitized.append(fullLine);
        sanitized.append(lineEnding);
        pos = nextPos;
    }

    return modified ? sanitized : rawBytes;
}

enum class AtomicMoveResult
{
    Moved,
    AlreadyExists,
    Failed,
};

AtomicMoveResult MoveWithoutOverwrite(const std::filesystem::path& tmpPath, const std::filesystem::path& targetPath,
                                      std::string& errorMessage)
{
#ifdef _WIN32
    if (MoveFileExW(tmpPath.c_str(), targetPath.c_str(), MOVEFILE_WRITE_THROUGH))
    {
        return AtomicMoveResult::Moved;
    }
    const DWORD err = GetLastError();
    if (err == ERROR_ALREADY_EXISTS || err == ERROR_FILE_EXISTS)
    {
        return AtomicMoveResult::AlreadyExists;
    }
    errorMessage = "MoveFileExW failed with Win32 error " + std::to_string(err);
    return AtomicMoveResult::Failed;
#else
    if (::link(tmpPath.c_str(), targetPath.c_str()) == 0)
    {
        ::unlink(tmpPath.c_str());
        return AtomicMoveResult::Moved;
    }
    const int err = errno;
    if (err == EEXIST)
    {
        return AtomicMoveResult::AlreadyExists;
    }
    errorMessage = std::string("link failed: ") + std::strerror(err);
    return AtomicMoveResult::Failed;
#endif
}

std::filesystem::path FindLegacyConfigPath(const std::filesystem::path& workingDir, const std::filesystem::path& exeDir)
{
    const std::filesystem::path normWorking = NormalizeDir(workingDir);
    const std::filesystem::path normExe = NormalizeDir(exeDir);

    if (!normWorking.empty())
    {
        const std::filesystem::path primary = normWorking / CfgFiles::CfgFileName;
        std::error_code ec;
        if (std::filesystem::is_regular_file(primary, ec) && !ec)
        {
            return primary;
        }
    }

    if (!normExe.empty() && (normWorking.empty() || !PathsEqual(normExe, normWorking)))
    {
        const std::filesystem::path secondary = normExe / CfgFiles::CfgFileName;
        std::error_code ec;
        if (std::filesystem::is_regular_file(secondary, ec) && !ec)
        {
            return secondary;
        }
    }

    return {};
}
#ifdef _WIN32
std::filesystem::path ReadEnvPath(const wchar_t* name)
{
    wchar_t* buffer = nullptr;
    std::size_t length = 0;
    if (_wdupenv_s(&buffer, &length, name) != 0 || buffer == nullptr)
    {
        return {};
    }
    std::filesystem::path result;
    if (buffer[0] != L'\0')
    {
        result = std::filesystem::path(buffer);
    }
    std::free(buffer);
    return result;
}
#endif
} // namespace

std::filesystem::path GetUserConfigDirectory()
{
#ifdef _WIN32
    if (const std::filesystem::path appData = ReadEnvPath(L"APPDATA"); !appData.empty())
    {
        return appData / CfgFiles::CfgUserAppDirName;
    }
    if (const std::filesystem::path localAppData = ReadEnvPath(L"LOCALAPPDATA"); !localAppData.empty())
    {
        return localAppData / CfgFiles::CfgUserAppDirName;
    }
#elif defined(__APPLE__)
    if (const char* home = std::getenv("HOME"); home != nullptr && home[0] != '\0')
    {
        return Core::Text::PathFromUtf8(home) / "Library" / "Application Support" / "HNMO";
    }
#else
    if (const char* xdgConfig = std::getenv("XDG_CONFIG_HOME"); xdgConfig != nullptr && xdgConfig[0] != '\0')
    {
        const std::filesystem::path xdgPath = Core::Text::PathFromUtf8(xdgConfig);
        if (xdgPath.is_absolute())
        {
            return xdgPath / "HNMO";
        }
    }
    if (const char* home = std::getenv("HOME"); home != nullptr && home[0] != '\0')
    {
        return Core::Text::PathFromUtf8(home) / ".config" / "HNMO";
    }
#endif
    std::error_code tempError;
    const std::filesystem::path tempDir = std::filesystem::temp_directory_path(tempError);
    return tempError ? std::filesystem::path{} : (tempDir / CfgFiles::CfgUserAppDirName);
}

std::filesystem::path GetUserConfigFilePath(const std::filesystem::path& userConfigDir)
{
    if (userConfigDir.empty())
    {
        return {};
    }
    return userConfigDir / CfgFiles::CfgUserFileName;
}

ClientConfigResolution ResolveAndMigrateClientConfigPath(const std::filesystem::path& workingDir,
                                                         const std::filesystem::path& exeDir,
                                                         const char* overridePath,
                                                         const std::filesystem::path& userConfigDirOverride)
{
    if (overridePath != nullptr && overridePath[0] != '\0')
    {
        return {Core::Text::PathFromUtf8(overridePath), false, false, {}};
    }

    const std::filesystem::path legacyPath = FindLegacyConfigPath(workingDir, exeDir);
    const std::filesystem::path userConfigDir =
        userConfigDirOverride.empty() ? GetUserConfigDirectory() : userConfigDirOverride;
    if (userConfigDir.empty())
    {
        if (!legacyPath.empty())
        {
            return {legacyPath, false, true, "User config directory is empty; using legacy config.ini."};
        }
        return {NormalizeDir(workingDir) / CfgFiles::CfgFileName, false, true,
                "User config directory is empty; using legacy config.ini path."};
    }

    const std::filesystem::path targetPath = GetUserConfigFilePath(userConfigDir);

    std::error_code dirError;
    std::filesystem::create_directories(userConfigDir, dirError);
    if (dirError)
    {
        const std::string warning = "Could not create user config directory '" + PathForLog(userConfigDir) +
                                    "': " + dirError.message() + "; falling back to legacy config.ini.";
        if (!legacyPath.empty())
        {
            return {legacyPath, false, true, warning};
        }
        return {targetPath, false, false, warning};
    }

    std::error_code existsError;
    const bool targetExists = std::filesystem::exists(targetPath, existsError);
    if (existsError)
    {
        const std::string warning = "Could not inspect user config file '" + PathForLog(targetPath) +
                                    "': " + existsError.message();
        if (!legacyPath.empty())
        {
            return {legacyPath, false, true, warning};
        }
        return {targetPath, false, false, warning};
    }

    if (targetExists)
    {
        return {targetPath, false, false, {}};
    }

    if (legacyPath.empty())
    {
        return {targetPath, false, false, {}};
    }

    std::string sourceBytes;
    if (!ReadAllBytes(legacyPath, sourceBytes))
    {
        return {legacyPath, false, true,
                "Could not read legacy config file '" + PathForLog(legacyPath) + "'; continuing with legacy path."};
    }

    const std::string sanitizedBytes = SanitizeLegacyConfigBytes(sourceBytes);
    const std::filesystem::path tmpPath =
        userConfigDir / (std::wstring(CfgFiles::CfgUserFileName) + L".tmp-" + std::to_wstring(CurrentProcessId()));
    if (!WriteAllBytes(tmpPath, sanitizedBytes))
    {
        std::error_code ignored;
        std::filesystem::remove(tmpPath, ignored);
        return {legacyPath, false, true,
                "Could not write migration temp file '" + PathForLog(tmpPath) + "'; keeping legacy config.ini."};
    }

    std::string tmpBytes;
    if (!ReadAllBytes(tmpPath, tmpBytes) || tmpBytes != sanitizedBytes)
    {
        std::error_code ignored;
        std::filesystem::remove(tmpPath, ignored);
        return {legacyPath, false, true,
                "Migration temp verification failed for '" + PathForLog(tmpPath) + "'; keeping legacy config.ini."};
    }

    std::string moveError;
    const AtomicMoveResult moveResult = MoveWithoutOverwrite(tmpPath, targetPath, moveError);
    if (moveResult == AtomicMoveResult::AlreadyExists)
    {
        std::error_code ignored;
        std::filesystem::remove(tmpPath, ignored);
        return {targetPath, false, false, {}};
    }
    if (moveResult == AtomicMoveResult::Failed)
    {
        std::error_code ignored;
        std::filesystem::remove(tmpPath, ignored);
        return {legacyPath, false, true,
                "Could not move migration file into '" + PathForLog(targetPath) + "' (" + moveError +
                    "); keeping legacy config.ini."};
    }

    std::string destBytes;
    if (!ReadAllBytes(targetPath, destBytes) || destBytes != sanitizedBytes)
    {
        return {legacyPath, false, true,
                "Destination verification failed for '" + PathForLog(targetPath) + "'; keeping legacy config.ini."};
    }

    std::string warning;
    std::error_code removeError;
    if (!std::filesystem::remove(legacyPath, removeError) && removeError)
    {
        warning = "Migrated legacy config to '" + PathForLog(targetPath) + "' but could not delete '" +
                  PathForLog(legacyPath) + "': " + removeError.message();
    }

    return {targetPath, true, false, warning};
}
} // namespace Data::Config
