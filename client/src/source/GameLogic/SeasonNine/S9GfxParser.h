#pragma once

#include <cstdint>
#include <span>
#include <string>
#include <vector>

namespace GameLogic::SeasonNine
{
inline constexpr std::size_t kMaxGfxTags = 10000;
inline constexpr std::size_t kMaxGfxSpriteDepth = 16;
inline constexpr std::size_t kMaxGfxStringBytes = 4096;

struct GfxRect
{
    float xMin = 0.0f;
    float yMin = 0.0f;
    float xMax = 0.0f;
    float yMax = 0.0f;
};

struct GfxMatrix
{
    float sx = 1.0f;
    float sy = 1.0f;
    float r0 = 0.0f;
    float r1 = 0.0f;
    float tx = 0.0f; // pixels
    float ty = 0.0f; // pixels
};

struct GfxExternalImage
{
    std::uint16_t charId = 0;
    std::uint16_t imgFormat = 0;
    std::uint16_t gfxWidth = 0;
    std::uint16_t gfxHeight = 0;
    std::string exportName;
    std::string fileName;
};

// A part of an external image that shapes fill with as a bitmap of its own (DefineSubImage): a frame
// whose bitmaps are one atlas names each of them so, by its corners in the atlas's pixels.
struct GfxSubImage
{
    std::uint16_t charId = 0;
    std::uint16_t imageCharId = 0;
    std::uint16_t x1 = 0;
    std::uint16_t y1 = 0;
    std::uint16_t x2 = 0;
    std::uint16_t y2 = 0;
};

struct GfxShapeFill
{
    std::uint16_t bitmapCharId = 0;
    GfxMatrix matrix;
    bool isBitmap = false;
    bool smoothed = false;
    bool repeat = false;
    // Where the shape's edges draw this fill, in the shape's pixels; unset when no edge uses it.
    bool hasExtent = false;
    GfxRect extent;
};

struct GfxShape
{
    std::uint16_t charId = 0;
    GfxRect bounds;
    // Every bitmap fill, from the shape's first style array and from each later NewStyles record.
    std::vector<GfxShapeFill> bitmapFills;
};

struct GfxPlacement
{
    std::uint16_t depth = 0;
    std::uint16_t charId = 0;
    std::uint16_t clipDepth = 0;
    std::string name;
    GfxMatrix matrix;
    std::uint16_t alphaMul = 256; // 256 = 1.0
    bool hasMatrix = false;
    bool hasDropShadow = false;
    // The timeline frame (1-based) the placement happens on, and whether it puts a new character at
    // its depth (false: it only moves or recolours the one already there).
    std::uint16_t frame = 1;
    bool hasCharacter = false;
};

// A RemoveObject on a sprite's timeline: `depth` is empty from `frame` on.
struct GfxRemoval
{
    std::uint16_t depth = 0;
    std::uint16_t frame = 1;
};

struct GfxFrameLabel
{
    std::uint16_t frame = 1;
    std::string name;
};

struct GfxSprite
{
    std::uint16_t charId = 0;
    std::uint16_t frameCount = 0;
    std::vector<GfxPlacement> placements;
    std::vector<GfxRemoval> removals;
    std::vector<GfxFrameLabel> labels;
};

// A text field (DefineEditText): its box in its own pixels, and how its words are set. The text
// itself is the frame script's, at run time, so only the layout is kept.
struct GfxEditText
{
    std::uint16_t charId = 0;
    GfxRect bounds;
    float fontHeight = 0.0f; // pixels; 0 when the field names no font
    std::uint8_t align = 0;  // 0 left, 1 right, 2 center, 3 justify
    float leftMargin = 0.0f; // pixels
    float rightMargin = 0.0f;
    float leading = 0.0f;    // extra pixels between lines
    bool multiline = false;
    bool wordWrap = false;
    bool hasColor = false;
    std::uint32_t color = 0; // 0xRRGGBBAA
};

struct GfxScalingGrid
{
    std::uint16_t charId = 0;
    GfxRect splitter;
};

struct ParsedGfxLayout
{
    bool ok = false;
    std::uint8_t version = 0;
    GfxRect canvasRect; // pixels
    float fps = 0.0f;
    std::uint16_t frameCount = 0;
    bool usesClientTtfFallback = false;
    std::vector<GfxExternalImage> externalImages;
    std::vector<GfxSubImage> subImages;
    std::vector<GfxShape> shapes;
    std::vector<GfxSprite> sprites;
    std::vector<GfxScalingGrid> scalingGrids;
    std::vector<GfxEditText> editTexts;
    std::vector<GfxPlacement> rootPlacements;
    std::string errorCode;
};

// Parses an uncompressed Scaleform GFX (or FWS) buffer into declarative layout structures.
// Never executes ActionScript (DoAction/DoInitAction tags are skipped).
ParsedGfxLayout ParseGfxLayout(std::span<const std::uint8_t> gfxBytes);
} // namespace GameLogic::SeasonNine
