#include "stdafx.h"

#include "doctest.h"

#include "Render/Textures/OzpFile.h"

#include <cstdint>
#include <vector>

using namespace Render::Textures::Ozp;

namespace
{
// Minimal valid 1x1 red RGBA PNG (67 bytes), prefixed with 4-byte OZP header (89 50 4E 47).
std::vector<std::uint8_t> MakeValid1x1RedOzp()
{
    return {
        // 4-byte OZP prefix
        0x89, 0x50, 0x4E, 0x47,
        // PNG signature
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        // IHDR (1x1, 8-bit RGBA)
        0x00, 0x00, 0x00, 0x0D, 'I', 'H', 'D', 'R',
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89,
        // IDAT (zlib-compressed 1x1 red pixel: filter=0, R=255, G=0, B=0, A=255)
        0x00, 0x00, 0x00, 0x0D, 'I', 'D', 'A', 'T',
        0x78, 0x9C, 0x63, 0xF8, 0xCF, 0xC0, 0xF0, 0x1F, 0x00, 0x05, 0x00, 0x01, 0xFF,
        0x89, 0x99, 0x3D, 0x1D,
        // IEND
        0x00, 0x00, 0x00, 0x00, 'I', 'E', 'N', 'D',
        0xAE, 0x42, 0x60, 0x82,
    };
}
} // namespace

TEST_CASE("Ozp::ReadHeader and ExtractPngPayload validate 4-byte prefix + PNG IHDR [data][season]")
{
    const auto ozp = MakeValid1x1RedOzp();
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

TEST_CASE("Ozp::DecodeRgba decodes valid 1x1 red OZP pixel [data][season]")
{
    const auto ozp = MakeValid1x1RedOzp();
    std::vector<std::uint8_t> rgba;
    int w = 0, h = 0;
    REQUIRE(DecodeRgba(ozp, 2048, 2048, rgba, w, h));
    CHECK(w == 1);
    CHECK(h == 1);
    REQUIRE(rgba.size() == 4);
    CHECK(rgba[0] == 255);
    CHECK(rgba[1] == 0);
    CHECK(rgba[2] == 0);
    CHECK(rgba[3] == 255);
}
