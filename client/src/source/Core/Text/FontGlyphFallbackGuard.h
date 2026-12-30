#pragma once

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>

namespace Core::Text
{
struct GlyphLookupDecision
{
    bool skip = false;
    bool usedFallback = false;
    char32_t codepoint = 0;
};

[[nodiscard]] bool IsControlOrZeroWidthCodepoint(char32_t cp) noexcept;

[[nodiscard]] char32_t DecodeNextUtf8Codepoint(std::string_view utf8, std::size_t& offset) noexcept;

[[nodiscard]] GlyphLookupDecision ResolveGlyphCodepoint(char32_t cp, bool hasGlyphInAtlas,
                                                        bool hasQuestionFallback = true) noexcept;

[[nodiscard]] std::string SanitizeRenderableUtf8(std::string_view raw);
} // namespace Core::Text
