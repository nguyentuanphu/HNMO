#include "GameConfigValidation.h"

#include "GameConfigConstants.h"
#include "Core/Text/Utf8Path.h"

#include <algorithm>
#include <array>
#include <atomic>
#include <cerrno>
#include <chrono>
#include <cstdint>
#include <cstdlib>
#include <cwctype>
#include <random>
#include <system_error>
#include <type_traits>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

namespace GameConfigValidation
{
int ValidateServerPort(int value, int defaultPort)
{
    return value > 0 && value <= 65535 ? value : defaultPort;
}

int ParseWebPort(const std::wstring& value)
{
    const auto first = value.find_first_not_of(L" \t\r\n");
    if (first == std::wstring::npos)
    {
        return 0;
    }
    const auto last = value.find_last_not_of(L" \t\r\n");
    const std::wstring_view digits(value.data() + first, last - first + 1);
    if (digits.size() > 5)
    {
        return -1;
    }
    int port = 0;
    for (const wchar_t c : digits)
    {
        if (c < L'0' || c > L'9')
        {
            return -1;
        }
        port = port * 10 + (c - L'0');
    }
    return port <= 65535 ? port : -1;
}

std::wstring ValidateServerIP(const std::wstring& value, const std::wstring& defaultIP)
{
    const auto first = value.find_first_not_of(L" \t\r\n");
    if (first == std::wstring::npos)
    {
        return defaultIP;
    }

    const auto last = value.find_last_not_of(L" \t\r\n");
    return value.substr(first, last - first + 1);
}

int ValidateAnisotropy(int value)
{
    return value < 1 ? 1 : value;
}

int ValidateAntialiasing(int value)
{
    if (value >= 8)
    {
        return 8;
    }
    if (value >= 4)
    {
        return 4;
    }
    if (value >= 2)
    {
        return 2;
    }
    return 0;
}

std::optional<LookPreset> ParseLook(std::wstring_view text)
{
    const auto first = text.find_first_not_of(L" \t");
    if (first == std::wstring_view::npos)
    {
        return std::nullopt;
    }
    text = text.substr(first, text.find_last_not_of(L" \t") - first + 1);
    const auto equals = [text](std::wstring_view name)
    {
        return text.size() == name.size() && std::equal(text.begin(), text.end(), name.begin(), [](wchar_t a, wchar_t b)
                                                        { return std::towlower(a) == std::towlower(b); });
    };
    if (equals(L"Classic"))
    {
        return LookPreset::Classic;
    }
    if (equals(L"Enhanced"))
    {
        return LookPreset::Enhanced;
    }
    return std::nullopt;
}

const wchar_t* FormatLook(LookPreset preset)
{
    return preset == LookPreset::Enhanced ? L"Enhanced" : L"Classic";
}

LookPreset ValidateLook(std::wstring_view text)
{
    if (const std::optional<LookPreset> preset = ParseLook(text))
    {
        return *preset;
    }
    return *ParseLook(CfgDefaults::CfgDefaultLook);
}

std::wstring ValidateRenderBackend(const std::wstring& value, const std::wstring& defaultValue)
{
    const auto first = value.find_first_not_of(L" \t\r\n");
    if (first == std::wstring::npos)
    {
        return defaultValue;
    }

    const auto last = value.find_last_not_of(L" \t\r\n");
    std::wstring trimmed = value.substr(first, last - first + 1);
    std::transform(trimmed.begin(), trimmed.end(), trimmed.begin(),
                    [](wchar_t c) { return static_cast<wchar_t>(std::towlower(c)); });

    if (trimmed == L"d3d12")
    {
        return L"direct3d12";
    }
    return trimmed;
}

std::wstring NormalizeDesktopUiLocale(std::wstring_view locale)
{
    const auto first = locale.find_first_not_of(L" \t\r\n");
    if (first == std::wstring_view::npos)
    {
        return L"en";
    }
    const auto last = locale.find_last_not_of(L" \t\r\n");
    const std::wstring_view trimmed = locale.substr(first, last - first + 1);
    if (trimmed.size() == 2 && (trimmed[0] == L'v' || trimmed[0] == L'V') &&
        (trimmed[1] == L'i' || trimmed[1] == L'I'))
    {
        return L"vi";
    }
    return L"en";
}

std::string NormalizeDesktopUiLocaleUtf8(std::string_view locale)
{
    const auto first = locale.find_first_not_of(" \t\r\n");
    if (first == std::string_view::npos)
    {
        return "en";
    }
    const auto last = locale.find_last_not_of(" \t\r\n");
    const std::string_view trimmed = locale.substr(first, last - first + 1);
    if (trimmed.size() == 2 && (trimmed[0] == 'v' || trimmed[0] == 'V') &&
        (trimmed[1] == 'i' || trimmed[1] == 'I'))
    {
        return "vi";
    }
    return "en";
}

namespace
{
inline constexpr std::uintmax_t MaxLegacyConfigBytes = 256u * 1024u;

template <typename CharT>
bool HasNonBlankText(const CharT* value)
{
    if (value == nullptr)
    {
        return false;
    }
    for (const CharT* p = value; *p != static_cast<CharT>('\0'); ++p)
    {
        if (*p != static_cast<CharT>(' ') && *p != static_cast<CharT>('\t') &&
            *p != static_cast<CharT>('\r') && *p != static_cast<CharT>('\n'))
        {
            return true;
        }
    }
    return false;
}

template <typename StringT>
bool HasControlChars(const StringT& value)
{
    for (const auto ch : value)
    {
        using UnsignedChar = std::make_unsigned_t<typename StringT::value_type>;
        const auto code = static_cast<UnsignedChar>(ch);
        if (code < 0x20 || code == 0x7F)
        {
            return true;
        }
    }
    return false;
}

bool HasNonBlankPath(const std::filesystem::path& path)
{
    return !path.empty() && HasNonBlankText(path.c_str());
}

bool HasIniExtension(const std::filesystem::path& path)
{
    const auto ext = path.extension().native();
    if (ext.size() != 4)
    {
        return false;
    }
    const auto lower = [](auto ch)
    {
        if (ch >= static_cast<decltype(ch)>('A') && ch <= static_cast<decltype(ch)>('Z'))
        {
            return static_cast<decltype(ch)>(ch - static_cast<decltype(ch)>('A') + static_cast<decltype(ch)>('a'));
        }
        return ch;
    };
    return ext[0] == static_cast<typename decltype(ext)::value_type>('.') &&
           lower(ext[1]) == static_cast<typename decltype(ext)::value_type>('i') &&
           lower(ext[2]) == static_cast<typename decltype(ext)::value_type>('n') &&
           lower(ext[3]) == static_cast<typename decltype(ext)::value_type>('i');
}

bool IsValidOverridePath(const std::filesystem::path& path)
{
    return HasNonBlankPath(path) && !HasControlChars(path.native()) && path.is_absolute() && HasIniExtension(path);
}

std::filesystem::path MakeTempSiblingPath(const std::filesystem::path& targetPath, std::uint64_t attempt)
{
    static std::atomic<std::uint64_t> counter{0};
    const auto seq = counter.fetch_add(1, std::memory_order_relaxed);
    const auto tick = static_cast<std::uint64_t>(
        std::chrono::steady_clock::now().time_since_epoch().count());
    std::random_device rd;
    const auto randVal = (static_cast<std::uint64_t>(rd()) << 32) ^ static_cast<std::uint64_t>(rd());
#ifdef _WIN32
    const auto pid = static_cast<std::uint64_t>(::GetCurrentProcessId());
    const std::wstring name = L"." + targetPath.filename().wstring() + L"." +
                              std::to_wstring(pid) + L"." + std::to_wstring(tick ^ randVal) + L"." +
                              std::to_wstring(seq) + L"." + std::to_wstring(attempt) + L".tmp";
#else
    const auto pid = static_cast<std::uint64_t>(::getpid());
    const std::string name = "." + targetPath.filename().string() + "." +
                             std::to_string(pid) + "." + std::to_string(tick ^ randVal) + "." +
                             std::to_string(seq) + "." + std::to_string(attempt) + ".tmp";
#endif
    return targetPath.parent_path() / name;
}

#ifdef _WIN32
struct UniqueWinHandle
{
    HANDLE handle = INVALID_HANDLE_VALUE;
    ~UniqueWinHandle()
    {
        if (handle != INVALID_HANDLE_VALUE)
        {
            ::CloseHandle(handle);
        }
    }
    void Reset(HANDLE next = INVALID_HANDLE_VALUE)
    {
        if (handle != INVALID_HANDLE_VALUE)
        {
            ::CloseHandle(handle);
        }
        handle = next;
    }
};
#else
struct UniqueFd
{
    int fd = -1;
    ~UniqueFd()
    {
        if (fd >= 0)
        {
            ::close(fd);
        }
    }
    void Reset(int next = -1)
    {
        if (fd >= 0)
        {
            ::close(fd);
        }
        fd = next;
    }
};
#endif
} // namespace

std::filesystem::path ResolveConfigPath(const std::filesystem::path& executableDirectory, const char* overridePath)
{
    if (overridePath != nullptr && overridePath[0] != '\0')
    {
        return Core::Text::PathFromUtf8(overridePath);
    }
    return executableDirectory / CfgFiles::CfgFileName;
}

std::filesystem::path ResolveUserConfigPath()
{
#ifdef _WIN32
    if (const wchar_t* localAppData = _wgetenv(L"LOCALAPPDATA"); HasNonBlankText(localAppData))
    {
        const std::filesystem::path basePath(localAppData);
        if (!HasControlChars(basePath.native()) && basePath.is_absolute())
        {
            return basePath / L"HNMO" / CfgFiles::CfgFileName;
        }
    }
#elif defined(__APPLE__)
    if (const char* home = std::getenv("HOME"); HasNonBlankText(home))
    {
        const std::filesystem::path homePath = Core::Text::PathFromUtf8(home);
        if (!HasControlChars(homePath.native()) && homePath.is_absolute())
        {
            return homePath / "Library" / "Application Support" / "HNMO" / CfgFiles::CfgFileName;
        }
    }
#else
    if (const char* xdgConfig = std::getenv("XDG_CONFIG_HOME"); HasNonBlankText(xdgConfig))
    {
        const std::filesystem::path xdgPath = Core::Text::PathFromUtf8(xdgConfig);
        if (!HasControlChars(xdgPath.native()) && xdgPath.is_absolute())
        {
            return xdgPath / "HNMO" / CfgFiles::CfgFileName;
        }
    }
    if (const char* home = std::getenv("HOME"); HasNonBlankText(home))
    {
        const std::filesystem::path homePath = Core::Text::PathFromUtf8(home);
        if (!HasControlChars(homePath.native()) && homePath.is_absolute())
        {
            return homePath / ".config" / "HNMO" / CfgFiles::CfgFileName;
        }
    }
#endif
    return {};
}

std::filesystem::path ResolvePlayerConfigPath(const std::filesystem::path& executableDirectory,
                                              const std::filesystem::path& hnmoOverridePath,
                                              const std::filesystem::path& muOverridePath,
                                              const std::filesystem::path& userConfigPath)
{
    if (IsValidOverridePath(hnmoOverridePath))
    {
        return hnmoOverridePath;
    }
    if (IsValidOverridePath(muOverridePath))
    {
        return muOverridePath;
    }
    if (!userConfigPath.empty())
    {
        return userConfigPath;
    }
    return executableDirectory / CfgFiles::CfgFileName;
}

std::filesystem::path ResolvePlayerConfigPath(const std::filesystem::path& executableDirectory,
                                              const char* hnmoOverridePath, const char* muOverridePath,
                                              const std::filesystem::path& userConfigPath)
{
    const std::filesystem::path hnmoPath =
        HasNonBlankText(hnmoOverridePath) ? Core::Text::PathFromUtf8(hnmoOverridePath) : std::filesystem::path();
    const std::filesystem::path muPath =
        HasNonBlankText(muOverridePath) ? Core::Text::PathFromUtf8(muOverridePath) : std::filesystem::path();
    return ResolvePlayerConfigPath(executableDirectory, hnmoPath, muPath, userConfigPath);
}

bool MigrateLegacyConfigIfNeeded(const std::filesystem::path& legacyPath, const std::filesystem::path& userPath)
{
    if (legacyPath.empty() || userPath.empty() ||
        HasControlChars(legacyPath.native()) || HasControlChars(userPath.native()))
    {
        return false;
    }

    std::error_code ec;
    const auto userStatus = std::filesystem::symlink_status(userPath, ec);
    if (ec && ec != std::errc::no_such_file_or_directory)
    {
        return false;
    }
    if (userStatus.type() != std::filesystem::file_type::not_found)
    {
        return false;
    }

    ec.clear();
    const auto legacyStatus = std::filesystem::symlink_status(legacyPath, ec);
    if (ec || legacyStatus.type() != std::filesystem::file_type::regular)
    {
        return false;
    }

    ec.clear();
    const auto legacySize = std::filesystem::file_size(legacyPath, ec);
    if (ec || legacySize > MaxLegacyConfigBytes)
    {
        return false;
    }

    const std::filesystem::path parent = userPath.parent_path();
    if (!parent.empty())
    {
        ec.clear();
        std::filesystem::create_directories(parent, ec);
        if (ec)
        {
            return false;
        }
    }

#ifdef _WIN32
    UniqueWinHandle source{::CreateFileW(legacyPath.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr)};
    if (source.handle == INVALID_HANDLE_VALUE)
    {
        return false;
    }

    BY_HANDLE_FILE_INFORMATION info{};
    if (!::GetFileInformationByHandle(source.handle, &info) ||
        (info.dwFileAttributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)) != 0)
    {
        return false;
    }

