#pragma once

#include <cstdint>
#include <string>

namespace GameLogic::Character
{
[[nodiscard]] std::uint32_t ComputeTotalStat(std::uint32_t baseStat, std::uint32_t bonusStat) noexcept;

[[nodiscard]] std::string FormatStatDisplay(std::uint32_t totalStat);
} // namespace GameLogic::Character
