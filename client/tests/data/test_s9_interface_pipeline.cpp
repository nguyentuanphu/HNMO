#include <doctest.h>

#include "Data/SeasonData/HnmoPak.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/S9DdsDecoder.h"
#include "GameLogic/SeasonNine/S9GfxParser.h"
#include "GameLogic/SeasonNine/S9InterfaceImporter.h"
#include "Render/Models/BmdModulusCipher.h"
#include "../render/BmdModulusTestEncryption.h"

#include <array>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <thread>
#include <vector>

namespace
{
using namespace GameLogic::SeasonNine;

void PushU16(std::vector<std::uint8_t>& buf, std::uint16_t v)
{
    buf.push_back(static_cast<std::uint8_t>(v & 0xFFu));
    buf.push_back(static_cast<std::uint8_t>((v >> 8) & 0xFFu));
}

void PushU32(std::vector<std::uint8_t>& buf, std::uint32_t v)
{
    buf.push_back(static_cast<std::uint8_t>(v & 0xFFu));
    buf.push_back(static_cast<std::uint8_t>((v >> 8) & 0xFFu));
    buf.push_back(static_cast<std::uint8_t>((v >> 16) & 0xFFu));
    buf.push_back(static_cast<std::uint8_t>((v >> 24) & 0xFFu));
}

std::vector<std::uint8_t> MakeDdsHeader(std::uint32_t width, std::uint32_t height, std::uint32_t pfFlags,
                                        std::uint32_t fourCC, std::uint32_t rgbBits,
                                        std::uint32_t rMask, std::uint32_t gMask,
                                        std::uint32_t bMask, std::uint32_t aMask)
{
    std::vector<std::uint8_t> h(128, 0);
    auto write32 = [&](std::size_t off, std::uint32_t val) {
        h[off + 0] = static_cast<std::uint8_t>(val & 0xFFu);
        h[off + 1] = static_cast<std::uint8_t>((val >> 8) & 0xFFu);
        h[off + 2] = static_cast<std::uint8_t>((val >> 16) & 0xFFu);
        h[off + 3] = static_cast<std::uint8_t>((val >> 24) & 0xFFu);
    };
    write32(0, 0x20534444u); // "DDS "
    write32(4, 124u);        // dwSize
    write32(8, 0x1007u);     // dwFlags
    write32(12, height);
    write32(16, width);
    write32(76, 32u);        // ddspf.dwSize
    write32(80, pfFlags);
    write32(84, fourCC);
    write32(88, rgbBits);
    write32(92, rMask);
    write32(96, gMask);
    write32(100, bMask);
    write32(104, aMask);
    return h;
}

// Writes SWF bit fields, most significant bit first.
class BitWriter
{
public:
    void Unsigned(std::uint32_t value, int bits)
    {
        for (int i = bits - 1; i >= 0; --i)
            Bit((value >> i) & 1u);
    }
    void Signed(std::int32_t value, int bits) { Unsigned(static_cast<std::uint32_t>(value), bits); }
    void Align()
    {
        while (m_used != 0)
            Bit(0);
    }
    void Byte(std::uint8_t value)
    {
        Align();
        m_bytes.push_back(value);
    }
    const std::vector<std::uint8_t>& Bytes()
    {
        Align();
        return m_bytes;
    }

private:
    void Bit(std::uint32_t bit)
    {
        if (m_used == 0)
            m_bytes.push_back(0);
        m_bytes.back() = static_cast<std::uint8_t>(m_bytes.back() | (bit << (7 - m_used)));
        m_used = (m_used + 1) % 8;
    }
    std::vector<std::uint8_t> m_bytes;
    int m_used = 0;
};

std::vector<std::uint8_t> MakeTag(std::uint16_t tag, std::span<const std::uint8_t> body)
{
    std::vector<std::uint8_t> out;
    if (body.size() < 63)
    {
        PushU16(out, static_cast<std::uint16_t>((tag << 6) | body.size()));
    }
    else
    {
        PushU16(out, static_cast<std::uint16_t>((tag << 6) | 0x3Fu));
        PushU32(out, static_cast<std::uint32_t>(body.size()));
    }
    out.insert(out.end(), body.begin(), body.end());
    return out;
}
} // namespace

TEST_CASE("S9DdsDecoder decodes non-block-multiple DXT3 with alpha, crops POT padding, and encodes PNG [data][season]")
{
    // 5x3 DXT3 -> 2x1 blocks (32 bytes of block data)
    auto dds = MakeDdsHeader(5, 3, 0x4u, 0x33545844u /* DXT3 */, 0, 0, 0, 0, 0);
    std::array<std::uint8_t, 32> blocks{};
    // Block 0 (x=0..3, y=0..2): alpha row 0 = 0xF0 (px0 alpha=0, px1 alpha=255), color c0 = pure red (0xF800)
    blocks[0] = 0xF0;
    blocks[8] = 0x00;
    blocks[9] = 0xF8; // c0 = 0xF800 (red)
    // Block 1 (x=4, y=0..2): alpha row 0 = 0x08 (px0 alpha=8*17=136), color c0 = pure blue (0x001F)
    blocks[16] = 0x08;
    blocks[24] = 0x1F;
    blocks[25] = 0x00;
    dds.insert(dds.end(), blocks.begin(), blocks.end());

    const DecodedDdsImage img = DecodeDdsToRgba(dds);
    REQUIRE(img.ok);
    CHECK(img.width == 5);
    CHECK(img.height == 3);
    // (0,0): red, alpha 0
    CHECK(img.rgba[0] == 255);
    CHECK(img.rgba[1] == 0);
    CHECK(img.rgba[2] == 0);
    CHECK(img.rgba[3] == 0);
    // (1,0): red, alpha 255
    CHECK(img.rgba[4] == 255);
    CHECK(img.rgba[7] == 255);
    // (4,0): blue, alpha 136
    const std::size_t p40 = 4 * 4;
    CHECK(img.rgba[p40 + 0] == 0);
    CHECK(img.rgba[p40 + 2] == 255);
    CHECK(img.rgba[p40 + 3] == 136);

    const DecodedDdsImage cropped = CropRgbaImage(img, 3, 2);
    REQUIRE(cropped.ok);
    CHECK(cropped.width == 3);
    CHECK(cropped.height == 2);

    std::vector<std::uint8_t> png;
    CHECK(EncodeRgbaToPng(cropped.width, cropped.height, cropped.rgba, png));
    REQUIRE(png.size() > 8);
    CHECK(png[0] == 0x89);
    CHECK(png[1] == 'P');
    CHECK(png[2] == 'N');
    CHECK(png[3] == 'G');
}

