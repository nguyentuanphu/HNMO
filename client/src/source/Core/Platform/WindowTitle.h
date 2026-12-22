#pragma once

#include "json.hpp"

#ifdef _WIN32
#include "Core/Platform/WinCompat.h"
#endif

#include <algorithm>
#include <cstddef>
#include <cstdlib>
#include <optional>
#include <string>
#include <string_view>

namespace Core::Platform
{
inline constexpr std::string_view kDefaultWindowTitle = "HNMO";
inline constexpr const char* kHostNameEnvVar = "HNMO_HOST_NAME";
inline constexpr std::size_t kMaxWindowTitleBytes = 128;

// Returns true when the 2-byte UTF-8 sequence starting at (b0, b1) encodes U+061C (Arabic Letter Mark).
inline constexpr bool IsTwoByteBidiFormat(unsigned char b0, unsigned char b1) noexcept
{
    return b0 == 0xD8u && b1 == 0x9Cu;
}

// Returns true when the 3-byte UTF-8 sequence starting at (b0, b1, b2) encodes a zero-width,
// line/paragraph separator, bidi embedding/override/isolate, or BOM code point
// (U+200B..U+200F, U+2028..U+202E, U+2066..U+2069, U+FEFF).
inline constexpr bool IsBidiFormatCodePoint(unsigned char b0, unsigned char b1, unsigned char b2) noexcept
{
    return (b0 == 0xE2u &&
            ((b1 == 0x80u && ((b2 >= 0x8Bu && b2 <= 0x8Fu) || (b2 >= 0xA8u && b2 <= 0xAEu))) ||
             (b1 == 0x81u && b2 >= 0xA6u && b2 <= 0xA9u))) ||
           (b0 == 0xEFu && b1 == 0xBBu && b2 == 0xBFu);
}

// Sanitizes a host-configured server name into a single-line window title capped safely at a
// UTF-8 codepoint boundary, stripping control characters, zero-width/BOM, and bidi formatting controls.
// Returns empty when no printable content remains.
inline std::string SanitizeHostNameTitle(std::string_view rawName)
{
    std::string cleaned;
    cleaned.reserve((std::min)(rawName.size(), kMaxWindowTitleBytes));
    bool pendingSpace = false;
    for (std::size_t i = 0; i < rawName.size();)
    {
        const unsigned char ch = static_cast<unsigned char>(rawName[i]);
        if (i + 1 < rawName.size() &&
            IsTwoByteBidiFormat(ch, static_cast<unsigned char>(rawName[i + 1])))
        {
            i += 2;
            continue;
        }
        if (i + 2 < rawName.size() &&
            IsBidiFormatCodePoint(ch,
                                  static_cast<unsigned char>(rawName[i + 1]),
                                  static_cast<unsigned char>(rawName[i + 2])))
        {
            i += 3;
            continue;
        }
        ++i;

        if (ch < 0x20u || ch == 0x7Fu || ch == ' ')
        {
            if (!cleaned.empty())
            {
                pendingSpace = true;
            }
            continue;
        }
        if (pendingSpace)
        {
            if (cleaned.size() + 1 >= kMaxWindowTitleBytes)
            {
                break;
            }
            cleaned.push_back(' ');
            pendingSpace = false;
        }
        cleaned.push_back(static_cast<char>(ch));
    }

    if (cleaned.size() > kMaxWindowTitleBytes)
    {
        std::size_t cut = kMaxWindowTitleBytes;
        while (cut > 0 && (static_cast<unsigned char>(cleaned[cut]) & 0xC0u) == 0x80u)
        {
            --cut;
        }
        cleaned.resize(cut);
    }

    while (!cleaned.empty() && cleaned.back() == ' ')
    {
        cleaned.pop_back();
    }
    return cleaned;
}

inline std::string ResolveWindowTitle(std::string_view configuredHostName)
{
    std::string sanitized = SanitizeHostNameTitle(configuredHostName);
    if (!sanitized.empty())
    {
        return sanitized;
    }
    return std::string(kDefaultWindowTitle);
}

inline std::string ResolveInitialWindowTitle()
{
#ifdef _WIN32
    // Read the wide environment directly on Windows so non-ASCII host names (e.g. Vietnamese)
    // do not undergo ANSI codepage loss before SDL converts UTF-8 to SetWindowTextW / CreateWindowExW.
    const wchar_t* rawHost = _wgetenv(L"HNMO_HOST_NAME");
    if (rawHost == nullptr)
    {
        return ResolveWindowTitle({});
    }
    return ResolveWindowTitle(mu_wchar_to_utf8(rawHost));
#else
    const char* rawHost = std::getenv(kHostNameEnvVar);
    return ResolveWindowTitle(rawHost != nullptr ? std::string_view(rawHost) : std::string_view{});
#endif
}

inline std::optional<std::string> ParseLauncherInfoHostName(std::string_view jsonText)
{
    const nlohmann::json parsed = nlohmann::json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        return std::nullopt;
    }
    const auto it = parsed.find("name");
    if (it == parsed.end() || !it->is_string())
    {
        return std::nullopt;
    }
    std::string sanitized = SanitizeHostNameTitle(it->get<std::string>());
    if (sanitized.empty())
    {
        return std::nullopt;
    }
    return sanitized;
}
} // namespace Core::Platform
