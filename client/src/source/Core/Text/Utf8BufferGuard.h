// <copyright file="Utf8BufferGuard.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstddef>
#include <string>
#include <string_view>

namespace Core::Text
{
/// Copies `src` into `dst` (capacity `dstSize` bytes including NUL) without ever overflowing
/// or slicing a 2-, 3-, or 4-byte UTF-8 sequence in half. Always NUL-terminates when `dstSize > 0`.
/// Returns the number of bytes written excluding the trailing NUL.
std::size_t CopyUtf8Bounded(char* dst, std::size_t dstSize, std::string_view src) noexcept;

/// Returns a prefix of `src` whose byte length is `<= maxBytes` and which never splits a
/// multi-byte UTF-8 code point (e.g., Vietnamese diacritics or 4-byte emoji).
[[nodiscard]] std::string TruncateUtf8ToMaxBytes(std::string_view src, std::size_t maxBytes);

/// Strips control bytes (`< 0x20` and `0x7F`) from chat/name strings and truncates safely
/// at a UTF-8 code point boundary within `maxBytes`.
[[nodiscard]] std::string SanitizeChatOrNameUtf8(std::string_view src, std::size_t maxBytes);
} // namespace Core::Text
