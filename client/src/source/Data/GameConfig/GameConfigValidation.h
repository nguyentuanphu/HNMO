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
int ValidateWindowWidth(int value, int defaultWidth);
int ValidateWindowHeight(int value, int defaultHeight);
int ValidateAudioVolume(int value, int defaultVolume);
// -1 (or <= 0) means uncapped; positive values are clamped to [15, 500].
int ValidateFpsCap(int value);
// Safe integer parser for config.ini values: returns `defaultValue` on empty/malformed/overflow text,
// otherwise clamps into [minValue, maxValue].
int ParseBoundedInt(std::wstring_view text, int defaultValue, int minValue, int maxValue);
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

// Whether `text` is an id as CreateDeviceId makes it: 8-4-4-4-12 hexadecimal digits, not all zero.
bool IsDeviceId(std::wstring_view text);
// A new random id (UUID version 4, lower case).
std::wstring CreateDeviceId();

// config.ini beside the executable, or `overridePath` when it is set and not empty (developer
// builds pass MU_CONFIG_PATH here, so a scripted client can run with settings of its own).
std::filesystem::path ResolveConfigPath(const std::filesystem::path& executableDirectory, const char* overridePath);
}
