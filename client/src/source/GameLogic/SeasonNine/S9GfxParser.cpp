#include "GameLogic/SeasonNine/S9GfxParser.h"

#include <algorithm>
#include <cstring>

namespace GameLogic::SeasonNine
{
namespace
{
class ByteReader
{
public:
    explicit ByteReader(std::span<const std::uint8_t> data) : m_data(data) {}

    [[nodiscard]] std::size_t Pos() const { return m_pos; }
    [[nodiscard]] std::size_t Remaining() const { return m_data.size() - m_pos; }
    [[nodiscard]] bool Ok() const { return m_ok; }

    void Fail() { m_ok = false; }

    std::uint8_t ReadU8()
    {
        if (Remaining() < 1) { m_ok = false; return 0; }
        return m_data[m_pos++];
    }

    std::uint16_t ReadU16()
    {
        if (Remaining() < 2) { m_ok = false; return 0; }
        const std::uint16_t v = static_cast<std::uint16_t>(m_data[m_pos]) |
                                (static_cast<std::uint16_t>(m_data[m_pos + 1]) << 8);
        m_pos += 2;
        return v;
    }

    std::uint32_t ReadU32()
    {
        if (Remaining() < 4) { m_ok = false; return 0; }
        const std::uint32_t v = static_cast<std::uint32_t>(m_data[m_pos]) |
                                (static_cast<std::uint32_t>(m_data[m_pos + 1]) << 8) |
                                (static_cast<std::uint32_t>(m_data[m_pos + 2]) << 16) |
                                (static_cast<std::uint32_t>(m_data[m_pos + 3]) << 24);
        m_pos += 4;
        return v;
    }

    std::span<const std::uint8_t> ReadSpan(std::size_t count)
    {
        if (Remaining() < count) { m_ok = false; return {}; }
        auto s = m_data.subspan(m_pos, count);
        m_pos += count;
        return s;
    }

    std::string ReadCString()
    {
        std::string s;
        while (m_pos < m_data.size())
        {
            const char ch = static_cast<char>(m_data[m_pos++]);
            if (ch == '\0')
            {
                return s;
            }
            if (s.size() >= kMaxGfxStringBytes)
            {
                m_ok = false;
                return {};
            }
            s.push_back(ch);
        }
        m_ok = false;
        return {};
    }

    std::string ReadLenStringU8()
    {
        const std::uint8_t len = ReadU8();
        if (!m_ok || Remaining() < len) { m_ok = false; return {}; }
        auto sp = ReadSpan(len);
        std::string s(reinterpret_cast<const char*>(sp.data()), sp.size());
        if (!s.empty() && s.back() == '\0')
        {
            s.pop_back();
        }
        return s;
    }

    void Skip(std::size_t n)
    {
        if (Remaining() < n) { m_ok = false; return; }
        m_pos += n;
    }

private:
    std::span<const std::uint8_t> m_data;
    std::size_t m_pos = 0;
    bool m_ok = true;
};

class BitReader
{
public:
    explicit BitReader(std::span<const std::uint8_t> data) : m_data(data) {}

    std::uint32_t ReadUB(int bits)
    {
        std::uint32_t val = 0;
        for (int i = 0; i < bits; ++i)
        {
            if (m_bitPos == 0)
            {
                if (m_bytePos >= m_data.size()) { m_ok = false; return 0; }
                m_cur = m_data[m_bytePos++];
            }
            val = (val << 1u) | ((m_cur >> (7 - m_bitPos)) & 1u);
            m_bitPos = (m_bitPos + 1) & 7;
        }
        return val;
    }

    std::int32_t ReadSB(int bits)
    {
        if (bits == 0) return 0;
        const std::uint32_t u = ReadUB(bits);
        if (!m_ok) return 0;
        const std::uint32_t signBit = 1u << (bits - 1);
        if ((u & signBit) != 0)
        {
            return static_cast<std::int32_t>(u | (~0u << bits));
        }
        return static_cast<std::int32_t>(u);
    }

