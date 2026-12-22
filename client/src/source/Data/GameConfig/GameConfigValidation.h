#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <string_view>

// The look preset ([Render] Look).
enum class LookPreset : std::uint8_t
{
    Classic,
    Enhanced,
};

namespace GameConfigValidation
{
int ValidateServerPort(int value, int defaultPort);
std::wstring ValidateServerIP(const std::wstring& value, const std::wstring& defaultIP);
// config.ini WebPort as written: 0 when empty, the number when it is a whole number 0..65535 (blanks around it
// ignored), and -1 otherwise, so a typo is refused rather than read as another port.
int ParseWebPort(const std::wstring& value);
// At least 1 (no anisotropy). The upper bound is what the GPU supports and is
// applied by the renderer, which logs when it clamps.
int ValidateAnisotropy(int value);
// 0 (off), 2, 4 or 8: other values round down to the nearest of those, 1 and
// below are off, above 8 is 8. What the GPU supports is applied by the
// renderer, which logs the count it uses.
int ValidateAntialiasing(int value);
// "Classic" or "Enhanced" in any case, surrounding blanks ignored; nothing otherwise.
std::optional<LookPreset> ParseLook(std::wstring_view text);
// The text ParseLook reads back as `preset`.
const wchar_t* FormatLook(LookPreset preset);
// A [Render] Look value, or the default when it is missing or invalid.
LookPreset ValidateLook(std::wstring_view text);

// Trims whitespace, lowercases, and expands the "d3d12" alias to "direct3d12". Does NOT reject
// unrecognized values -- an unknown string is passed through as-is and left for
// SDL_CreateGPUDevice's own fail-and-fallback path to handle safely.
std::wstring ValidateRenderBackend(const std::wstring& value, const std::wstring& defaultValue);

// Normalizes a saved [UI] Locale code to the supported desktop player locales ("en", "vi").
// Legacy or unknown codes (e.g. "de", "zh-CN", "") fall back safely to "en".
std::wstring NormalizeDesktopUiLocale(std::wstring_view locale);
std::string NormalizeDesktopUiLocaleUtf8(std::string_view locale);

// config.ini beside the executable, or `overridePath` when it is set and not empty (developer
// builds pass MU_CONFIG_PATH here, so a scripted client can run with settings of its own).
std::filesystem::path ResolveConfigPath(const std::filesystem::path& executableDirectory, const char* overridePath);

// Per-user config.ini path matching MuLogger's OS conventions:
// Windows: %LOCALAPPDATA%\HNMO\config.ini
// macOS:   ~/Library/Application Support/HNMO/config.ini
// Linux:   $XDG_CONFIG_HOME/HNMO/config.ini (or ~/.config/HNMO/config.ini)
// Returns empty when no suitable user directory environment variable is set.
std::filesystem::path ResolveUserConfigPath();

// Resolves the player config.ini path with precedence:
// 1. `hnmoOverridePath` (HNMO_CONFIG_PATH), when absolute, control-char-free, and ending in `.ini`
// 2. `muOverridePath` (MU_CONFIG_PATH), when absolute, control-char-free, and ending in `.ini`
// 3. `userConfigPath`, when non-empty
// 4. `executableDirectory / "config.ini"` fallback
std::filesystem::path ResolvePlayerConfigPath(const std::filesystem::path& executableDirectory,
                                              const std::filesystem::path& hnmoOverridePath,
                                              const std::filesystem::path& muOverridePath,
                                              const std::filesystem::path& userConfigPath);
std::filesystem::path ResolvePlayerConfigPath(const std::filesystem::path& executableDirectory,
                                              const char* hnmoOverridePath, const char* muOverridePath,
                                              const std::filesystem::path& userConfigPath);

// Copies legacy `<dir>/config.ini` to `userPath` once when `userPath` does not yet exist.
// Refuses symlinks/reparse points and files larger than 256 KiB, writes to a unique sibling
// temp file, and publishes atomically without overwriting an existing file or link.
// Returns true if the legacy file was copied.
bool MigrateLegacyConfigIfNeeded(const std::filesystem::path& legacyPath, const std::filesystem::path& userPath);

// Migrates (see above) and returns the file to use for this run: `userPath`, or `legacyPath` when the player's settings
// are still only there because the copy failed (the file was busy, or the user folder can't be written). Starting with
// defaults instead would save them to `userPath` and hide the player's settings for good.
std::filesystem::path PreparePlayerConfig(const std::filesystem::path& legacyPath, const std::filesystem::path& userPath);
}
