#include <doctest.h>

#include "GameLogic/SeasonNine/S9FrameLayout.h"
#include "UI/RmlBridge/S9ThemeLayout.h"

#include <filesystem>
#include <fstream>
#include <map>
#include <string>

namespace
{
using namespace GameLogic::SeasonNine;

// A small synthetic frame in the importer's gfx/<Frame>.json shape: a root sprite at (100, 50)
// holding a background shape, a button, a text field, a scale-9 sprite drawn twice as wide, and a
// later-frame placement that frame 1 must ignore.
constexpr const char* FrameJson = R"({
  "version": 9,
  "canvasRect": {"xMin": 0.0, "yMin": 0.0, "xMax": 1024.0, "yMax": 768.0},
  "externalImages": [
    {"charId": 100, "normalizedPng": "bg.png", "gfxWidth": 200, "gfxHeight": 73},
    {"charId": 101, "normalizedPng": "btn.png", "gfxWidth": 21, "gfxHeight": 21},
    {"charId": 102, "normalizedPng": "box.png", "gfxWidth": 70, "gfxHeight": 30},
    {"charId": 103, "normalizedPng": "btn_over.png", "gfxWidth": 21, "gfxHeight": 21}
  ],
  "shapes": [
    {"charId": 1, "bounds": {"xMin": 0, "yMin": 0, "xMax": 200, "yMax": 300},
     "bitmapFills": [{"bitmapCharId": 100, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 2, "bounds": {"xMin": 0, "yMin": 0, "xMax": 21, "yMax": 21},
     "bitmapFills": [{"bitmapCharId": 101, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 3, "bounds": {"xMin": 0, "yMin": 0, "xMax": 70, "yMax": 30},
     "bitmapFills": [{"bitmapCharId": 65535, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
                     {"bitmapCharId": 102, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 4, "bounds": {"xMin": 0, "yMin": 0, "xMax": 21, "yMax": 21},
     "bitmapFills": [{"bitmapCharId": 103, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]}
  ],
  "sprites": [
    {"charId": 10, "frameCount": 1, "placements": [
      {"depth": 1, "charId": 1, "name": "", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
      {"depth": 2, "charId": 11, "name": "btnA", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 20, "ty": 30}},
      {"depth": 3, "charId": 12, "name": "tfText", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 5, "ty": 7}},
      {"depth": 4, "charId": 13, "name": "panel9", "matrix": {"sx": 2, "sy": 1, "r0": 0, "r1": 0, "tx": 40, "ty": 100}}
    ]},
    {"charId": 11, "frameCount": 2, "placements": [
      {"depth": 1, "charId": 2, "name": "", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
      {"depth": 1, "charId": 4, "name": "", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
    ]},
    {"charId": 12, "frameCount": 1, "placements": []},
    {"charId": 13, "frameCount": 1, "placements": [
      {"depth": 1, "charId": 3, "name": "", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
    ]}
  ],
  "scalingGrids": [{"charId": 13, "splitter": {"xMin": 8, "yMin": 6, "xMax": 62, "yMax": 23}}],
  "rootPlacements": [
    {"depth": 1, "charId": 10, "name": "g_root", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 100, "ty": 50}}
  ]
})";

S9FrameLayout Layout()
{
    std::string error;
    auto layout = S9FrameLayout::Parse(FrameJson, &error);
    REQUIRE_MESSAGE(layout.has_value(), error);
    return *layout;
}

void CheckRect(const S9Rect& rect, float x, float y, float width, float height)
{
    CHECK(rect.x == doctest::Approx(x));
    CHECK(rect.y == doctest::Approx(y));
    CHECK(rect.width == doctest::Approx(width));
    CHECK(rect.height == doctest::Approx(height));
}
} // namespace

TEST_CASE("S9 frame layout places named elements from their first-frame shapes [data][season]")
{
    const S9FrameLayout layout = Layout();
    CheckRect(layout.Canvas(), 0.f, 0.f, 1024.f, 768.f);

    const auto button = layout.Find("g_root/btnA");
    REQUIRE(button);
    CHECK(button->hasSize);
    CheckRect(*button, 120.f, 80.f, 21.f, 21.f);

    // A text field draws no shape: only where it is.
    const auto text = layout.Find("g_root/tfText");
    REQUIRE(text);
    CHECK_FALSE(text->hasSize);
    CHECK(text->x == doctest::Approx(105.f));
    CHECK(text->y == doctest::Approx(57.f));

    // The root is the union of everything it draws; the scale-9 sprite counts at its scaled size.
    const auto root = layout.Find("g_root");
    REQUIRE(root);
    CheckRect(*root, 100.f, 50.f, 200.f, 300.f);
    const auto panel = layout.Find("g_root/panel9");
    REQUIRE(panel);
    CheckRect(*panel, 140.f, 150.f, 140.f, 30.f);

    // An unnamed child by its depth.
    const auto byDepth = layout.Find("g_root/@2");
    REQUIRE(byDepth);
    CheckRect(*byDepth, 120.f, 80.f, 21.f, 21.f);

    CHECK_FALSE(layout.Find("g_root/missing"));
    CHECK_FALSE(layout.Find("other/btnA"));
    CHECK_FALSE(layout.Find(""));
}

TEST_CASE("S9 frame anchors unite their parts and fail when one is missing [data][season]")
{
    const S9FrameLayout layout = Layout();
    const auto united = layout.FindAnchor("g_root", "btnA+panel9");
    REQUIRE(united);
    CheckRect(*united, 120.f, 80.f, 160.f, 100.f);

    const auto rootOnly = layout.FindAnchor("g_root", "");
    REQUIRE(rootOnly);
    CheckRect(*rootOnly, 100.f, 50.f, 200.f, 300.f);

    CHECK_FALSE(layout.FindAnchor("g_root", "btnA+missing"));

    // A part starting with '/' is a path from the frame's top, not under the root.
    CHECK(S9FrameLayout::AnchorPath("g_root/inner", "btnA") == "g_root/inner/btnA");
    CHECK(S9FrameLayout::AnchorPath("g_root/inner", "/g_root/btnA") == "g_root/btnA");
    const auto beside = layout.FindAnchor("g_root/panel9", "/g_root/btnA");
    REQUIRE(beside);
    CheckRect(*beside, 120.f, 80.f, 21.f, 21.f);
}

TEST_CASE("S9 frame text fields give their box and how they set their words [data][season]")
{
    // A label component (tfLabel: a sprite around a "textField") and a button with a text field in it.
    constexpr const char* Json = R"({
      "canvasRect": {"xMin": 0.0, "yMin": 0.0, "xMax": 1024.0, "yMax": 768.0},
      "externalImages": [{"charId": 100, "normalizedPng": "btn.png", "gfxWidth": 45, "gfxHeight": 25}],
      "shapes": [{"charId": 1, "bounds": {"xMin": 0, "yMin": 0, "xMax": 45, "yMax": 25},
        "bitmapFills": [{"bitmapCharId": 100, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]}],
      "editTexts": [
        {"charId": 30, "bounds": {"xMin": -2, "yMin": -2, "xMax": 57, "yMax": 14.6}, "fontHeight": 12,
         "align": 2, "leftMargin": 1, "rightMargin": 3, "leading": 2, "multiline": false},
        {"charId": 31, "bounds": {"xMin": -2, "yMin": -2, "xMax": 37, "yMax": 14}, "fontHeight": 11, "align": 0}
      ],
      "sprites": [
        {"charId": 10, "frameCount": 1, "placements": [
          {"depth": 1, "charId": 11, "name": "tfLabel", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 10, "ty": 20}},
          {"depth": 2, "charId": 12, "name": "btnWord", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 100, "ty": 20}},
          {"depth": 3, "charId": 13, "name": "isSlot0", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 200, "ty": 20}}
        ]},
        {"charId": 13, "frameCount": 1, "placements": [
          {"depth": 1, "charId": 1, "name": "", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
          {"depth": 2, "charId": 31, "name": "qtyFld", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 20, "ty": 10}}
        ]},
        {"charId": 11, "frameCount": 1, "placements": [
          {"depth": 1, "charId": 30, "name": "textField", "frame": 1, "matrix": {"sx": 2, "sy": 2, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
        ]},
        {"charId": 12, "frameCount": 1, "placements": [
          {"depth": 1, "charId": 1, "name": "", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
          {"depth": 2, "charId": 31, "name": "textField", "frame": 1, "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 4, "ty": 5}}
        ]}
      ],
      "rootPlacements": [
        {"depth": 1, "charId": 10, "name": "g_root", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
      ]
    })";
    std::string error;
    const auto layout = S9FrameLayout::Parse(Json, &error);
    REQUIRE_MESSAGE(layout.has_value(), error);

    // The label draws nothing, so its box is its text field's, at the field's scale.
    const auto label = layout->Find("g_root/tfLabel");
    REQUIRE(label);
    CHECK(label->hasSize);
    CheckRect(*label, 6.f, 16.f, 118.f, 33.2f);
    const auto labelText = layout->TextStyle("g_root/tfLabel");
    REQUIRE(labelText);
    CHECK(labelText->fontHeight == doctest::Approx(24.f));
    CHECK(labelText->align == 2);
    CHECK(labelText->leftMargin == doctest::Approx(2.f));
    CHECK(labelText->rightMargin == doctest::Approx(6.f));
    CHECK(labelText->leading == doctest::Approx(4.f));
    CHECK_FALSE(labelText->multiline);
    CheckRect(labelText->box, 6.f, 16.f, 118.f, 33.2f);

    // A button keeps its art's box; its words are set in its text field's.
    const auto button = layout->Find("g_root/btnWord");
    REQUIRE(button);
    CheckRect(*button, 100.f, 20.f, 45.f, 25.f);
    const auto buttonText = layout->TextStyle("g_root/btnWord");
    REQUIRE(buttonText);
    CHECK(buttonText->fontHeight == doctest::Approx(11.f));
    CheckRect(buttonText->box, 102.f, 23.f, 39.f, 16.f);

    // An item slot's count field is not the slot's caption: the slot has no text style, the field has.
    CHECK_FALSE(layout->TextStyle("g_root/isSlot0"));
    const auto count = layout->TextStyle("g_root/isSlot0/qtyFld");
    REQUIRE(count);
    CheckRect(count->box, 218.f, 28.f, 39.f, 16.f);

    // Anything else has no text style.
    CHECK_FALSE(layout->TextStyle("g_root"));
    CHECK_FALSE(layout->TextStyle("g_root/missing"));
}

TEST_CASE("S9 frame art keeps frame 1, clamps short bitmaps and nine-slices scale-9 sprites [data][season]")
{
    const S9FrameLayout layout = Layout();
    const auto art = layout.Art("g_root");
    // The background, the button's frame-1 bitmap (not its later btn_over), and the box; the solid
    // fill with no bitmap draws nothing.
    REQUIRE(art.size() == 3);

    CHECK(art[0].png == "bg.png");
    CheckRect(art[0].rect, 100.f, 50.f, 200.f, 300.f);
    // 73 px of image in a 300 px shape: its last row repeats to the bottom.
    CHECK(art[0].nineSlice);
    CHECK(art[0].insetTop == doctest::Approx(72.f));
    CHECK(art[0].insetBottom == doctest::Approx(0.f));
    CHECK(art[0].insetLeft == doctest::Approx(0.f));

    CHECK(art[1].png == "btn.png");
    CheckRect(art[1].rect, 120.f, 80.f, 21.f, 21.f);
    CHECK_FALSE(art[1].nineSlice);

    CHECK(art[2].png == "box.png");
    CheckRect(art[2].rect, 140.f, 150.f, 140.f, 30.f);
    CHECK(art[2].nineSlice);
    CHECK(art[2].insetLeft == doctest::Approx(8.f));
    CHECK(art[2].insetRight == doctest::Approx(8.f));
    CHECK(art[2].insetTop == doctest::Approx(6.f));
    CHECK(art[2].insetBottom == doctest::Approx(7.f));

    CHECK(layout.Art("g_root/missing").empty());

    // A hidden element (a state the frame's script shows) draws nothing, nor does anything under it.
    const auto withoutButton = layout.Art("g_root", {"btnA"});
    REQUIRE(withoutButton.size() == 2);
    CHECK(withoutButton[0].png == "bg.png");
    CHECK(withoutButton[1].png == "box.png");

    // An entry with a '/' hides that one element by its path under the art's root, unnamed ones too.
    const auto withoutBackground = layout.Art("g_root", {"panel9/@1", "./missing/@9"});
    REQUIRE(withoutBackground.size() == 2);
    CHECK(withoutBackground[0].png == "bg.png");
    CHECK(withoutBackground[1].png == "btn.png");

    // The root's children in drawing order, unnamed ones by depth.
    CHECK(layout.ChildPaths("g_root") == std::vector<std::string>{"@1", "btnA", "tfText", "panel9"});
    CHECK(layout.ChildPaths("g_root/missing").empty());
}

TEST_CASE("S9 several-line text fields cut into one-line fields [data][season]")
{
    // taEX: 238 x 46 at (671, 175), 12 px with 2 px leading, cut into three lines inside a 2 px gutter.
    S9TextStyle field;
    field.fontHeight = 12.f;
    field.leading = 2.f;
    field.multiline = true;
    field.box = {671.f, 175.f, 238.f, 46.f, true};
    const S9TextStyle second = TextLine(field, 1, 3, 2.f);
    CheckRect(second.box, 671.f, 189.f, 238.f, 18.f); // inner 42 / 3 = 14 a line, plus its gutters
    CHECK_FALSE(second.multiline);
    CHECK(second.leading == doctest::Approx(0.f));
    CHECK(second.fontHeight == doctest::Approx(11.f)); // floor(14 / 1.2)
    CheckRect(TextLine(field, 0, 2, 2.f).box, 671.f, 175.f, 238.f, 25.f);
    CHECK(TextLine(field, 0, 2, 2.f).fontHeight == doctest::Approx(12.f));
    // Out of range: the field as it is.
    CheckRect(TextLine(field, 3, 3, 2.f).box, 671.f, 175.f, 238.f, 46.f);
    CHECK(TextLine(field, 3, 3, 2.f).multiline);
}

TEST_CASE("S9 one-line texts shrink to their field only when wider [data][season]")
{
    // 40 px wide at 10 px: 48 px at the field's 12 px; room for 60 keeps 12, room for 24 halves it.
    CHECK(FitTextFontSize(12.f, 10.f, 40.f, 60.f, 7.f) == doctest::Approx(12.f));
    CHECK(FitTextFontSize(12.f, 10.f, 40.f, 24.f, 7.f) == doctest::Approx(7.f));
    CHECK(FitTextFontSize(12.f, 10.f, 40.f, 40.f, 7.f) == doctest::Approx(10.f));
    // Never under the minimum (unless the field itself is smaller); nothing to measure keeps the field.
    CHECK(FitTextFontSize(12.f, 12.f, 400.f, 20.f, 7.f) == doctest::Approx(7.f));
    CHECK(FitTextFontSize(6.f, 6.f, 400.f, 20.f, 7.f) == doctest::Approx(6.f));
    CHECK(FitTextFontSize(12.f, 12.f, 0.f, 20.f, 7.f) == doctest::Approx(12.f));
}

// A button sprite with its timeline as the importer keeps it: "up" on frame 1, "over" on frame 2 (a new
// bitmap, keeping the up frame's place), "down" on frame 3 (moved 1 px), and a glow placed only from
// frame 2 on, which frame 1 must not draw.
constexpr const char* ButtonJson = R"({
  "canvasRect": {"xMin": 0.0, "yMin": 0.0, "xMax": 1024.0, "yMax": 768.0},
  "externalImages": [
    {"charId": 100, "normalizedPng": "up.png", "gfxWidth": 21, "gfxHeight": 21},
    {"charId": 101, "normalizedPng": "over.png", "gfxWidth": 21, "gfxHeight": 21},
    {"charId": 102, "normalizedPng": "glow.png", "gfxWidth": 21, "gfxHeight": 21}
  ],
  "shapes": [
    {"charId": 1, "bounds": {"xMin": 0, "yMin": 0, "xMax": 21, "yMax": 21},
     "bitmapFills": [{"bitmapCharId": 100, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 2, "bounds": {"xMin": 0, "yMin": 0, "xMax": 21, "yMax": 21},
     "bitmapFills": [{"bitmapCharId": 101, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 3, "bounds": {"xMin": 0, "yMin": 0, "xMax": 21, "yMax": 21},
     "bitmapFills": [{"bitmapCharId": 102, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]}
  ],
  "sprites": [
    {"charId": 10, "frameCount": 1, "placements": [
      {"depth": 1, "charId": 11, "name": "btnA", "frame": 1, "hasCharacter": true, "hasMatrix": true,
       "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 20, "ty": 30}},
      {"depth": 2, "charId": 1, "name": "picture", "frame": 1, "hasCharacter": true, "hasMatrix": true,
       "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 60, "ty": 30}}
    ]},
    {"charId": 11, "frameCount": 3, "placements": [
      {"depth": 1, "charId": 1, "name": "", "frame": 1, "hasCharacter": true, "hasMatrix": true,
       "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
      {"depth": 1, "charId": 2, "name": "", "frame": 2, "hasCharacter": true, "hasMatrix": false,
       "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
      {"depth": 2, "charId": 3, "name": "", "frame": 2, "hasCharacter": true, "hasMatrix": true,
       "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
      {"depth": 1, "charId": 0, "name": "", "frame": 3, "hasCharacter": false, "hasMatrix": true,
       "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 1, "ty": 1}}
    ], "removals": [{"depth": 2, "frame": 3}],
       "labels": [{"frame": 1, "name": "up"}, {"frame": 2, "name": "over"}, {"frame": 3, "name": "down"}]}
  ],
  "scalingGrids": [],
  "rootPlacements": [
    {"depth": 1, "charId": 10, "name": "g_root", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 100, "ty": 50}}
  ]
})";

TEST_CASE("S9 frame buttons give each labelled frame's bitmaps and frame 1 stays the art [data][season]")
{
    std::string error;
    const auto layout = S9FrameLayout::Parse(ButtonJson, &error);
    REQUIRE_MESSAGE(layout.has_value(), error);

    // Frame 1 only: the up bitmap and the picture, not the glow placed on frame 2.
    const auto art = layout->Art("g_root");
    REQUIRE(art.size() == 2);
    CHECK(art[0].png == "up.png");
    CheckRect(art[0].rect, 120.f, 80.f, 21.f, 21.f);
    CHECK(art[1].png == "up.png");

    const auto states = layout->States("g_root/btnA", {"up", "over", "down", "disabled"});
    REQUIRE(states.size() == 3);
    CHECK(states.count("disabled") == 0);
    REQUIRE(states.at("up").size() == 1);
    CHECK(states.at("up")[0].png == "up.png");
    // Over: the new bitmap where up was, and the glow.
    REQUIRE(states.at("over").size() == 2);
    CHECK(states.at("over")[0].png == "over.png");
    CheckRect(states.at("over")[0].rect, 120.f, 80.f, 21.f, 21.f);
    CHECK(states.at("over")[1].png == "glow.png");
    // Down: over's bitmap moved by 1 px; the glow removed.
    REQUIRE(states.at("down").size() == 1);
    CHECK(states.at("down")[0].png == "over.png");
    CheckRect(states.at("down")[0].rect, 121.f, 81.f, 21.f, 21.f);

    // A plain picture has no looks; neither has a missing element.
    CHECK(layout->States("g_root/picture", {"up", "over"}).empty());
    CHECK(layout->States("g_root/missing", {"up"}).empty());
}

TEST_CASE("S9 frame art draws each fill over its own extent, not the whole shape [data][season]")
{
    // One 200 x 300 shape: a 73 px header bitmap over its top, a body bitmap over the rest.
    constexpr const char* Json = R"({
      "canvasRect": {"xMin": 0.0, "yMin": 0.0, "xMax": 1024.0, "yMax": 768.0},
      "externalImages": [
        {"charId": 100, "normalizedPng": "header.png", "gfxWidth": 200, "gfxHeight": 73},
        {"charId": 101, "normalizedPng": "body.png", "gfxWidth": 200, "gfxHeight": 227}
      ],
      "shapes": [
        {"charId": 1, "bounds": {"xMin": 0, "yMin": 0, "xMax": 200, "yMax": 300},
         "bitmapFills": [
           {"bitmapCharId": 100, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0},
            "extent": {"xMin": 0, "yMin": 0, "xMax": 200, "yMax": 73}},
           {"bitmapCharId": 101, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 73},
            "extent": {"xMin": 0, "yMin": 73, "xMax": 200, "yMax": 300}}]}
      ],
      "sprites": [],
      "rootPlacements": [
        {"depth": 1, "charId": 1, "name": "g_root", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 100, "ty": 50}}
      ]
    })";
    std::string error;
    const auto layout = S9FrameLayout::Parse(Json, &error);
    REQUIRE_MESSAGE(layout.has_value(), error);
    const auto art = layout->Art("g_root");
    REQUIRE(art.size() == 2);
    CHECK(art[0].png == "header.png");
    CheckRect(art[0].rect, 100.f, 50.f, 200.f, 73.f);
    // Its own extent: no last row stretched over the body.
    CHECK_FALSE(art[0].nineSlice);
    CHECK(art[1].png == "body.png");
    CheckRect(art[1].rect, 100.f, 123.f, 200.f, 227.f);
    CHECK_FALSE(art[1].nineSlice);
}

TEST_CASE("S9 frame gauges split the empty look from the fill their last frame shows [data][season]")
{
    // An orb as pbHP draws it (the empty orb, a mask that grows over the frames, the liquid under the
    // mask) and a bar as pbSD draws it (its frame over a bar that grows from frame 2 on).
    constexpr const char* Json = R"({
      "canvasRect": {"xMin": 0.0, "yMin": 0.0, "xMax": 1024.0, "yMax": 768.0},
      "externalImages": [
        {"charId": 100, "normalizedPng": "orb_empty.png", "gfxWidth": 89, "gfxHeight": 89},
        {"charId": 101, "normalizedPng": "orb_full.png", "gfxWidth": 89, "gfxHeight": 89},
        {"charId": 102, "normalizedPng": "bar_frame.png", "gfxWidth": 96, "gfxHeight": 14},
        {"charId": 103, "normalizedPng": "bar_fill.png", "gfxWidth": 96, "gfxHeight": 14}
      ],
      "shapes": [
        {"charId": 1, "bounds": {"xMin": 0, "yMin": 0, "xMax": 89, "yMax": 89},
         "bitmapFills": [{"bitmapCharId": 100, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
        {"charId": 2, "bounds": {"xMin": -44.5, "yMin": -44.5, "xMax": 44.5, "yMax": 44.5}, "bitmapFills": []},
        {"charId": 3, "bounds": {"xMin": 0, "yMin": 0, "xMax": 89, "yMax": 89},
         "bitmapFills": [{"bitmapCharId": 101, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
        {"charId": 4, "bounds": {"xMin": 0, "yMin": 0, "xMax": 96, "yMax": 14},
         "bitmapFills": [{"bitmapCharId": 102, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
        {"charId": 5, "bounds": {"xMin": 0, "yMin": 0, "xMax": 96, "yMax": 14},
         "bitmapFills": [{"bitmapCharId": 103, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]}
      ],
      "sprites": [
        {"charId": 10, "frameCount": 1, "placements": [
          {"depth": 1, "charId": 11, "name": "pbHP", "frame": 1, "hasCharacter": true,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 200, "ty": 600}},
          {"depth": 2, "charId": 12, "name": "pbSD", "frame": 1, "hasCharacter": true,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 300, "ty": 630}},
          {"depth": 3, "charId": 1, "name": "picture", "frame": 1, "hasCharacter": true,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
        ]},
        {"charId": 11, "frameCount": 3, "placements": [
          {"depth": 1, "charId": 1, "name": "", "frame": 1, "hasCharacter": true,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
          {"depth": 2, "charId": 2, "name": "", "frame": 1, "hasCharacter": true, "clipDepth": 3,
           "matrix": {"sx": 1, "sy": 0.01, "r0": 0, "r1": 0, "tx": 44.5, "ty": 88.5}},
          {"depth": 3, "charId": 3, "name": "", "frame": 1, "hasCharacter": true,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
          {"depth": 2, "charId": 0, "name": "", "frame": 3, "hasCharacter": false,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 44.5, "ty": 44.5}}
        ]},
        {"charId": 12, "frameCount": 3, "placements": [
          {"depth": 2, "charId": 4, "name": "", "frame": 1, "hasCharacter": true,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
          {"depth": 1, "charId": 5, "name": "", "frame": 2, "hasCharacter": true,
           "matrix": {"sx": 0.5, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
          {"depth": 1, "charId": 0, "name": "", "frame": 3, "hasCharacter": false,
           "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
        ]}
      ],
      "rootPlacements": [
        {"depth": 1, "charId": 10, "name": "g_root", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
      ]
    })";
    std::string error;
    const auto layout = S9FrameLayout::Parse(Json, &error);
    REQUIRE_MESSAGE(layout.has_value(), error);

    const auto orb = layout->Gauge("g_root/pbHP");
    REQUIRE(orb);
    REQUIRE(orb->back.size() == 1);
    CHECK(orb->back[0].png == "orb_empty.png");
    REQUIRE(orb->fill.size() == 1);
    CHECK(orb->fill[0].png == "orb_full.png");
    CheckRect(orb->fill[0].rect, 200.f, 600.f, 89.f, 89.f);
    CHECK(orb->front.empty());

    const auto bar = layout->Gauge("g_root/pbSD");
    REQUIRE(bar);
    CHECK(bar->back.empty());
    REQUIRE(bar->fill.size() == 1);
    CHECK(bar->fill[0].png == "bar_fill.png");
    CheckRect(bar->fill[0].rect, 300.f, 630.f, 96.f, 14.f);
    REQUIRE(bar->front.size() == 1);
    CHECK(bar->front[0].png == "bar_frame.png");

    // One frame, or no sprite: no gauge.
    CHECK_FALSE(layout->Gauge("g_root"));
    CHECK_FALSE(layout->Gauge("g_root/picture"));
    CHECK_FALSE(layout->Gauge("g_root/missing"));
}

TEST_CASE("S9 canvas maps to the screen uniformly and centred [data][season]")
{
    const S9Rect canvas{0.f, 0.f, 1024.f, 768.f, true};
    const S9Rect button{780.f, 278.f, 21.f, 21.f, true};

    const S9ScreenMap same = MapCanvasToScreen(canvas, 1024.f, 768.f);
    CHECK(same.scale == doctest::Approx(1.f));
    CheckRect(ToScreen(button, same), 780.f, 278.f, 21.f, 21.f);

    // 16:9: height-limited, centred horizontally.
    const S9ScreenMap wide = MapCanvasToScreen(canvas, 1920.f, 1080.f);
    CHECK(wide.scale == doctest::Approx(1080.f / 768.f));
    CHECK(wide.offsetX == doctest::Approx(240.f));
    CHECK(wide.offsetY == doctest::Approx(0.f));
    CheckRect(ToScreen(button, wide), 240.f + 780.f * 1.40625f, 278.f * 1.40625f, 21.f * 1.40625f, 21.f * 1.40625f);

    // 4:3 at half size.
    const S9ScreenMap small = MapCanvasToScreen(canvas, 512.f, 384.f);
    CheckRect(ToScreen(button, small), 390.f, 139.f, 10.5f, 10.5f);

    // A degenerate screen or canvas is the identity, never a division by zero.
    const S9ScreenMap none = MapCanvasToScreen(canvas, 0.f, 0.f);
    CHECK(none.scale == doctest::Approx(1.f));
}

TEST_CASE("S9 frame layout refuses what is not an imported frame [data][season]")
{
    std::string error;
    CHECK_FALSE(S9FrameLayout::Parse("not json", &error));
    CHECK(error == "invalid_json");
    CHECK_FALSE(S9FrameLayout::Parse(R"({"rootPlacements": []})", &error));
    CHECK(error == "missing_canvas");
    CHECK_FALSE(S9FrameLayout::Parse(R"({"canvasRect": {"xMin": 0, "yMin": 0, "xMax": 10, "yMax": 10}})", &error));
    CHECK(error == "no_root_placements");
}

TEST_CASE("S9 lengths snap to half pixels and S9 documents drop bindings by element [data][season]")
{
    // An 8-slot grid measured 207.9 px wide holds eight 26 px cells once snapped.
    CHECK(SnapToHalfPixel(207.9f) == doctest::Approx(208.f));
    CHECK(SnapToHalfPixel(486.5f) == doctest::Approx(486.5f));
    CHECK(SnapToHalfPixel(-0.2f) == doctest::Approx(0.f));

    const std::string markup = R"(<span id="name" data-style-opacity="a">x</span>)"
                               R"(<span id="classname" class="c" data-style-opacity="classname_opacity">{{c}}</span>)";
    const std::string stripped = UI::RmlBridge::StripElementAttribute(markup, "classname", "data-style-opacity");
    CHECK(stripped == R"(<span id="name" data-style-opacity="a">x</span><span id="classname" class="c">{{c}}</span>)");
    // Another element's attribute, an unknown id or attribute: unchanged.
    CHECK(UI::RmlBridge::StripElementAttribute(markup, "missing", "data-style-opacity") == markup);
    CHECK(UI::RmlBridge::StripElementAttribute(markup, "classname", "data-class-on") == markup);
}
TEST_CASE("S9 one-string lines split into their label and their number [data][season]")
{
    const auto point = SplitLabelAndNumber("Point: 20000");
    CHECK(point.label == "Point");
    CHECK(point.number == "20000");
    const auto spaced = SplitLabelAndNumber("Punkte 1,250");
    CHECK(spaced.label == "Punkte");
    CHECK(spaced.number == "1,250");
    const auto none = SplitLabelAndNumber("No points");
    CHECK(none.label == "No points");
    CHECK(none.number.empty());
    CHECK(SplitLabelAndNumber("").label.empty());
}
TEST_CASE("S9 one-string lines split into their label and their value [data][season]")
{
    const auto life = SplitLabelAndValue("Life: 255/255");
    CHECK(life.label == "Life");
    CHECK(life.number == "255/255");
    const auto dmg = SplitLabelAndValue("Dmg(rate): 1376~2054 (1016)");
    CHECK(dmg.label == "Dmg(rate)");
    CHECK(dmg.number == "1376~2054 (1016)");
    const auto level = SplitLabelAndValue("Level : 1 ");
    CHECK(level.label == "Level");
    CHECK(level.number == "1");
    // No colon: the trailing number, as SplitLabelAndNumber.
    const auto spaced = SplitLabelAndValue("Punkte 1,250");
    CHECK(spaced.label == "Punkte");
    CHECK(spaced.number == "1,250");
    const auto trailing = SplitLabelAndValue("Level 400 ");
    CHECK(trailing.label == "Level");
    CHECK(trailing.number == "400");
    CHECK(SplitLabelAndValue("").label.empty());
}

namespace
{
// A frame whose bitmaps share one atlas png (DefineSubImage): the importer's subImages give each bitmap's
// place in the atlas image they name.
constexpr const char* AtlasFrameJson = R"({
  "version": 9,
  "canvasRect": {"xMin": 0.0, "yMin": 0.0, "xMax": 1024.0, "yMax": 768.0},
  "externalImages": [{"charId": 100, "normalizedPng": "atlas.png", "gfxWidth": 256, "gfxHeight": 128}],
  "subImages": [
    {"charId": 200, "imageCharId": 100, "x": 10, "y": 20, "width": 40, "height": 30},
    {"charId": 201, "imageCharId": 999, "x": 0, "y": 0, "width": 8, "height": 8},
    {"charId": 202, "imageCharId": 100, "x": 0, "y": 0, "width": 0, "height": 8}
  ],
  "shapes": [
    {"charId": 1, "bounds": {"xMin": 0, "yMin": 0, "xMax": 40, "yMax": 30},
     "bitmapFills": [{"bitmapCharId": 200, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 2, "bounds": {"xMin": 0, "yMin": 0, "xMax": 8, "yMax": 8},
     "bitmapFills": [{"bitmapCharId": 201, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]},
    {"charId": 3, "bounds": {"xMin": 0, "yMin": 0, "xMax": 8, "yMax": 8},
     "bitmapFills": [{"bitmapCharId": 202, "matrix": {"sx": 20, "sy": 20, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}]}
  ],
  "sprites": [
    {"charId": 10, "frameCount": 1, "placements": [
      {"depth": 1, "charId": 1, "name": "part", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 5, "ty": 6}},
      {"depth": 2, "charId": 2, "name": "lost", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}},
      {"depth": 3, "charId": 3, "name": "empty", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 0, "ty": 0}}
    ]}
  ],
  "rootPlacements": [
    {"depth": 1, "charId": 10, "name": "g_atlas", "matrix": {"sx": 1, "sy": 1, "r0": 0, "r1": 0, "tx": 100, "ty": 50}}
  ]
})";
} // namespace

TEST_CASE("S9 frame art draws an atlas part from its place in the atlas png [data][season]")
{
    std::string error;
    const auto layout = S9FrameLayout::Parse(AtlasFrameJson, &error);
    REQUIRE_MESSAGE(layout.has_value(), error);

    // Only the part of a known atlas with a size draws: the one of an unknown atlas and the empty one do not.
    const auto art = layout->Art("g_atlas");
    REQUIRE(art.size() == 1);
    CHECK(art[0].png == "atlas.png");
    CHECK(art[0].imageX == 10);
    CHECK(art[0].imageY == 20);
    CHECK(art[0].imageWidth == 40);
    CHECK(art[0].imageHeight == 30);
    CheckRect(art[0].rect, 105.f, 56.f, 40.f, 30.f);
    CHECK_FALSE(art[0].nineSlice);
}

TEST_CASE("S9 frame art of a whole bitmap starts at its png's corner [data][season]")
{
    const auto art = Layout().Art("g_root");
    REQUIRE_FALSE(art.empty());
    for (const auto& piece : art)
    {
        CHECK(piece.imageX == 0);
        CHECK(piece.imageY == 0);
    }
}

TEST_CASE("S9 document entries give the frame, root, element and length unit [ui][season]")
{
    using UI::RmlBridge::ParseS9DocumentEntry;
    using UI::RmlBridge::S9Length;

    const auto px = ParseS9DocumentEntry("InventoryFrame:g_mcInventory panel");
    REQUIRE(px);
    CHECK(px->frame == "InventoryFrame");
    CHECK(px->root == "g_mcInventory");
    CHECK(px->element == "panel");
    CHECK_FALSE(px->dp);
    CHECK(px->scale == doctest::Approx(1.f));
    CHECK(S9Length(40.f, *px) == "40px");

    const auto dp = ParseS9DocumentEntry("MainFrame:g_mcMain hud dp");
    REQUIRE(dp);
    CHECK(dp->dp);
    CHECK(dp->scale == doctest::Approx(1.f));
    CHECK(S9Length(12.5f, *dp) == "12.5dp");

    // canvasdp: a dp document at the S9 windows' size, 768 canvas units to the dp ratio's 480.
    const auto canvas = ParseS9DocumentEntry("Caution:g_mcCaution/mcCaution panel canvasdp");
    REQUIRE(canvas);
    CHECK(canvas->root == "g_mcCaution/mcCaution");
    CHECK(canvas->dp);
    CHECK(canvas->scale == doctest::Approx(0.625f));
    CHECK(S9Length(40.f, *canvas) == "25dp");
    CHECK(S9Length(-80.f, *canvas) == "-50dp");

    CHECK_FALSE(ParseS9DocumentEntry(""));
    CHECK_FALSE(ParseS9DocumentEntry("InventoryFrame panel"));
    CHECK_FALSE(ParseS9DocumentEntry("InventoryFrame:g_mcInventory"));
    CHECK_FALSE(ParseS9DocumentEntry(":g_root panel"));
    CHECK_FALSE(ParseS9DocumentEntry("Frame: panel"));
}

TEST_CASE("The S9 theme lays help, gens and the message box out on their S9 frames [ui][season]")
{
    // [S9Documents] of the shipped themes/s9/theme.ini.
    std::ifstream file(std::filesystem::path(MU_TEST_DATA_DIR) / "Interface/RmlUi/themes/s9/theme.ini");
    REQUIRE(file);
    std::map<std::string, std::string> documents;
    bool inSection = false;
    for (std::string line; std::getline(file, line);)
    {
        if (!line.empty() && line.back() == '\r')
            line.pop_back();
        if (!line.empty() && line.front() == '[')
        {
            inSection = line == "[S9Documents]";
            continue;
        }
        const size_t equals = line.find('=');
        if (inSection && equals != std::string::npos && line.front() != ';' && line.front() != '#')
            documents[line.substr(0, equals)] = line.substr(equals + 1);
    }

    const auto help = UI::RmlBridge::ParseS9DocumentEntry(documents["help_window.rml"]);
    REQUIRE(help);
    CHECK(help->frame == "HelpWindow");
    CHECK(help->root == "g_mcHelpWindow");
    CHECK_FALSE(help->dp);

    const auto gens = UI::RmlBridge::ParseS9DocumentEntry(documents["gens_ranking.rml"]);
    REQUIRE(gens);
    CHECK(gens->frame == "GensFrame");
    CHECK(gens->root == "scene/mcGens");
    CHECK_FALSE(gens->dp);

    const auto caution = UI::RmlBridge::ParseS9DocumentEntry(documents["generic_confirm_dialog.rml"]);
    REQUIRE(caution);
    CHECK(caution->frame == "Caution");
    CHECK(caution->root == "g_mcCaution/mcCaution");
    CHECK(caution->dp);
    CHECK(caution->scale == doctest::Approx(0.625f));

    // Remaining S9-only & event/HUD windows (i129, Windows).
    const auto muun = UI::RmlBridge::ParseS9DocumentEntry(documents["muun_window.rml"]);
    REQUIRE(muun);
    CHECK(muun->frame == "PetInventoryFrame");
    CHECK(muun->root == "g_mcPetInventory");

    const auto pentagram = UI::RmlBridge::ParseS9DocumentEntry(documents["pentagram_window.rml"]);
    REQUIRE(pentagram);
    CHECK(pentagram->frame == "Pentagram");
    CHECK(pentagram->root == "g_mcPentagram");

    const auto bc = UI::RmlBridge::ParseS9DocumentEntry(documents["blood_castle_enter.rml"]);
    REQUIRE(bc);
    CHECK(bc->frame == "EnterBloodCastle");
    CHECK(bc->root == "g_mcEnterBloodCastle");

    const auto eg = UI::RmlBridge::ParseS9DocumentEntry(documents["empire_guardian_enter.rml"]);
    REQUIRE(eg);
    CHECK(eg->frame == "EnterEmpireGuardian");
    CHECK(eg->root == "g_mcEnterEmpireGuardian");
}

TEST_CASE("The S9 message box has an opaque backing and keeps its item preview inside the frame [ui][season]")
{
    std::ifstream file(std::filesystem::path(MU_TEST_DATA_DIR) / "Interface/RmlUi/themes/s9/s9_frames.rcss");
    REQUIRE(file);
    std::string rules;
    for (std::string line; std::getline(file, line);)
        rules += line + "\n";

    // The Caution sheet's box has alpha in its art: without a backing the world shows through the text.
    const std::string backing = "#panel.s9-frame[data-model=\"generic_confirm_dialog\"] { background-color: rgba(";
    const size_t at = rules.find(backing);
    REQUIRE(at != std::string::npos);
    const int alpha = std::stoi(rules.substr(rules.find_last_of(',', rules.find(')', at)) + 1));
    CHECK(alpha >= 230);

    // The model's image reaches 25 dp past its 25 dp slot at most, so it stays inside the box (modern's 50 dp went
    // past its top).
    CHECK(rules.find(".s9-frame #gcd_item3d { left: -25dp; top: -25dp; width: 75dp; height: 75dp; }") !=
          std::string::npos);
}

namespace
{
std::string ReadShippedText(const char* relative)
{
    std::ifstream file(std::filesystem::path(MU_TEST_DATA_DIR) / relative);
    REQUIRE(file);
    std::string text;
    for (std::string line; std::getline(file, line);)
    {
        if (!line.empty() && line.back() == '\r')
            line.pop_back();
        text += line + "\n";
    }
    return text;
}
} // namespace

TEST_CASE("The S9 help names its columns on the header bar and scrolls with S9's scroll bar art [ui][season]")
{
    const std::string rml = ReadShippedText("Interface/RmlUi/themes/s9/help_window.rml");
    CHECK(rml.find("<span id=\"help_head_key\">{{key_heading}}</span>") != std::string::npos);
    CHECK(rml.find("<span id=\"help_head_description\">{{description_heading}}</span>") != std::string::npos);

    const std::string ini = ReadShippedText("Interface/RmlUi/themes/s9/theme.ini");
    CHECK(ini.find("help_head_key=mcHelpWindow/mcHotKey/tfFunction\n") != std::string::npos);
    CHECK(ini.find("help_head_description=mcHelpWindow/mcHotKey/tfFunctionMent\n") != std::string::npos);

    // The list's own scroll bar wears the frame's scroll bar pieces (sbHotKey: 22 x 14 arrows, the 16 x 41 thumb),
    // so the thumb moves with the list.
    const std::string rcss = ReadShippedText("Interface/RmlUi/themes/s9/s9_frames.rcss");
    CHECK(rcss.find(".s9-frame #help_rows scrollbarvertical { width: 22px;") != std::string::npos);
    CHECK(rcss.find("decorator: image(s9tex://scroll01.png fill)") != std::string::npos);
    CHECK(rcss.find("decorator: image(s9tex://scroll_btn01.png)") != std::string::npos);
    CHECK(rcss.find("decorator: image(s9tex://scroll_btn05.png)") != std::string::npos);
    CHECK(rcss.find("decorator: image(s9tex://scroll_bg02.png fill)") != std::string::npos);
}

TEST_CASE("The S9 gens window keeps its long labels at a readable size [ui][season]")
{
    // FitS9Texts shrinks a field's plain text to the field (down to 7 units); "Gens Ranking" and "Gain Contribution"
    // are wider than their 70-unit fields, so they hold their words in an inner span and wrap instead.
    const std::string rml = ReadShippedText("Interface/RmlUi/themes/s9/gens_ranking.rml");
    for (const char* label : {"gr_rank_label", "gr_contrib_label", "gr_desc_label"})
    {
        CAPTURE(label);
        const size_t at = rml.find(std::string("<span id=\"") + label + "\"");
        REQUIRE(at != std::string::npos);
        const std::string element = rml.substr(at, rml.find('\n', at) - at);
        CHECK(element.find("<span class=\"gr-s9-words\">{{") != std::string::npos);
    }
    const std::string rcss = ReadShippedText("Interface/RmlUi/themes/s9/s9_frames.rcss");
    CHECK(rcss.find(".s9-frame .gr-s9-wrap .gr-s9-words { display: block; white-space: normal; font-size: 11px;") !=
          std::string::npos);
}

TEST_CASE("A cooldown wipe is measured on the S9 icon box, so half of the cool time clears half of the icon [ui][season]")
{
    // The wipe's height is a percentage (main_frame.rml), taken from its containing block. Every wipe sits in a
    // cooldown box: the whole slot in the base themes, the 25 x 35 dp icon box in S9. Measured on the 45 dp slot and
    // cut at 35 dp, the S9 wipe left only about 40% of the icon clear at half of the cool time (i174).
    const std::string rml = ReadShippedText("Interface/RmlUi/main_frame.rml");
    size_t wipes = 0;
    for (size_t at = rml.find("<div class=\"cooldown-wipe\""); at != std::string::npos;
         at = rml.find("<div class=\"cooldown-wipe\"", at + 1))
    {
        ++wipes;
        const std::string box = "<div class=\"cooldown-box\">";
        REQUIRE(at >= box.size());
        CHECK(rml.compare(at - box.size(), box.size(), box) == 0);
    }
    CHECK(wipes == 8);

    for (const char* theme : {"Interface/RmlUi/themes/legacy/main_frame.rcss",
                              "Interface/RmlUi/themes/modern/main_frame.rcss"})
    {
        CAPTURE(theme);
        const std::string rcss = ReadShippedText(theme);
        CHECK(rcss.find(".cooldown-box {\n\tposition: absolute;\n\tleft: 0;\n\ttop: 0;\n\twidth: 100%;\n\theight: 100%;") !=
              std::string::npos);
    }

    const std::string s9 = ReadShippedText("Interface/RmlUi/themes/s9/s9_frames.rcss");
    CHECK(s9.find(".s9-frame #skill_slots .cooldown-box, .s9-frame .skill-cell .cooldown-box { left: 5dp; top: 5dp; "
                  "width: 25dp; height: 35dp; }") != std::string::npos);
    CHECK(s9.find("max-height: 35dp") == std::string::npos);
}

TEST_CASE("An S9 list cell's hotkey digit sits inside its icon [ui][season]")
{
    // Modern puts the digit at 2dp, 2dp of the cell; S9's icon box starts at 5dp, 5dp, so the digit was drawn up and
    // to the left of the icon (i174).
    const std::string s9 = ReadShippedText("Interface/RmlUi/themes/s9/s9_frames.rcss");
    CHECK(s9.find(".s9-frame .skill-cell .skill-hotkey-label { left: 7dp; top: 7dp; }") != std::string::npos);
}
