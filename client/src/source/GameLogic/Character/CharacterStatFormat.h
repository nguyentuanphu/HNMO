#pragma once

#include <cstdint>
#include <string>
#include <string_view>

namespace GameLogic::Character
{
[[nodiscard]] std::uint32_t ComputeTotalStat(std::uint32_t baseStat, std::uint32_t bonusStat) noexcept;

[[nodiscard]] std::string FormatStatDisplay(std::uint32_t totalStat);

// Formats an integer with ',' thousands separators (e.g. 65000 -> "65,000").
[[nodiscard]] std::string FormatGroupedNumber(std::uint64_t value);

// Inserts ',' thousands separators into 4+ digit integer tokens inside a formatted line.
[[nodiscard]] std::string FormatNumbersWithCommas(std::string_view text);
} // namespace GameLogic::Character
