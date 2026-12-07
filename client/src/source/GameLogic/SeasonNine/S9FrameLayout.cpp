#include "GameLogic/SeasonNine/S9FrameLayout.h"

#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <charconv>
#include <cmath>

namespace GameLogic::SeasonNine
{
namespace
{
using json = nlohmann::json;
using Matrix = S9FrameLayout::Matrix;

// A sprite nested deeper than this is a malformed (or cyclic) layout, not a real frame.
constexpr int MaxNesting = 32;
// The importer keeps bitmap fill matrices in SWF units: 20 per image pixel.
constexpr float FillUnitsPerPixel = 20.f;
// A fill's bitmap id for a solid colour fill the importer could not name.
constexpr int NoBitmap = 0xFFFF;

float Number(const json& object, const char* key, float fallback = 0.f)
{
    const auto it = object.find(key);
    return it != object.end() && it->is_number() ? it->get<float>() : fallback;
}

int Integer(const json& object, const char* key, int fallback = 0)
{
    const auto it = object.find(key);
    return it != object.end() && it->is_number_integer() ? it->get<int>() : fallback;
}

std::string Text(const json& object, const char* key)
{
    const auto it = object.find(key);
    return it != object.end() && it->is_string() ? it->get<std::string>() : std::string();
}

const json& Array(const json& object, const char* key)
{
    static const json empty = json::array();
    const auto it = object.find(key);
    return it != object.end() && it->is_array() ? *it : empty;
}

Matrix ReadMatrix(const json& object)
{
    Matrix m;
    const auto it = object.find("matrix");
    if (it == object.end() || !it->is_object())
        return m;
    m.sx = Number(*it, "sx", 1.f);
    m.sy = Number(*it, "sy", 1.f);
    m.r0 = Number(*it, "r0");
    m.r1 = Number(*it, "r1");
    m.tx = Number(*it, "tx");
    m.ty = Number(*it, "ty");
    return m;
}

bool Flag(const json& object, const char* key, bool fallback)
{
    const auto it = object.find(key);
    return it != object.end() && it->is_boolean() ? it->get<bool>() : fallback;
}

S9FrameLayout::Placement ReadPlacement(const json& object)
{
    S9FrameLayout::Placement p;
    p.depth = Integer(object, "depth");
    p.charId = Integer(object, "charId");
    p.name = Text(object, "name");
    p.matrix = ReadMatrix(object);
    // An importer before frames were kept: every placement is a new character on frame 1.
    p.frame = std::max(1, Integer(object, "frame", 1));
    p.hasCharacter = Flag(object, "hasCharacter", p.charId != 0);
    p.hasMatrix = Flag(object, "hasMatrix", true);
    p.clipDepth = Integer(object, "clipDepth");
    return p;
}

// SWF order: x' = sx*x + r1*y + tx, y' = r0*x + sy*y + ty.
Matrix Multiply(const Matrix& a, const Matrix& b)
{
    Matrix m;
    m.sx = a.sx * b.sx + a.r1 * b.r0;
    m.r1 = a.sx * b.r1 + a.r1 * b.sy;
    m.r0 = a.r0 * b.sx + a.sy * b.r0;
    m.sy = a.r0 * b.r1 + a.sy * b.sy;
    m.tx = a.sx * b.tx + a.r1 * b.ty + a.tx;
    m.ty = a.r0 * b.tx + a.sy * b.ty + a.ty;
    return m;
}

void TransformBox(const Matrix& m, float xMin, float yMin, float xMax, float yMax, float& x0, float& y0, float& x1,
                  float& y1)
{
    const float xs[] = {xMin, xMax, xMin, xMax};
    const float ys[] = {yMin, yMin, yMax, yMax};
    x0 = y0 = INFINITY;
    x1 = y1 = -INFINITY;
    for (int i = 0; i < 4; ++i)
    {
        const float x = m.sx * xs[i] + m.r1 * ys[i] + m.tx;
        const float y = m.r0 * xs[i] + m.sy * ys[i] + m.ty;
        x0 = std::min(x0, x);
        y0 = std::min(y0, y);
        x1 = std::max(x1, x);
        y1 = std::max(y1, y);
    }
}

std::vector<std::string_view> Split(std::string_view text, char separator)
{
    std::vector<std::string_view> parts;
    while (true)
    {
        const size_t at = text.find(separator);
        const std::string_view part = text.substr(0, at);
        if (!part.empty())
            parts.push_back(part);
        if (at == std::string_view::npos)
            return parts;
        text.remove_prefix(at + 1);
    }
}

bool Matches(const S9FrameLayout::Placement& placement, std::string_view component)
{
    if (component.size() > 1 && component.front() == '@')
    {
        int depth = -1;
        const auto* begin = component.data() + 1;
        const auto* end = component.data() + component.size();
        const auto [ptr, ec] = std::from_chars(begin, end, depth);
        return ec == std::errc() && ptr == end && placement.depth == depth;
    }
    return placement.name == component;
}

float Clamp(float value, float low, float high)
{
    return std::max(low, std::min(value, high));
}
} // namespace

std::optional<S9FrameLayout> S9FrameLayout::Parse(std::string_view text, std::string* error)
{
    const json document = json::parse(text.begin(), text.end(), nullptr, false);
    if (document.is_discarded() || !document.is_object())
    {
        if (error)
            *error = "invalid_json";
        return std::nullopt;
    }

    S9FrameLayout layout;
    if (const auto canvas = document.find("canvasRect"); canvas != document.end() && canvas->is_object())
    {
        layout.m_canvas.x = Number(*canvas, "xMin");
        layout.m_canvas.y = Number(*canvas, "yMin");
        layout.m_canvas.width = Number(*canvas, "xMax") - layout.m_canvas.x;
        layout.m_canvas.height = Number(*canvas, "yMax") - layout.m_canvas.y;
        layout.m_canvas.hasSize = layout.m_canvas.width > 0.f && layout.m_canvas.height > 0.f;
    }
    if (!layout.m_canvas.hasSize)
    {
        if (error)
            *error = "missing_canvas";
        return std::nullopt;
    }

    for (const json& root : Array(document, "rootPlacements"))
        if (root.is_object())
            layout.m_roots.push_back(ReadPlacement(root));
    std::stable_sort(layout.m_roots.begin(), layout.m_roots.end(),
                     [](const Placement& a, const Placement& b) { return a.depth < b.depth; });

    for (const json& sprite : Array(document, "sprites"))
    {
        if (!sprite.is_object())
            continue;
        Timeline timeline;
        timeline.frameCount = std::max(1, Integer(sprite, "frameCount", 1));
        for (const json& placement : Array(sprite, "placements"))
            if (placement.is_object())
                timeline.placements.push_back(ReadPlacement(placement));
        for (const json& removal : Array(sprite, "removals"))
            if (removal.is_object())
                timeline.removals.emplace_back(std::max(1, Integer(removal, "frame", 1)), Integer(removal, "depth"));
        for (const json& label : Array(sprite, "labels"))
            if (label.is_object() && !Text(label, "name").empty())
                timeline.labels.try_emplace(Text(label, "name"), std::max(1, Integer(label, "frame", 1)));
        const int charId = Integer(sprite, "charId");
        if (Array(sprite, "placements").empty() || Array(sprite, "placements").front().contains("frame"))
            layout.m_sprites[charId] = layout.DisplayList(timeline, 1);
        else
        {
            // No frames recorded: the first placement at each depth is frame 1.
            std::map<int, Placement> firstFrame;
            for (const Placement& p : timeline.placements)
                firstFrame.try_emplace(p.depth, p);
            auto& children = layout.m_sprites[charId];
            for (auto& [depth, placement] : firstFrame)
                children.push_back(std::move(placement));
        }
        layout.m_timelines[charId] = std::move(timeline);
    }

    for (const json& shape : Array(document, "shapes"))
    {
        if (!shape.is_object())
            continue;
        Shape s;
        if (const auto bounds = shape.find("bounds"); bounds != shape.end() && bounds->is_object())
        {
            s.xMin = Number(*bounds, "xMin");
            s.yMin = Number(*bounds, "yMin");
            s.xMax = Number(*bounds, "xMax");
            s.yMax = Number(*bounds, "yMax");
        }
        for (const json& fill : Array(shape, "bitmapFills"))
            if (fill.is_object())
            {
                Fill f{Integer(fill, "bitmapCharId", NoBitmap), ReadMatrix(fill)};
                if (const auto extent = fill.find("extent"); extent != fill.end() && extent->is_object())
                {
                    f.hasExtent = true;
                    f.xMin = Number(*extent, "xMin");
                    f.yMin = Number(*extent, "yMin");
                    f.xMax = Number(*extent, "xMax");
                    f.yMax = Number(*extent, "yMax");
                }
                s.fills.push_back(f);
            }
        layout.m_shapes[Integer(shape, "charId")] = std::move(s);
    }

    for (const json& image : Array(document, "externalImages"))
    {
        if (!image.is_object())
            continue;
        Image i{Text(image, "normalizedPng"), Integer(image, "gfxWidth"), Integer(image, "gfxHeight")};
        if (!i.png.empty() && i.width > 0 && i.height > 0)
            layout.m_images[Integer(image, "charId")] = std::move(i);
    }
    // Bitmaps that are parts of an image (an atlas): the image's png, at their own place in it.
    for (const json& sub : Array(document, "subImages"))
    {
        if (!sub.is_object())
            continue;
        const auto atlas = layout.m_images.find(Integer(sub, "imageCharId"));
        if (atlas == layout.m_images.end())
            continue;
        Image i{atlas->second.png, Integer(sub, "width"), Integer(sub, "height"), atlas->second.x + Integer(sub, "x"),
                atlas->second.y + Integer(sub, "y")};
        if (i.width > 0 && i.height > 0)
            layout.m_images[Integer(sub, "charId")] = std::move(i);
    }

    for (const json& grid : Array(document, "scalingGrids"))
    {
        if (!grid.is_object())
            continue;
        const auto splitter = grid.find("splitter");
        if (splitter == grid.end() || !splitter->is_object())
            continue;
        layout.m_grids[Integer(grid, "charId")] = {Number(*splitter, "xMin"), Number(*splitter, "yMin"),
                                                   Number(*splitter, "xMax"), Number(*splitter, "yMax")};
    }

    for (const json& text : Array(document, "editTexts"))
    {
        if (!text.is_object())
            continue;
        const auto bounds = text.find("bounds");
        if (bounds == text.end() || !bounds->is_object())
            continue;
        TextField t;
        t.xMin = Number(*bounds, "xMin");
        t.yMin = Number(*bounds, "yMin");
        t.xMax = Number(*bounds, "xMax");
        t.yMax = Number(*bounds, "yMax");
        t.fontHeight = Number(text, "fontHeight");
        t.align = Integer(text, "align");
        t.leftMargin = Number(text, "leftMargin");
        t.rightMargin = Number(text, "rightMargin");
        t.leading = Number(text, "leading");
        t.multiline = Flag(text, "multiline", false);
        if (t.xMax > t.xMin && t.yMax > t.yMin)
            layout.m_texts[Integer(text, "charId")] = t;
    }

    if (layout.m_roots.empty())
    {
        if (error)
            *error = "no_root_placements";
        return std::nullopt;
    }
    return layout;
}

std::vector<S9FrameLayout::Placement> S9FrameLayout::DisplayList(const Timeline& timeline, int frame) const
{
    std::map<int, Placement> list;
    size_t next = 0;
    for (int f = 1; f <= frame; ++f)
    {
        for (const auto& [removedAt, depth] : timeline.removals)
            if (removedAt == f)
                list.erase(depth);
        for (; next < timeline.placements.size() && timeline.placements[next].frame <= f; ++next)
        {
            const Placement& p = timeline.placements[next];
            const auto existing = list.find(p.depth);
            if (p.hasCharacter)
            {
                Placement placed = p;
                if (!p.hasMatrix && existing != list.end())
                    placed.matrix = existing->second.matrix;
                if (placed.name.empty() && existing != list.end() && existing->second.charId == p.charId)
                    placed.name = existing->second.name;
                list[p.depth] = std::move(placed);
            }
            else if (existing != list.end())
            {
                if (p.hasMatrix)
                    existing->second.matrix = p.matrix;
                if (p.clipDepth != 0)
                    existing->second.clipDepth = p.clipDepth;
                if (!p.name.empty())
                    existing->second.name = p.name;
            }
        }
    }
    std::vector<Placement> out;
    out.reserve(list.size());
    for (auto& [depth, placement] : list)
        out.push_back(std::move(placement));
    return out;
}

const std::vector<S9FrameLayout::Placement>* S9FrameLayout::Children(int charId) const
{
    const auto it = m_sprites.find(charId);
    return it != m_sprites.end() ? &it->second : nullptr;
}

std::optional<S9FrameLayout::Node> S9FrameLayout::Resolve(std::string_view path) const
{
    const auto components = Split(path, '/');
    if (components.empty())
        return std::nullopt;

    Node node;
    const std::vector<Placement>* level = &m_roots;
    int container = -1;
    for (const std::string_view component : components)
    {
        if (level == nullptr)
            return std::nullopt;
        const auto found = std::find_if(level->begin(), level->end(),
                                        [component](const Placement& p) { return Matches(p, component); });
        if (found == level->end())
            return std::nullopt;
        node.world = node.placement != nullptr ? Multiply(node.world, found->matrix) : found->matrix;
        const auto grid = m_grids.find(container);
        node.grid = grid != m_grids.end() ? &grid->second : nullptr;
        node.placement = &*found;
        container = found->charId;
        level = Children(found->charId);
    }
    return node;
}

void S9FrameLayout::Bounds(const Node& node, int depthLeft, bool texts, bool& any, float& x0, float& y0, float& x1,
                           float& y1) const
{
    if (depthLeft <= 0)
        return;
    const int charId = node.placement->charId;
    if (const auto shape = m_shapes.find(charId); shape != m_shapes.end())
    {
        float a, b, c, d;
        TransformBox(node.world, shape->second.xMin, shape->second.yMin, shape->second.xMax, shape->second.yMax, a, b,
                     c, d);
        x0 = any ? std::min(x0, a) : a;
        y0 = any ? std::min(y0, b) : b;
        x1 = any ? std::max(x1, c) : c;
        y1 = any ? std::max(y1, d) : d;
        any = true;
        return;
    }
    if (const auto text = m_texts.find(charId); texts && text != m_texts.end())
    {
        // A text field: its own box (it draws no bitmap, but its words go there).
        float a, b, c, d;
        TransformBox(node.world, text->second.xMin, text->second.yMin, text->second.xMax, text->second.yMax, a, b, c,
                     d);
        x0 = any ? std::min(x0, a) : a;
        y0 = any ? std::min(y0, b) : b;
        x1 = any ? std::max(x1, c) : c;
        y1 = any ? std::max(y1, d) : d;
        any = true;
        return;
    }
    if (const auto* children = Children(charId))
        for (const Placement& child : *children)
            Bounds({&child, Multiply(node.world, child.matrix), nullptr}, depthLeft - 1, texts, any, x0, y0, x1, y1);
}

std::optional<S9Rect> S9FrameLayout::Find(std::string_view path) const
{
    const auto node = Resolve(path);
    if (!node)
        return std::nullopt;
    bool any = false;
    float x0 = 0.f, y0 = 0.f, x1 = 0.f, y1 = 0.f;
    Bounds(*node, MaxNesting, false, any, x0, y0, x1, y1);
    // Nothing drawn: a text field (or a component around one) is the box its words take.
    if (!any)
        Bounds(*node, MaxNesting, true, any, x0, y0, x1, y1);
    if (!any)
        return S9Rect{node->world.tx, node->world.ty, 0.f, 0.f, false};
    return S9Rect{x0, y0, x1 - x0, y1 - y0, true};
}

std::optional<S9TextStyle> S9FrameLayout::TextStyle(std::string_view path) const
{
    const auto node = Resolve(path);
    if (!node)
        return std::nullopt;
    auto style = [this](const Node& at) -> std::optional<S9TextStyle> {
        const auto text = m_texts.find(at.placement->charId);
        if (text == m_texts.end())
            return std::nullopt;
        const TextField& t = text->second;
        const float scaleY = std::sqrt(at.world.r0 * at.world.r0 + at.world.sy * at.world.sy);
        const float scaleX = std::sqrt(at.world.sx * at.world.sx + at.world.r1 * at.world.r1);
        S9TextStyle out;
        out.fontHeight = t.fontHeight * scaleY;
        out.align = t.align;
        out.leftMargin = t.leftMargin * scaleX;
        out.rightMargin = t.rightMargin * scaleX;
        out.leading = t.leading * scaleY;
        out.multiline = t.multiline;
        float x0, y0, x1, y1;
        TransformBox(at.world, t.xMin, t.yMin, t.xMax, t.yMax, x0, y0, x1, y1);
        out.box = {x0, y0, x1 - x0, y1 - y0, true};
        return out;
    };
    // The field itself, or the component's own one directly inside it (a label's, a text input's or a
    // button's "textField"; not an item slot's count field, which only says how many).
    if (auto own = style(*node))
        return own;
    if (const auto* children = Children(node->placement->charId))
        for (const Placement& child : *children)
            if (child.name == "textField")
                if (auto inner = style({&child, Multiply(node->world, child.matrix), nullptr}))
                    return inner;
    return std::nullopt;
}

std::string S9FrameLayout::AnchorPath(std::string_view root, std::string_view part)
{
    if (!part.empty() && part.front() == '/')
        return std::string(part.substr(1));
    std::string path(root);
    if (!path.empty() && !part.empty())
        path += '/';
    path += part;
    return path;
}

std::optional<S9Rect> S9FrameLayout::FindAnchor(std::string_view root, std::string_view spec) const
{
    const auto parts = Split(spec, '+');
    if (parts.empty())
        return Find(root);

    std::optional<S9Rect> united;
    for (const std::string_view part : parts)
    {
        const auto rect = Find(AnchorPath(root, part));
        if (!rect)
            return std::nullopt;
        if (!united)
        {
            united = rect;
            continue;
        }
        const float x0 = std::min(united->x, rect->x);
        const float y0 = std::min(united->y, rect->y);
        const float x1 = std::max(united->x + united->width, rect->x + rect->width);
        const float y1 = std::max(united->y + united->height, rect->y + rect->height);
        united = S9Rect{x0, y0, x1 - x0, y1 - y0, united->hasSize || rect->hasSize};
    }
    return united;
}

void S9FrameLayout::Collect(const Node& node, int depthLeft, const std::set<std::string>& hidden,
                            std::vector<S9ArtPiece>& out) const
{
    if (depthLeft <= 0 || (!node.placement->name.empty() && hidden.count(node.placement->name) != 0) ||
        (m_hiddenAt != nullptr && m_hiddenAt->count(node.placement) != 0))
        return;
    const int charId = node.placement->charId;
    if (const auto found = m_shapes.find(charId); found != m_shapes.end())
    {
        const Shape& shape = found->second;
        for (const Fill& fill : shape.fills)
        {
            const auto image = m_images.find(fill.bitmapId);
            if (fill.bitmapId == NoBitmap || image == m_images.end())
                continue;
            S9ArtPiece piece;
            piece.png = image->second.png;
            piece.imageWidth = image->second.width;
            piece.imageHeight = image->second.height;
            piece.imageX = image->second.x;
            piece.imageY = image->second.y;
            // The fill's own part of the shape (a window body and its header are one shape, each drawn
            // with its own bitmap), else the whole shape.
            const float left = fill.hasExtent ? fill.xMin : shape.xMin;
            const float top = fill.hasExtent ? fill.yMin : shape.yMin;
            const float right = fill.hasExtent ? fill.xMax : shape.xMax;
            const float bottom = fill.hasExtent ? fill.yMax : shape.yMax;
            if (right - left <= 0.f || bottom - top <= 0.f)
                continue;
            float x0, y0, x1, y1;
            TransformBox(node.world, left, top, right, bottom, x0, y0, x1, y1);
            piece.rect = {x0, y0, x1 - x0, y1 - y0, true};

            const float w = static_cast<float>(piece.imageWidth);
            const float h = static_cast<float>(piece.imageHeight);
            const float pixelX = std::abs(fill.matrix.sx) / FillUnitsPerPixel;
            const float pixelY = std::abs(fill.matrix.sy) / FillUnitsPerPixel;
            const float shapeW = right - left;
            const float shapeH = bottom - top;
            if (node.grid != nullptr)
            {
                // A scale-9 sprite: its corners keep their size, its middle stretches.
                const float px = pixelX > 0.f ? pixelX : 1.f;
                const float py = pixelY > 0.f ? pixelY : 1.f;
                piece.insetLeft = Clamp((node.grid->xMin - left) / px, 0.f, (w - 1.f) / 2.f);
                piece.insetRight = Clamp((right - node.grid->xMax) / px, 0.f, (w - 1.f) / 2.f);
                piece.insetTop = Clamp((node.grid->yMin - top) / py, 0.f, (h - 1.f) / 2.f);
                piece.insetBottom = Clamp((bottom - node.grid->yMax) / py, 0.f, (h - 1.f) / 2.f);
            }
            else
            {
                // A clipped bitmap smaller than its shape: past its far edge the last row or column
                // repeats, as the player drew it.
                if (w * pixelX < shapeW - 0.5f)
                    piece.insetLeft = w - 1.f;
                if (h * pixelY < shapeH - 0.5f)
                    piece.insetTop = h - 1.f;
            }
            piece.nineSlice = piece.insetLeft > 0.f || piece.insetTop > 0.f || piece.insetRight > 0.f ||
                              piece.insetBottom > 0.f;
            out.push_back(std::move(piece));
        }
        return;
    }
    if (const auto* children = Children(charId))
    {
        const auto grid = m_grids.find(charId);
        for (const Placement& child : *children)
            Collect({&child, Multiply(node.world, child.matrix), grid != m_grids.end() ? &grid->second : nullptr},
                    depthLeft - 1, hidden, out);
    }
}

std::vector<S9ArtPiece> S9FrameLayout::Art(std::string_view path, const std::set<std::string>& hidden) const
{
    std::vector<S9ArtPiece> pieces;
    const auto node = Resolve(path);
    if (!node)
        return pieces;
    // An entry with a '/' is a path under `path`: that one element, named or not ("mcCharacter/@71").
    std::set<const Placement*> hiddenAt;
    for (const std::string& entry : hidden)
        if (entry.find('/') != std::string::npos || (!entry.empty() && entry.front() == '@'))
            if (const auto at = Resolve(std::string(path) + "/" + entry))
                hiddenAt.insert(at->placement);
    m_hiddenAt = &hiddenAt;
    Collect(*node, MaxNesting, hidden, pieces);
    m_hiddenAt = nullptr;
    return pieces;
}

std::vector<std::string> S9FrameLayout::ChildPaths(std::string_view path) const
{
    std::vector<std::string> paths;
    const auto node = Resolve(path);
    if (!node)
        return paths;
    if (const auto* children = Children(node->placement->charId))
        for (const Placement& child : *children)
            paths.push_back(child.name.empty() ? "@" + std::to_string(child.depth) : child.name);
    return paths;
}

std::map<std::string, std::vector<S9ArtPiece>> S9FrameLayout::States(std::string_view path,
                                                                     const std::vector<std::string>& labels) const
{
    std::map<std::string, std::vector<S9ArtPiece>> states;
    const auto node = Resolve(path);
    if (!node)
        return states;
    const auto timeline = m_timelines.find(node->placement->charId);
    if (timeline == m_timelines.end())
        return states;
    const auto grid = m_grids.find(node->placement->charId);
    for (const std::string& label : labels)
    {
        const auto frame = timeline->second.labels.find(label);
        if (frame == timeline->second.labels.end())
            continue;
        std::vector<S9ArtPiece> pieces;
        for (const Placement& child : DisplayList(timeline->second, frame->second))
            Collect({&child, Multiply(node->world, child.matrix), grid != m_grids.end() ? &grid->second : nullptr},
                    MaxNesting - 1, {}, pieces);
        states.emplace(label, std::move(pieces));
    }
    return states;
}

std::optional<S9FrameLayout::GaugeArt> S9FrameLayout::Gauge(std::string_view path) const
{
    const auto node = Resolve(path);
    if (!node)
        return std::nullopt;
    const auto timeline = m_timelines.find(node->placement->charId);
    if (timeline == m_timelines.end() || timeline->second.frameCount < 2)
        return std::nullopt;
    const auto grid = m_grids.find(node->placement->charId);
    const Grid* childGrid = grid != m_grids.end() ? &grid->second : nullptr;

    // A frame's bitmaps with the depth of the child that draws them, split by whether a mask (a
    // placement with a clip depth) covers them; the masks themselves draw nothing.
    using Layered = std::vector<std::pair<int, S9ArtPiece>>;
    auto collect = [&](int frame, Layered& open, Layered& masked) {
        int maskedUpTo = 0;
        for (const Placement& child : DisplayList(timeline->second, frame))
        {
            if (child.clipDepth > 0)
            {
                maskedUpTo = std::max(maskedUpTo, child.clipDepth);
                continue;
            }
            std::vector<S9ArtPiece> pieces;
            Collect({&child, Multiply(node->world, child.matrix), childGrid}, MaxNesting - 1, {}, pieces);
            for (S9ArtPiece& piece : pieces)
                (child.depth <= maskedUpTo ? masked : open).emplace_back(child.depth, std::move(piece));
        }
    };
    Layered back, maskedFirst, openLast, fill;
    collect(1, back, maskedFirst);
    collect(timeline->second.frameCount, openLast, fill);
    auto same = [](const S9ArtPiece& a, const S9ArtPiece& b) {
        return a.png == b.png && std::abs(a.rect.x - b.rect.x) < 0.5f && std::abs(a.rect.y - b.rect.y) < 0.5f &&
               std::abs(a.rect.width - b.rect.width) < 0.5f && std::abs(a.rect.height - b.rect.height) < 0.5f;
    };
    for (auto& [depth, piece] : openLast)
        if (std::none_of(back.begin(), back.end(), [&](const auto& b) { return same(piece, b.second); }))
            fill.emplace_back(depth, std::move(piece));
    if (fill.empty())
        return std::nullopt;

    // What the first frame draws above the fill (a bar's frame over its growing bar) goes in front.
    int fillDepth = fill.front().first;
    for (const auto& [depth, piece] : fill)
        fillDepth = std::min(fillDepth, depth);
    GaugeArt gauge;
    for (auto& [depth, piece] : back)
        (depth > fillDepth ? gauge.front : gauge.back).push_back(std::move(piece));
    for (auto& [depth, piece] : fill)
        gauge.fill.push_back(std::move(piece));
    return gauge;
}

float FitTextFontSize(float fieldSize, float fontSize, float width, float room, float minimum)
{
    if (fieldSize <= 0.f || fontSize <= 0.f || width <= 0.f || room <= 0.f)
        return fieldSize;
    // A text's width grows with its font size: what it measures at the field's own size.
    const float widthAtField = width * fieldSize / fontSize;
    if (widthAtField <= room)
        return fieldSize;
    return std::max(std::min(minimum, fieldSize), fieldSize * room / widthAtField);
}

S9TextStyle TextLine(const S9TextStyle& field, int line, int lines, float gutter)
{
    S9TextStyle out = field;
    if (lines <= 0 || line < 0 || line >= lines)
        return out;
    const float inner = std::max(0.f, field.box.height - 2.f * gutter);
    const float height = inner / static_cast<float>(lines);
    out.box.y = field.box.y + gutter + height * static_cast<float>(line) - gutter;
    out.box.height = height + 2.f * gutter;
    out.multiline = false;
    out.leading = 0.f;
    // A line takes about 1.2 of its font size.
    if (out.fontHeight > 0.f)
        out.fontHeight = std::min(out.fontHeight, std::floor(height / 1.2f));
    return out;
}

LabelAndNumber SplitLabelAndNumber(std::string_view text)
{
    size_t start = text.size();
    while (start > 0 && (std::isdigit(static_cast<unsigned char>(text[start - 1])) || text[start - 1] == ',' || text[start - 1] == '.'))
        --start;
    while (start < text.size() && !std::isdigit(static_cast<unsigned char>(text[start])))
        ++start; // a leading separator belongs to the label's side
    if (start == text.size())
        return {std::string(text), {}};
    std::string_view label = text.substr(0, start);
    while (!label.empty() && (label.back() == ' ' || label.back() == ':'))
        label.remove_suffix(1);
    return {std::string(label), std::string(text.substr(start))};
}

LabelAndNumber SplitLabelAndValue(std::string_view text)
{
    while (!text.empty() && text.back() == ' ')
        text.remove_suffix(1);
    const size_t colon = text.find(':');
    if (colon == std::string_view::npos)
        return SplitLabelAndNumber(text);
    std::string_view label = text.substr(0, colon);
    std::string_view value = text.substr(colon + 1);
    while (!label.empty() && label.back() == ' ')
        label.remove_suffix(1);
    while (!value.empty() && value.front() == ' ')
        value.remove_prefix(1);
    while (!value.empty() && value.back() == ' ')
        value.remove_suffix(1);
    return {std::string(label), std::string(value)};
}

float SnapToHalfPixel(float value)
{
    return std::round(value * 2.f) / 2.f;
}

S9ScreenMap MapCanvasToScreen(const S9Rect& canvas, float screenWidth, float screenHeight)
{
    S9ScreenMap map;
    if (canvas.width <= 0.f || canvas.height <= 0.f || screenWidth <= 0.f || screenHeight <= 0.f)
        return map;
    map.scale = std::min(screenWidth / canvas.width, screenHeight / canvas.height);
    map.offsetX = (screenWidth - canvas.width * map.scale) / 2.f - canvas.x * map.scale;
    map.offsetY = (screenHeight - canvas.height * map.scale) / 2.f - canvas.y * map.scale;
    return map;
}

S9Rect ToScreen(const S9Rect& rect, const S9ScreenMap& map)
{
    return {rect.x * map.scale + map.offsetX, rect.y * map.scale + map.offsetY, rect.width * map.scale,
            rect.height * map.scale, rect.hasSize};
}
} // namespace GameLogic::SeasonNine
