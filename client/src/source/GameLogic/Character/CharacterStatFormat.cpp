#include "GameLogic/Character/CharacterStatFormat.h"

#include <cctype>
#include <cstddef>
#include <limits>
#include <string_view>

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

std::string FormatGroupedNumber(std::uint64_t value)
{
    const std::string raw = std::to_string(value);
    if (raw.size() <= 3)
        return raw;
    std::string out;
    out.reserve(raw.size() + (raw.size() - 1) / 3);
    const size_t firstGroup = raw.size() % 3 == 0 ? 3 : raw.size() % 3;
    out.append(raw, 0, firstGroup);
    for (size_t i = firstGroup; i < raw.size(); i += 3)
    {
        out.push_back(',');
        out.append(raw, i, 3);
    }
    return out;
}

std::string FormatNumbersWithCommas(std::string_view text)
{
    std::string out;
    out.reserve(text.size() + 8);
    size_t i = 0;
    while (i < text.size())
    {
        if (std::isdigit(static_cast<unsigned char>(text[i])))
        {
            const size_t start = i;
            while (i < text.size() && std::isdigit(static_cast<unsigned char>(text[i])))
                ++i;
            const std::string_view digits = text.substr(start, i - start);
            // Leave short values and decimals alone; insert commas only on 4+ digit whole numbers.
            const bool isDecimal = (start > 0 && text[start - 1] == '.') || (i < text.size() && text[i] == '.');
            if (!isDecimal && digits.size() >= 4)
            {
                const size_t firstGroup = digits.size() % 3 == 0 ? 3 : digits.size() % 3;
                out.append(digits.substr(0, firstGroup));
                for (size_t j = firstGroup; j < digits.size(); j += 3)
                {
                    out.push_back(',');
                    out.append(digits.substr(j, 3));
                }
            }
            else
            {
                out.append(digits);
            }
        }
        else
        {
            out.push_back(text[i++]);
        }
    }
    return out;
}
} // namespace GameLogic::Character
