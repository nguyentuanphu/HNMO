// Tests for CL-122c: Desktop C++ UI text-clipping & UTF-8 Vietnamese glyph-measurement suite.

#include "doctest.h"

#include "Core/Text/Utf8GlyphMetrics.h"

#include <string>
#include <string_view>

using namespace Core::Text;

namespace
{
// Simulates proportional glyph measurement: 7px per Unicode code point (not per UTF-8 byte).
int MeasureByCodePoints7Px(std::string_view text)
{
    return static_cast<int>(CountUtf8CodePoints(text)) * 7;
}
} // namespace

TEST_CASE("CL122c CountUtf8CodePoints and TruncateUtf8ToCodePoints preserve multi-byte Vietnamese glyphs")
{
    const std::string viLabel = "Độ phân giải"; // 12 code points, 16 UTF-8 bytes
    CHECK(viLabel.size() > 12u);
    CHECK(CountUtf8CodePoints(viLabel) == 12u);

    const std::string truncated = TruncateUtf8ToCodePoints(viLabel, 5u);
    CHECK(CountUtf8CodePoints(truncated) == 5u);
    CHECK(truncated == "Độ ph");
    CHECK(TruncateUtf8ToCodePoints(viLabel, 0u).empty());
}

TEST_CASE("CL122c EllipsizeUtf8ToWidth prevents mid-glyph clipping on Vietnamese UI labels")
{
    const std::string viAutoPlay = "Tự động nhặt đồ gần"; // 19 code points
    CHECK(FitsWithinWidth(viAutoPlay, 140, MeasureByCodePoints7Px));
    CHECK_FALSE(FitsWithinWidth(viAutoPlay, 80, MeasureByCodePoints7Px));

    // 70px / 7px = 10 code points max, including "..." (3) -> 7 prefix code points + "..."
    const std::string clipped = EllipsizeUtf8ToWidth(viAutoPlay, 70, MeasureByCodePoints7Px);
    CHECK(CountUtf8CodePoints(clipped) == 10u);
    CHECK(clipped == "Tự động...");
    CHECK(MeasureByCodePoints7Px(clipped) <= 70);

    CHECK(EllipsizeUtf8ToWidth(viAutoPlay, 0, MeasureByCodePoints7Px).empty());
}

TEST_CASE("CL122c CountUtf8CodePoints handles truncated UTF-8 tail bytes safely")
{
    // First 2 bytes of 3-byte UTF-8 'ộ' (E1 BB 99) without final byte.
    const std::string truncatedTail("\xE1\xBB", 2);
    CHECK(CountUtf8CodePoints(truncatedTail) == 1u);
}