TEST_CASE("S9DdsDecoder decodes RGBA32 with explicit channel masks and rejects malformed DDS [data][season]")
{
    // 2x1 BGRA32 (B=0xFF000000? standard little-endian BGRA: B=0x000000FF, G=0x0000FF00, R=0x00FF0000, A=0xFF000000)
    auto dds = MakeDdsHeader(2, 1, 0x41u, 0, 32, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u);
    // Pixel 0: B=10, G=20, R=30, A=40; Pixel 1: B=50, G=60, R=70, A=80
    dds.insert(dds.end(), {10, 20, 30, 40, 50, 60, 70, 80});
    const DecodedDdsImage img = DecodeDdsToRgba(dds);
    REQUIRE(img.ok);
    CHECK(img.rgba[0] == 30);
    CHECK(img.rgba[1] == 20);
    CHECK(img.rgba[2] == 10);
    CHECK(img.rgba[3] == 40);
    CHECK(img.rgba[4] == 70);
    CHECK(img.rgba[7] == 80);

    // Truncated / bad magic / unsupported FourCC
    CHECK_FALSE(DecodeDdsToRgba(std::span<const std::uint8_t>(dds.data(), 100)).ok);
    auto badMagic = dds;
    badMagic[0] = 'X';
    CHECK(DecodeDdsToRgba(badMagic).errorCode == "dds_bad_magic");
    auto badFourcc = MakeDdsHeader(4, 4, 0x4u, 0x39393939u, 0, 0, 0, 0, 0);
    CHECK(DecodeDdsToRgba(badFourcc).errorCode == "dds_unsupported_fourcc");
}

TEST_CASE("S9 textures scale back from their power-of-two DDS to their GFx size [data][season]")
{
    // 4 x 2: left half opaque red, right half blue whose right column is fully transparent green.
    DecodedDdsImage src;
    src.ok = true;
    src.width = 4;
    src.height = 2;
    for (int y = 0; y < 2; ++y)
    {
        src.rgba.insert(src.rgba.end(), {255, 0, 0, 255, 255, 0, 0, 255, 0, 0, 255, 255, 0, 255, 0, 0});
    }
    const DecodedDdsImage half = ResampleRgbaImage(src, 2, 1);
    REQUIRE(half.ok);
    REQUIRE(half.width == 2);
    REQUIRE(half.height == 1);
    REQUIRE(half.rgba.size() == 8u);
    // The whole texture is kept, squeezed: red on the left, blue on the right.
    CHECK(half.rgba[0] == 255);
    CHECK(half.rgba[2] == 0);
    CHECK(half.rgba[3] == 255);
    // The transparent texel's green does not bleed in; it only halves the coverage.
    CHECK(half.rgba[4] == 0);
    CHECK(half.rgba[5] == 0);
    CHECK(half.rgba[6] == 255);
    CHECK(half.rgba[7] == 128);

    // A non-integer ratio (3 -> 2) weighs the shared texel by the part each output pixel covers.
    DecodedDdsImage row;
    row.ok = true;
    row.width = 3;
    row.height = 1;
    row.rgba = {0, 0, 0, 255, 90, 90, 90, 255, 180, 180, 180, 255};
    const DecodedDdsImage two = ResampleRgbaImage(row, 2, 1);
    REQUIRE(two.ok);
    CHECK(two.rgba[0] == 30);  // (0 * 1 + 90 * 0.5) / 1.5
    CHECK(two.rgba[4] == 150); // (90 * 0.5 + 180 * 1) / 1.5

    // Same size: unchanged; a broken source fails.
    CHECK(ResampleRgbaImage(row, 3, 1).rgba == row.rgba);
    CHECK_FALSE(ResampleRgbaImage(DecodedDdsImage{}, 2, 2).ok);
}

TEST_CASE("S9GfxParser extracts DefineExternalImage2, PlaceObject2, ImportAssets2 and rejects corrupt GFX [data][season]")
{
    std::vector<std::uint8_t> tags;

    // Tag 1009: DefineExternalImage2 (charId=1 u32, imgFmt=14, gfxW=150, gfxH=64, export="mf1", file="mainframe1.dds")
    std::vector<std::uint8_t> extBody;
    PushU16(extBody, 1);
    PushU16(extBody, 0);
    PushU16(extBody, 14);
    PushU16(extBody, 150);
    PushU16(extBody, 64);
    extBody.push_back(3);
    extBody.insert(extBody.end(), {'m', 'f', '1'});
    extBody.push_back(14);
    const char* fn = "mainframe1.dds";
    extBody.insert(extBody.end(), fn, fn + 14);
    auto tExt = MakeTag(1009, extBody);
    tags.insert(tags.end(), tExt.begin(), tExt.end());

    // Tag 71: ImportAssets2 ("gfxfontlib.swf")
    std::vector<std::uint8_t> impBody;
    const char* swf = "gfxfontlib.swf";
    impBody.insert(impBody.end(), swf, swf + std::strlen(swf) + 1);
    impBody.push_back(1);
    impBody.push_back(0);
    PushU16(impBody, 0);
    auto tImp = MakeTag(71, impBody);
    tags.insert(tags.end(), tImp.begin(), tImp.end());

    // Tag 26: PlaceObject2 (flags = HasCharacter(2) | HasName(0x20), depth=5, charId=1, name="hud")
    std::vector<std::uint8_t> placeBody = {0x22, 5, 0, 1, 0, 'h', 'u', 'd', 0};
    auto tPlace = MakeTag(26, placeBody);
    tags.insert(tags.end(), tPlace.begin(), tPlace.end());

    // Tag 0: End
    auto tEnd = MakeTag(0, {});
    tags.insert(tags.end(), tEnd.begin(), tEnd.end());

    // Minimal GFX v9 header: "GFX", ver=9, fileLength, minimal 1-byte RECT (nbits=0 -> 0x00), fps=30.0 (0x1E00), frames=1
    std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
    gfx.insert(gfx.end(), tags.begin(), tags.end());
    const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
    gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
    gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
    gfx[6] = static_cast<std::uint8_t>((totalLen >> 16) & 0xFFu);
    gfx[7] = static_cast<std::uint8_t>((totalLen >> 24) & 0xFFu);

    const ParsedGfxLayout parsed = ParseGfxLayout(gfx);
    REQUIRE(parsed.ok);
    CHECK(parsed.version == 9);
    CHECK(parsed.usesClientTtfFallback);
    REQUIRE(parsed.externalImages.size() == 1);
    CHECK(parsed.externalImages[0].fileName == "mainframe1.dds");
    CHECK(parsed.externalImages[0].gfxWidth == 150);
    CHECK(parsed.externalImages[0].gfxHeight == 64);
    REQUIRE(parsed.rootPlacements.size() == 1);
    CHECK(parsed.rootPlacements[0].depth == 5);
    CHECK(parsed.rootPlacements[0].name == "hud");

    // Corrupt / truncated GFX
    auto badGfx = gfx;
    badGfx[0] = 'X';
    CHECK(ParseGfxLayout(badGfx).errorCode == "gfx_bad_magic");
    CHECK(ParseGfxLayout(std::span<const std::uint8_t>(gfx.data(), gfx.size() - 5)).errorCode == "gfx_length_mismatch");
}

