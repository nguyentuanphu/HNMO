#include "Core/Utilities/SafeFilenameGuard.h"

#include <algorithm>
#include <array>
#include <cctype>
#include <cstdint>

namespace Core::Utilities
{
namespace
{
[[nodiscard]] bool IsReservedWinChar(unsigned char ch) noexcept
{
    if (ch < 0x20u || ch == 0x7Fu)
    {
        return true;
    }
    switch (ch)
    {
    case '<':
    case '>':
    case ':':
    case '"':
    case '/':
    case '\\':
    case '|':
    case '?':
    case '*':
        return true;
    default:
        return false;
    }
}

[[nodiscard]] bool EqualsIgnoreCase(std::string_view a, std::string_view b) noexcept
{
    if (a.size() != b.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < a.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(a[i])) != std::tolower(static_cast<unsigned char>(b[i])))
        {
            return false;
        }
    }
    return true;
}

[[nodiscard]] std::string TruncateUtf8Safe(std::string_view text, std::size_t maxBytes)
{
    if (text.size() <= maxBytes)
    {
        return std::string(text);
    }
    std::size_t end = maxBytes;
    while (end > 0 && (static_cast<std::uint8_t>(text[end]) & 0xC0u) == 0x80u)
    {
        --end;
    }
    return std::string(text.substr(0, end));
}
} // namespace

bool HasPathTraversal(std::string_view path) noexcept
{
    if (path.empty())
    {
        return false;
    }

    if (path.find('\0') != std::string_view::npos)
    {
        return true;
    }

    // Drive-rooted or UNC paths.
    if ((path.size() >= 2 && std::isalpha(static_cast<unsigned char>(path[0])) && path[1] == ':') ||
        path[0] == '/' || path[0] == '\\')
    {
        return true;
    }

    std::size_t pos = 0;
    while (pos <= path.size())
    {
        const std::size_t nextSlash = path.find_first_of("/\\", pos);
        const std::string_view segment =
            (nextSlash == std::string_view::npos) ? path.substr(pos) : path.substr(pos, nextSlash - pos);
        if (segment == "..")
        {
            return true;
        }
        if (nextSlash == std::string_view::npos)
        {
            break;
        }
        pos = nextSlash + 1;
    }

    return false;
}

bool IsWindowsReservedDeviceName(std::string_view filename) noexcept
{
    if (filename.empty())
    {
        return false;
    }

    const std::size_t dotPos = filename.find('.');
    std::string_view stem = (dotPos == std::string_view::npos) ? filename : filename.substr(0, dotPos);
    while (!stem.empty() && stem.back() == ' ')
    {
        stem.remove_suffix(1);
    }

    static constexpr std::array<std::string_view, 22> kReserved = {
        "CON",  "PRN",  "AUX",  "NUL",  "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7",
        "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    for (const std::string_view word : kReserved)
    {
        if (EqualsIgnoreCase(stem, word))
        {
            return true;
        }
    }
    return false;
}

std::string SanitizeSafeFilename(std::string_view raw, std::string_view fallback, std::size_t maxBytes)
{
    while (!raw.empty() && (raw.back() == '.' || raw.back() == ' '))
    {
        raw.remove_suffix(1);
    }
    while (!raw.empty() && raw.front() == ' ')
    {
        raw.remove_prefix(1);
    }

    std::string out;
    out.reserve(std::min(raw.size(), maxBytes));

    for (std::size_t i = 0; i < raw.size(); ++i)
    {
        const auto ch = static_cast<unsigned char>(raw[i]);
        if (IsReservedWinChar(ch))
        {
            out.push_back('_');
        }
        else if (ch == '.' && i + 1 < raw.size() && raw[i + 1] == '.')
        {
            // Collapse ".." traversal sequences.
            out.push_back('_');
            out.push_back('_');
            ++i;
        }
        else
        {
            out.push_back(static_cast<char>(ch));
        }
    }

    while (!out.empty() && (out.back() == '.' || out.back() == ' '))
    {
        out.pop_back();
    }
    while (!out.empty() && out.front() == ' ')
    {
        out.erase(out.begin());
    }

    if (out.empty() || std::all_of(out.begin(), out.end(), [](char c) { return c == '.'; }))
    {
        out = std::string(fallback.empty() ? "unnamed" : fallback);
    }

    if (IsWindowsReservedDeviceName(out))
    {
        out.insert(out.begin(), '_');
    }

    if (maxBytes > 0 && out.size() > maxBytes)
    {
        out = TruncateUtf8Safe(out, maxBytes);
        while (!out.empty() && (out.back() == '.' || out.back() == ' '))
        {
            out.pop_back();
        }
    }

    return out;
}
} // namespace Core::Utilities
