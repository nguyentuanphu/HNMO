#include <doctest/doctest.h>

#include "Core/Utilities/NumericWidthGuard.h"

#include <limits>

using Core::Utilities::ClampToNonNegativeInt32;
using Core::Utilities::ComputeSafeFillRatio;
using Core::Utilities::FormatPairUnsigned32;
using Core::Utilities::FormatUnsigned32;
using Core::Utilities::ToUnsignedStat32;

TEST_CASE("NumericWidthGuard preserves 0, 65535, 65536, 70000, and 2000000000 without 16-bit wrap")
{
    CHECK(ToUnsignedStat32(0) == 0u);
    CHECK(ToUnsignedStat32(65535) == 65535u);
    CHECK(ToUnsignedStat32(65536) == 65536u);
    CHECK(ToUnsignedStat32(70000) == 70000u);
    CHECK(ToUnsignedStat32(2000000000LL) == 2000000000u);

    CHECK(FormatUnsigned32(0u) == "0");
    CHECK(FormatUnsigned32(65535u) == "65535");
    CHECK(FormatUnsigned32(65536u) == "65536");
    CHECK(FormatUnsigned32(70000u) == "70000");
    CHECK(FormatUnsigned32(2000000000u) == "2000000000");
    CHECK(FormatPairUnsigned32(70000u, 2000000000u) == "70000 / 2000000000");
}

TEST_CASE("NumericWidthGuard prevents negative wrap on signed casts and huge values")
{
    CHECK(ToUnsignedStat32(-1) == 0u);
    CHECK(ToUnsignedStat32(-50000) == 0u);
    CHECK(ClampToNonNegativeInt32(-42) == 0);
    CHECK(ClampToNonNegativeInt32(2000000000LL) == 2000000000);
    CHECK(ClampToNonNegativeInt32(999999999999LL) == (std::numeric_limits<int>::max)());
}

TEST_CASE("NumericWidthGuard computes safe fill ratios for large HP/MP/SD/AG values")
{
    CHECK(ComputeSafeFillRatio(0u, 0u) == doctest::Approx(0.0f));
    CHECK(ComputeSafeFillRatio(1000000000u, 2000000000u) == doctest::Approx(0.5f));
    CHECK(ComputeSafeFillRatio(2000000000u, 2000000000u) == doctest::Approx(1.0f));
    CHECK(ComputeSafeFillRatio(2100000000u, 2000000000u) == doctest::Approx(1.0f));
}
