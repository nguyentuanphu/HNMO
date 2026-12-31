// <copyright file="Utf8BufferGuard.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Core/Text/Utf8BufferGuard.h"

#include <algorithm>
#include <cstdint>
#include <cstring>

namespace Core::Text
{
namespace
{
std::size_t SafeUtf8PrefixBytes(std::string_view src, std::size_t maxBytes) noexcept
{
    if (maxBytes == 0u || src.empty())
    {
        return 0u;
    }

    const std::size_t limit = (std::min)(src.size(), maxBytes);
    std::size_t pos = 0u;
    while (pos < limit)
    {
        const auto lead = static_cast<std::uint8_t>(src[pos]);
        std::size_t seqLen = 1u;
        if ((lead & 0x80u) == 0x00u)
        {
            seqLen = 1u;
        }
        else if ((lead & 0xE0u) == 0xC0u)
        {
            seqLen = 2u;
        }
        else if ((lead & 0xF0u) == 0xE0u)
        {
            seqLen = 3u;
        }
        else if ((lead & 0xF8u) == 0xF0u)
        {
            seqLen = 4u;
        }
        else
        {
            break; // invalid lead or stray continuation byte
        }

        if (pos + seqLen > limit)
        {
            break; // would split multi-byte sequence or exceed maxBytes
        }

        bool validCont = true;
        for (std::size_t k = 1u; k < seqLen; ++k)
        {
            if ((static_cast<std::uint8_t>(src[pos + k]) & 0xC0u) != 0x80u)
            {
                validCont = false;
                break;
            }
        }
        if (!validCont)
        {
            break;
        }

        pos += seqLen;
    }
    return pos;
}
} // namespace

std::size_t CopyUtf8Bounded(char* dst, std::size_t dstSize, std::string_view src) noexcept
{
    if (dst == nullptr || dstSize == 0u)
    {
        return 0u;
    }
    if (dstSize == 1u)
    {
        dst[0] = '\0';
        return 0u;
    }

    const std::size_t bytesToCopy = SafeUtf8PrefixBytes(src, dstSize - 1u);
    if (bytesToCopy > 0u)
    {
        std::memcpy(dst, src.data(), bytesToCopy);
    }
    dst[bytesToCopy] = '\0';
    return bytesToCopy;
}

std::string TruncateUtf8ToMaxBytes(std::string_view src, std::size_t maxBytes)
{
    return std::string(src.substr(0u, SafeUtf8PrefixBytes(src, maxBytes)));
}

std::string SanitizeChatOrNameUtf8(std::string_view src, std::size_t maxBytes)
{
    std::string cleaned;
    cleaned.reserve((std::min)(src.size(), maxBytes));
    for (const char ch : src)
    {
        const auto byte = static_cast<std::uint8_t>(ch);
        if (byte < 0x20u || byte == 0x7Fu)
        {
            continue;
        }
        cleaned.push_back(ch);
    }
    return TruncateUtf8ToMaxBytes(cleaned, maxBytes);
}
} // namespace Core::Text