    LARGE_INTEGER fileSize{};
    if (!::GetFileSizeEx(source.handle, &fileSize) || fileSize.QuadPart < 0 ||
        static_cast<std::uintmax_t>(fileSize.QuadPart) > MaxLegacyConfigBytes)
    {
        return false;
    }

    std::filesystem::path tempPath;
    UniqueWinHandle dest;
    for (std::uint64_t attempt = 0; attempt < 16; ++attempt)
    {
        tempPath = MakeTempSiblingPath(userPath, attempt);
        dest.Reset(::CreateFileW(tempPath.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_WRITE_THROUGH, nullptr));
        if (dest.handle != INVALID_HANDLE_VALUE)
        {
            break;
        }
        if (::GetLastError() != ERROR_FILE_EXISTS)
        {
            return false;
        }
    }
    if (dest.handle == INVALID_HANDLE_VALUE)
    {
        return false;
    }

    bool ok = true;
    std::uintmax_t totalWritten = 0;
    std::array<char, 4096> buffer{};
    while (true)
    {
        DWORD bytesRead = 0;
        if (!::ReadFile(source.handle, buffer.data(), static_cast<DWORD>(buffer.size()), &bytesRead, nullptr))
        {
            ok = false;
            break;
        }
        if (bytesRead == 0)
        {
            break;
        }
        if (bytesRead > MaxLegacyConfigBytes - totalWritten)
        {
            ok = false;
            break;
        }
        DWORD bytesWritten = 0;
        if (!::WriteFile(dest.handle, buffer.data(), bytesRead, &bytesWritten, nullptr) || bytesWritten != bytesRead)
        {
            ok = false;
            break;
        }
        totalWritten += bytesWritten;
    }

