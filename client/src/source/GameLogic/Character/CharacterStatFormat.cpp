#include "GameLogic/Character/CharacterStatFormat.h"

#include <limits>

namespace GameLogic::Character
{
std::uint32_t ComputeTotalStat(std::uint32_t baseStat, std::uint32_t bonusStat) noexcept
{
    constexpr auto maxVal = (std::numeric_limits<std::uint32_t>::max)();
    if (bonusStat > maxVal - baseStat)
    {
        return maxVal;
    }
    return baseStat + bonusStat;
}

std::string FormatStatDisplay(std::uint32_t totalStat)
{
    return std::to_string(totalStat);
}
} // namespace GameLogic::Character
