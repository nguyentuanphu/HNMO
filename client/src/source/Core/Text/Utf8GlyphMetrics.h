// <copyright file="Utf8GlyphMetrics.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstddef>
#include <functional>
#include <string>
#include <string_view>

namespace Core::Text
{
using MeasureUtf8WidthFn = std::function<int(std::string_view)>;

/// Counts valid UTF-8 code points in `utf8` (treats malformed/truncated bytes as 1-byte steps safely).
[[nodiscard]] std::size_t CountUtf8CodePoints(std::string_view utf8) noexcept;

/// Truncates `utf8` to at most `maxCodePoints` without ever splitting a multi-byte UTF-8 sequence.
[[nodiscard]] std::string TruncateUtf8ToCodePoints(std::string_view utf8, std::size_t maxCodePoints);

/// Truncates `utf8` with `"..."` at a valid UTF-8 code point boundary so `measurePx(result) <= maxWidthPx`.
[[nodiscard]] std::string EllipsizeUtf8ToWidth(
    std::string_view utf8,
    int maxWidthPx,
    const MeasureUtf8WidthFn& measurePx);

/// Returns true if `utf8` fits within `maxWidthPx` according to `measurePx`.
[[nodiscard]] bool FitsWithinWidth(
    std::string_view utf8,
    int maxWidthPx,
    const MeasureUtf8WidthFn& measurePx);
} // namespace Core::Text