TEST_CASE("S9GfxParser keeps each placement's frame, a sprite's removals and its frame labels [data][season]")
{
    // DefineSprite 7, two frames: "up" places char 2 at depth 1; "over" removes it and places char 3 there,
    // then moves it (no character).
    std::vector<std::uint8_t> spriteBody;
    PushU16(spriteBody, 7);
    PushU16(spriteBody, 2);
    auto append = [&spriteBody](const std::vector<std::uint8_t>& tag) {
        spriteBody.insert(spriteBody.end(), tag.begin(), tag.end());
    };
    append(MakeTag(26, std::vector<std::uint8_t>{0x02, 1, 0, 2, 0}));
    append(MakeTag(43, std::vector<std::uint8_t>{'u', 'p', 0}));
    append(MakeTag(1, {}));
    append(MakeTag(28, std::vector<std::uint8_t>{1, 0}));
    append(MakeTag(43, std::vector<std::uint8_t>{'o', 'v', 'e', 'r', 0}));
    append(MakeTag(26, std::vector<std::uint8_t>{0x02, 1, 0, 3, 0}));
    append(MakeTag(26, std::vector<std::uint8_t>{0x01, 1, 0}));
    append(MakeTag(1, {}));
    append(MakeTag(0, {}));

    std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
    const auto sprite = MakeTag(39, spriteBody);
    gfx.insert(gfx.end(), sprite.begin(), sprite.end());
    const auto end = MakeTag(0, {});
    gfx.insert(gfx.end(), end.begin(), end.end());
    const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
    gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
    gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);

    const ParsedGfxLayout parsed = ParseGfxLayout(gfx);
    REQUIRE(parsed.ok);
    REQUIRE(parsed.sprites.size() == 1);
    const GfxSprite& parsedSprite = parsed.sprites[0];
    REQUIRE(parsedSprite.placements.size() == 3);
    CHECK(parsedSprite.placements[0].frame == 1);
    CHECK(parsedSprite.placements[0].hasCharacter);
    CHECK(parsedSprite.placements[1].frame == 2);
    CHECK(parsedSprite.placements[1].charId == 3);
    CHECK(parsedSprite.placements[2].frame == 2);
    CHECK_FALSE(parsedSprite.placements[2].hasCharacter);
    REQUIRE(parsedSprite.removals.size() == 1);
    CHECK(parsedSprite.removals[0].depth == 1);
    CHECK(parsedSprite.removals[0].frame == 2);
    REQUIRE(parsedSprite.labels.size() == 2);
    CHECK(parsedSprite.labels[0].name == "up");
    CHECK(parsedSprite.labels[0].frame == 1);
    CHECK(parsedSprite.labels[1].name == "over");
    CHECK(parsedSprite.labels[1].frame == 2);
}

TEST_CASE("S9GfxParser reads a text field's box, font size, alignment and margins [data][season]")
{
    // DefineEditText 40: bounds (-2, -2)-(59.75, 14.6) px, multiline, a 12 px font, an orange colour and a
    // centred layout with 1 / 2 px margins and 2 px leading, then its variable name and initial text.
    BitWriter bounds;
    bounds.Unsigned(12, 5);
    bounds.Signed(-40, 12);
    bounds.Signed(1195, 12);
    bounds.Signed(-40, 12);
    bounds.Signed(292, 12);
    std::vector<std::uint8_t> body;
    PushU16(body, 40);
    body.insert(body.end(), bounds.Bytes().begin(), bounds.Bytes().end());
    body.push_back(0x80 | 0x20 | 0x04 | 0x01); // HasText, Multiline, HasTextColor, HasFont
    body.push_back(0x20);                      // HasLayout
    PushU16(body, 1);                          // font id
    PushU16(body, 240);                        // 12 px
    body.insert(body.end(), {0xFF, 0x9E, 0x00, 0xFF});
    body.push_back(2); // center
    PushU16(body, 20);
    PushU16(body, 40);
    PushU16(body, 0);
    PushU16(body, 40);
    body.insert(body.end(), {'v', 0, 'h', 'i', 0});

    std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
    const auto text = MakeTag(37, body);
    gfx.insert(gfx.end(), text.begin(), text.end());
    const auto end = MakeTag(0, {});
    gfx.insert(gfx.end(), end.begin(), end.end());
    const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
    gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
    gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);

    const ParsedGfxLayout parsed = ParseGfxLayout(gfx);
    REQUIRE(parsed.ok);
    REQUIRE(parsed.editTexts.size() == 1);
    const GfxEditText& field = parsed.editTexts[0];
    CHECK(field.charId == 40);
    CHECK(field.bounds.xMin == doctest::Approx(-2.f));
    CHECK(field.bounds.xMax == doctest::Approx(59.75f));
    CHECK(field.bounds.yMin == doctest::Approx(-2.f));
    CHECK(field.bounds.yMax == doctest::Approx(14.6f));
    CHECK(field.fontHeight == doctest::Approx(12.f));
    CHECK(field.multiline);
    CHECK_FALSE(field.wordWrap);
    CHECK(field.hasColor);
    CHECK(field.color == 0xFF9E00FFu);
    CHECK(field.align == 2);
    CHECK(field.leftMargin == doctest::Approx(1.f));
    CHECK(field.rightMargin == doctest::Approx(2.f));
    CHECK(field.leading == doctest::Approx(2.f));
}

TEST_CASE("S9GfxParser reads DefineSubImage parts of an atlas and rejects an empty one [data][season]")
{
    // Tag 1008: charId, the atlas image's charId, then the part's corners x1, y1, x2, y2 in the atlas.
    const auto gfxWith = [](std::uint16_t x2)
    {
        std::vector<std::uint8_t> body;
        for (const std::uint16_t value : {std::uint16_t{7}, std::uint16_t{3}, std::uint16_t{10}, std::uint16_t{20}, x2,
                                          std::uint16_t{50}})
            PushU16(body, value);
        std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
        const auto sub = MakeTag(1008, body);
        gfx.insert(gfx.end(), sub.begin(), sub.end());
        const auto end = MakeTag(0, {});
        gfx.insert(gfx.end(), end.begin(), end.end());
        const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
        gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
        gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
        return gfx;
    };

    const ParsedGfxLayout parsed = ParseGfxLayout(gfxWith(40));
    REQUIRE(parsed.ok);
    REQUIRE(parsed.subImages.size() == 1);
    CHECK(parsed.subImages[0].charId == 7);
    CHECK(parsed.subImages[0].imageCharId == 3);
    CHECK(parsed.subImages[0].x1 == 10);
    CHECK(parsed.subImages[0].y1 == 20);
    CHECK(parsed.subImages[0].x2 == 40);
    CHECK(parsed.subImages[0].y2 == 50);

    // x2 not past x1: no part.
    const ParsedGfxLayout empty = ParseGfxLayout(gfxWith(10));
    CHECK_FALSE(empty.ok);
    CHECK(empty.errorCode == "gfx_bad_sub_image");
}

