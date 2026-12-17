#pragma once

#include "json.hpp"

#include <algorithm>
#include <cstddef>
#include <cstdlib>
#include <optional>
#include <string>
#include <string_view>

namespace Core::Platform
{
inline constexpr std::string_view kDefaultWindowTitle = "MU Online";
inline constexpr const char* kHostNameEnvVar = "HNMO_HOST_NAME";
inline constexpr std::size_t kMaxWindowTitleBytes = 128;

// Sanitizes a host-configured server name into a single-line window title capped safely at a
// UTF-8 codepoint boundary. Returns empty when no printable content remains.
inline std::string SanitizeHostNameTitle(std::string_view rawName)
{
    std::string cleaned;
    cleaned.reserve((std::min)(rawName.size(), kMaxWindowTitleBytes));
    bool pendingSpace = false;
    for (const unsigned char ch : rawName)
    {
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
    const char* rawHost = std::getenv(kHostNameEnvVar);
    return ResolveWindowTitle(rawHost != nullptr ? std::string_view(rawHost) : std::string_view{});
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
