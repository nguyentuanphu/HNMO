#pragma once

#include <map>
#include <optional>
#include <set>
#include <string>
#include <string_view>
#include <vector>

// Reads a Season 9 frame layout (the importer's gfx/<Frame>.json) as rectangles: where a named
// element of the frame sits and which bitmaps its first frame draws, on the frame's canvas
// (1024 x 768 for the S9 interface). Frame 1 only, like the importer's layout dump: a sprite's
// children are its first placement at each depth. Never runs ActionScript.
namespace GameLogic::SeasonNine
{
struct S9Rect
{
    float x = 0.f;
    float y = 0.f;
    float width = 0.f;
    float height = 0.f;
    // False for an element that draws no shape (a text field): only its position is known.
    bool hasSize = false;
};

// One bitmap the frame draws: `png` stretched over `rect`, keeping the image's edges at their own
// size (a nine-slice) where `nineSlice` is set. Insets are in image pixels from each edge.
struct S9ArtPiece
{
    std::string png;
    S9Rect rect;
    int imageWidth = 0;
    int imageHeight = 0;
    // Where the bitmap lies in the png: 0, 0 unless the png is an atlas of the frame's bitmaps.
    int imageX = 0;
    int imageY = 0;
    bool nineSlice = false;
    float insetLeft = 0.f;
    float insetTop = 0.f;
    float insetRight = 0.f;
    float insetBottom = 0.f;
};

// How a text field sets its words, on the canvas (its font height and margins scaled with it).
struct S9TextStyle
{
    float fontHeight = 0.f; // 0 when the field names no font
    int align = 0;          // 0 left, 1 right, 2 center, 3 justify
    float leftMargin = 0.f;
    float rightMargin = 0.f;
    float leading = 0.f;
    bool multiline = false;
    S9Rect box; // the field's own box on the canvas (inside a button, not the button's)
};

// How canvas pixels map to the screen: the canvas scaled uniformly to fit the screen and centred
// (Scaleform's "show all"), so a 1024 x 768 canvas on a 1024 x 768 screen is the identity.
struct S9ScreenMap
{
    float scale = 1.f;
    float offsetX = 0.f;
    float offsetY = 0.f;
};

class S9FrameLayout
{
public:
    // Parses the importer's JSON; nullopt (with a reason) for anything that isn't one.
    static std::optional<S9FrameLayout> Parse(std::string_view json, std::string* error = nullptr);

    const S9Rect& Canvas() const { return m_canvas; }

    // The element at `path` ("g_mcInventory/mcInventoryFrame/btnRepair"), its first-frame shapes'
    // bounds on the canvas; for an element that draws nothing, its text fields' boxes. A path
    // component "@<depth>" names an unnamed child by its depth.
    std::optional<S9Rect> Find(std::string_view path) const;

    // The text field at `path`, or the "textField" directly inside it (a label's, a text input's or a
    // button's): how it sets its words. Nullopt for anything else.
    std::optional<S9TextStyle> TextStyle(std::string_view path) const;

    // `root` + "/" + each '+'-separated part of `spec`, united ("isSlot0+isSlot63"); an empty spec
    // is the root itself. A part starting with '/' is a path from the frame's top instead, for an
    // element beside the root (the main frame's skill list, beside its bar). Nullopt when any part
    // is missing.
    std::optional<S9Rect> FindAnchor(std::string_view root, std::string_view spec) const;

    // The path of one anchor part: `root` + "/" + `part`, or `part` without its '/' when it starts
    // with one (see FindAnchor).
    static std::string AnchorPath(std::string_view root, std::string_view part);

    // Every bitmap drawn under `path`, back to front, on the canvas, leaving out the elements named
    // in `hidden` and everything under them (states the player's script shows, e.g. "mcSelected"). An
    // entry with a '/', or starting with '@', is instead the path of one element under `path`, named
    // or not ("mcCharacter/@71", "@17").
    std::vector<S9ArtPiece> Art(std::string_view path, const std::set<std::string>& hidden = {}) const;

    // The children of the element at path, in the player's back-to-front order, as path components (a
    // name, or "@<depth>" for an unnamed one). Empty for anything without children.
    std::vector<std::string> ChildPaths(std::string_view path) const;

    // A button's looks: for each of `labels` ("up", "over", "down") the sprite at `path` has a frame
    // for, the bitmaps that frame draws, on the canvas. Empty for an element with no labelled frames
    // (a plain picture, or a layout from an importer that kept no frames).
    std::map<std::string, std::vector<S9ArtPiece>> States(std::string_view path,
                                                          const std::vector<std::string>& labels) const;

    // A progress bar (a sprite whose frames run empty to full, as pbHP's do): what its first frame
    // draws outside any mask (the empty orb or bar), split into what lies under the fill (`back`) and
    // over it (`front`, a bar's frame), and `fill`, what its last frame adds (the masked liquid, or the
    // bar that grows). Nullopt for a sprite with one frame or no fill.
    struct GaugeArt
    {
        std::vector<S9ArtPiece> back;
        std::vector<S9ArtPiece> fill;
        std::vector<S9ArtPiece> front;
    };
    std::optional<GaugeArt> Gauge(std::string_view path) const;

