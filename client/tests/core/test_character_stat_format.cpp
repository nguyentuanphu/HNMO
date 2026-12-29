#include <doctest/doctest.h>

#include "GameLogic/Character/CharacterStatFormat.h"

#include <limits>

using GameLogic::Character::ComputeTotalStat;
using GameLogic::Character::FormatStatDisplay;

TEST_CASE("CharacterStatFormat preserves values above 65535 without 16-bit wrap")
{
    CHECK(FormatStatDisplay(65535u) == "65535");
    CHECK(FormatStatDisplay(65536u) == "65536");
    CHECK(FormatStatDisplay(70000u) == "70000");
    CHECK(FormatStatDisplay(150000u) == "150000");
}

TEST_CASE("CharacterStatFormat adds base and bonus stats as 32-bit unsigned and saturates on overflow")
{
    CHECK(ComputeTotalStat(70000u, 250u) == 70250u);
    CHECK(FormatStatDisplay(ComputeTotalStat(65000u, 5000u)) == "70000");
    CHECK(FormatStatDisplay(ComputeTotalStat(140000u, 10000u)) == "150000");

    constexpr auto maxU32 = (std::numeric_limits<std::uint32_t>::max)();
    CHECK(ComputeTotalStat(maxU32, 100u) == maxU32);
}
