#include "Core/Utilities/ViewportAndClipboardGuard.h"

#include <algorithm>
#include <cmath>
#include <cstdint>

namespace Core::Utilities
{
SafeWindowDimensions SanitizeWindowDimensions(int width, int height, int maxWidth, int maxHeight) noexcept
{
    if (width <= 0 || height <= 0 || maxWidth <= 0 || maxHeight <= 0)
    {
        return {false, 0, 0};
    }

    return {
        true,
        std::clamp(width, 1, maxWidth),
        std::clamp(height, 1, maxHeight),
    };
}

float ClampDpiScale(float rawScale, float minScale, float maxScale) noexcept
{
    if (!std::isfinite(rawScale) || rawScale <= 0.0f)
    {
        return 1.0f;
    }

    if (minScale > maxScale)
    {
        return 1.0f;
    }

    return std::clamp(rawScale, minScale, maxScale);
}

float ComputeSafeAspectRatio(int width, int height) noexcept
{
    if (width <= 0 || height <= 0)
    {
        return 0.0f;
    }

    return static_cast<float>(width) / static_cast<float>(height);
}

std::string SanitizeClipboardText(std::string_view raw, std::size_t maxBytes)
{
    std::string out;
    if (raw.empty() || maxBytes == 0)
    {
        return out;
    }

    out.reserve(std::min(raw.size(), maxBytes));
    std::size_t i = 0;
    while (i < raw.size() && out.size() < maxBytes)
    {
        const auto byte = static_cast<std::uint8_t>(raw[i]);
        if (byte < 0x20 || byte == 0x7F)
        {
            ++i;
            continue;
        }

        std::size_t seqLen = 1;
        if ((byte & 0x80u) == 0x00u)
        {
            seqLen = 1;
        }
        else if ((byte & 0xE0u) == 0xC0u)
        {
            seqLen = 2;
        }
        else if ((byte & 0xF0u) == 0xE0u)
        {
            seqLen = 3;
        }
        else if ((byte & 0xF8u) == 0xF0u)
        {
            seqLen = 4;
        }
        else
        {
            // Skip stray UTF-8 continuation or invalid lead byte.
            ++i;
            continue;
        }

        if (i + seqLen > raw.size())
        {
            break;
        }

        bool validContinuation = true;
        for (std::size_t k = 1; k < seqLen; ++k)
        {
            if ((static_cast<std::uint8_t>(raw[i + k]) & 0xC0u) != 0x80u)
            {
                validContinuation = false;
                break;
            }
        }
        if (!validContinuation)
        {
            ++i;
            continue;
        }

        if (out.size() + seqLen > maxBytes)
        {
            break;
        }

        out.append(raw.substr(i, seqLen));
        i += seqLen;
    }

    return out;
}
} // namespace Core::Utilities
