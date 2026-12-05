#include "stdafx.h"

#include "doctest.h"

#include "Render/Textures/OzpFile.h"

#include <array>
#include <cstdint>
#include <vector>

using namespace Render::Textures::Ozp;

namespace
{
std::uint32_t PngCrc32(const std::uint8_t* data, std::size_t len)
{
    std::uint32_t crc = 0xFFFFFFFFu;
    for (std::size_t i = 0; i < len; ++i)
    {
        crc ^= data[i];
        for (int b = 0; b < 8; ++b)
        {
            crc = (crc & 1u) ? ((crc >> 1) ^ 0xEDB88320u) : (crc >> 1);
        }
    }
    return crc ^ 0xFFFFFFFFu;
}

void AppendBe32(std::vector<std::uint8_t>& out, std::uint32_t v)
{
    out.push_back(static_cast<std::uint8_t>((v >> 24) & 0xFFu));
    out.push_back(static_cast<std::uint8_t>((v >> 16) & 0xFFu));
    out.push_back(static_cast<std::uint8_t>((v >> 8) & 0xFFu));
    out.push_back(static_cast<std::uint8_t>(v & 0xFFu));
}

void AppendChunk(std::vector<std::uint8_t>& out, const char type[4], const std::vector<std::uint8_t>& payload)
{
    AppendBe32(out, static_cast<std::uint32_t>(payload.size()));
    const std::size_t typeStart = out.size();
    out.insert(out.end(), type, type + 4);
    out.insert(out.end(), payload.begin(), payload.end());
    const std::uint32_t crc = PngCrc32(out.data() + typeStart, 4 + payload.size());
    AppendBe32(out, crc);
}

std::uint32_t Adler32(const std::vector<std::uint8_t>& data)
{
    std::uint32_t s1 = 1, s2 = 0;
    for (std::uint8_t b : data)
    {
        s1 = (s1 + b) % 65521u;
        s2 = (s2 + s1) % 65521u;
    }
    return (s2 << 16) | s1;
}

// Builds a valid OZP (4-byte prefix + uncompressed-deflate RGBA PNG) for any small W x H.
std::vector<std::uint8_t> MakeRgbaOzp(int width, int height, const std::vector<std::uint8_t>& rgba)
{
    std::vector<std::uint8_t> out = {0x89, 0x50, 0x4E, 0x47, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A};
    std::vector<std::uint8_t> ihdr;
    AppendBe32(ihdr, static_cast<std::uint32_t>(width));
    AppendBe32(ihdr, static_cast<std::uint32_t>(height));
    ihdr.insert(ihdr.end(), {8, 6, 0, 0, 0}); // 8-bit RGBA
    AppendChunk(out, "IHDR", ihdr);

    std::vector<std::uint8_t> raw;
    const std::size_t rowBytes = static_cast<std::size_t>(width) * 4u;
    for (int y = 0; y < height; ++y)
    {
        raw.push_back(0); // filter type 0
        raw.insert(raw.end(), rgba.begin() + static_cast<std::ptrdiff_t>(y * rowBytes),
                   rgba.begin() + static_cast<std::ptrdiff_t>((y + 1) * rowBytes));
    }

    // Stored zlib block (valid for raw.size() <= 65535)
    std::vector<std::uint8_t> z = {0x78, 0x01, 0x01};
    const std::uint16_t len = static_cast<std::uint16_t>(raw.size());
    const std::uint16_t nlen = static_cast<std::uint16_t>(~len);
    z.push_back(static_cast<std::uint8_t>(len & 0xFFu));
    z.push_back(static_cast<std::uint8_t>((len >> 8) & 0xFFu));
    z.push_back(static_cast<std::uint8_t>(nlen & 0xFFu));
    z.push_back(static_cast<std::uint8_t>((nlen >> 8) & 0xFFu));
    z.insert(z.end(), raw.begin(), raw.end());
    AppendBe32(z, Adler32(raw));
    AppendChunk(out, "IDAT", z);
    AppendChunk(out, "IEND", {});
    return out;
}
} // namespace

TEST_CASE("Ozp::ReadHeader and ExtractPngPayload validate 4-byte prefix + PNG IHDR [data][season]")
{
    const auto ozp = MakeRgbaOzp(1, 1, {255, 0, 0, 255});
    const Header h = ReadHeader(ozp, 2048, 2048);
    CHECK(h.status == Status::Valid);
    CHECK(h.width == 1);
    CHECK(h.height == 1);

    const auto png = ExtractPngPayload(ozp);
    CHECK(png.size() == ozp.size() - 4);
    CHECK(png[0] == 0x89);
    CHECK(png[1] == 0x50);

    const std::vector<std::uint8_t> tooSmall = {0x89, 0x50, 0x4E, 0x47};
    CHECK(ReadHeader(tooSmall, 2048, 2048).status == Status::TooSmall);
    CHECK(ExtractPngPayload(tooSmall).empty());

    auto badSig = ozp;
    badSig[4] = 0x00;
    CHECK(ReadHeader(badSig, 2048, 2048).status == Status::InvalidFormat);
    CHECK(ExtractPngPayload(badSig).empty());

    CHECK(ReadHeader(ozp, 0, 2048).status == Status::InvalidFormat);
}

TEST_CASE("Ozp::DecodeRgba decodes NPOT image and preserves alpha 0/128/255 with non-zero transparent RGB [data][season]")
{
    // 3x2 NPOT image with alpha 0 (non-zero RGB), 128, and 255
    const std::vector<std::uint8_t> pixels = {
        120, 45, 200, 0,    10, 200, 30, 128,   255, 255, 0, 255,
        0,   0,  0,   0,    64, 128, 192, 128,  15,  30,  45, 255,
    };
    const auto ozp = MakeRgbaOzp(3, 2, pixels);

    std::vector<std::uint8_t> rgba;
    int w = 0, h = 0;
    REQUIRE(DecodeRgba(ozp, 2048, 2048, rgba, w, h));
    CHECK(w == 3);
    CHECK(h == 2);
    REQUIRE(rgba == pixels);
}

TEST_CASE("Ozp::DecodeRgba rejects out-of-limit dimensions and corrupt PNG payloads [data][season]")
{
    const std::vector<std::uint8_t> pixels(3 * 2 * 4, 255);
    const auto ozp = MakeRgbaOzp(3, 2, pixels);

    std::vector<std::uint8_t> rgba;
    int w = 0, h = 0;
    CHECK_FALSE(DecodeRgba(ozp, 2, 2, rgba, w, h));

    auto truncated = ozp;
    truncated.resize(ozp.size() - 10);
    CHECK_FALSE(DecodeRgba(truncated, 2048, 2048, rgba, w, h));
}