    if (ok && !::FlushFileBuffers(dest.handle))
    {
        ok = false;
    }

    dest.Reset();
    source.Reset();

    if (ok && ::MoveFileExW(tempPath.c_str(), userPath.c_str(), MOVEFILE_WRITE_THROUGH))
    {
        return true;
    }

    ec.clear();
    std::filesystem::remove(tempPath, ec);
    return false;
#else
    UniqueFd source{::open(legacyPath.c_str(), O_RDONLY | O_NOFOLLOW)};
    if (source.fd < 0)
    {
        return false;
    }

    struct stat st{};
    if (::fstat(source.fd, &st) != 0 || !S_ISREG(st.st_mode) || st.st_size < 0 ||
        static_cast<std::uintmax_t>(st.st_size) > MaxLegacyConfigBytes)
    {
        return false;
    }

    std::filesystem::path tempPath;
    UniqueFd dest;
    for (std::uint64_t attempt = 0; attempt < 16; ++attempt)
    {
        tempPath = MakeTempSiblingPath(userPath, attempt);
        dest.Reset(::open(tempPath.c_str(), O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW, 0600));
        if (dest.fd >= 0)
        {
            break;
        }
        if (errno != EEXIST)
        {
            return false;
        }
    }
    if (dest.fd < 0)
    {
        return false;
    }

