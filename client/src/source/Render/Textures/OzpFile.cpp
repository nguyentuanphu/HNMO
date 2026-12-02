#include "stdafx.h"
#include "Render/Textures/OzpFile.h"

#include <SDL3/SDL.h>
#include <SDL3_image/SDL_image.h>

#include <array>
#include <cstring>

namespace Render::Textures::Ozp
{
namespace
{
constexpr std::array<std::uint8_t, 8> kPngSignature = {0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A};
constexpr std::array<std::uint8_t, 4> kIhdrType = {'I', 'H', 'D', 'R'};

int ReadBigEndianInt32(const std::uint8_t* p)
{
    const std::uint32_t u = (static_cast<std::uint32_t>(p[0]) << 24)
                          | (static_cast<std::uint32_t>(p[1]) << 16)
                          | (static_cast<std::uint32_t>(p[2]) << 8)
                          | static_cast<std::uint32_t>(p[3]);
    return static_cast<int>(u);
}
} // namespace

Header ReadHeader(std::span<const std::uint8_t> file, int maxWidth, int maxHeight)
{
    Header h;
    if (file.size() < HeaderSize)
    {
        h.status = Status::TooSmall;
        return h;
    }

    const std::uint8_t* png = file.data() + PrefixSize;
    if (std::memcmp(png, kPngSignature.data(), kPngSignature.size()) != 0)
    {
        return h;
    }
    if (std::memcmp(png + 12, kIhdrType.data(), kIhdrType.size()) != 0)
    {
        return h;
    }

    h.width = ReadBigEndianInt32(png + 16);
    h.height = ReadBigEndianInt32(png + 20);
    if (h.width <= 0 || h.height <= 0 || h.width > maxWidth || h.height > maxHeight)
    {
        return h;
    }

    h.status = Status::Valid;
    return h;
}

std::span<const std::uint8_t> ExtractPngPayload(std::span<const std::uint8_t> file)
{
    if (file.size() < PrefixSize + kPngSignature.size())
    {
        return {};
    }
    const std::span<const std::uint8_t> png = file.subspan(PrefixSize);
    if (std::memcmp(png.data(), kPngSignature.data(), kPngSignature.size()) != 0)
    {
        return {};
    }
    return png;
}

bool DecodeRgba(std::span<const std::uint8_t> file, int maxWidth, int maxHeight,
                std::vector<std::uint8_t>& outRgba, int& outWidth, int& outHeight)
{
    outRgba.clear();
    outWidth = 0;
    outHeight = 0;

    const Header h = ReadHeader(file, maxWidth, maxHeight);
    if (h.status != Status::Valid)
    {
        return false;
    }

    const std::span<const std::uint8_t> png = ExtractPngPayload(file);
    if (png.empty())
    {
        return false;
    }

    SDL_IOStream* io = SDL_IOFromConstMem(png.data(), png.size());
    if (io == nullptr)
    {
        return false;
    }

    SDL_Surface* loaded = IMG_LoadTyped_IO(io, true, "PNG");
    if (loaded == nullptr)
    {
        return false;
    }

    SDL_Surface* rgba = (loaded->format == SDL_PIXELFORMAT_RGBA32)
        ? loaded
        : SDL_ConvertSurface(loaded, SDL_PIXELFORMAT_RGBA32);
    if (rgba == nullptr)
    {
        SDL_DestroySurface(loaded);
        return false;
    }

    outWidth = rgba->w;
    outHeight = rgba->h;
    const std::size_t rowBytes = static_cast<std::size_t>(outWidth) * 4;
    outRgba.resize(rowBytes * static_cast<std::size_t>(outHeight));
    const auto* src = static_cast<const std::uint8_t*>(rgba->pixels);
    for (int y = 0; y < outHeight; ++y)
    {
        std::memcpy(outRgba.data() + static_cast<std::size_t>(y) * rowBytes,
                    src + static_cast<std::size_t>(y) * static_cast<std::size_t>(rgba->pitch),
                    rowBytes);
    }

    if (rgba != loaded)
    {
        SDL_DestroySurface(rgba);
    }
    SDL_DestroySurface(loaded);
    return true;
}
} // namespace Render::Textures::Ozp
