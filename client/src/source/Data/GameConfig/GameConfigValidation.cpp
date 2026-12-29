#include "GameConfigValidation.h"

#include "GameConfigConstants.h"
#include "Core/Text/Utf8Path.h"

#include <algorithm>
#include <cwctype>
#include <random>

namespace GameConfigValidation
{
namespace
{
constexpr std::size_t DeviceIdLength = 36;

constexpr bool IsDeviceIdDash(std::size_t position)
{
    return position == 8 || position == 13 || position == 18 || position == 23;
}
} // namespace

int ValidateServerPort(int value, int defaultPort)
{
    return value > 0 && value <= 65535 ? value : defaultPort;
}

int ValidateWindowWidth(int value, int defaultWidth)
{
    if (value <= 0)
    {
        return std::clamp(defaultWidth, 640, 7680);
    }
    return std::clamp(value, 640, 7680);
}

int ValidateWindowHeight(int value, int defaultHeight)
{
    if (value <= 0)
    {
        return std::clamp(defaultHeight, 480, 4320);
    }
    return std::clamp(value, 480, 4320);
}

int ValidateAudioVolume(int value, int defaultVolume)
{
    (void)defaultVolume;
    return std::clamp(value, 0, 10);
}

int ValidateFpsCap(int value)
{
    if (value <= 0)
    {
        return -1;
    }
    return std::clamp(value, 15, 500);
}

int ParseBoundedInt(std::wstring_view text, int defaultValue, int minValue, int maxValue)
{
    const auto first = text.find_first_not_of(L" \t\r\n");
    if (first == std::wstring_view::npos)
    {
        return defaultValue;
    }
    const auto last = text.find_last_not_of(L" \t\r\n");
    std::wstring_view token = text.substr(first, last - first + 1);

    bool negative = false;
    if (token.front() == L'-' || token.front() == L'+')
    {
        negative = (token.front() == L'-');
        token.remove_prefix(1);
    }
    if (token.empty())
    {
        return defaultValue;
    }

    long long accum = 0;
    for (const wchar_t ch : token)
    {
        if (ch < L'0' || ch > L'9')
        {
            return defaultValue;
        }
        accum = accum * 10 + (ch - L'0');
        if (accum > 1000000000LL)
        {
            return negative ? minValue : maxValue;
        }
    }

    const long long signedVal = negative ? -accum : accum;
    if (signedVal < minValue)
    {
        return minValue;
    }
    if (signedVal > maxValue)
    {
        return maxValue;
    }
    return static_cast<int>(signedVal);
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

bool IsDeviceId(std::wstring_view text)
{
    if (text.size() != DeviceIdLength)
    {
        return false;
    }

    bool hasDigit = false;
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        const wchar_t c = text[i];
        if (IsDeviceIdDash(i))
        {
            if (c != L'-')
            {
                return false;
            }
            continue;
        }

        const bool isHex = (c >= L'0' && c <= L'9') || (c >= L'a' && c <= L'f') || (c >= L'A' && c <= L'F');
        if (!isHex)
        {
            return false;
        }
        hasDigit = hasDigit || c != L'0';
    }
    return hasDigit;
}

std::wstring CreateDeviceId()
{
    static constexpr wchar_t Hex[] = L"0123456789abcdef";
    std::random_device random;
    std::wstring id(DeviceIdLength, L'-');
    for (std::size_t i = 0; i < id.size(); ++i)
    {
        if (!IsDeviceIdDash(i))
        {
            id[i] = Hex[random() & 0x0Fu];
        }
    }
    id[14] = L'4';                          // version 4: random
    id[19] = Hex[8u | (random() & 0x03u)];  // variant
    return id;
}

std::filesystem::path ResolveConfigPath(const std::filesystem::path& executableDirectory, const char* overridePath)
{
    if (overridePath != nullptr && overridePath[0] != '\0')
    {
        return Core::Text::PathFromUtf8(overridePath);
    }
    return executableDirectory / CfgFiles::CfgFileName;
}
}