    struct Matrix
    {
        float sx = 1.f, sy = 1.f, r0 = 0.f, r1 = 0.f, tx = 0.f, ty = 0.f;
    };
    struct Placement
    {
        int depth = 0;
        int charId = 0;
        std::string name;
        Matrix matrix;
        int frame = 1;
        bool hasCharacter = true;
        bool hasMatrix = true;
        int clipDepth = 0; // a mask over the depths above it, up to this one
    };
    struct Timeline
    {
        int frameCount = 1;
        std::vector<Placement> placements; // every frame, in file order
        std::vector<std::pair<int, int>> removals; // (frame, depth)
        std::map<std::string, int> labels; // name -> frame
    };
    struct Fill
    {
        int bitmapId = 0;
        Matrix matrix;
        // Where the shape's edges draw this fill; without one (an older importer), the shape's bounds.
        bool hasExtent = false;
        float xMin = 0.f, yMin = 0.f, xMax = 0.f, yMax = 0.f;
    };
    struct Shape
    {
        float xMin = 0.f, yMin = 0.f, xMax = 0.f, yMax = 0.f;
        std::vector<Fill> fills;
    };
    struct Image
    {
        std::string png;
        int width = 0;
        int height = 0;
        // A sub-image's place in its atlas (the png); 0, 0 and the png's size for a whole image.
        int x = 0;
        int y = 0;
    };
    struct Grid
    {
        float xMin = 0.f, yMin = 0.f, xMax = 0.f, yMax = 0.f;
    };
    struct TextField
    {
        float xMin = 0.f, yMin = 0.f, xMax = 0.f, yMax = 0.f;
        float fontHeight = 0.f;
        int align = 0;
        float leftMargin = 0.f, rightMargin = 0.f, leading = 0.f;
        bool multiline = false;
    };

private:
    struct Node
    {
        const Placement* placement = nullptr;
        Matrix world;
        const Grid* grid = nullptr; // the scaling grid of the sprite that holds this node
    };
    std::optional<Node> Resolve(std::string_view path) const;
    // `texts`: count text fields' boxes too (only for an element that draws nothing).
    void Bounds(const Node& node, int depthLeft, bool texts, bool& any, float& x0, float& y0, float& x1,
                float& y1) const;
    void Collect(const Node& node, int depthLeft, const std::set<std::string>& hidden,
                 std::vector<S9ArtPiece>& out) const;
    const std::vector<Placement>* Children(int charId) const;
    // What sprite `charId` shows at `frame`, by depth.
    std::vector<Placement> DisplayList(const Timeline& timeline, int frame) const;

    S9Rect m_canvas;
    std::vector<Placement> m_roots;
    std::map<int, std::vector<Placement>> m_sprites; // frame 1, by depth
    std::map<int, Timeline> m_timelines;
    std::map<int, Shape> m_shapes;
    std::map<int, Image> m_images;
    std::map<int, Grid> m_grids;
    std::map<int, TextField> m_texts;
    // While Art() collects: the elements its path entries hide.
    mutable const std::set<const Placement*>* m_hiddenAt = nullptr;
};

// The font size a one-line text measured `width` wide at `fontSize` takes to fit `room`: its field's
// `fieldSize` when it fits there, else smaller in proportion, never under `minimum`.
float FitTextFontSize(float fieldSize, float fontSize, float width, float room, float minimum);

// Line line of lines equal lines a several-line text field is cut into, as a one-line field of its own:
// its box the line's share of the field's (inside the gutter the player keeps on each side, which the line
// keeps too), its font no taller than the line leaves room for.
S9TextStyle TextLine(const S9TextStyle& field, int line, int lines, float gutter);

// A line HNMO writes as one string, "<label>: <number>" ("Point: 20000"), for an S9 window that sets the label
// and the number in fields of their own: the label without its colon, and the number. No number at the end:
// the whole text as the label.
struct LabelAndNumber
{
    std::string label;
    std::string number;
};
LabelAndNumber SplitLabelAndNumber(std::string_view text);
// A line "<label>: <value>" whose value is more than a number ("Life: 255/255", "Dmg(rate): 1376~2054 (1016)"):
// the label before the first colon and the value after it, both trimmed. No colon: SplitLabelAndNumber.
LabelAndNumber SplitLabelAndValue(std::string_view text);

// A canvas length to the nearest half pixel: the frames are laid out in whole and half pixels, and the
// player's float matrices leave hairs (an 8-slot grid 207.9 px wide fits only seven 26 px cells).
float SnapToHalfPixel(float value);

S9ScreenMap MapCanvasToScreen(const S9Rect& canvas, float screenWidth, float screenHeight);
S9Rect ToScreen(const S9Rect& rect, const S9ScreenMap& map);
} // namespace GameLogic::SeasonNine