TEST_CASE("S9GfxParser reads every bitmap fill of a shape with the extent its edges draw [data][season]")
{
    // DefineShape2 5: a 100 x 253 px window whose header (bitmap 7) covers y 0..73 and whose body, from
    // a NewStyles record, is bitmap 6 over y 73..253 -- one shape, two bitmaps, as the S9 windows are.
    constexpr int Bits = 15;
    BitWriter shape;
    shape.Byte(5);
    shape.Byte(0);
    shape.Unsigned(Bits, 5); // bounds
    shape.Signed(0, Bits);
    shape.Signed(2000, Bits);
    shape.Signed(0, Bits);
    shape.Signed(5060, Bits);
    shape.Byte(1);    // one fill style
    shape.Byte(0x41); // clipped bitmap
    shape.Byte(7);
    shape.Byte(0);
    shape.Byte(0x00); // identity matrix
    shape.Byte(0);    // no line styles
    shape.Unsigned(1, 4); // fill bits
    shape.Unsigned(0, 4); // line bits
    auto box = [&shape](std::int32_t top, std::int32_t height) {
        shape.Unsigned(0b11, 2); // edge, straight
        shape.Unsigned(Bits - 2, 4);
        shape.Unsigned(0b00, 2); // horizontal
        shape.Signed(2000, Bits);
        shape.Unsigned(0b11, 2);
        shape.Unsigned(Bits - 2, 4);
        shape.Unsigned(0b01, 2); // vertical
        shape.Signed(height, Bits);
        shape.Unsigned(0b11, 2);
        shape.Unsigned(Bits - 2, 4);
        shape.Unsigned(0b1, 1); // general
        shape.Signed(-2000, Bits);
        shape.Signed(-height, Bits);
        (void)top;
    };
    shape.Unsigned(0, 1); // style change: move to (0, 0), fill1 = 1
    shape.Unsigned(0b00101, 5);
    shape.Unsigned(Bits, 5);
    shape.Signed(0, Bits);
    shape.Signed(0, Bits);
    shape.Unsigned(1, 1);
    box(0, 1460);
    shape.Unsigned(0, 1); // style change: move to (0, 73 px), fill1 = 1, new styles
    shape.Unsigned(0b10101, 5);
    shape.Unsigned(Bits, 5);
    shape.Signed(0, Bits);
    shape.Signed(1460, Bits);
    shape.Unsigned(1, 1);
    shape.Byte(2);    // two fill styles: a solid colour, then bitmap 6
    shape.Byte(0x00);
    shape.Byte(10);
    shape.Byte(20);
    shape.Byte(30);
    shape.Byte(0x41);
    shape.Byte(6);
    shape.Byte(0);
    shape.Byte(0x00);
    shape.Byte(0);
    shape.Unsigned(2, 4);
    shape.Unsigned(0, 4);
    shape.Unsigned(0, 1); // fill1 = 2 (the bitmap)
    shape.Unsigned(0b00100, 5);
    shape.Unsigned(2, 2);
    box(1460, 3600);
    shape.Unsigned(0, 6); // end
    const std::vector<std::uint8_t> body = shape.Bytes();

    std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
    const auto tag = MakeTag(22, body);
    gfx.insert(gfx.end(), tag.begin(), tag.end());
    const auto end = MakeTag(0, {});
    gfx.insert(gfx.end(), end.begin(), end.end());
    const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
    gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
    gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);

    const ParsedGfxLayout parsed = ParseGfxLayout(gfx);
    REQUIRE(parsed.ok);
    REQUIRE(parsed.shapes.size() == 1);
    const GfxShape& parsedShape = parsed.shapes[0];
    CHECK(parsedShape.bounds.yMax == doctest::Approx(253.f));
    REQUIRE(parsedShape.bitmapFills.size() == 2);
    CHECK(parsedShape.bitmapFills[0].bitmapCharId == 7);
    REQUIRE(parsedShape.bitmapFills[0].hasExtent);
    CHECK(parsedShape.bitmapFills[0].extent.xMin == doctest::Approx(0.f));
    CHECK(parsedShape.bitmapFills[0].extent.yMin == doctest::Approx(0.f));
    CHECK(parsedShape.bitmapFills[0].extent.xMax == doctest::Approx(100.f));
    CHECK(parsedShape.bitmapFills[0].extent.yMax == doctest::Approx(73.f));
    CHECK(parsedShape.bitmapFills[1].bitmapCharId == 6);
    REQUIRE(parsedShape.bitmapFills[1].hasExtent);
    CHECK(parsedShape.bitmapFills[1].extent.yMin == doctest::Approx(73.f));
    CHECK(parsedShape.bitmapFills[1].extent.yMax == doctest::Approx(253.f));
    CHECK(parsedShape.bitmapFills[1].extent.xMax == doctest::Approx(100.f));
}

