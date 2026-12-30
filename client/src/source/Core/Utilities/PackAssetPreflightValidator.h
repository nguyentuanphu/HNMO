#pragma once

#include <filesystem>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace Core::Utilities
{
struct PackPreflightReport
{
    bool ok = false;
    std::vector<std::string> missingFiles;
    std::vector<std::string> emptyFiles;
    std::string recoveryHint;
};

[[nodiscard]] std::span<const std::string_view> DefaultRequiredPackFiles() noexcept;

[[nodiscard]] PackPreflightReport ValidatePackAssets(const std::filesystem::path& clientRoot,
                                                       std::span<const std::string_view> requiredFiles,
                                                       bool vietnamese = false);

[[nodiscard]] PackPreflightReport ValidateDefaultPackAssets(const std::filesystem::path& clientRoot,
                                                              bool vietnamese = false);
} // namespace Core::Utilities
