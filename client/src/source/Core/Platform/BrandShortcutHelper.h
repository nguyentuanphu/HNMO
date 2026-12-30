// <copyright file="BrandShortcutHelper.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstdint>
#include <optional>
#include <span>
#include <string>
#include <string_view>

namespace Core::Platform
{
/// Input specification for creating a branded Windows Desktop `.lnk` shortcut
/// without modifying the signed target executable (preserving 100% Authenticode validity).
struct BrandShortcutSpec
{
    std::string shortcutName;
    std::string targetExePath;
    std::string workingDirectory;
    std::string arguments;
    std::string brandIcoPath;
    int iconIndex = 0;
    std::string description;
};

/// Validated, normalized `.lnk` shortcut plan ready for ShellLink creation.
struct BrandShortcutPlan
{
    std::string lnkFilePath;
    std::string targetExePath;
    std::string workingDirectory;
    std::string arguments;
    std::string iconPath;
    int iconIndex = 0;
    std::string description;
    /// Always false: `.lnk` icon assignment never patches PE resources on signed `HNMO.exe`.
    bool modifiesTargetExecutable = false;
};

/// Validates that `icoBytes` begins with a valid Windows `.ico` ICONDIR header (`00 00 01 00`, count >= 1)
/// and contains enough bytes for all ICONDIRENTRY records.
[[nodiscard]] bool ValidateIcoHeader(std::span<const std::uint8_t> icoBytes) noexcept;

/// Sanitizes a shortcut display name into a safe `.lnk` filename (strips invalid path chars, appends `.lnk`).
[[nodiscard]] std::string SanitizeShortcutFileName(std::string_view rawName);

/// Builds a validated `.lnk` shortcut plan for `desktopDirectory`.
/// Returns `std::nullopt` if `targetExePath` or `desktopDirectory` is empty.
/// If `brandIcoPath` is empty or not a `.ico` path, falls back to `targetExePath` icon 0.
[[nodiscard]] std::optional<BrandShortcutPlan> BuildBrandShortcutPlan(
    const BrandShortcutSpec& spec,
    std::string_view desktopDirectory);

/// Creates or updates the Windows Desktop `.lnk` shortcut via `IShellLinkW` / `IPersistFile` without
/// touching `targetExePath` bytes (preserving Authenticode signature). Returns false on non-Windows.
[[nodiscard]] bool CreateOrUpdateDesktopShortcut(const BrandShortcutPlan& plan);
} // namespace Core::Platform
