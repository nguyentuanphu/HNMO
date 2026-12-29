#include <doctest/doctest.h>

#include "Core/Text/FontGlyphFallbackGuard.h"

#include <string>
#include <vector>

using Core::Text::DecodeNextUtf8Codepoint;
using Core::Text::IsControlOrZeroWidthCodepoint;
using Core::Text::ResolveGlyphCodepoint;
using Core::Text::SanitizeRenderableUtf8;

TEST_CASE("FontGlyphFallbackGuard decodes ASCII, Vietnamese, CJK, and emoji codepoints")
{
    const std::string text = "Aế魔\xF0\x9F\x97\xA1"; // 'A', U+1EBF, U+9B54, U+1F5E1
    std::size_t offset = 0;
    std::vector<char32_t> cps;
    while (offset < text.size())
    {
        cps.push_back(DecodeNextUtf8Codepoint(text, offset));
    }

    REQUIRE(cps.size() == 4);
    CHECK(cps[0] == U'A');
    CHECK(cps[1] == 0x1EBFu);
    CHECK(cps[2] == 0x9B54u);
    CHECK(cps[3] == 0x1F5E1u);
}

TEST_CASE("FontGlyphFallbackGuard replaces invalid UTF-8 sequences without OOB reads")
{
    const std::string bad("\xFF\xC0\x80\xE2\x82" "OK", 7);
    std::size_t offset = 0;
    std::vector<char32_t> cps;
    while (offset < bad.size())
    {
        cps.push_back(DecodeNextUtf8Codepoint(bad, offset));
    }

    REQUIRE(cps.size() >= 3);
    CHECK(cps[0] == 0xFFFDu);
    CHECK(cps[cps.size() - 2] == U'O');
    CHECK(cps[cps.size() - 1] == U'K');
}

TEST_CASE("FontGlyphFallbackGuard skips control and zero-width glyphs and falls back for unmapped glyphs")
{
    CHECK(IsControlOrZeroWidthCodepoint(0x00u));
    CHECK(IsControlOrZeroWidthCodepoint(0x1Fu));
    CHECK(IsControlOrZeroWidthCodepoint(0x7Fu));
    CHECK(IsControlOrZeroWidthCodepoint(0x200Bu));
    CHECK(IsControlOrZeroWidthCodepoint(0xFEFFu));
    CHECK_FALSE(IsControlOrZeroWidthCodepoint(U'ế'));

    const auto ctrlDecision = ResolveGlyphCodepoint(0x200Bu, false);
    CHECK(ctrlDecision.skip);

    const auto mappedDecision = ResolveGlyphCodepoint(0x9B54u, true);
    CHECK_FALSE(mappedDecision.skip);
    CHECK_FALSE(mappedDecision.usedFallback);
    CHECK(mappedDecision.codepoint == 0x9B54u);

    const auto missingDecision = ResolveGlyphCodepoint(0x1F5E1u, false, true);
    CHECK_FALSE(missingDecision.skip);
    CHECK(missingDecision.usedFallback);
    CHECK(missingDecision.codepoint == U'?');

    const auto spaceDecision = ResolveGlyphCodepoint(0x1F5E1u, false, false);
    CHECK_FALSE(spaceDecision.skip);
    CHECK(spaceDecision.usedFallback);
    CHECK(spaceDecision.codepoint == U' ');
}

TEST_CASE("FontGlyphFallbackGuard sanitizes control/zero-width chars while preserving EN/VI/CJK")
{
    const std::string mixed = "\xEF\xBB\xBF" "Chiến\x07\u200BBinh 魔法師";
    CHECK(SanitizeRenderableUtf8(mixed) == "ChiếnBinh 魔法師");
}
