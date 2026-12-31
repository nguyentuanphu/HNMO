#include "Core/Utilities/NumericWidthGuard.h"

#include <algorithm>
#include <limits>

namespace Core::Utilities
{
int ClampToNonNegativeInt32(std::int64_t value) noexcept
{
    if (value <= 0)
    {
        return 0;
    }
    constexpr auto maxI32 = static_cast<std::int64_t>((std::numeric_limits<int>::max)());
    return static_cast<int>(std::min(value, maxI32));
}

std::uint32_t ToUnsignedStat32(std::int64_t value) noexcept
{
    if (value <= 0)
    {
        return 0u;
    }
    constexpr auto maxU32 = static_cast<std::int64_t>((std::numeric_limits<std::uint32_t>::max)());
    return static_cast<std::uint32_t>(std::min(value, maxU32));
}

std::string FormatUnsigned32(std::uint32_t value)
{
    return std::to_string(value);
}

std::string FormatPairUnsigned32(std::uint32_t current, std::uint32_t maximum)
{
    return std::to_string(current) + " / " + std::to_string(maximum);
}

float ComputeSafeFillRatio(std::uint32_t current, std::uint32_t maximum) noexcept
{
    if (maximum == 0u)
    {
        return 0.0f;
    }
    if (current >= maximum)
    {
        return 1.0f;
    }
    return static_cast<float>(static_cast<double>(current) / static_cast<double>(maximum));
}
} // namespace Core::Utilities
