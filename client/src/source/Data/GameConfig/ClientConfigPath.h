#pragma once

#include <filesystem>
#include <string>

namespace Data::Config
{
struct ClientConfigResolution
{
    std::filesystem::path path;
    bool migrated = false;
    bool usedLegacyFallback = false;
    std::string warning;
};

// Per-user config directory:
// - Windows: %APPDATA%\HNMO (fallback %LOCALAPPDATA%\HNMO, then temp\HNMO)
// - macOS:   $HOME/Library/Application Support/HNMO (fallback temp/HNMO)
// - Linux:   $XDG_CONFIG_HOME/HNMO -> $HOME/.config/HNMO (fallback temp/HNMO)
[[nodiscard]] std::filesystem::path GetUserConfigDirectory();

// Canonical per-user client config file path (<userConfigDir>/client.ini).
[[nodiscard]] std::filesystem::path GetUserConfigFilePath(
    const std::filesystem::path& userConfigDir = GetUserConfigDirectory());

// Resolves the active client config path and safely migrates any legacy <clientDir>/config.ini
// (or distinct <exeDir>/config.ini) into <userConfigDir>/client.ini on first start.
//
// Semantics:
// - When `overridePath` is non-empty (MU_CONFIG_PATH), returns it unchanged and skips migration.
// - Never overwrites an existing client.ini (including on concurrent creation).
// - Uses binary read -> sibling client.ini.tmp-<pid> -> read-back verify -> non-overwriting atomic
//   move -> destination verify -> delete legacy config.ini (delete failures are non-fatal warnings).
// - If creating `userConfigDir` fails, falls back cleanly to the legacy path without deleting it.
[[nodiscard]] ClientConfigResolution ResolveAndMigrateClientConfigPath(
    const std::filesystem::path& workingDir,
    const std::filesystem::path& exeDir,
    const char* overridePath,
    const std::filesystem::path& userConfigDirOverride = {});
} // namespace Data::Config
