#include "Core/Text/FontGlyphFallbackGuard.h"

namespace Core::Text
{
namespace
{
void AppendUtf8(std::string& out, char32_t cp)
{
    if (cp <= 0x7Fu)
    {
        out.push_back(static_cast<char>(cp));
    }
    else if (cp <= 0x7FFu)
    {
        out.push_back(static_cast<char>(0xC0u | (cp >> 6)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3Fu)));
    }
    else if (cp <= 0xFFFFu)
    {
        out.push_back(static_cast<char>(0xE0u | (cp >> 12)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3Fu)));
    }
    else
    {
        out.push_back(static_cast<char>(0xF0u | (cp >> 18)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 12) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3Fu)));
    }
}
} // namespace

bool IsControlOrZeroWidthCodepoint(char32_t cp) noexcept
{
    if (cp < 0x20u || cp == 0x7Fu)
    {
        return true;
    }
    if (cp >= 0x80u && cp <= 0x9Fu)
    {
        return true;
    }
    if (cp >= 0xD800u && cp <= 0xDFFFu)
    {
        return true;
    }
    if (cp == 0x00ADu || (cp >= 0x200Bu && cp <= 0x200Du) || cp == 0x2060u || cp == 0xFEFFu)
    {
        return true;
    }
    return cp > 0x10FFFFu;
}

char32_t DecodeNextUtf8Codepoint(std::string_view utf8, std::size_t& offset) noexcept
{
    if (offset >= utf8.size())
    {
        return 0;
    }

    const auto b0 = static_cast<std::uint8_t>(utf8[offset]);
    if (b0 < 0x80u)
    {
        ++offset;
        return static_cast<char32_t>(b0);
    }

    auto isCont = [&](std::size_t idx) noexcept -> bool {
        return idx < utf8.size() && (static_cast<std::uint8_t>(utf8[idx]) & 0xC0u) == 0x80u;
    };

    if ((b0 & 0xE0u) == 0xC0u && isCont(offset + 1))
    {
        const char32_t cp =
            (static_cast<char32_t>(b0 & 0x1Fu) << 6) | static_cast<char32_t>(static_cast<std::uint8_t>(utf8[offset + 1]) & 0x3Fu);
        if (cp >= 0x80u)
        {
            offset += 2;
            return cp;
        }
    }
    else if ((b0 & 0xF0u) == 0xE0u && isCont(offset + 1) && isCont(offset + 2))
    {
        const char32_t cp =
            (static_cast<char32_t>(b0 & 0x0Fu) << 12) |
            (static_cast<char32_t>(static_cast<std::uint8_t>(utf8[offset + 1]) & 0x3Fu) << 6) |
            static_cast<char32_t>(static_cast<std::uint8_t>(utf8[offset + 2]) & 0x3Fu);
        if (cp >= 0x800u && !(cp >= 0xD800u && cp <= 0xDFFFu))
        {
            offset += 3;
            return cp;
        }
    }
    else if ((b0 & 0xF8u) == 0xF0u && isCont(offset + 1) && isCont(offset + 2) && isCont(offset + 3))
    {
        const char32_t cp =
            (static_cast<char32_t>(b0 & 0x07u) << 18) |
            (static_cast<char32_t>(static_cast<std::uint8_t>(utf8[offset + 1]) & 0x3Fu) << 12) |
            (static_cast<char32_t>(static_cast<std::uint8_t>(utf8[offset + 2]) & 0x3Fu) << 6) |
            static_cast<char32_t>(static_cast<std::uint8_t>(utf8[offset + 3]) & 0x3Fu);
        if (cp >= 0x10000u && cp <= 0x10FFFFu)
        {
            offset += 4;
            return cp;
        }
    }

    ++offset;
    return 0xFFFDu;
}

GlyphLookupDecision ResolveGlyphCodepoint(char32_t cp, bool hasGlyphInAtlas, bool hasQuestionFallback) noexcept
{
    if (IsControlOrZeroWidthCodepoint(cp))
    {
        return {true, false, 0};
    }

    if (hasGlyphInAtlas)
    {
        return {false, false, cp};
    }

    return {false, true, hasQuestionFallback ? U'?' : U' '};
}

std::string SanitizeRenderableUtf8(std::string_view raw)
{
    std::string out;
    out.reserve(raw.size());

    std::size_t offset = 0;
    while (offset < raw.size())
    {
        const char32_t cp = DecodeNextUtf8Codepoint(raw, offset);
        if (IsControlOrZeroWidthCodepoint(cp))
        {
            continue;
        }
        AppendUtf8(out, cp);
    }

    return out;
}
} // namespace Core::Text
