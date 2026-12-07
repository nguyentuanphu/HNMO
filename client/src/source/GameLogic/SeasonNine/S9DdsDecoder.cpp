#include "GameLogic/SeasonNine/S9DdsDecoder.h"

#include <algorithm>
#include <array>
#include <cstring>

#include <SDL3/SDL.h>
#include <SDL3_image/SDL_image.h>

namespace GameLogic::SeasonNine
{
namespace
{
constexpr std::uint32_t kDdsMagic = 0x20534444u; // "DDS "
constexpr std::size_t kDdsHeaderSize = 128;      // 4-byte magic + 124-byte DDS_HEADER
constexpr std::uint32_t kDdpfFourCC = 0x4u;
constexpr std::uint32_t kDdpfRgb = 0x40u;

std::uint32_t ReadU32LE(const std::uint8_t* p)
{
    return static_cast<std::uint32_t>(p[0])
         | (static_cast<std::uint32_t>(p[1]) << 8)
         | (static_cast<std::uint32_t>(p[2]) << 16)
         | (static_cast<std::uint32_t>(p[3]) << 24);
}

std::uint16_t ReadU16LE(const std::uint8_t* p)
{
    return static_cast<std::uint16_t>(p[0]) | (static_cast<std::uint16_t>(p[1]) << 8);
}

void UnpackRgb565(std::uint16_t c, std::uint8_t& r, std::uint8_t& g, std::uint8_t& b)
{
    const std::uint32_t r5 = (c >> 11) & 0x1Fu;
    const std::uint32_t g6 = (c >> 5) & 0x3Fu;
    const std::uint32_t b5 = c & 0x1Fu;
    r = static_cast<std::uint8_t>((r5 << 3) | (r5 >> 2));
    g = static_cast<std::uint8_t>((g6 << 2) | (g6 >> 4));
    b = static_cast<std::uint8_t>((b5 << 3) | (b5 >> 2));
}

void DecodeColorBlock(const std::uint8_t* block, bool allowTransparent,
                      std::array<std::array<std::uint8_t, 4>, 4>& palette)
{
    const std::uint16_t c0 = ReadU16LE(block);
    const std::uint16_t c1 = ReadU16LE(block + 2);
    UnpackRgb565(c0, palette[0][0], palette[0][1], palette[0][2]);
    palette[0][3] = 255;
    UnpackRgb565(c1, palette[1][0], palette[1][1], palette[1][2]);
    palette[1][3] = 255;

    if (!allowTransparent || c0 > c1)
    {
        for (int i = 0; i < 3; ++i)
        {
            palette[2][i] = static_cast<std::uint8_t>((2 * palette[0][i] + palette[1][i]) / 3);
            palette[3][i] = static_cast<std::uint8_t>((palette[0][i] + 2 * palette[1][i]) / 3);
        }
        palette[2][3] = 255;
        palette[3][3] = 255;
    }
    else
    {
        for (int i = 0; i < 3; ++i)
        {
            palette[2][i] = static_cast<std::uint8_t>((palette[0][i] + palette[1][i]) / 2);
            palette[3][i] = 0;
        }
        palette[2][3] = 255;
        palette[3][3] = 0;
    }
}

std::uint8_t ExtractMaskedChannel(std::uint32_t pixel, std::uint32_t mask)
{
    if (mask == 0)
    {
        return 0;
    }
    int shift = 0;
    std::uint32_t m = mask;
    while ((m & 1u) == 0)
    {
        m >>= 1u;
        ++shift;
    }
    int bits = 0;
    std::uint32_t mBits = m;
    while ((mBits & 1u) != 0)
    {
        mBits >>= 1u;
        ++bits;
    }
    if (bits <= 0 || m == 0)
    {
        return 0;
    }
    const std::uint32_t val = (pixel & mask) >> shift;
    if (bits == 8)
    {
        return static_cast<std::uint8_t>(val);
    }
    return static_cast<std::uint8_t>((val * 255u) / m);
}

void StbWriteCallback(void* context, void* data, int size)
{
    if (context == nullptr || data == nullptr || size <= 0)
    {
        return;
    }
    auto* out = static_cast<std::vector<std::uint8_t>*>(context);
    const auto* bytes = static_cast<const std::uint8_t*>(data);
    out->insert(out->end(), bytes, bytes + size);
}
} // namespace

DecodedDdsImage DecodeDdsToRgba(std::span<const std::uint8_t> ddsBytes)
{
    DecodedDdsImage out;
    if (ddsBytes.size() < kDdsHeaderSize)
    {
        out.errorCode = "dds_too_small";
        return out;
    }
    const std::uint8_t* p = ddsBytes.data();
    if (ReadU32LE(p) != kDdsMagic)
    {
        out.errorCode = "dds_bad_magic";
        return out;
    }
    const std::uint32_t headerSize = ReadU32LE(p + 4);
    if (headerSize != 124u)
    {
        out.errorCode = "dds_bad_header_size";
        return out;
    }

    const std::uint32_t height = ReadU32LE(p + 12);
    const std::uint32_t width = ReadU32LE(p + 16);
    if (width == 0 || height == 0 || width > kMaxDdsDimension || height > kMaxDdsDimension)
    {
        out.errorCode = "dds_bad_dimensions";
        return out;
    }
    const std::uint64_t totalPixels = static_cast<std::uint64_t>(width) * static_cast<std::uint64_t>(height);
    if (totalPixels > kMaxDdsPixels)
    {
        out.errorCode = "dds_pixels_over_limit";
        return out;
    }

    // DDS_PIXELFORMAT starts at offset 76 (4 + 72)
    const std::uint32_t pfSize = ReadU32LE(p + 76);
    if (pfSize != 32u)
    {
        out.errorCode = "dds_bad_pf_size";
        return out;
    }
    const std::uint32_t pfFlags = ReadU32LE(p + 80);
    const std::uint32_t fourCC = ReadU32LE(p + 84);
    const std::uint32_t rgbBitCount = ReadU32LE(p + 88);
    const std::uint32_t rMask = ReadU32LE(p + 92);
    const std::uint32_t gMask = ReadU32LE(p + 96);
    const std::uint32_t bMask = ReadU32LE(p + 100);
    const std::uint32_t aMask = ReadU32LE(p + 104);

    std::span<const std::uint8_t> data = ddsBytes.subspan(kDdsHeaderSize);
    out.width = width;
    out.height = height;
    out.rgba.resize(static_cast<std::size_t>(totalPixels * 4ull), 0);

    if ((pfFlags & kDdpfFourCC) != 0)
    {
        const std::uint32_t bw = (width + 3u) / 4u;
        const std::uint32_t bh = (height + 3u) / 4u;
        const std::size_t blockBytes = (fourCC == 0x31545844u /* DXT1 */) ? 8u : 16u;
        if (fourCC != 0x31545844u && fourCC != 0x33545844u && fourCC != 0x35545844u)
        {
            out.errorCode = "dds_unsupported_fourcc";
            out.rgba.clear();
            return out;
        }
        const std::size_t required = static_cast<std::size_t>(bw) * static_cast<std::size_t>(bh) * blockBytes;
        if (data.size() < required)
        {
            out.errorCode = "dds_truncated_blocks";
            out.rgba.clear();
            return out;
        }

        for (std::uint32_t by = 0; by < bh; ++by)
        {
            for (std::uint32_t bx = 0; bx < bw; ++bx)
            {
                const std::uint8_t* blk = data.data() + (static_cast<std::size_t>(by) * bw + bx) * blockBytes;
                std::array<std::array<std::uint8_t, 4>, 4> palette{};
                std::uint32_t colorBits = 0;

                if (fourCC == 0x31545844u) // DXT1
                {
                    DecodeColorBlock(blk, true, palette);
                    colorBits = ReadU32LE(blk + 4);
                }
                else // DXT3 or DXT5
                {
                    DecodeColorBlock(blk + 8, false, palette);
                    colorBits = ReadU32LE(blk + 12);
                }

                std::array<std::uint8_t, 8> dxt5Alpha{};
                std::uint64_t dxt5Indices = 0;
                if (fourCC == 0x35545844u)
                {
                    dxt5Alpha[0] = blk[0];
                    dxt5Alpha[1] = blk[1];
                    if (dxt5Alpha[0] > dxt5Alpha[1])
                    {
                        for (int i = 2; i < 8; ++i)
                        {
                            dxt5Alpha[i] = static_cast<std::uint8_t>(((8 - i) * dxt5Alpha[0] + (i - 1) * dxt5Alpha[1]) / 7);
                        }
                    }
                    else
                    {
                        for (int i = 2; i < 6; ++i)
                        {
                            dxt5Alpha[i] = static_cast<std::uint8_t>(((6 - i) * dxt5Alpha[0] + (i - 1) * dxt5Alpha[1]) / 5);
                        }
                        dxt5Alpha[6] = 0;
                        dxt5Alpha[7] = 255;
                    }
                    for (int i = 0; i < 6; ++i)
                    {
                        dxt5Indices |= (static_cast<std::uint64_t>(blk[2 + i]) << (8 * i));
                    }
                }

                for (std::uint32_t py = 0; py < 4; ++py)
                {
                    const std::uint32_t y = by * 4 + py;
                    if (y >= height)
                    {
                        continue;
                    }
                    for (std::uint32_t px = 0; px < 4; ++px)
                    {
                        const std::uint32_t x = bx * 4 + px;
                        if (x >= width)
                        {
                            continue;
                        }
                        const std::uint32_t idx = py * 4 + px;
                        const std::uint32_t cIdx = (colorBits >> (2 * idx)) & 0x3u;
                        std::uint8_t a = palette[cIdx][3];
                        if (fourCC == 0x33545844u) // DXT3
                        {
                            const std::uint8_t rowByte = blk[py * 2 + (px / 2)];
                            const std::uint8_t nibble = (px % 2 == 0) ? (rowByte & 0x0Fu) : ((rowByte >> 4) & 0x0Fu);
                            a = static_cast<std::uint8_t>(nibble * 17u);
                        }
                        else if (fourCC == 0x35545844u) // DXT5
                        {
                            const std::uint32_t aIdx = static_cast<std::uint32_t>((dxt5Indices >> (3 * idx)) & 0x7u);
                            a = dxt5Alpha[aIdx];
                        }
                        const std::size_t dst = (static_cast<std::size_t>(y) * width + x) * 4u;
                        out.rgba[dst + 0] = palette[cIdx][0];
                        out.rgba[dst + 1] = palette[cIdx][1];
                        out.rgba[dst + 2] = palette[cIdx][2];
                        out.rgba[dst + 3] = a;
                    }
                }
            }
        }
        out.ok = true;
        return out;
    }

    if ((pfFlags & kDdpfRgb) != 0 && (rgbBitCount == 16u || rgbBitCount == 24u || rgbBitCount == 32u))
    {
        const std::size_t bpp = rgbBitCount / 8u;
        const std::size_t required = static_cast<std::size_t>(totalPixels) * bpp;
        if (data.size() < required)
        {
            out.errorCode = "dds_truncated_raw";
            out.rgba.clear();
            return out;
        }
        for (std::uint64_t i = 0; i < totalPixels; ++i)
        {
            std::uint32_t pixel = 0;
            for (std::size_t b = 0; b < bpp; ++b)
            {
                pixel |= (static_cast<std::uint32_t>(data[i * bpp + b]) << (8u * b));
            }
            const std::size_t dst = static_cast<std::size_t>(i) * 4u;
            out.rgba[dst + 0] = ExtractMaskedChannel(pixel, rMask);
            out.rgba[dst + 1] = ExtractMaskedChannel(pixel, gMask);
            out.rgba[dst + 2] = ExtractMaskedChannel(pixel, bMask);
            out.rgba[dst + 3] = (aMask != 0) ? ExtractMaskedChannel(pixel, aMask) : 255u;
        }
        out.ok = true;
        return out;
    }

    out.errorCode = "dds_unsupported_format";
    out.rgba.clear();
    return out;
}

DecodedDdsImage CropRgbaImage(const DecodedDdsImage& src, std::uint32_t gfxWidth, std::uint32_t gfxHeight)
{
    DecodedDdsImage out;
    if (!src.ok || src.width == 0 || src.height == 0)
    {
        out.errorCode = src.errorCode.empty() ? "invalid_source_image" : src.errorCode;
        return out;
    }
    const std::uint32_t cw = (gfxWidth > 0 && gfxWidth <= src.width) ? gfxWidth : src.width;
    const std::uint32_t ch = (gfxHeight > 0 && gfxHeight <= src.height) ? gfxHeight : src.height;
    out.width = cw;
    out.height = ch;
    out.rgba.resize(static_cast<std::size_t>(cw) * ch * 4u);
    for (std::uint32_t y = 0; y < ch; ++y)
    {
        const std::size_t srcOff = static_cast<std::size_t>(y) * src.width * 4u;
        const std::size_t dstOff = static_cast<std::size_t>(y) * cw * 4u;
        std::memcpy(out.rgba.data() + dstOff, src.rgba.data() + srcOff, static_cast<std::size_t>(cw) * 4u);
    }
    out.ok = true;
    return out;
}

DecodedDdsImage ResampleRgbaImage(const DecodedDdsImage& src, std::uint32_t gfxWidth, std::uint32_t gfxHeight)
{
    DecodedDdsImage out;
    if (!src.ok || src.width == 0 || src.height == 0 || src.rgba.size() < static_cast<std::size_t>(src.width) * src.height * 4u)
    {
        out.errorCode = src.errorCode.empty() ? "invalid_source_image" : src.errorCode;
        return out;
    }
    const std::uint32_t w = gfxWidth > 0 ? std::min(gfxWidth, kMaxDdsDimension) : src.width;
    const std::uint32_t h = gfxHeight > 0 ? std::min(gfxHeight, kMaxDdsDimension) : src.height;
    if (w == src.width && h == src.height)
        return src;

    // Each output pixel averages the source area it covers (partial pixels weighted), in premultiplied
    // alpha so transparent texels do not darken the edges.
    const double scaleX = static_cast<double>(src.width) / w;
    const double scaleY = static_cast<double>(src.height) / h;
    out.width = w;
    out.height = h;
    out.rgba.resize(static_cast<std::size_t>(w) * h * 4u);
    for (std::uint32_t y = 0; y < h; ++y)
    {
        const double y0 = y * scaleY;
        const double y1 = std::min<double>(src.height, (y + 1) * scaleY);
        for (std::uint32_t x = 0; x < w; ++x)
        {
            const double x0 = x * scaleX;
            const double x1 = std::min<double>(src.width, (x + 1) * scaleX);
            double sum[4] = {0.0, 0.0, 0.0, 0.0};
            double area = 0.0;
            for (std::uint32_t sy = static_cast<std::uint32_t>(y0); sy < src.height && sy < y1; ++sy)
            {
                const double wy = std::min<double>(sy + 1, y1) - std::max<double>(sy, y0);
                if (wy <= 0.0)
                    continue;
                for (std::uint32_t sx = static_cast<std::uint32_t>(x0); sx < src.width && sx < x1; ++sx)
                {
                    const double wx = std::min<double>(sx + 1, x1) - std::max<double>(sx, x0);
                    if (wx <= 0.0)
                        continue;
                    const double weight = wx * wy;
                    const std::uint8_t* p = src.rgba.data() + (static_cast<std::size_t>(sy) * src.width + sx) * 4u;
                    const double alpha = p[3] / 255.0;
                    sum[0] += p[0] * alpha * weight;
                    sum[1] += p[1] * alpha * weight;
                    sum[2] += p[2] * alpha * weight;
                    sum[3] += alpha * weight;
                    area += weight;
                }
            }
            std::uint8_t* q = out.rgba.data() + (static_cast<std::size_t>(y) * w + x) * 4u;
            const double alpha = area > 0.0 ? sum[3] / area : 0.0;
            for (int c = 0; c < 3; ++c)
            {
                const double value = sum[3] > 0.0 ? sum[c] / sum[3] : 0.0;
                q[c] = static_cast<std::uint8_t>(std::min(255.0, std::max(0.0, value) + 0.5));
            }
            q[3] = static_cast<std::uint8_t>(std::min(255.0, alpha * 255.0 + 0.5));
        }
    }
    out.ok = true;
    return out;
}

bool EncodeRgbaToPng(std::uint32_t width, std::uint32_t height, std::span<const std::uint8_t> rgba,
                     std::vector<std::uint8_t>& outPng)
{
    outPng.clear();
    if (width == 0 || height == 0 || width > kMaxDdsDimension || height > kMaxDdsDimension)
    {
        return false;
    }
    const std::size_t rowBytes = static_cast<std::size_t>(width) * 4u;
    const std::size_t expected = rowBytes * height;
    if (rgba.size() < expected)
    {
        return false;
    }

    SDL_Surface* surface = SDL_CreateSurfaceFrom(static_cast<int>(width), static_cast<int>(height),
                                                 SDL_PIXELFORMAT_RGBA32,
                                                 const_cast<std::uint8_t*>(rgba.data()),
                                                 static_cast<int>(rowBytes));
    if (!surface)
    {
        return false;
    }

    SDL_IOStream* io = SDL_IOFromDynamicMem();
    if (!io)
    {
        SDL_DestroySurface(surface);
        return false;
    }

    const bool saved = IMG_SavePNG_IO(surface, io, false);
    SDL_DestroySurface(surface);
    if (!saved)
    {
        SDL_CloseIO(io);
        return false;
    }

    const Sint64 size = SDL_GetIOSize(io);
    const void* mem = SDL_GetPointerProperty(SDL_GetIOProperties(io), SDL_PROP_IOSTREAM_DYNAMIC_MEMORY_POINTER, nullptr);
    if (size <= 0 || mem == nullptr)
    {
        SDL_CloseIO(io);
        return false;
    }

    outPng.resize(static_cast<std::size_t>(size));
    std::memcpy(outPng.data(), mem, outPng.size());
    SDL_CloseIO(io);
    return !outPng.empty();
}
} // namespace GameLogic::SeasonNine
