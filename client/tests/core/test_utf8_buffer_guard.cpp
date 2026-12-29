// Tests for CL-125c: Desktop C++ UTF-8 Truncation & Chat/Name Buffer Safety Guard.

#include "doctest.h"

#include "Core/Text/Utf8BufferGuard.h"

#include <array>
#include <string>

using namespace Core::Text;

TEST_CASE("CL125c CopyUtf8Bounded enforces 0, 1, exact-limit, and NUL-termination bounds")
{
    CHECK(CopyUtf8Bounded(nullptr, 10u, "hello") == 0u);

    std::array<char, 1> tiny{'X'};
    CHECK(CopyUtf8Bounded(tiny.data(), 0u, "hello") == 0u);
    CHECK(CopyUtf8Bounded(tiny.data(), 1u, "hello") == 0u);
    CHECK(tiny[0] == '\0');

    std::array<char, 6> exact{};
    CHECK(CopyUtf8Bounded(exact.data(), exact.size(), "hello") == 5u);
    CHECK(std::string(exact.data()) == "hello");
}

TEST_CASE("CL125c TruncateUtf8ToMaxBytes never slices multi-byte Vietnamese diacritics")
{
    const std::string t1 = "Tiếng Việt";
    // "Ti" = 2B, "ế" = 3B (total 5B). Capping at 4B must back off to "Ti" (2B), not split "ế".
    CHECK(TruncateUtf8ToMaxBytes(t1, 4u) == "Ti");
    CHECK(TruncateUtf8ToMaxBytes(t1, 5u) == "Ti\xE1\xBA\xBF");

    const std::string t2 = "Tự động chơi";
    const std::string t3 = "Đặt lại";
    CHECK(TruncateUtf8ToMaxBytes(t2, t2.size()) == t2);
    // "Đ" = 2B; capping at 1B must return empty rather than half of 'Đ'.
    CHECK(TruncateUtf8ToMaxBytes(t3, 1u).empty());
    CHECK(TruncateUtf8ToMaxBytes(t3, 2u) == "Đ");
}

TEST_CASE("CL125c TruncateUtf8ToMaxBytes handles 4-byte emoji and SanitizeChatOrNameUtf8 strips control chars")
{
    const std::string emoji = "Hi\xF0\x9F\x98\x80!"; // "Hi😀!" (2 + 4 + 1 = 7B)
    CHECK(TruncateUtf8ToMaxBytes(emoji, 5u) == "Hi");
    CHECK(TruncateUtf8ToMaxBytes(emoji, 6u) == "Hi\xF0\x9F\x98\x80");

    const std::string dirty = "Anp1\n\r\tDk\x7F";
    CHECK(SanitizeChatOrNameUtf8(dirty, 10u) == "Anp1Dk");
}
