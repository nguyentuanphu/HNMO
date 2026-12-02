#pragma once

#include <cstdint>
#include <span>
#include <string>
#include <vector>

namespace GameLogic::SeasonNine
{
struct DecodedDdsImage
{
    bool ok = false;
    std::uint32_t width = 0;
    std::uint32_t height = 0;
    std::vector<std::uint8_t> rgba; // Straight RGBA8888, top-down (width * height * 4 bytes)
    std::string errorCode;
};

// Strict DDS limits to bound memory and prevent malformed pack assets from OOMing.
inline constexpr std::uint32_t kMaxDdsDimension = 4096;
inline constexpr std::uint64_t kMaxDdsPixels = 16ull * 1024ull * 1024ull;

// Decodes a DDS buffer (DXT1, DXT3, DXT5, or uncompressed 16/24/32-bit bitmask) to straight RGBA8888.
DecodedDdsImage DecodeDdsToRgba(std::span<const std::uint8_t> ddsBytes);

// Crops a top-down RGBA8888 image to [0..gfxWidth, 0..gfxHeight] for POT-padded GFx textures.
// When gfxWidth/gfxHeight == 0 or >= width/height, returns the clamped bounds.
DecodedDdsImage CropRgbaImage(const DecodedDdsImage& src, std::uint32_t gfxWidth, std::uint32_t gfxHeight);

// Encodes straight RGBA8888 pixels as PNG bytes in memory.
bool EncodeRgbaToPng(std::uint32_t width, std::uint32_t height, std::span<const std::uint8_t> rgba,
                     std::vector<std::uint8_t>& outPng);
} // namespace GameLogic::SeasonNine