TEST_CASE("S9InterfaceImporter decodes synthetic ozg+ozd, hits content cache, and rejects escape/corrupt assets [data][season]")
{
    namespace fs = std::filesystem;
    const fs::path tempRoot = fs::temp_directory_path() / "hnmo_s9_importer_test";
    std::error_code ec;
    fs::remove_all(tempRoot, ec);
    const fs::path sourceRoot = tempRoot / "src";
    const fs::path gfxDir = sourceRoot / "Interface" / "GFx";
    const fs::path cacheRoot = tempRoot / "cache";
    fs::create_directories(gfxDir, ec);

    auto writeBytes = [](const fs::path& p, const std::vector<std::uint8_t>& bytes) {
        std::ofstream out(p, std::ios::binary | std::ios::trunc);
        REQUIRE(out.good());
        out.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
        out.flush();
        REQUIRE(out.good());
    };

    // Build synthetic 4x4 RGBA32 DDS (scaled to 3x2 by DefineExternalImage2)
    auto makeDds = [](std::uint8_t r, std::uint8_t g, std::uint8_t b, std::uint8_t a) {
        std::vector<std::uint8_t> dds(128 + 4 * 4 * 4, 0);
        dds[0] = 'D'; dds[1] = 'D'; dds[2] = 'S'; dds[3] = ' ';
        dds[4] = 124; dds[8] = 0x07; dds[9] = 0x10;
        dds[12] = 4; dds[16] = 4;
        dds[76] = 32; dds[80] = 0x41; dds[88] = 32;
        dds[92] = 0x00; dds[93] = 0x00; dds[94] = 0xFF; dds[95] = 0x00;
        dds[96] = 0x00; dds[97] = 0xFF; dds[98] = 0x00; dds[99] = 0x00;
        dds[100] = 0xFF; dds[101] = 0x00; dds[102] = 0x00; dds[103] = 0x00;
        dds[104] = 0x00; dds[105] = 0x00; dds[106] = 0x00; dds[107] = 0xFF;
        for (std::size_t i = 0; i < 16; ++i)
        {
            const std::size_t off = 128 + i * 4;
            dds[off + 0] = b;
            dds[off + 1] = g;
            dds[off + 2] = r;
            dds[off + 3] = a;
        }
        return dds;
    };

    auto makeGfx = [](const std::string& imageName) {
        std::vector<std::uint8_t> extBody;
        PushU16(extBody, 1);
        PushU16(extBody, 0);
        PushU16(extBody, 14);
        PushU16(extBody, 3); // gfxWidth
        PushU16(extBody, 2); // gfxHeight
        extBody.push_back(4);
        extBody.insert(extBody.end(), {'i', 'm', 'g', '1'});
        extBody.push_back(static_cast<std::uint8_t>(imageName.size()));
        extBody.insert(extBody.end(), imageName.begin(), imageName.end());
        auto tExt = MakeTag(1009, extBody);
        auto tEnd = MakeTag(0, {});

        std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
        gfx.insert(gfx.end(), tExt.begin(), tExt.end());
        gfx.insert(gfx.end(), tEnd.begin(), tEnd.end());
        const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
        gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
        gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
        gfx[6] = static_cast<std::uint8_t>((totalLen >> 16) & 0xFFu);
        gfx[7] = static_cast<std::uint8_t>((totalLen >> 24) & 0xFFu);
        return gfx;
    };

    const fs::path recipePath = tempRoot / "recipe.json";
    {
        std::ofstream rOut(recipePath, std::ios::binary | std::ios::trunc);
        rOut << R"({"schemaVersion":1,"recipeVersion":1,"gfxSubdir":"Interface/GFx","frames":[{"id":"MainFrame","ozgFile":"MainFrame.ozg"}]})";
    }

    writeBytes(gfxDir / "MainFrame.ozg", BmdModulusTest::Encrypt(0, 3, makeGfx("MainFrame1.dds")));
    writeBytes(gfxDir / "MainFrame1.ozd", BmdModulusTest::Encrypt(0, 3, makeDds(200, 100, 50, 255)));

    S9ImportOptions opts;
    opts.sourceRoot = sourceRoot;
    opts.cacheRoot = cacheRoot;
    opts.recipePath = recipePath;
    opts.realmId = "s9";

    const S9ImportResult first = ImportS9InterfaceAssets(opts);
    REQUIRE(first.ok);
    CHECK_FALSE(first.cacheHit);
    CHECK(first.convertedGfxCount == 1);
    CHECK(first.convertedPngCount == 1);
    CHECK(ValidateS9BundleManifest(first.bundleDir));
    const auto activeBundle = FindActiveS9BundleDir(cacheRoot, "s9");
    REQUIRE(activeBundle.has_value());
    CHECK(*activeBundle == first.bundleDir);
    CHECK(ResolveS9BundleTexture(*activeBundle, "MainFrame1.png").has_value());

    // Re-running with identical inputs hits cache
    const S9ImportResult second = ImportS9InterfaceAssets(opts);
    REQUIRE(second.ok);
    CHECK(second.cacheHit);
    CHECK(second.cacheKey == first.cacheKey);

    // Changing input bytes (even if mtime is kept or bumped) misses cache and produces a new key
    const auto origTime = fs::last_write_time(gfxDir / "MainFrame1.ozd");
    writeBytes(gfxDir / "MainFrame1.ozd", BmdModulusTest::Encrypt(0, 3, makeDds(10, 20, 30, 255)));
    fs::last_write_time(gfxDir / "MainFrame1.ozd", origTime, ec);
    const S9ImportResult third = ImportS9InterfaceAssets(opts);
    REQUIRE(third.ok);
    CHECK_FALSE(third.cacheHit);
    CHECK(third.cacheKey != first.cacheKey);

    // Tampered output fails manifest SHA-256 validation
    {
        std::ofstream tamper(*ResolveS9BundleTexture(third.bundleDir, "MainFrame1.png"), std::ios::binary | std::ios::app);
        tamper << "corrupt";
    }
    CHECK_FALSE(ValidateS9BundleManifest(third.bundleDir));
    CHECK_FALSE(FindActiveS9BundleDir(cacheRoot, "s9").has_value());

    // Path traversal inside DefineExternalImage2 is rejected
    writeBytes(gfxDir / "MainFrame.ozg", BmdModulusTest::Encrypt(0, 3, makeGfx("../escape.dds")));
    const S9ImportResult escaped = ImportS9InterfaceAssets(opts);
    CHECK_FALSE(escaped.ok);
    CHECK(escaped.errorCode == "path_traversal_rejected");

    fs::remove_all(tempRoot, ec);
}

