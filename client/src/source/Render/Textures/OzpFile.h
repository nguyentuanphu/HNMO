#pragma once

#include <cstddef>
#include <cstdint>
#include <span>
#include <vector>

// The OZP files the Season 9 interface uses (e.g. Data_S9/Interface/GFx/NaviMap/Navimap01.OZP):
// a 4-byte prefix (89 50 4E 47) followed by a standard PNG stream (89 50 4E 47 0D 0A 1A 0A ...).
namespace Render::Textures::Ozp
{
inline constexpr std::size_t PrefixSize = 4;
// 4-byte prefix + 8-byte PNG signature + 4-byte IHDR length + 4-byte "IHDR" + 8-byte width/height.
inline constexpr std::size_t HeaderSize = PrefixSize + 24;

enum class Status
{
    Valid,
    TooSmall,
    InvalidFormat,
};

struct Header
{
    Status status = Status::InvalidFormat;
    int width = 0;
    int height = 0;
};

/// Reads and validates the 4-byte prefix + PNG signature + IHDR dimensions (<= maxWidth x maxHeight).
Header ReadHeader(std::span<const std::uint8_t> file, int maxWidth, int maxHeight);

/// Returns the embedded PNG byte span after the 4-byte OZP prefix, or an empty span if invalid.
std::span<const std::uint8_t> ExtractPngPayload(std::span<const std::uint8_t> file);

/// Decodes an OZP buffer into tightly packed top-down RGBA8888 pixels.
bool DecodeRgba(std::span<const std::uint8_t> file, int maxWidth, int maxHeight,
                std::vector<std::uint8_t>& outRgba, int& outWidth, int& outHeight);
} // namespace Render::Textures::Ozp
