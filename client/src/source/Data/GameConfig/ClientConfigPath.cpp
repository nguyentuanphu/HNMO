#include "ClientConfigPath.h"

#include "GameConfigConstants.h"
#include "Core/Text/Utf8Path.h"

#include <array>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <cwctype>
#include <fstream>
#include <iterator>
#include <random>
#include <string>
#include <string_view>
#include <system_error>
#include <vector>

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
#include <fcntl.h>
#include <sys/stat.h>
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

std::string RandomHexSuffix(std::size_t byteCount)
{
    static constexpr char kHex[] = "0123456789abcdef";
    std::random_device rd;
    std::string out;
    out.reserve(byteCount * 2);
    for (std::size_t i = 0; i < byteCount; ++i)
    {
        const unsigned int b = rd() & 0xFFu;
        out.push_back(kHex[(b >> 4) & 0x0Fu]);
        out.push_back(kHex[b & 0x0Fu]);
    }
    return out;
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

bool WriteUniqueTempFile(const std::filesystem::path& dir, const std::string& bytes,
                         std::filesystem::path& outTmpPath, std::string& errorMessage)
{
#ifdef _WIN32
    for (int attempt = 0; attempt < 16; ++attempt)
    {
        const std::filesystem::path candidate = dir / ("client.ini.tmp-" + RandomHexSuffix(16));
        HANDLE handle = CreateFileW(candidate.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW,
                                    FILE_ATTRIBUTE_NORMAL | FILE_FLAG_WRITE_THROUGH, nullptr);
        if (handle == INVALID_HANDLE_VALUE)
        {
            const DWORD err = GetLastError();
            if (err == ERROR_FILE_EXISTS)
            {
                continue;
            }
            errorMessage = "CreateFileW failed with Win32 error " + std::to_string(err);
            return false;
        }

        std::size_t offset = 0;
        bool writeOk = true;
        while (offset < bytes.size())
        {
            const std::size_t remaining = bytes.size() - offset;
            const DWORD chunk = static_cast<DWORD>(remaining > 0x1000000u ? 0x1000000u : remaining);
            DWORD written = 0;
            if (!WriteFile(handle, bytes.data() + offset, chunk, &written, nullptr) || written == 0)
            {
                errorMessage = "WriteFile failed with Win32 error " + std::to_string(GetLastError());
                writeOk = false;
                break;
            }
            offset += written;
        }

        if (writeOk && !FlushFileBuffers(handle))
        {
            errorMessage = "FlushFileBuffers failed with Win32 error " + std::to_string(GetLastError());
            writeOk = false;
        }

        if (!CloseHandle(handle) && writeOk)
        {
            errorMessage = "CloseHandle failed with Win32 error " + std::to_string(GetLastError());
            writeOk = false;
        }
        if (!writeOk)
        {
            std::error_code ignored;
            std::filesystem::remove(candidate, ignored);
            return false;
        }

        outTmpPath = candidate;
        return true;
    }

    errorMessage = "Could not allocate a unique migration temp file.";
    return false;
#else
    std::string tmpl = (dir / "client.ini.tmp-XXXXXX").string();
    std::vector<char> mutableTemplate(tmpl.begin(), tmpl.end());
    mutableTemplate.push_back('\0');

    const int fd = ::mkstemp(mutableTemplate.data());
    if (fd < 0)
    {
        errorMessage = std::string("mkstemp failed: ") + std::strerror(errno);
        return false;
    }

    const std::filesystem::path candidate(std::string(mutableTemplate.data()));
    bool ok = true;
    if (::fchmod(fd, 0600) != 0)
    {
        errorMessage = std::string("fchmod failed: ") + std::strerror(errno);
        ok = false;
    }

    std::size_t offset = 0;
    while (ok && offset < bytes.size())
    {
        const ssize_t written = ::write(fd, bytes.data() + offset, bytes.size() - offset);
        if (written < 0)
        {
            if (errno == EINTR)
            {
                continue;
            }
            errorMessage = std::string("write failed: ") + std::strerror(errno);
            ok = false;
            break;
        }
        if (written == 0)
        {
            errorMessage = "write returned 0 bytes";
            ok = false;
            break;
        }
        offset += static_cast<std::size_t>(written);
    }

    if (ok)
    {
        int syncResult = 0;
        do
        {
            syncResult = ::fsync(fd);
        } while (syncResult != 0 && errno == EINTR);
        if (syncResult != 0)
        {
            errorMessage = std::string("fsync failed: ") + std::strerror(errno);
            ok = false;
        }
    }

    if (::close(fd) != 0 && ok)
    {
        errorMessage = std::string("close failed: ") + std::strerror(errno);
        ok = false;
    }

    if (!ok)
    {
        if (::unlink(candidate.c_str()) != 0 && errno != ENOENT)
        {
            errorMessage += std::string(" (temp unlink failed: ") + std::strerror(errno) + ")";
        }
        return false;
    }

    outTmpPath = candidate;
    return true;
#endif
}

bool EnsureSecureUserConfigDirectory(const std::filesystem::path& userConfigDir, std::string& errorMessage)
{
    const std::filesystem::path normalized = NormalizeDir(userConfigDir);
    if (normalized.empty())
    {
        errorMessage = "user config directory path is empty";
        return false;
    }

#ifdef _WIN32
    std::error_code dirError;
    std::filesystem::create_directories(normalized, dirError);
    if (dirError)
    {
        errorMessage = dirError.message();
        return false;
    }
    return true;
#else
    const std::filesystem::path parent = normalized.parent_path();
    if (!parent.empty() && parent != normalized)
    {
        std::error_code parentError;
        std::filesystem::create_directories(parent, parentError);
        if (parentError)
        {
            errorMessage = parentError.message();
            return false;
        }
    }

    if (::mkdir(normalized.c_str(), 0700) != 0 && errno != EEXIST)
    {
        errorMessage = std::string("mkdir failed: ") + std::strerror(errno);
        return false;
    }

    struct stat st
    {};
    if (::lstat(normalized.c_str(), &st) != 0)
    {
        errorMessage = std::string("lstat failed: ") + std::strerror(errno);
        return false;
    }
    if (!S_ISDIR(st.st_mode))
    {
        errorMessage = "user config path is not a regular directory";
        return false;
    }
    if (st.st_uid != ::geteuid())
    {
        errorMessage = "user config directory is not owned by the current user";
        return false;
    }
    if ((st.st_mode & 0077) != 0 && ::chmod(normalized.c_str(), 0700) != 0)
    {
        errorMessage = std::string("chmod(0700) failed: ") + std::strerror(errno);
        return false;
    }
    return true;
#endif
}

std::string RemoveOrQuarantineCorruptTarget(const std::filesystem::path& targetPath)
{
    std::error_code removeError;
    std::filesystem::remove(targetPath, removeError);
    std::error_code existsError;
    if (!removeError && !std::filesystem::exists(targetPath, existsError) && !existsError)
    {
        return "removed corrupt destination";
    }

    for (int attempt = 0; attempt < 8; ++attempt)
    {
        const std::filesystem::path quarantinePath =
            targetPath.parent_path() / ("client.ini.corrupt-" + RandomHexSuffix(8));
        std::error_code qExistsError;
        if (std::filesystem::exists(quarantinePath, qExistsError) && !qExistsError)
        {
            continue;
        }
        std::error_code renameError;
        std::filesystem::rename(targetPath, quarantinePath, renameError);
        if (!renameError)
        {
            return "quarantined corrupt destination to '" + PathForLog(quarantinePath) + "'";
        }
    }

    return "could not remove or quarantine corrupt destination";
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

void AppendUtf8(std::uint32_t codePoint, std::string& out)
{
    if (codePoint <= 0x7Fu)
    {
        out.push_back(static_cast<char>(codePoint));
    }
    else if (codePoint <= 0x7FFu)
    {
        out.push_back(static_cast<char>(0xC0u | (codePoint >> 6)));
        out.push_back(static_cast<char>(0x80u | (codePoint & 0x3Fu)));
    }
    else if (codePoint <= 0xFFFFu)
    {
        out.push_back(static_cast<char>(0xE0u | (codePoint >> 12)));
        out.push_back(static_cast<char>(0x80u | ((codePoint >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (codePoint & 0x3Fu)));
    }
    else
    {
        out.push_back(static_cast<char>(0xF0u | (codePoint >> 18)));
        out.push_back(static_cast<char>(0x80u | ((codePoint >> 12) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | ((codePoint >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (codePoint & 0x3Fu)));
    }
}

bool DecodeUtf16ToUtf8(const unsigned char* data, std::size_t size, bool bigEndian, std::string& outUtf8,
                       std::string& errorMessage)
{
    if ((size % 2) != 0)
    {
        errorMessage = "malformed odd-length UTF-16 legacy config";
        return false;
    }

    auto readUnit = [data, bigEndian](std::size_t offset) -> std::uint16_t {
        if (bigEndian)
        {
            return static_cast<std::uint16_t>((static_cast<std::uint16_t>(data[offset]) << 8) |
                                              static_cast<std::uint16_t>(data[offset + 1]));
        }
        return static_cast<std::uint16_t>(static_cast<std::uint16_t>(data[offset]) |
                                          (static_cast<std::uint16_t>(data[offset + 1]) << 8));
    };

    outUtf8.clear();
    outUtf8.reserve(size);

    for (std::size_t i = 0; i < size; i += 2)
    {
        const std::uint16_t unit = readUnit(i);
        if (unit >= 0xD800u && unit <= 0xDBFFu)
        {
            if (i + 2 < size)
            {
                const std::uint16_t next = readUnit(i + 2);
                if (next >= 0xDC00u && next <= 0xDFFFu)
                {
                    const std::uint32_t codePoint =
                        0x10000u + ((static_cast<std::uint32_t>(unit - 0xD800u) << 10) |
                                    static_cast<std::uint32_t>(next - 0xDC00u));
                    AppendUtf8(codePoint, outUtf8);
                    i += 2;
                    continue;
                }
            }
            AppendUtf8(0xFFFDu, outUtf8);
            continue;
        }
        if (unit >= 0xDC00u && unit <= 0xDFFFu)
        {
            AppendUtf8(0xFFFDu, outUtf8);
            continue;
        }
        AppendUtf8(unit, outUtf8);
    }

    return true;
}

bool TrySanitizeLegacyConfigBytes(const std::string& rawBytes, std::string& outBytes, std::string& errorMessage)
{
    constexpr std::string_view kUtf8Bom("\xEF\xBB\xBF", 3);
    constexpr std::string_view kUtf32LeBom("\xFF\xFE\x00\x00", 4);
    constexpr std::string_view kUtf32BeBom("\x00\x00\xFE\xFF", 4);
    constexpr std::string_view kUtf16LeBom("\xFF\xFE", 2);
    constexpr std::string_view kUtf16BeBom("\xFE\xFF", 2);

    const std::string_view rawView(rawBytes);
    if (rawView.starts_with(kUtf32LeBom) || rawView.starts_with(kUtf32BeBom))
    {
        errorMessage = "unsupported UTF-32 legacy config encoding";
        return false;
    }

    std::string decodedUtf8;
    const std::string* working = &rawBytes;
    bool convertedFromUtf16 = false;
    if (rawView.starts_with(kUtf16LeBom) || rawView.starts_with(kUtf16BeBom))
    {
        const bool bigEndian = rawView.starts_with(kUtf16BeBom);
        const auto* payload = reinterpret_cast<const unsigned char*>(rawBytes.data() + 2);
        if (!DecodeUtf16ToUtf8(payload, rawBytes.size() - 2, bigEndian, decodedUtf8, errorMessage))
        {
            return false;
        }
        working = &decodedUtf8;
        convertedFromUtf16 = true;
    }

    std::string sanitized;
    sanitized.reserve(working->size());

    bool modified = false;
    bool inLoginSection = false;
    std::size_t pos = 0;
    bool isFirstLine = true;

    while (pos < working->size())
    {
        const std::size_t lineStart = pos;
        std::size_t lineEnd = pos;
        while (lineEnd < working->size() && (*working)[lineEnd] != '\r' && (*working)[lineEnd] != '\n')
        {
            ++lineEnd;
        }

        std::size_t nextPos = lineEnd;
        if (nextPos < working->size())
        {
            if ((*working)[nextPos] == '\r' && nextPos + 1 < working->size() && (*working)[nextPos + 1] == '\n')
            {
                nextPos += 2;
            }
            else
            {
                ++nextPos;
            }
        }

        std::string_view fullLine(working->data() + lineStart, lineEnd - lineStart);
        std::string_view lineEnding(working->data() + lineEnd, nextPos - lineEnd);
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

    outBytes = (convertedFromUtf16 || modified) ? std::move(sanitized) : *working;
    return true;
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
        if (::unlink(tmpPath.c_str()) != 0 && errno != ENOENT)
        {
            errorMessage = std::string("temp unlink failed after link: ") + std::strerror(errno);
        }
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
    return {};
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

    std::string dirError;
    if (!EnsureSecureUserConfigDirectory(userConfigDir, dirError))
    {
        const std::string warning = "Could not prepare user config directory '" + PathForLog(userConfigDir) +
                                    "': " + dirError + "; falling back to legacy config.ini.";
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
        std::error_code postReadTargetError;
        if (std::filesystem::exists(targetPath, postReadTargetError) && !postReadTargetError)
        {
            return {targetPath, false, false, {}};
        }
        std::error_code postReadLegacyError;
        if (!std::filesystem::exists(legacyPath, postReadLegacyError) && !postReadLegacyError)
        {
            return {targetPath, false, false, {}};
        }
        return {legacyPath, false, true,
                "Could not read legacy config file '" + PathForLog(legacyPath) + "'; continuing with legacy path."};
    }

    std::string sanitizedBytes;
    std::string sanitizeError;
    if (!TrySanitizeLegacyConfigBytes(sourceBytes, sanitizedBytes, sanitizeError))
    {
        return {legacyPath, false, true,
                "Could not sanitize legacy config file '" + PathForLog(legacyPath) + "' (" + sanitizeError +
                    "); keeping legacy config.ini."};
    }

    std::filesystem::path tmpPath;
    std::string writeError;
    if (!WriteUniqueTempFile(userConfigDir, sanitizedBytes, tmpPath, writeError))
    {
        return {legacyPath, false, true,
                "Could not write unique migration temp file in '" + PathForLog(userConfigDir) + "' (" + writeError +
                    "); keeping legacy config.ini."};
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
        const std::string cleanupNote = RemoveOrQuarantineCorruptTarget(targetPath);
        return {legacyPath, false, true,
                "Destination verification failed for '" + PathForLog(targetPath) + "' (" + cleanupNote +
                    "); keeping legacy config.ini."};
    }

    return {targetPath, true, false, moveError};
}
} // namespace Data::Config
