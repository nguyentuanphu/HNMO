// <copyright file="StartupDiagnostics.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <filesystem>
#include <string>
#include <string_view>

namespace App
{
inline constexpr std::string_view kServerStartupDllMarker = "HNMO.Startup.dll";
inline constexpr std::string_view kServerAppSettingsMarker = "appsettings.json";

struct SameFolderCollisionResult
{
    bool detected = false;
    bool hasStartupDll = false;
    bool hasAppSettingsJson = false;
    std::string message;
};

struct GpuStartupFallbackResult
{
    bool shouldSuggestCompatOrWeb = false;
    std::string message;
    std::string logSummary;
};

/// Formats the localized EN/VI prompt when server files (`HNMO.Startup.dll` or `appsettings.json`) collide.
[[nodiscard]] std::string SameFolderCollisionText(std::string_view locale,
                                                  const SameFolderCollisionResult& collision);

/// Pure deterministic detector taking marker booleans cleanly without filesystem access.
[[nodiscard]] SameFolderCollisionResult DetectSameFolderCollisionFromMarkers(std::string_view locale,
                                                                               bool hasStartupDll,
                                                                               bool hasAppSettingsJson);

/// Checks `appDir` safely (fail-safe on filesystem errors) for server markers alongside the desktop client.
[[nodiscard]] SameFolderCollisionResult DetectSameFolderCollision(std::string_view locale,
                                                                    const std::filesystem::path& appDir);

/// Detects whether GPU initialization failed due to missing dedicated GPU, office/iGPU, or legacy GL/GPU driver.
[[nodiscard]] bool ShouldSuggestOfficeCompatOrWebOnGpuFailure(std::string_view renderBackend,
                                                              std::string_view sdlError,
                                                              std::string_view adapterHint = {});

/// Evaluates GPU init failure and builds a clean EN/VI message suggesting Office Compat Mode / Web Client (no raw crash).
[[nodiscard]] GpuStartupFallbackResult EvaluateGpuStartupFallback(std::string_view locale,
                                                                    std::string_view renderBackend,
                                                                    std::string_view sdlError,
                                                                    std::string_view adapterHint = {});

[[nodiscard]] std::string GpuStartupFallbackText(std::string_view locale,
                                                 std::string_view renderBackend,
                                                 std::string_view sdlError,
                                                 std::string_view adapterHint = {});
} // namespace App