    bool ok = true;
    std::uintmax_t totalWritten = 0;
    std::array<char, 4096> buffer{};
    while (true)
    {
        const ssize_t bytesRead = ::read(source.fd, buffer.data(), buffer.size());
        if (bytesRead < 0)
        {
            if (errno == EINTR)
            {
                continue;
            }
            ok = false;
            break;
        }
        if (bytesRead == 0)
        {
            break;
        }
        if (static_cast<std::uintmax_t>(bytesRead) > MaxLegacyConfigBytes - totalWritten)
        {
            ok = false;
            break;
        }
        ssize_t offset = 0;
        while (offset < bytesRead)
        {
            const ssize_t written = ::write(dest.fd, buffer.data() + offset, static_cast<size_t>(bytesRead - offset));
            if (written < 0)
            {
                if (errno == EINTR)
                {
                    continue;
                }
                ok = false;
                break;
            }
            offset += written;
        }
        if (!ok)
        {
            break;
        }
        totalWritten += static_cast<std::uintmax_t>(bytesRead);
    }

    if (ok && ::fsync(dest.fd) != 0)
    {
        ok = false;
    }

    dest.Reset();
    source.Reset();

    const bool published = ok && (::link(tempPath.c_str(), userPath.c_str()) == 0);
    ::unlink(tempPath.c_str());
    return published;
#endif
}

std::filesystem::path PreparePlayerConfig(const std::filesystem::path& legacyPath, const std::filesystem::path& userPath)
{
    if (MigrateLegacyConfigIfNeeded(legacyPath, userPath))
    {
        return userPath;
    }

    // Another launcher or game may have made the file meanwhile, so look again.
    std::error_code ec;
    const auto userType = std::filesystem::symlink_status(userPath, ec).type();
    if (userType != std::filesystem::file_type::not_found && userType != std::filesystem::file_type::none)
    {
        return userPath;
    }

    ec.clear();
    if (std::filesystem::symlink_status(legacyPath, ec).type() != std::filesystem::file_type::regular)
    {
        return userPath;
    }
    const auto legacySize = std::filesystem::file_size(legacyPath, ec);
    return !ec && legacySize <= MaxLegacyConfigBytes ? legacyPath : userPath;
}
}
