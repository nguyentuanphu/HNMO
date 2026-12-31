// <copyright file="Utf8GlyphMetrics.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Core/Text/Utf8GlyphMetrics.h"

#include <cstdint>

namespace Core::Text
{
namespace
{
std::size_t Utf8SequenceLength(std::string_view text, std::size_t index) noexcept
{
    if (index >= text.size())
    {
        return 0u;
    }

    const auto lead = static_cast<std::uint8_t>(text[index]);
    std::size_t expected = 1u;
    if ((lead & 0x80u) == 0x00u)
    {
        expected = 1u;
    }
    else if ((lead & 0xE0u) == 0xC0u)
    {
        expected = 2u;
    }
    else if ((lead & 0xF0u) == 0xE0u)
    {
        expected = 3u;
    }
    else if ((lead & 0xF8u) == 0xF0u)
    {
        expected = 4u;
    }
    else
    {
        return 1u; // stray continuation or invalid lead byte
    }

    if (index + expected > text.size())
    {
        return text.size() - index; // truncated tail
    }

    for (std::size_t k = 1u; k < expected; ++k)
    {
        const auto cont = static_cast<std::uint8_t>(text[index + k]);
        if ((cont & 0xC0u) != 0x80u)
        {
            return 1u;
        }
    }
    return expected;
}
} // namespace

std::size_t CountUtf8CodePoints(std::string_view utf8) noexcept
{
    std::size_t count = 0u;
    std::size_t i = 0u;
    while (i < utf8.size())
    {
        const std::size_t step = Utf8SequenceLength(utf8, i);
        i += (step > 0u) ? step : 1u;
        ++count;
    }
    return count;
}

std::string TruncateUtf8ToCodePoints(std::string_view utf8, std::size_t maxCodePoints)
{
    if (maxCodePoints == 0u || utf8.empty())
    {
        return {};
    }

    std::size_t count = 0u;
    std::size_t byteEnd = 0u;
    while (byteEnd < utf8.size() && count < maxCodePoints)
    {
        const std::size_t step = Utf8SequenceLength(utf8, byteEnd);
        if (step == 0u || byteEnd + step > utf8.size())
        {
            break;
        }
        byteEnd += step;
        ++count;
    }
    return std::string(utf8.substr(0, byteEnd));
}

bool FitsWithinWidth(
    std::string_view utf8,
    int maxWidthPx,
    const MeasureUtf8WidthFn& measurePx)
{
    if (maxWidthPx < 0 || !measurePx)
    {
        return false;
    }
    return measurePx(utf8) <= maxWidthPx;
}

std::string EllipsizeUtf8ToWidth(
    std::string_view utf8,
    int maxWidthPx,
    const MeasureUtf8WidthFn& measurePx)
{
    if (maxWidthPx <= 0 || utf8.empty() || !measurePx)
    {
        return {};
    }
    if (measurePx(utf8) <= maxWidthPx)
    {
        return std::string(utf8);
    }

    constexpr std::string_view kEllipsis = "...";
    if (measurePx(kEllipsis) > maxWidthPx)
    {
        return {};
    }

    std::size_t bestByteEnd = 0u;
    std::size_t cursor = 0u;
    while (cursor < utf8.size())
    {
        const std::size_t step = Utf8SequenceLength(utf8, cursor);
        if (step == 0u || cursor + step > utf8.size())
        {
            break;
        }
        const std::size_t next = cursor + step;
        std::string candidate(utf8.substr(0, next));
        candidate.append(kEllipsis);
        if (measurePx(candidate) > maxWidthPx)
        {
            break;
        }
        bestByteEnd = next;
        cursor = next;
    }

    std::string result(utf8.substr(0, bestByteEnd));
    result.append(kEllipsis);
    return result;
}
} // namespace Core::Text
