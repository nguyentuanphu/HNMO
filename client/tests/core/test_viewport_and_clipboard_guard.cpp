#include <doctest/doctest.h>

#include "Core/Utilities/ViewportAndClipboardGuard.h"

#include <limits>
#include <string>

using Core::Utilities::ClampDpiScale;
using Core::Utilities::ComputeSafeAspectRatio;
using Core::Utilities::SanitizeClipboardText;
using Core::Utilities::SanitizeWindowDimensions;

TEST_CASE("ViewportAndClipboardGuard rejects 0x0 minimize and negative window sizes")
{
    const auto minimized = SanitizeWindowDimensions(0, 0);
    CHECK_FALSE(minimized.valid);
    CHECK(minimized.width == 0);
    CHECK(minimized.height == 0);

    CHECK_FALSE(SanitizeWindowDimensions(1024, 0).valid);
    CHECK_FALSE(SanitizeWindowDimensions(0, 768).valid);
    CHECK_FALSE(SanitizeWindowDimensions(-320, 240).valid);
}

TEST_CASE("ViewportAndClipboardGuard clamps ultra-wide and extreme window dimensions")
{
    const auto ultrawide = SanitizeWindowDimensions(3440, 1440);
    CHECK(ultrawide.valid);
    CHECK(ultrawide.width == 3440);
    CHECK(ultrawide.height == 1440);

    const auto extreme = SanitizeWindowDimensions(99999, 50000);
    CHECK(extreme.valid);
    CHECK(extreme.width == 16384);
    CHECK(extreme.height == 16384);
}

TEST_CASE("ViewportAndClipboardGuard clamps high-DPI scales and rejects NaN/Inf/non-positive")
{
    CHECK(ClampDpiScale(1.25f) == doctest::Approx(1.25f));
    CHECK(ClampDpiScale(1.50f) == doctest::Approx(1.50f));
    CHECK(ClampDpiScale(2.00f) == doctest::Approx(2.00f));
    CHECK(ClampDpiScale(0.10f) == doctest::Approx(0.50f));
    CHECK(ClampDpiScale(8.00f) == doctest::Approx(4.00f));
    CHECK(ClampDpiScale(0.0f) == doctest::Approx(1.0f));
    CHECK(ClampDpiScale(-1.5f) == doctest::Approx(1.0f));
    CHECK(ClampDpiScale(std::numeric_limits<float>::quiet_NaN()) == doctest::Approx(1.0f));
    CHECK(ClampDpiScale(std::numeric_limits<float>::infinity()) == doctest::Approx(1.0f));
}

TEST_CASE("ViewportAndClipboardGuard computes safe aspect ratio without division by zero")
{
    CHECK(ComputeSafeAspectRatio(0, 0) == doctest::Approx(0.0f));
    CHECK(ComputeSafeAspectRatio(1920, 0) == doctest::Approx(0.0f));
    CHECK(ComputeSafeAspectRatio(1920, 1080) == doctest::Approx(1920.0f / 1080.0f));
}

TEST_CASE("ViewportAndClipboardGuard strips control chars and bounds huge clipboard pastes")
{
    const std::string dirty = "Abc\r\n\t\x01\x1F\x7F" "Def";
    CHECK(SanitizeClipboardText(dirty) == "AbcDef");

    const std::string huge(10000, 'X');
    const std::string truncated = SanitizeClipboardText(huge, 4096);
    CHECK(truncated.size() == 4096);
}

TEST_CASE("ViewportAndClipboardGuard preserves UTF-8 Vietnamese and truncates on codepoint boundary")
{
    // "Chiến" = C(1) h(1) i(1) ế(3: E1 BA BF) n(1) = 7 bytes
    const std::string vi = "Chiến Binh";
    CHECK(SanitizeClipboardText(vi, 64) == "Chiến Binh");

    // maxBytes=5 cannot fit the 3-byte 'ế' starting at offset 3, so it stops cleanly at "Chi".
    CHECK(SanitizeClipboardText(vi, 5) == "Chi");
    CHECK(SanitizeClipboardText(vi, 6) == "Chiế");
}