TEST_CASE("EnsureS9BundleFromLocalOrHost isolates per host, updates digests, and serializes concurrent runs [data][season]")
{
    namespace fs = std::filesystem;
    const fs::path tempRoot = fs::temp_directory_path() / "hnmo_s9_host_isolation_test";
    std::error_code ec;
    fs::remove_all(tempRoot, ec);
    const fs::path cacheRoot = tempRoot / "cache";
    const fs::path recipePath = tempRoot / "recipe.json";
    fs::create_directories(tempRoot, ec);
    {
        std::ofstream rOut(recipePath, std::ios::binary | std::ios::trunc);
        rOut << R"({"schemaVersion":1,"recipeVersion":1,"gfxSubdir":"Interface/GFx","frames":[{"id":"MainFrame","ozgFile":"MainFrame.ozg"}]})";
    }

    auto makeDds = [](std::uint8_t r, std::uint8_t g, std::uint8_t b) {
        std::vector<std::uint8_t> dds(128 + 4 * 4 * 4, 0);
        dds[0] = 'D'; dds[1] = 'D'; dds[2] = 'S'; dds[3] = ' ';
        dds[4] = 124; dds[8] = 0x07; dds[9] = 0x10;
        dds[12] = 4; dds[16] = 4;
        dds[76] = 32; dds[80] = 0x41; dds[88] = 32;
        dds[92] = 0x00; dds[93] = 0x00; dds[94] = 0xFF; dds[95] = 0x00;
        dds[96] = 0x00; dds[97] = 0xFF; dds[98] = 0x00; dds[99] = 0x00;
        dds[100] = 0xFF; dds[101] = 0x00; dds[102] = 0x00; dds[103] = 0x00;
        dds[104] = 0x00; dds[105] = 0x00; dds[106] = 0x00; dds[107] = 0xFF;
        for (std::size_t i = 0; i < 16; ++i)
        {
            const std::size_t off = 128 + i * 4;
            dds[off + 0] = b;
            dds[off + 1] = g;
            dds[off + 2] = r;
            dds[off + 3] = 255;
        }
        return dds;
    };

    auto makeGfx = [](const std::string& imageName) {
        std::vector<std::uint8_t> extBody;
        PushU16(extBody, 1);
        PushU16(extBody, 0);
        PushU16(extBody, 14);
        PushU16(extBody, 3);
        PushU16(extBody, 2);
        extBody.push_back(4);
        extBody.insert(extBody.end(), {'i', 'm', 'g', '1'});
        extBody.push_back(static_cast<std::uint8_t>(imageName.size()));
        extBody.insert(extBody.end(), imageName.begin(), imageName.end());
        auto tExt = MakeTag(1009, extBody);
        auto tEnd = MakeTag(0, {});
        std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
        gfx.insert(gfx.end(), tExt.begin(), tExt.end());
        gfx.insert(gfx.end(), tEnd.begin(), tEnd.end());
        const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
        gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
        gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
        gfx[6] = static_cast<std::uint8_t>((totalLen >> 16) & 0xFFu);
        gfx[7] = static_cast<std::uint8_t>((totalLen >> 24) & 0xFFu);
        return gfx;
    };

    auto toStr = [](const std::vector<std::uint8_t>& v) {
        return std::string(reinterpret_cast<const char*>(v.data()), v.size());
    };

    MetadataEndpoint hostA;
    hostA.ok = true;
    hostA.scheme = WebScheme::Https;
    hostA.urlHost = "alpha.example";
    hostA.port = 443;

    MetadataEndpoint hostB;
    hostB.ok = true;
    hostB.scheme = WebScheme::Https;
    hostB.urlHost = "beta.example";
    hostB.port = 8443;

    std::string ozgA = toStr(BmdModulusTest::Encrypt(0, 3, makeGfx("HostImg.dds")));
    std::string ozdA1 = toStr(BmdModulusTest::Encrypt(0, 3, makeDds(10, 20, 30)));
    std::string ozdA2 = toStr(BmdModulusTest::Encrypt(0, 3, makeDds(40, 50, 60)));
    std::string ozdB = toStr(BmdModulusTest::Encrypt(0, 3, makeDds(200, 100, 10)));

    std::string activeOzdA = ozdA1;
    auto fetcher = [&](const std::string& url, long) -> HttpFetchResult {
        HttpFetchResult r;
        if (url.find("alpha.example:443") != std::string::npos)
        {
            if (url.ends_with("/MainFrame.ozg")) { r.ok = true; r.body = ozgA; }
            else if (url.ends_with("/hostimg.ozd")) { r.ok = true; r.body = activeOzdA; }
        }
        else if (url.find("beta.example:8443") != std::string::npos)
        {
            if (url.ends_with("/MainFrame.ozg")) { r.ok = true; r.body = ozgA; }
            else if (url.ends_with("/hostimg.ozd")) { r.ok = true; r.body = ozdB; }
        }
        return r;
    };

    const S9ImportResult resA1 = EnsureS9BundleFromLocalOrHostWithFetcher(&hostA, {}, cacheRoot, fetcher, recipePath);
    REQUIRE(resA1.ok);
    CHECK_FALSE(resA1.cacheHit);

    // Switching to Host B must NOT collide with Host A's active "s9" pointer
    const S9ImportResult resB = EnsureS9BundleFromLocalOrHostWithFetcher(&hostB, {}, cacheRoot, fetcher, recipePath);
    REQUIRE(resB.ok);
    CHECK(resB.cacheKey != resA1.cacheKey);
    CHECK(FindActiveS9BundleDir(cacheRoot, "s9").value() == resB.bundleDir);

    // Host A update produces a brand-new digest and updates active "s9"
    activeOzdA = ozdA2;
    const S9ImportResult resA2 = EnsureS9BundleFromLocalOrHostWithFetcher(&hostA, {}, cacheRoot, fetcher, recipePath);
    REQUIRE(resA2.ok);
    CHECK(resA2.cacheKey != resA1.cacheKey);
    CHECK(resA2.cacheKey != resB.cacheKey);
    CHECK(FindActiveS9BundleDir(cacheRoot, "s9").value() == resA2.bundleDir);

    // Host-scoped offline fallback reuses Host B's bundle only for Host B, and never leaks Host A's to Host C
    auto offlineFetcher = [](const std::string&, long) -> HttpFetchResult { return {}; };
    const S9ImportResult offlineB = EnsureS9BundleFromLocalOrHostWithFetcher(&hostB, {}, cacheRoot, offlineFetcher, recipePath);
    REQUIRE(offlineB.ok);
    CHECK(offlineB.cacheHit);
    CHECK(offlineB.cacheKey == resB.cacheKey);

    MetadataEndpoint hostC = hostB;
    hostC.urlHost = "gamma.example";
    const S9ImportResult offlineC = EnsureS9BundleFromLocalOrHostWithFetcher(&hostC, {}, cacheRoot, offlineFetcher, recipePath);
    CHECK_FALSE(offlineC.ok);

    // Concurrent calls for the same host serialize cleanly under ScopedFileLock
    S9ImportResult c1;
    S9ImportResult c2;
    std::thread t1([&]() { c1 = EnsureS9BundleFromLocalOrHostWithFetcher(&hostA, {}, cacheRoot, fetcher, recipePath); });
    std::thread t2([&]() { c2 = EnsureS9BundleFromLocalOrHostWithFetcher(&hostA, {}, cacheRoot, fetcher, recipePath); });
    t1.join();
    t2.join();
    REQUIRE(c1.ok);
    REQUIRE(c2.ok);
    CHECK(c1.cacheKey == resA2.cacheKey);
    CHECK(c2.cacheKey == resA2.cacheKey);

    fs::remove_all(tempRoot, ec);
}

TEST_CASE("EnsureS9BundleFromLocalOrHost rejects colons, Windows reserved device names, and staging escapes [data][season]")
{
    namespace fs = std::filesystem;
    using namespace GameLogic::SeasonNine;

    std::error_code ec;
    const fs::path tempRoot = fs::temp_directory_path() / "hnmo_s9_unsafe_filename_tests";
    fs::remove_all(tempRoot, ec);
    fs::create_directories(tempRoot, ec);
    const fs::path cacheRoot = tempRoot / "cache";

    MetadataEndpoint host;
    host.ok = true;
    host.scheme = WebScheme::Https;
    host.urlHost = "unsafe.example";
    host.port = 8443;

    auto makeExternalImgGfx = [](const std::string& imageName) {
        std::vector<std::uint8_t> extBody;
        PushU16(extBody, 1);
        PushU16(extBody, 0);
        PushU16(extBody, 14);
        PushU16(extBody, 3);
        PushU16(extBody, 2);
        extBody.push_back(4);
        extBody.insert(extBody.end(), {'i', 'm', 'g', '1'});
        extBody.push_back(static_cast<std::uint8_t>(imageName.size()));
        extBody.insert(extBody.end(), imageName.begin(), imageName.end());
        auto tExt = MakeTag(1009, extBody);
        auto tEnd = MakeTag(0, {});
        std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
        gfx.insert(gfx.end(), tExt.begin(), tExt.end());
        gfx.insert(gfx.end(), tEnd.begin(), tEnd.end());
        const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
        gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
        gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
        gfx[6] = static_cast<std::uint8_t>((totalLen >> 16) & 0xFFu);
        gfx[7] = static_cast<std::uint8_t>((totalLen >> 24) & 0xFFu);
        return gfx;
    };

    auto writeRecipe = [&](const std::string& ozgName) {
        const fs::path recipePath = tempRoot / "recipe.json";
        std::ofstream out(recipePath, std::ios::binary | std::ios::trunc);
        out << R"({"schemaVersion":1,"recipeVersion":2,"gfxSubdir":"Interface/GFx","frames":[{"id":"Evil","ozgFile":")"
            << ozgName << R"("}]})";
        return recipePath;
    };

    const std::vector<std::string> unsafeOzgNames = {
        "C:evil.ozg",
        "foo:bar.ozg",
        "CON.ozg",
        "nul.ozg",
        "com1.ozg",
        "LPT9.ozg",
        "bad*.ozg",
        "trail.",
        " lead.ozg",
    };

    for (const std::string& unsafeName : unsafeOzgNames)
    {
        CAPTURE(unsafeName);
        bool fetchedUnsafe = false;
        auto fetcher = [&](const std::string& url, long) -> HttpFetchResult {
            if (url.find(unsafeName) != std::string::npos)
                fetchedUnsafe = true;
            return {};
        };
        const fs::path recipePath = writeRecipe(unsafeName);
        const S9ImportResult res = EnsureS9BundleFromLocalOrHostWithFetcher(&host, {}, cacheRoot, fetcher, recipePath);
        CHECK_FALSE(res.ok);
        CHECK(res.errorCode == "unsafe_ozg_name");
        CHECK_FALSE(fetchedUnsafe);
    }

    // Valid .ozg whose embedded GFX externalImages references an unsafe .dds/.ozd filename.
    const std::vector<std::string> unsafeExternalNames = {
        "C:evil.dds",
        "AUX.dds",
        "prn.dds",
        "bad:ads.dds",
    };

    for (const std::string& extName : unsafeExternalNames)
    {
        CAPTURE(extName);
        const std::vector<std::uint8_t> encryptedOzg = BmdModulusTest::Encrypt(0, 3, makeExternalImgGfx(extName));
        bool fetchedEvilOzd = false;
        auto fetcher = [&](const std::string& url, long) -> HttpFetchResult {
            if (url.ends_with("/MainFrame.ozg"))
            {
                HttpFetchResult okRes;
                okRes.ok = true;
                okRes.body.assign(reinterpret_cast<const char*>(encryptedOzg.data()), encryptedOzg.size());
                return okRes;
            }
            fetchedEvilOzd = true;
            return {};
        };

        const fs::path recipePath = writeRecipe("MainFrame.ozg");
        const S9ImportResult res = EnsureS9BundleFromLocalOrHostWithFetcher(&host, {}, cacheRoot, fetcher, recipePath);
        CHECK_FALSE(res.ok);
        CHECK(res.errorCode == "unsafe_ozd_name");
        CHECK_FALSE(fetchedEvilOzd);
    }

    fs::remove_all(tempRoot, ec);
}

