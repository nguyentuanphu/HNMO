#pragma once

#include <cstddef>
#include <string>
#include <string_view>

namespace Core::Utilities
{
[[nodiscard]] bool HasPathTraversal(std::string_view path) noexcept;

[[nodiscard]] bool IsWindowsReservedDeviceName(std::string_view filename) noexcept;

[[nodiscard]] std::string SanitizeSafeFilename(std::string_view raw, std::string_view fallback = "unnamed",
                                               std::size_t maxBytes = 128);
} // namespace Core::Utilities
