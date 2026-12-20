#include "GameConfigValidation.h"

#include "GameConfigConstants.h"
#include "Core/Text/Utf8Path.h"

#include <algorithm>
#include <cstdlib>
#include <cwctype>
#include <system_error>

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
        return std::filesystem::path(localAppData) / L"HNMO" / CfgFiles::CfgFileName;
    }
#elif defined(__APPLE__)
    if (const char* home = std::getenv("HOME"); HasNonBlankText(home))
    {
        return Core::Text::PathFromUtf8(home) / "Library" / "Application Support" / "HNMO" / CfgFiles::CfgFileName;
    }
#else
    if (const char* xdgConfig = std::getenv("XDG_CONFIG_HOME"); HasNonBlankText(xdgConfig))
    {
        const std::filesystem::path xdgPath = Core::Text::PathFromUtf8(xdgConfig);
        if (xdgPath.is_absolute())
        {
            return xdgPath / "HNMO" / CfgFiles::CfgFileName;
        }
    }
    if (const char* home = std::getenv("HOME"); HasNonBlankText(home))
    {
        return Core::Text::PathFromUtf8(home) / ".config" / "HNMO" / CfgFiles::CfgFileName;
    }
#endif
    return {};
}

std::filesystem::path ResolvePlayerConfigPath(const std::filesystem::path& executableDirectory,
                                              const char* hnmoOverridePath, const char* muOverridePath,
                                              const std::filesystem::path& userConfigPath)
{
    if (HasNonBlankText(hnmoOverridePath))
    {
        return Core::Text::PathFromUtf8(hnmoOverridePath);
    }
    if (HasNonBlankText(muOverridePath))
    {
        return Core::Text::PathFromUtf8(muOverridePath);
    }
    if (!userConfigPath.empty())
    {
        return userConfigPath;
    }
    return executableDirectory / CfgFiles::CfgFileName;
}

bool MigrateLegacyConfigIfNeeded(const std::filesystem::path& legacyPath, const std::filesystem::path& userPath)
{
    if (legacyPath.empty() || userPath.empty())
    {
        return false;
    }

    std::error_code ec;
    if (std::filesystem::exists(userPath, ec) || ec)
    {
        return false;
    }

    if (!std::filesystem::is_regular_file(legacyPath, ec) || ec)
    {
        return false;
    }

    const std::filesystem::path parent = userPath.parent_path();
    if (!parent.empty())
    {
        std::filesystem::create_directories(parent, ec);
        if (ec)
        {
            return false;
        }
    }

    std::filesystem::copy_file(legacyPath, userPath, std::filesystem::copy_options::none, ec);
    return !ec;
}
}