    float ReadFB(int bits)
    {
        return static_cast<float>(ReadSB(bits)) / 65536.0f;
    }

    void Align()
    {
        m_bitPos = 0;
    }

    [[nodiscard]] std::size_t BytePos() const { return m_bytePos; }
    [[nodiscard]] bool Ok() const { return m_ok; }

private:
    std::span<const std::uint8_t> m_data;
    std::size_t m_bytePos = 0;
    std::uint8_t m_cur = 0;
    int m_bitPos = 0;
    bool m_ok = true;
};

GfxRect ReadRect(ByteReader& r)
{
    BitReader br(r.ReadSpan(r.Remaining()));
    // Wait: ReadRect only consumes ceil((5 + 4*nbits)/8) bytes, so read from current pos without advancing r first.
    (void)br;
    return {};
}

bool ReadRectFromSpan(std::span<const std::uint8_t> data, std::size_t& consumed, GfxRect& outRect)
{
    BitReader br(data);
    const int nbits = static_cast<int>(br.ReadUB(5));
    const std::int32_t xMin = br.ReadSB(nbits);
    const std::int32_t xMax = br.ReadSB(nbits);
    const std::int32_t yMin = br.ReadSB(nbits);
    const std::int32_t yMax = br.ReadSB(nbits);
    br.Align();
    if (!br.Ok()) return false;
    consumed = br.BytePos();
    outRect.xMin = static_cast<float>(xMin) / 20.0f;
    outRect.xMax = static_cast<float>(xMax) / 20.0f;
    outRect.yMin = static_cast<float>(yMin) / 20.0f;
    outRect.yMax = static_cast<float>(yMax) / 20.0f;
    return true;
}

// DefineEditText (SWF 4+): id, bounds, two flag bytes, then the optional parts its flags announce.
bool ParseEditText(std::span<const std::uint8_t> body, GfxEditText& out)
{
    if (body.size() < 3)
        return false;
    out.charId = static_cast<std::uint16_t>(body[0]) | (static_cast<std::uint16_t>(body[1]) << 8);
    std::size_t rc = 0;
    if (!ReadRectFromSpan(body.subspan(2), rc, out.bounds))
        return false;
    ByteReader r(body.subspan(2 + rc));
    const std::uint8_t flags1 = r.ReadU8();
    const std::uint8_t flags2 = r.ReadU8();
    const bool hasText = (flags1 & 0x80u) != 0;
    out.wordWrap = (flags1 & 0x40u) != 0;
    out.multiline = (flags1 & 0x20u) != 0;
    out.hasColor = (flags1 & 0x04u) != 0;
    const bool hasMaxLength = (flags1 & 0x02u) != 0;
    const bool hasFont = (flags1 & 0x01u) != 0;
    const bool hasFontClass = (flags2 & 0x80u) != 0;
    const bool hasLayout = (flags2 & 0x20u) != 0;
    if (hasFont)
        (void)r.ReadU16(); // font id
    if (hasFontClass)
        (void)r.ReadCString();
    if (hasFont || hasFontClass)
        out.fontHeight = static_cast<float>(r.ReadU16()) / 20.0f;
    if (out.hasColor)
    {
        const std::uint32_t red = r.ReadU8(), green = r.ReadU8(), blue = r.ReadU8(), alpha = r.ReadU8();
        out.color = (red << 24) | (green << 16) | (blue << 8) | alpha;
    }
    if (hasMaxLength)
        (void)r.ReadU16();
    if (hasLayout)
    {
        out.align = r.ReadU8();
        out.leftMargin = static_cast<float>(r.ReadU16()) / 20.0f;
        out.rightMargin = static_cast<float>(r.ReadU16()) / 20.0f;
        (void)r.ReadU16(); // indent
        out.leading = static_cast<float>(static_cast<std::int16_t>(r.ReadU16())) / 20.0f;
    }
    (void)hasText; // the variable name and initial text follow; the script writes the words
    return r.Ok();
}

bool ReadMatrixFromSpan(std::span<const std::uint8_t> data, std::size_t& consumed, GfxMatrix& outMat)
{
    BitReader br(data);
    if (br.ReadUB(1) != 0)
    {
        const int nScale = static_cast<int>(br.ReadUB(5));
        outMat.sx = br.ReadFB(nScale);
        outMat.sy = br.ReadFB(nScale);
    }
    if (br.ReadUB(1) != 0)
    {
        const int nRot = static_cast<int>(br.ReadUB(5));
        outMat.r0 = br.ReadFB(nRot);
        outMat.r1 = br.ReadFB(nRot);
    }
    const int nTrans = static_cast<int>(br.ReadUB(5));
    outMat.tx = static_cast<float>(br.ReadSB(nTrans)) / 20.0f;
    outMat.ty = static_cast<float>(br.ReadSB(nTrans)) / 20.0f;
    br.Align();
    if (!br.Ok()) return false;
    consumed = br.BytePos();
    return true;
}

bool ReadCxformAlphaFromSpan(std::span<const std::uint8_t> data, std::size_t& consumed, std::uint16_t& outAlphaMul)
{
    BitReader br(data);
    const bool hasAdd = br.ReadUB(1) != 0;
    const bool hasMul = br.ReadUB(1) != 0;
    const int nbits = static_cast<int>(br.ReadUB(4));
    outAlphaMul = 256;
    if (hasMul)
    {
        (void)br.ReadSB(nbits);
        (void)br.ReadSB(nbits);
        (void)br.ReadSB(nbits);
        const std::int32_t a = br.ReadSB(nbits);
        outAlphaMul = static_cast<std::uint16_t>(a < 0 ? 0 : (a > 256 ? 256 : a));
    }
    if (hasAdd)
    {
        (void)br.ReadSB(nbits);
        (void)br.ReadSB(nbits);
        (void)br.ReadSB(nbits);
        (void)br.ReadSB(nbits);
    }
    br.Align();
    if (!br.Ok()) return false;
    consumed = br.BytePos();
    return true;
}

bool ParseFillStyleArray(ByteReader& r, std::uint16_t shapeTag, std::vector<GfxShapeFill>& outFills)
{
    std::uint16_t count = r.ReadU8();
    if (!r.Ok()) return false;
    if (count == 0xFF && shapeTag >= 22)
    {
        count = r.ReadU16();
        if (!r.Ok()) return false;
    }

    for (std::uint16_t i = 0; i < count; ++i)
    {
        const std::uint8_t fillType = r.ReadU8();
        if (!r.Ok()) return false;
        if (fillType == 0x00) // solid
        {
            r.Skip(shapeTag >= 32 ? 4u : 3u);
        }
        else if (fillType == 0x10 || fillType == 0x12 || fillType == 0x13) // gradient
        {
            std::size_t mc = 0;
            GfxMatrix gm;
            if (!ReadMatrixFromSpan(r.ReadSpan(r.Remaining()), mc, gm))
            {
                return false;
            }
            // Rewind unused tail: ReadSpan consumed all remaining, so parse gradients from subspan carefully:
            return true; // gradient fills don't reference bitmaps; stop safely on gradient shapes if encountered
        }
        else if (fillType >= 0x40 && fillType <= 0x43) // bitmap
        {
            const std::uint16_t charId = r.ReadU16();
            if (!r.Ok()) return false;
            // Read matrix at current pos
            const std::size_t rem = r.Remaining();
            auto tail = r.ReadSpan(rem);
            std::size_t mc = 0;
            GfxMatrix gm;
            if (!ReadMatrixFromSpan(tail, mc, gm))
            {
                return false;
            }
            // Advance only mc bytes: create new reader on tail.subspan(mc) by returning? Better: pass span!
            // Keep it exact via recursion or helper — let's use a local sub-reader below.
            (void)charId;
            return false;
        }
        else
        {
            return false;
        }
        if (!r.Ok()) return false;
    }
    return true;
}

// `styleToFill`, when given, gets one entry per fill style: its index in `outFills`, or -1 for a fill
// that is not a bitmap.
bool ParseFillStyleArraySpan(std::span<const std::uint8_t> data, std::size_t& pos, std::uint16_t shapeTag,
                             std::vector<GfxShapeFill>& outFills, std::vector<int>* styleToFill = nullptr)
{
    if (pos >= data.size()) return false;
    std::uint16_t count = data[pos++];
    if (count == 0xFF && shapeTag >= 22)
    {
        if (pos + 2 > data.size()) return false;
        count = static_cast<std::uint16_t>(data[pos]) | (static_cast<std::uint16_t>(data[pos + 1]) << 8);
        pos += 2;
    }

    for (std::uint16_t i = 0; i < count; ++i)
    {
        if (pos >= data.size()) return false;
        const std::uint8_t fillType = data[pos++];
        if (styleToFill != nullptr)
            styleToFill->push_back(fillType >= 0x40 && fillType <= 0x43 ? static_cast<int>(outFills.size()) : -1);
        if (fillType == 0x00)
        {
            const std::size_t colorBytes = (shapeTag >= 32) ? 4u : 3u;
            if (pos + colorBytes > data.size()) return false;
            pos += colorBytes;
        }
        else if (fillType == 0x10 || fillType == 0x12 || fillType == 0x13)
        {
            std::size_t mc = 0;
            GfxMatrix gm;
            if (!ReadMatrixFromSpan(data.subspan(pos), mc, gm)) return false;
            pos += mc;
            if (pos >= data.size()) return false;
            const std::uint8_t numStops = data[pos++] & 0x0Fu;
            const std::size_t stopBytes = static_cast<std::size_t>(numStops) * (1u + (shapeTag >= 32 ? 4u : 3u));
            if (pos + stopBytes > data.size()) return false;
            pos += stopBytes;
            if (fillType == 0x13)
            {
                if (pos + 2 > data.size()) return false;
                pos += 2;
            }
        }
        else if (fillType >= 0x40 && fillType <= 0x43)
        {
            if (pos + 2 > data.size()) return false;
            const std::uint16_t charId = static_cast<std::uint16_t>(data[pos]) |
                                         (static_cast<std::uint16_t>(data[pos + 1]) << 8);
            pos += 2;
            std::size_t mc = 0;
            GfxMatrix gm;
            if (!ReadMatrixFromSpan(data.subspan(pos), mc, gm)) return false;
            pos += mc;

            GfxShapeFill fill;
            fill.isBitmap = true;
            fill.bitmapCharId = charId;
            fill.matrix = gm;
            fill.repeat = (fillType == 0x40 || fillType == 0x42);
            fill.smoothed = (fillType == 0x40 || fillType == 0x41);
            outFills.push_back(fill);
        }
        else
        {
            return false;
        }
    }
    return true;
}

bool SkipLineStyleArraySpan(std::span<const std::uint8_t> data, std::size_t& pos, std::uint16_t shapeTag)
{
    if (pos >= data.size()) return false;
    std::size_t count = data[pos++];
    if (count == 0xFF && shapeTag >= 22)
    {
        if (pos + 2 > data.size()) return false;
        count = static_cast<std::size_t>(data[pos]) | (static_cast<std::size_t>(data[pos + 1]) << 8);
        pos += 2;
    }
    const std::size_t bytes = count * (2u + (shapeTag >= 32 ? 4u : 3u));
    if (pos + bytes > data.size()) return false;
    pos += bytes;
    return true;
}

// The shape's edges, read only for where each bitmap fill is drawn: a fill's extent is the box of the
// edges that use it (a curve counts its control point). Fills from the records' NewStyles are added to
// shape.bitmapFills. `styleToFill` maps the first style array, already read from `pos` on.
void ParseShapeRecords(std::span<const std::uint8_t> data, std::size_t pos, std::uint16_t shapeTag, GfxShape& shape,
                       std::vector<int> styleToFill)
{
    constexpr std::size_t MaxRecords = 200000;
    if (!SkipLineStyleArraySpan(data, pos, shapeTag) || pos >= data.size())
        return;
    BitReader bits(data.subspan(pos));
    int fillBits = static_cast<int>(bits.ReadUB(4));
    int lineBits = static_cast<int>(bits.ReadUB(4));
    std::int32_t x = 0;
    std::int32_t y = 0;
    std::uint32_t fill0 = 0;
    std::uint32_t fill1 = 0;
    auto grow = [&](std::uint32_t style, std::int32_t px, std::int32_t py) {
        if (style == 0 || style > styleToFill.size() || styleToFill[style - 1] < 0)
            return;
        GfxShapeFill& fill = shape.bitmapFills[static_cast<std::size_t>(styleToFill[style - 1])];
        const float fx = static_cast<float>(px) / 20.0f;
        const float fy = static_cast<float>(py) / 20.0f;
        if (!fill.hasExtent)
        {
            fill.extent = {fx, fy, fx, fy};
            fill.hasExtent = true;
            return;
        }
        fill.extent.xMin = std::min(fill.extent.xMin, fx);
        fill.extent.yMin = std::min(fill.extent.yMin, fy);
        fill.extent.xMax = std::max(fill.extent.xMax, fx);
        fill.extent.yMax = std::max(fill.extent.yMax, fy);
    };
    auto edgePoint = [&](std::int32_t px, std::int32_t py) {
        grow(fill0, px, py);
        grow(fill1, px, py);
    };
    for (std::size_t record = 0; record < MaxRecords && bits.Ok(); ++record)
    {
        if (bits.ReadUB(1) == 0)
        {
            const std::uint32_t flags = bits.ReadUB(5);
            if (flags == 0 || !bits.Ok())
                return; // EndShapeRecord
            if ((flags & 0x01u) != 0)
            {
                const int n = static_cast<int>(bits.ReadUB(5));
                x = bits.ReadSB(n);
                y = bits.ReadSB(n);
            }
            if ((flags & 0x02u) != 0)
                fill0 = bits.ReadUB(fillBits);
            if ((flags & 0x04u) != 0)
                fill1 = bits.ReadUB(fillBits);
            if ((flags & 0x08u) != 0)
                (void)bits.ReadUB(lineBits);
            if ((flags & 0x10u) != 0 && shapeTag >= 22)
            {
                bits.Align();
                std::size_t at = pos + bits.BytePos();
                styleToFill.clear();
                if (!ParseFillStyleArraySpan(data, at, shapeTag, shape.bitmapFills, &styleToFill) ||
                    !SkipLineStyleArraySpan(data, at, shapeTag) || at >= data.size())
                    return;
                pos = at;
                bits = BitReader(data.subspan(pos));
                fillBits = static_cast<int>(bits.ReadUB(4));
                lineBits = static_cast<int>(bits.ReadUB(4));
            }
            continue;
        }
        const bool straight = bits.ReadUB(1) != 0;
        const int n = static_cast<int>(bits.ReadUB(4)) + 2;
        const std::int32_t startX = x;
        const std::int32_t startY = y;
        if (straight)
        {
            if (bits.ReadUB(1) != 0)
            {
                x += bits.ReadSB(n);
                y += bits.ReadSB(n);
            }
            else if (bits.ReadUB(1) != 0)
                y += bits.ReadSB(n);
            else
                x += bits.ReadSB(n);
        }
        else // curved
        {
            x += bits.ReadSB(n);
            y += bits.ReadSB(n);
            edgePoint(x, y);
            x += bits.ReadSB(n);
            y += bits.ReadSB(n);
        }
        if (!bits.Ok())
            return;
        edgePoint(startX, startY);
        edgePoint(x, y);
    }
}

bool ParsePlaceObject(std::uint16_t tag, std::span<const std::uint8_t> body, GfxPlacement& outPlace)
{
    if (body.size() < 3) return false;
    std::size_t pos = 0;
    const std::uint8_t flags = body[pos++];
    std::uint8_t flags2 = 0;
    if (tag == 70) // PlaceObject3
    {
        if (pos >= body.size()) return false;
        flags2 = body[pos++];
    }
    if (pos + 2 > body.size()) return false;
    outPlace.depth = static_cast<std::uint16_t>(body[pos]) | (static_cast<std::uint16_t>(body[pos + 1]) << 8);
    pos += 2;

    if ((flags & 0x02u) != 0) // HasCharacter
    {
        if (pos + 2 > body.size()) return false;
        outPlace.charId = static_cast<std::uint16_t>(body[pos]) | (static_cast<std::uint16_t>(body[pos + 1]) << 8);
        outPlace.hasCharacter = true;
        pos += 2;
    }
    if ((flags & 0x04u) != 0) // HasMatrix
    {
        std::size_t mc = 0;
        if (!ReadMatrixFromSpan(body.subspan(pos), mc, outPlace.matrix)) return false;
        pos += mc;
        outPlace.hasMatrix = true;
    }
    if ((flags & 0x08u) != 0) // HasColorTransform
    {
        std::size_t cc = 0;
        if (!ReadCxformAlphaFromSpan(body.subspan(pos), cc, outPlace.alphaMul)) return false;
        pos += cc;
    }
    if ((flags & 0x10u) != 0) // HasRatio
    {
        if (pos + 2 > body.size()) return false;
        pos += 2;
    }
    if ((flags & 0x20u) != 0) // HasName
    {
        while (pos < body.size() && body[pos] != 0)
        {
            if (outPlace.name.size() < kMaxGfxStringBytes)
            {
                outPlace.name.push_back(static_cast<char>(body[pos]));
            }
            ++pos;
        }
        if (pos < body.size()) ++pos;
    }
    if ((flags & 0x40u) != 0) // HasClipDepth
    {
        if (pos + 2 > body.size()) return false;
        outPlace.clipDepth = static_cast<std::uint16_t>(body[pos]) | (static_cast<std::uint16_t>(body[pos + 1]) << 8);
        pos += 2;
    }
    if (tag == 70 && (flags2 & 0x01u) != 0) // HasFilterList
    {
        if (pos < body.size() && body[pos] > 0)
        {
            outPlace.hasDropShadow = true;
        }
    }
    return true;
}

bool ParseTagStream(std::span<const std::uint8_t> stream, ParsedGfxLayout& layout, std::vector<GfxPlacement>& placements,
                    std::size_t spriteDepth, GfxSprite* sprite = nullptr)
{
    std::uint16_t frame = 1;
    if (spriteDepth > kMaxGfxSpriteDepth)
    {
        layout.errorCode = "gfx_sprite_depth_exceeded";
        return false;
    }

    std::size_t pos = 0;
    std::size_t tagCount = 0;
    while (pos + 2 <= stream.size())
    {
        if (++tagCount > kMaxGfxTags)
        {
            layout.errorCode = "gfx_tag_limit_exceeded";
            return false;
        }
        const std::uint16_t tagAndLen = static_cast<std::uint16_t>(stream[pos]) |
                                        (static_cast<std::uint16_t>(stream[pos + 1]) << 8);
        pos += 2;
        const std::uint16_t tag = tagAndLen >> 6;
        std::uint32_t len = tagAndLen & 0x3Fu;
        if (len == 0x3Fu)
        {
            if (pos + 4 > stream.size()) { layout.errorCode = "gfx_truncated_long_tag"; return false; }
            len = static_cast<std::uint32_t>(stream[pos]) |
                  (static_cast<std::uint32_t>(stream[pos + 1]) << 8) |
                  (static_cast<std::uint32_t>(stream[pos + 2]) << 16) |
                  (static_cast<std::uint32_t>(stream[pos + 3]) << 24);
            pos += 4;
        }
        if (len > stream.size() - pos)
        {
            layout.errorCode = "gfx_tag_len_out_of_bounds";
            return false;
        }
        std::span<const std::uint8_t> body = stream.subspan(pos, len);
        pos += len;

        if (tag == 0) // End
        {
            return true;
        }
        if (tag == 1) // ShowFrame
        {
            if (frame < 0xFFFFu)
                ++frame;
            continue;
        }
        if ((tag == 5 || tag == 28) && sprite != nullptr) // RemoveObject / RemoveObject2
        {
            const std::size_t at = tag == 5 ? 2u : 0u;
            if (body.size() >= at + 2)
                sprite->removals.push_back(
                    {static_cast<std::uint16_t>(body[at] | (static_cast<std::uint16_t>(body[at + 1]) << 8)), frame});
            continue;
        }
        if (tag == 43 && sprite != nullptr) // FrameLabel
        {
            ByteReader r(body);
            std::string name = r.ReadCString();
            if (r.Ok() && !name.empty())
                sprite->labels.push_back({frame, std::move(name)});
            continue;
        }
        if (tag == 1009) // DefineExternalImage2
        {
            ByteReader r(body);
            GfxExternalImage img;
            img.charId = r.ReadU16();
            (void)r.ReadU16(); // upper 16 bits of 32-bit characterId / reserved in Scaleform GFx DefineExternalImage2
            img.imgFormat = r.ReadU16();
            img.gfxWidth = r.ReadU16();
            img.gfxHeight = r.ReadU16();
            img.exportName = r.ReadLenStringU8();
            img.fileName = r.ReadLenStringU8();
            if (!r.Ok()) { layout.errorCode = "gfx_bad_external_image2"; return false; }
            layout.externalImages.push_back(std::move(img));
        }
        else if (tag == 1008) // DefineSubImage
        {
            ByteReader r(body);
            GfxSubImage sub;
            sub.charId = r.ReadU16();
            sub.imageCharId = r.ReadU16();
            sub.x1 = r.ReadU16();
            sub.y1 = r.ReadU16();
            sub.x2 = r.ReadU16();
            sub.y2 = r.ReadU16();
            if (!r.Ok() || sub.x2 <= sub.x1 || sub.y2 <= sub.y1)
            {
                layout.errorCode = "gfx_bad_sub_image";
                return false;
            }
            layout.subImages.push_back(sub);
        }
        else if (tag == 2 || tag == 22 || tag == 32) // DefineShape / 2 / 3
        {
            if (body.size() < 4) { layout.errorCode = "gfx_bad_shape"; return false; }
            GfxShape shape;
            shape.charId = static_cast<std::uint16_t>(body[0]) | (static_cast<std::uint16_t>(body[1]) << 8);
            std::size_t rc = 0;
            if (!ReadRectFromSpan(body.subspan(2), rc, shape.bounds))
            {
                layout.errorCode = "gfx_bad_shape_rect";
                return false;
            }
            std::size_t sp = 2 + rc;
            std::vector<int> styleToFill;
            if (ParseFillStyleArraySpan(body, sp, tag, shape.bitmapFills, &styleToFill))
                ParseShapeRecords(body, sp, tag, shape, std::move(styleToFill));
            layout.shapes.push_back(std::move(shape));
        }
        else if (tag == 39) // DefineSprite
        {
            if (body.size() < 4) { layout.errorCode = "gfx_bad_sprite"; return false; }
            GfxSprite sprite;
            sprite.charId = static_cast<std::uint16_t>(body[0]) | (static_cast<std::uint16_t>(body[1]) << 8);
            sprite.frameCount = static_cast<std::uint16_t>(body[2]) | (static_cast<std::uint16_t>(body[3]) << 8);
            if (!ParseTagStream(body.subspan(4), layout, sprite.placements, spriteDepth + 1, &sprite))
            {
                return false;
            }
            layout.sprites.push_back(std::move(sprite));
        }
        else if (tag == 26 || tag == 70) // PlaceObject2 / PlaceObject3
        {
            GfxPlacement p;
            if (ParsePlaceObject(tag, body, p))
            {
                p.frame = frame;
                placements.push_back(std::move(p));
            }
        }
        else if (tag == 78) // DefineScalingGrid
        {
            if (body.size() >= 3)
            {
                GfxScalingGrid sg;
                sg.charId = static_cast<std::uint16_t>(body[0]) | (static_cast<std::uint16_t>(body[1]) << 8);
                std::size_t rc = 0;
                if (ReadRectFromSpan(body.subspan(2), rc, sg.splitter))
                {
                    layout.scalingGrids.push_back(std::move(sg));
                }
            }
        }
        else if (tag == 37) // DefineEditText
        {
            GfxEditText text;
            if (ParseEditText(body, text))
                layout.editTexts.push_back(std::move(text));
        }
        else if (tag == 71) // ImportAssets2
        {
            ByteReader r(body);
            const std::string swfUrl = r.ReadCString();
            if (swfUrl.find("gfxfontlib") != std::string::npos)
            {
                layout.usesClientTtfFallback = true;
            }
        }
    }
    return true;
}
} // namespace

ParsedGfxLayout ParseGfxLayout(std::span<const std::uint8_t> gfxBytes)
{
    ParsedGfxLayout layout;
    if (gfxBytes.size() < 12)
    {
        layout.errorCode = "gfx_too_small";
        return layout;
    }
    const bool isGfx = gfxBytes[0] == 'G' && gfxBytes[1] == 'F' && gfxBytes[2] == 'X';
    const bool isFws = gfxBytes[0] == 'F' && gfxBytes[1] == 'W' && gfxBytes[2] == 'S';
    if (!isGfx && !isFws)
    {
        layout.errorCode = "gfx_bad_magic";
        return layout;
    }
    layout.version = gfxBytes[3];
    if (layout.version < 6 || layout.version > 10)
    {
        layout.errorCode = "gfx_unsupported_version";
        return layout;
    }
    const std::uint32_t declaredLen = static_cast<std::uint32_t>(gfxBytes[4]) |
                                      (static_cast<std::uint32_t>(gfxBytes[5]) << 8) |
                                      (static_cast<std::uint32_t>(gfxBytes[6]) << 16) |
                                      (static_cast<std::uint32_t>(gfxBytes[7]) << 24);
    if (declaredLen > gfxBytes.size() || declaredLen < 12)
    {
        layout.errorCode = "gfx_length_mismatch";
        return layout;
    }

    std::size_t rc = 0;
    if (!ReadRectFromSpan(gfxBytes.subspan(8, declaredLen - 8), rc, layout.canvasRect))
    {
        layout.errorCode = "gfx_bad_frame_rect";
        return layout;
    }
    const std::size_t hdrEnd = 8 + rc;
    if (hdrEnd + 4 > declaredLen)
    {
        layout.errorCode = "gfx_truncated_header";
        return layout;
    }
    const std::uint16_t fpsFixed = static_cast<std::uint16_t>(gfxBytes[hdrEnd]) |
                                   (static_cast<std::uint16_t>(gfxBytes[hdrEnd + 1]) << 8);
    layout.fps = static_cast<float>(fpsFixed) / 256.0f;
    layout.frameCount = static_cast<std::uint16_t>(gfxBytes[hdrEnd + 2]) |
                        (static_cast<std::uint16_t>(gfxBytes[hdrEnd + 3]) << 8);

    if (!ParseTagStream(gfxBytes.subspan(hdrEnd + 4, declaredLen - (hdrEnd + 4)), layout, layout.rootPlacements, 0))
    {
        return layout;
    }

    layout.ok = true;
    return layout;
}
} // namespace GameLogic::SeasonNine