TEST_CASE("S9 interface importer waits past 5s for active cold import and shares concurrent EnsureS9Bundle")
{
    namespace fs = std::filesystem;
    std::error_code ec;
    const fs::path tempRoot = fs::temp_directory_path() / "hnmo_s9_pipeline_concurrent_test";
    fs::remove_all(tempRoot, ec);
    const fs::path sourceRoot = tempRoot / "source";
    const fs::path gfxDir = sourceRoot / "Interface" / "GFx";
    const fs::path cacheRoot = tempRoot / "cache";
    fs::create_directories(gfxDir, ec);
    REQUIRE(!ec);

    auto writeBytes = [](const fs::path& p, const std::vector<std::uint8_t>& bytes) {
        std::ofstream out(p, std::ios::binary | std::ios::trunc);
        REQUIRE(out.good());
        out.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
        REQUIRE(out.good());
    };

    auto makeDds = [](std::uint8_t r, std::uint8_t g, std::uint8_t b, std::uint8_t a) {
        std::vector<std::uint8_t> dds(128 + 4 * 4 * 4, 0);
        dds[0] = 'D'; dds[1] = 'D'; dds[2] = 'S'; dds[3] = ' ';
        dds[4] = 124; dds[8] = 0x07; dds[9] = 0x10;
        dds[12] = 4; dds[16] = 4;
        dds[76] = 32; dds[80] = 0x41; dds[88] = 32;
        dds[92] = 0x00; dds[93] = 0x00; dds[94] = 0xFF; dds[95] = 0x00;
        dds[96] = 0x00; dds[97] = 0xFF; dds[98] = 0x00; dds[99] = 0x00;
        dds[100] = 0xFF; dds[101] = 0x00; dds[102] = 0x00; dds[103] = 0x00;
        dds[104] = 0x00; dds[105] = 0x00; dds[106] = 0x00; dds[107] = 0xFF;
        for (std::size_t i = 0; i < 16; ++i)
        {
            const std::size_t off = 128 + i * 4;
            dds[off + 0] = b;
            dds[off + 1] = g;
            dds[off + 2] = r;
            dds[off + 3] = a;
        }
        return dds;
    };

    auto makeGfx = [](const std::string& imageName) {
        std::vector<std::uint8_t> extBody;
        PushU16(extBody, 1);
        PushU16(extBody, 0);
        PushU16(extBody, 14);
        PushU16(extBody, 3);
        PushU16(extBody, 2);
        extBody.push_back(4);
        extBody.insert(extBody.end(), {'i', 'm', 'g', '1'});
        extBody.push_back(static_cast<std::uint8_t>(imageName.size()));
        extBody.insert(extBody.end(), imageName.begin(), imageName.end());
        auto tExt = MakeTag(1009, extBody);
        auto tEnd = MakeTag(0, {});

        std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
        gfx.insert(gfx.end(), tExt.begin(), tExt.end());
        gfx.insert(gfx.end(), tEnd.begin(), tEnd.end());
        const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
        gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
        gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
        gfx[6] = static_cast<std::uint8_t>((totalLen >> 16) & 0xFFu);
        gfx[7] = static_cast<std::uint8_t>((totalLen >> 24) & 0xFFu);
        return gfx;
    };

    const fs::path recipePath = tempRoot / "recipe.json";
    {
        std::ofstream rOut(recipePath, std::ios::binary | std::ios::trunc);
        rOut << R"({"schemaVersion":1,"recipeVersion":1,"gfxSubdir":"Interface/GFx","frames":[{"id":"MainFrame","ozgFile":"MainFrame.ozg"}]})";
    }
    writeBytes(gfxDir / "MainFrame.ozg", BmdModulusTest::Encrypt(0, 3, makeGfx("MainFrame1.dds")));
    writeBytes(gfxDir / "MainFrame1.ozd", BmdModulusTest::Encrypt(0, 3, makeDds(100, 150, 200, 255)));

    S9ImportOptions opts;
    opts.sourceRoot = sourceRoot;
    opts.cacheRoot = cacheRoot;
    opts.recipePath = recipePath;
    opts.realmId = "s9";

    const S9ImportResult seed = ImportS9InterfaceAssets(opts);
    REQUIRE(seed.ok);

    // Reset published bundles/active while simulating an active cold import holding the key lock for >5s.
    fs::remove_all(cacheRoot / "bundles", ec);
    fs::remove_all(cacheRoot / "active", ec);
    const fs::path lockPath = cacheRoot / "locks" / (seed.cacheKey + ".lock");
    fs::create_directories(lockPath.parent_path(), ec);
    {
        std::ofstream lockFile(lockPath, std::ios::binary | std::ios::trunc);
        REQUIRE(lockFile.good());
    }

    std::thread holder([&]() {
        std::this_thread::sleep_for(std::chrono::milliseconds(5300));
        std::error_code remEc;
        fs::remove(lockPath, remEc);
    });
    const S9ImportResult waited = ImportS9InterfaceAssets(opts);
    holder.join();
    INFO("errorCode=" << waited.errorCode);
    REQUIRE(waited.ok);
    CHECK(waited.errorCode.empty());

    // Populate all DefaultS9Recipe frames and race 3 concurrent EnsureS9BundleFromLocalOrHost calls on a cold cache.
    const fs::path fullSource = tempRoot / "full_source";
    const fs::path fullGfx = fullSource / "Interface" / "GFx";
    const fs::path fullCache = tempRoot / "full_cache";
    fs::create_directories(fullGfx, ec);
    REQUIRE(!ec);
    writeBytes(fullGfx / "Shared1.ozd", BmdModulusTest::Encrypt(0, 3, makeDds(40, 80, 120, 255)));
    for (const auto& f : DefaultS9Recipe().frames)
    {
        writeBytes(fullGfx / f.ozgFile, BmdModulusTest::Encrypt(0, 3, makeGfx("Shared1.dds")));
    }

    std::vector<S9ImportResult> concurrentResults(3);
    std::vector<std::thread> workers;
    for (int i = 0; i < 3; ++i)
    {
        workers.emplace_back([&, i]() {
            concurrentResults[i] = EnsureS9BundleFromLocalOrHost(nullptr, fullSource, fullCache);
        });
    }
    for (auto& w : workers) w.join();
    for (const auto& r : concurrentResults)
    {
        INFO("concurrent errorCode=" << r.errorCode);
        CHECK(r.ok);
        CHECK(r.errorCode.empty());
        CHECK(ValidateS9BundleManifest(r.bundleDir));
    }

    fs::remove_all(tempRoot, ec);
}

