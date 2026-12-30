#pragma once

#include <cstdint>
#include <string>

namespace Core::Utilities
{
[[nodiscard]] int ClampToNonNegativeInt32(std::int64_t value) noexcept;

[[nodiscard]] std::uint32_t ToUnsignedStat32(std::int64_t value) noexcept;

[[nodiscard]] std::string FormatUnsigned32(std::uint32_t value);

[[nodiscard]] std::string FormatPairUnsigned32(std::uint32_t current, std::uint32_t maximum);

[[nodiscard]] float ComputeSafeFillRatio(std::uint32_t current, std::uint32_t maximum) noexcept;
} // namespace Core::Utilities
