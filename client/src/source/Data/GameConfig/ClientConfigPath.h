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

// Per-user config directory (returns empty when user environment variables are unset;
// never falls back to a shared temp directory):
// - Windows: %APPDATA%\HNMO (fallback %LOCALAPPDATA%\HNMO)
// - macOS:   $HOME/Library/Application Support/HNMO
// - Linux:   $XDG_CONFIG_HOME/HNMO -> $HOME/.config/HNMO
[[nodiscard]] std::filesystem::path GetUserConfigDirectory();

// Canonical per-user client config file path (<userConfigDir>/client.ini).
[[nodiscard]] std::filesystem::path GetUserConfigFilePath(
    const std::filesystem::path& userConfigDir = GetUserConfigDirectory());

// Resolves the active client config path and safely migrates any legacy <clientDir>/config.ini
// (or distinct <exeDir>/config.ini) into <userConfigDir>/client.ini on first start.
//
// Semantics:
// - When `overridePath` is non-empty (MU_CONFIG_PATH), returns it unchanged and skips migration.
// - Never falls back to shared temp storage when user config directory env vars are unset.
// - On POSIX, creates `userConfigDir` with owner-only (0700) permissions and rejects symlinks or foreign owners.
// - Never overwrites an existing client.ini (including on concurrent creation).
// - Decodes UTF-16LE/UTF-16BE BOM legacy inputs to UTF-8 (without BOM) before sanitizing [LOGIN].
// - Uses binary read -> unique exclusive temp file (O_CREAT|O_EXCL / CREATE_NEW, mode 0600 on POSIX) ->
//   read-back verify -> non-overwriting atomic move -> destination verify (removing/quarantining corrupt
//   targets so future launches retry cleanly) -> delete legacy config.ini (delete failures are non-fatal warnings).
// - If creating `userConfigDir` fails or sanitization fails, falls back cleanly to the legacy path without deleting it.
[[nodiscard]] ClientConfigResolution ResolveAndMigrateClientConfigPath(
    const std::filesystem::path& workingDir,
    const std::filesystem::path& exeDir,
    const char* overridePath,
    const std::filesystem::path& userConfigDirOverride = {});
} // namespace Data::Config