TEST_CASE("EnsureS9BundleFromLocalOrHost reads layer-1 Data_S9 GFx from hnmo.pak with empty cache and no network [data][season]")
{
    namespace fs = std::filesystem;
    std::error_code ec;
    const fs::path tempRoot = fs::temp_directory_path() / "hnmo_s9_pak_importer_test";
    fs::remove_all(tempRoot, ec);
    const fs::path packedRoot = tempRoot / "packed_client";
    const fs::path cacheRoot = tempRoot / "empty_s9_cache";
    fs::create_directories(packedRoot / "Data", ec);
    REQUIRE(!ec);

    auto makeDds = [](std::uint8_t r, std::uint8_t g, std::uint8_t b, std::uint8_t a) {
        std::vector<std::uint8_t> dds = MakeDdsHeader(2, 2, 0x41u, 0u, 32u, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u);
        for (int i = 0; i < 4; ++i)
        {
            dds.push_back(b);
            dds.push_back(g);
            dds.push_back(r);
            dds.push_back(a);
        }
        return dds;
    };

    auto makeGfx = [](const std::string& imageName) {
        std::vector<std::uint8_t> extBody;
        PushU16(extBody, 1);
        PushU16(extBody, 0);
        PushU16(extBody, 14);
        PushU16(extBody, 3);
        PushU16(extBody, 2);
        extBody.push_back(4);
        extBody.insert(extBody.end(), {'i', 'm', 'g', '1'});
        extBody.push_back(static_cast<std::uint8_t>(imageName.size()));
        extBody.insert(extBody.end(), imageName.begin(), imageName.end());
        auto tExt = MakeTag(1009, extBody);
        auto tEnd = MakeTag(0, {});

        std::vector<std::uint8_t> gfx = {'G', 'F', 'X', 9, 0, 0, 0, 0, 0x00, 0x00, 0x1E, 0x01, 0x00};
        gfx.insert(gfx.end(), tExt.begin(), tExt.end());
        gfx.insert(gfx.end(), tEnd.begin(), tEnd.end());
        const std::uint32_t totalLen = static_cast<std::uint32_t>(gfx.size());
        gfx[4] = static_cast<std::uint8_t>(totalLen & 0xFFu);
        gfx[5] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
        gfx[6] = static_cast<std::uint8_t>((totalLen >> 16) & 0xFFu);
        gfx[7] = static_cast<std::uint8_t>((totalLen >> 24) & 0xFFu);
        return gfx;
    };

    const fs::path recipePath = tempRoot / "recipe.json";
    {
        std::ofstream rOut(recipePath, std::ios::binary | std::ios::trunc);
        rOut << R"({"schemaVersion":1,"recipeVersion":1,"gfxSubdir":"Interface/GFx","frames":[{"id":"MainFrame","ozgFile":"MainFrame.ozg"}]})";
    }

    const std::vector<std::uint8_t> ozgBytes = BmdModulusTest::Encrypt(0, 3, makeGfx("MainFrame1.dds"));
    const std::vector<std::uint8_t> ozdBytes = BmdModulusTest::Encrypt(0, 3, makeDds(64, 128, 192, 255));

    struct ScopedPak
    {
        explicit ScopedPak(Data::SeasonData::HnmoPak pak, const fs::path& root)
        {
            Data::SeasonData::SetPakForTests(std::move(pak));
            Data::SeasonData::SetPakRootForTests(root);
        }
        ~ScopedPak() { Data::SeasonData::ResetPakForTests(); }
    };

    {
        ScopedPak pakGuard(
            Data::SeasonData::HnmoPak::CreateFromLayer1EntriesForTests({
                {"data/interface/gfx/mainframe.ozg", ozgBytes},
                {"data/interface/gfx/mainframe1.ozd", ozdBytes},
            }),
            packedRoot);

        // Loose Data_S9 does not exist in packedRoot; cacheRoot is empty; endpoint is nullptr.
        REQUIRE_FALSE(fs::exists(packedRoot / "Data_S9"));
        const S9ImportResult imported = EnsureS9BundleFromLocalOrHostWithFetcher(
            nullptr, packedRoot / "Data_S9", cacheRoot, nullptr, recipePath);
        INFO("pak import errorCode=" << imported.errorCode);
        REQUIRE(imported.ok);
        CHECK(imported.errorCode.empty());
        CHECK(ValidateS9BundleManifest(imported.bundleDir));
        CHECK(imported.convertedGfxCount == 1);
        CHECK(imported.convertedPngCount == 1);
        CHECK(ResolveS9BundleTexture(imported.bundleDir, "MainFrame1.png").has_value());

        // A Data_S9 folder an older installation left behind has another picture: the pak's look is used.
        const fs::path oldGfx = packedRoot / "Data_S9" / "Interface" / "GFx";
        fs::create_directories(oldGfx, ec);
        REQUIRE(!ec);
        const auto write = [](const fs::path& file, const std::vector<std::uint8_t>& bytes) {
            std::ofstream(file, std::ios::binary)
                .write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
        };
        write(oldGfx / "MainFrame.ozg", ozgBytes);
        write(oldGfx / "MainFrame1.ozd", BmdModulusTest::Encrypt(0, 3, makeDds(1, 2, 3, 255)));
        const S9ImportResult again = EnsureS9BundleFromLocalOrHostWithFetcher(
            nullptr, packedRoot / "Data_S9", tempRoot / "cache_with_leftover", nullptr, recipePath);
        INFO("import beside leftovers errorCode=" << again.errorCode);
        REQUIRE(again.ok);
        CHECK(again.cacheKey == imported.cacheKey);
        fs::remove_all(packedRoot / "Data_S9", ec);
        REQUIRE(!ec);
    }

    {
        // Missing S9 interface assets in both disk and pak must fail with an error code (not silent success).
        const fs::path emptyCache = tempRoot / "empty_cache_missing";
        ScopedPak emptyPak(Data::SeasonData::HnmoPak::CreateFromLayeredKeysForTests({}, {}), packedRoot);
        const S9ImportResult missing = EnsureS9BundleFromLocalOrHostWithFetcher(
            nullptr, packedRoot / "Data_S9", emptyCache, nullptr, recipePath);
        CHECK_FALSE(missing.ok);
        CHECK_FALSE(missing.errorCode.empty());
    }

    fs::remove_all(tempRoot, ec);
}
