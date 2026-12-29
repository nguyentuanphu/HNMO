#pragma once

#include <cstddef>
#include <string>
#include <string_view>

namespace Core::Utilities
{
struct SafeWindowDimensions
{
    bool valid = false;
    int width = 0;
    int height = 0;
};

[[nodiscard]] SafeWindowDimensions SanitizeWindowDimensions(int width, int height, int maxWidth = 16384,
                                                            int maxHeight = 16384) noexcept;

[[nodiscard]] float ClampDpiScale(float rawScale, float minScale = 0.5f, float maxScale = 4.0f) noexcept;

[[nodiscard]] float ComputeSafeAspectRatio(int width, int height) noexcept;

[[nodiscard]] std::string SanitizeClipboardText(std::string_view raw, std::size_t maxBytes = 4096);
} // namespace Core::Utilities
