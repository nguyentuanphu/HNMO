#pragma once

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <span>
#include <string>
#include <string_view>

namespace Core::Utilities
{
struct HostBrandConfigResult
{
    std::string windowTitle;
    bool useCustomIcon = false;
    std::filesystem::path resolvedIconPath;
};

[[nodiscard]] std::string SanitizeHostWindowTitle(std::string_view rawTitle,
                                                  std::string_view defaultTitle = "HenryN Mu Online",
                                                  std::size_t maxBytes = 80);

[[nodiscard]] bool IsAllowedIconExtension(const std::filesystem::path& path) noexcept;

[[nodiscard]] bool HasValidIconMagic(const std::filesystem::path& path,
                                     std::span<const std::uint8_t> bytes) noexcept;

[[nodiscard]] bool IsSafeContainedIconPath(const std::filesystem::path& brandRoot,
                                           std::string_view relativeIconPath,
                                           std::filesystem::path& outResolvedPath);

[[nodiscard]] HostBrandConfigResult ValidateHostBrandConfig(const std::filesystem::path& brandRoot,
                                                            std::string_view rawTitle,
                                                            std::string_view relativeIconPath,
                                                            std::size_t maxIconBytes = 2u * 1024u * 1024u);
} // namespace Core::Utilities
