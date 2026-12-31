#include "stdafx.h"
#include <doctest.h>

#include "RmlLayoutFixture.h"
#include "Data/GameData/ServerListData/LoadBar.h"
#include "UI/HUD/ChatLogWindow.h"
#include "UI/RmlBridge/RmlElementBox.h"
#include "UI/RmlBridge/RmlNativeTextFit.h"
#include "UI/RmlBridge/RmlPanelGeometry.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/ThemeInheritance.h"
#include "UI/Scaling/UITransform.h"
#include "UI/Windows/LoginMainWin.h"
#include "../../src/ThirdParty/RmlUi/Source/Core/DecoratorTiled.h"
#include <RmlUi/Core/ComputedValues.h>
#include <RmlUi/Core/ElementText.h>
#include <RmlUi/Core/ElementUtilities.h>
#include <RmlUi/Core/FontEngineInterface.h>
#include <RmlUi/Core/Mesh.h>
#include <RmlUi/Core/StyleSheetTypes.h>
#include <RmlUi/Core/TextShapingContext.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <vector>

namespace
{
Rml::DecoratorTiled::Tile AtlasTile(Rml::DecoratorTiled::TileFitMode mode)
{
    Rml::DecoratorTiled::Tile tile;
    tile.fit_mode = mode;
    tile.size = {8.f, 6.f};
    tile.tile_data_calculated = true;
    tile.tile_data.size = tile.size;
    tile.tile_data.texcoords[0] = {0.25f, 0.25f};
    tile.tile_data.texcoords[1] = {0.5f, 0.5f};
    tile.align[0] = {Rml::Style::LengthPercentage::Percentage, 0.f};
    tile.align[1] = {Rml::Style::LengthPercentage::Percentage, 0.f};
    return tile;
}

// The area the mesh's triangles cover: the surface's area when its quads neither leave gaps nor overlap.
float CoveredArea(const Rml::Mesh& mesh)
{
    float area = 0.f;
    for (size_t i = 0; i + 2 < mesh.indices.size(); i += 3)
    {
        const Rml::Vector2f a = mesh.vertices[mesh.indices[i]].position;
        const Rml::Vector2f b = mesh.vertices[mesh.indices[i + 1]].position;
        const Rml::Vector2f c = mesh.vertices[mesh.indices[i + 2]].position;
        area += std::abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) * 0.5f;
    }
    return area;
}
}

TEST_CASE("atlas repetition clips partial tiles without sampling adjacent sprites [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    auto* document = fixture.LoadMarkup(R"(<rml><body><div id="panel"></div></body></rml>)");
    REQUIRE(document);
    auto* panel = document->GetElementById("panel");
    // Half a texel of the 8 x 6 sprite spanning 0.25..0.5 of the texture: no sample comes closer to its edge.
    const float halfTexelX = 0.5f * 0.25f / 8.f;
    const float halfTexelY = 0.5f * 0.25f / 6.f;
    for (auto mode : {Rml::DecoratorTiled::REPEAT, Rml::DecoratorTiled::REPEAT_X, Rml::DecoratorTiled::REPEAT_Y})
    {
        CAPTURE(mode);
        Rml::Mesh mesh;
        auto tile = AtlasTile(mode);
        tile.GenerateGeometry(mesh, panel->GetComputedValues(), {}, {19.f, 14.f}, {8.f, 6.f});
        const float width = mode == Rml::DecoratorTiled::REPEAT_Y ? 8.f : 19.f;
        const float height = mode == Rml::DecoratorTiled::REPEAT_X ? 6.f : 14.f;
        CHECK(CoveredArea(mesh) == doctest::Approx(width * height));
        for (const auto& vertex : mesh.vertices)
        {
            CHECK(vertex.position.x >= 0.f);
            CHECK(vertex.position.x <= 19.f);
            CHECK(vertex.position.y >= 0.f);
            CHECK(vertex.position.y <= 14.f);
            CHECK(vertex.tex_coord.x >= 0.25f + halfTexelX - 1e-5f);
            CHECK(vertex.tex_coord.x <= 0.5f - halfTexelX + 1e-5f);
            CHECK(vertex.tex_coord.y >= 0.25f + halfTexelY - 1e-5f);
            CHECK(vertex.tex_coord.y <= 0.5f - halfTexelY + 1e-5f);
        }
        CHECK(mesh.vertices.back().position.y == height);
    }
}

TEST_CASE("a sheet sprite stays half a texel inside its sprite at every edge [ui][styling]")
{
    // The cash shop's zone tab: the upper 76 x 23 sprite of a 76 x 46 sheet, drawn at 1.6x. Its bottom edge lies on
    // the next sprite, the others on the texture border.
    UI::Tests::RmlLayoutFixture fixture;
    auto* document = fixture.LoadMarkup(R"(<rml><body><div id="panel"></div></body></rml>)");
    REQUIRE(document);
    auto* panel = document->GetElementById("panel");
    Rml::DecoratorTiled::Tile tile;
    tile.fit_mode = Rml::DecoratorTiled::FILL;
    tile.size = {76.f, 23.f};
    tile.tile_data_calculated = true;
    tile.tile_data.size = tile.size;
    tile.tile_data.texcoords[0] = {0.f, 0.f};
    tile.tile_data.texcoords[1] = {1.f, 0.5f};
    Rml::Mesh mesh;
    tile.GenerateGeometry(mesh, panel->GetComputedValues(), {}, {121.6f, 36.8f}, {121.6f, 36.8f});

    // A band half a texel wide along every edge, the sprite mapped as one quad would be in between.
    CHECK(mesh.vertices.size() == 16);
    float width = 0.f;
    float height = 0.f;
    for (const auto& vertex : mesh.vertices)
    {
        width = std::max(width, vertex.position.x);
        height = std::max(height, vertex.position.y);
    }
    for (const auto& vertex : mesh.vertices)
    {
        CAPTURE(vertex.position.x);
        CAPTURE(vertex.position.y);
        CHECK(vertex.tex_coord.x == doctest::Approx(std::clamp(vertex.position.x / width, 0.5f / 76.f, 75.5f / 76.f)));
        CHECK(vertex.tex_coord.y ==
              doctest::Approx(std::clamp(vertex.position.y / height * 0.5f, 0.5f / 46.f, 22.5f / 46.f)));
    }
    document->Close();
}

TEST_CASE("fractional letter spacing accumulates consistently in measurement and drawing [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    auto* fonts = Rml::GetFontEngineInterface();
    const auto face = fonts->GetFontFaceHandle("liberation sans", Rml::Style::FontStyle::Normal,
                                              Rml::Style::FontWeight::Normal, 16);
    REQUIRE(face);
    const Rml::String text = "iiiiiiii";
    const Rml::String language = "en";
    Rml::TextShapingContext shaping{language};
    const int baseline = fonts->GetStringWidth(face, text, shaping);
    for (float spacing : {0.25f, -0.25f, 2.f})
    {
        CAPTURE(spacing);
        shaping.letter_spacing = spacing;
        const int measured = fonts->GetStringWidth(face, text, shaping);
        CHECK(measured == baseline + static_cast<int>(spacing * text.size()));
        Rml::TexturedMeshList meshes;
        const int drawn = fonts->GenerateString(fixture.context->GetRenderManager(), face, 0, text, {},
                                                Rml::ColourbPremultiplied(255, 255, 255, 255), 1.f, shaping, meshes);
        CHECK(drawn == measured);
    }
}

TEST_CASE("chat fill respects theme insets independently of modal backdrop styles [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const std::string theme : {"legacy", "modern"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "chat_log");
        REQUIRE(document);
        auto* panel = document->GetElementById("panel");
        auto* fill = document->GetElementById("chat_backdrop");
        REQUIRE(panel);
        REQUIRE(fill);
        panel->SetClass("framed", true);
        panel->SetProperty("width", "281px");
        panel->SetProperty("height", "100px");
        fill->SetProperty("left", "10px");
        fill->SetProperty("right", "10px");
        fill->SetProperty("top", "5px");
        fill->SetProperty("bottom", "5px");
        fixture.Refresh();
        CHECK(fill->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(261.f));
        CHECK(fill->GetBox().GetSize(Rml::BoxArea::Border).y == doctest::Approx(90.f));
        document->Close();
    }
}

TEST_CASE("the legacy HUD's menu art reaches the cash shop button [ui][styling]")
{
    // The button row starts 1dp into #buttons; art that ended where #buttons starts left the world
    // showing through that 1dp.
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    auto* document = fixture.Load("legacy", "main_frame");
    REQUIRE(document);
    fixture.Refresh();
    auto* art = document->GetElementById("frame_right");
    auto* button = document->GetElementById("btn_cshop");
    REQUIRE(art);
    REQUIRE(button);
    const float artRight =
        art->GetAbsoluteOffset(Rml::BoxArea::Border).x + art->GetBox().GetSize(Rml::BoxArea::Border).x;
    const float buttonLeft = button->GetAbsoluteOffset(Rml::BoxArea::Border).x;
    CHECK(artRight >= buttonLeft - 0.01f);
    document->Close();
}

namespace
{
struct DrawnRect
{
    float left = 0.f;
    float top = 0.f;
    float right = 0.f;
    float bottom = 0.f;
};

DrawnRect Drawn(Rml::Element& element)
{
    Rml::Vector2f offset, size;
    REQUIRE(UI::RmlBridge::DrawnBox(element, Rml::BoxArea::Border, offset, size));
    return {offset.x, offset.y, offset.x + size.x, offset.y + size.y};
}

Rml::Element& Required(Rml::ElementDocument& document, const char* selector)
{
    Rml::Element* element = document.QuerySelector(selector);
    CAPTURE(selector);
    REQUIRE(element != nullptr);
    return *element;
}

// The element's decorator as the stylesheet declares it, e.g. "ninepatch(option-tab-idle, ...)".
std::string DecoratorText(Rml::Element& element)
{
    const Rml::Property* property = element.GetProperty(Rml::PropertyId::Decorator);
    if (property == nullptr || property->unit != Rml::Unit::DECORATOR)
        return {};
    const auto decorators = property->Get<Rml::DecoratorsPtr>();
    return decorators ? decorators->value : std::string{};
}

// A legacy options tab row of `tabCount` tabs with tab `active` selected, styled by the theme's sheet.
std::string OptionTabRowMarkup(int tabCount, int active)
{
    const auto stylesheet = (std::filesystem::path(MU_RMLUI_DIR) / "themes/legacy/option_window.rcss").generic_string();
    std::string tabs;
    for (int tab = 0; tab < tabCount; ++tab)
        tabs += std::string(R"(<div class="option-tab-btn)") + (tab == active ? " active-tab" : "") + R"(">Tab</div>)";
    return R"(<rml><head><link type="text/rcss" href=")" + stylesheet +
           R"("/></head><body><div id="row" class="option-tab-row" style="width: 404dp;">)" + tabs +
           "</div></body></rml>";
}

// What the element paints: its decorator and the colours that tint, edge or fill it.
std::string PaintText(Rml::Element& element)
{
    const auto& computed = element.GetComputedValues();
    return DecoratorText(element) + '|' + Rml::ToString(computed.image_color()) + '|' +
           Rml::ToString(computed.border_top_color()) + '|' + Rml::ToString(computed.background_color());
}

// An enabled band lights its art under the mouse and when pressed; legacy swaps the sprite.
void CheckEntryArtStates(UI::Tests::RmlLayoutFixture& fixture, const std::string& theme, Rml::Element& band)
{
    auto* art = band.QuerySelector(".entry-btn-art");
    REQUIRE(art);
    const std::string idle = PaintText(*art);
    band.SetPseudoClass("hover", true);
    fixture.Refresh();
    const std::string hovered = PaintText(*art);
    band.SetPseudoClass("active", true);
    fixture.Refresh();
    const std::string pressed = PaintText(*art);
    CHECK(hovered != idle);
    CHECK(pressed != idle);
    if (theme != "legacy")
        return;
    CHECK(idle.find("(entry-btn-up)") != std::string::npos);
    CHECK(hovered.find("(entry-btn-over)") != std::string::npos);
    CHECK(pressed.find("(entry-btn-down)") != std::string::npos);
}

// Lays out the first level band of an event entry window and checks that whatever paints it covers
// the whole band.
void CheckEntryArt(UI::Tests::RmlLayoutFixture& fixture, const std::string& theme, const std::string& window,
                   Rml::Vector2i viewport)
{
    CAPTURE(theme);
    CAPTURE(window);
    CAPTURE(viewport.x);
    fixture.Configure(viewport, 100);
    auto* document = fixture.Load(theme, window);
    REQUIRE(document);
    UI::RmlBridge::SlotPlacement placement;
    placement.Set(0.f, 0.f, UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX);
    placement.Apply(document, "panel");
    auto* band = document->QuerySelector(".entry-btn");
    REQUIRE(band);
    band->SetClass("enabled", true);
    auto* label = band->QuerySelector(".entry-label");
    REQUIRE(label);
    label->SetInnerRML("The 1 Square (15-130 level)");
    fixture.Refresh();
    const Rml::Vector2f bandSize = band->GetBox().GetSize(Rml::BoxArea::Border);
    REQUIRE(bandSize.y > label->GetBox().GetSize(Rml::BoxArea::Border).y);
    Rml::ElementList painters;
    band->QuerySelectorAll(painters, "*");
    painters.push_back(band);
    int painted = 0;
    for (auto* painter : painters)
    {
        const auto& computed = painter->GetComputedValues();
        if (!computed.has_decorator() && computed.background_color().alpha == 0)
            continue;
        ++painted;
        const Rml::Vector2f size = painter->GetBox().GetSize(Rml::BoxArea::Border);
        CHECK(size.x == doctest::Approx(bandSize.x));
        CHECK(size.y == doctest::Approx(bandSize.y));
    }
    CHECK(painted > 0);
    CheckEntryArtStates(fixture, theme, *band);
    fixture.context->UnloadDocument(document);
    fixture.Refresh();
}
} // namespace

TEST_CASE("the event entry level art covers its whole band in every theme [ui][styling]")
{
    // The band is an auto-height flex box that grows to its minimum height, and its art an absolute
    // child (classic: a block band). RmlUi used to size such a child against the flex box's height
    // from before that growth (FlexContainer::Close kept its pre-layout box), so the art covered only
    // the band's padding: a strip above the label.
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "classic"})
        for (const char* window : {"devil_square_enter", "blood_castle_enter"})
            for (Rml::Vector2i viewport : {Rml::Vector2i{1024, 768}, Rml::Vector2i{1920, 1080}})
                CheckEntryArt(fixture, theme, window, viewport);
}

TEST_CASE("the legacy character window shows the points to spend between the summary and STR [ui][styling]")
{
    constexpr float Tolerance = 0.5f;
    UI::Tests::RmlLayoutFixture fixture;
    struct Screen
    {
        Rml::Vector2i viewport;
        int percent;
        float contentScale;
    };
    const Screen screens[] = {{{800, 600}, 100, 1.f},    {{1024, 768}, 75, 1.f},    {{1024, 768}, 100, 1.f},
                              {{1280, 720}, 100, 1.f},   {{1280, 720}, 150, 1.f},   {{1920, 1080}, 100, 1.f},
                              {{1920, 1080}, 125, 1.f},  {{1920, 1080}, 150, 1.f},  {{2560, 1440}, 100, 1.f},
                              {{1920, 1080}, 100, 1.5f}, {{2560, 1440}, 100, 1.5f}, {{3840, 2160}, 100, 2.f}};
    for (const auto& [viewport, percent, contentScale] : screens)
    {
        CAPTURE(viewport.x);
        CAPTURE(viewport.y);
        CAPTURE(percent);
        CAPTURE(contentScale);
        fixture.Configure(viewport, percent, contentScale);
        auto* document = fixture.Load("legacy", "character_info");
        REQUIRE(document);
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX);
        placement.Apply(document, "panel");
        auto& panelEl = Required(*document, "#panel");
        panelEl.SetClass("has-levelup", true);
        auto& level = Required(*document, ".level-label");
        auto& pointsPlate = Required(*document, ".levelup-point-plate");
        auto& points = Required(*document, ".levelup-point-text");
        level.SetInnerRML("Level");
        points.SetInnerRML("Point");
        fixture.Refresh();

        const DrawnRect panel = Drawn(panelEl);
        const DrawnRect levelBox = Drawn(level);
        const DrawnRect expRow = Drawn(Required(*document, ".point-text"));
        const DrawnRect pointsBox = Drawn(pointsPlate);
        const DrawnRect strength = Drawn(Required(*document, ".attr-textbox-str"));
        CHECK(pointsBox.top >= expRow.bottom - Tolerance);
        CHECK(pointsBox.bottom <= strength.top + Tolerance);
        CHECK(pointsBox.right <= panel.right + Tolerance);
        CHECK(UI::RmlBridge::DrawnScale(points) == doctest::Approx(UI::RmlBridge::DrawnScale(level)));
        CHECK((pointsBox.top >= levelBox.bottom || pointsBox.left >= levelBox.right));

        const DrawnRect command = Drawn(Required(*document, ".attr-textbox-cmd"));
        const DrawnRect actions = Drawn(Required(*document, ".info-btn-quest"));
        CHECK(command.bottom <= actions.top);

        // When no points remain, the banner hides and STR collapses cleanly up without a hole.
        panelEl.SetClass("has-levelup", false);
        pointsPlate.SetClass("hidden", true);
        points.SetClass("hidden", true);
        fixture.Refresh();
        CHECK(pointsPlate.GetComputedValues().display() == Rml::Style::Display::None);
        CHECK(Drawn(Required(*document, ".attr-textbox-str")).top >= expRow.bottom - Tolerance);
        CHECK(Drawn(Required(*document, ".attr-textbox-str")).top < strength.top - Tolerance);

        fixture.context->UnloadDocument(document);
        fixture.Refresh();
    }
}

TEST_CASE("every legacy attribute row sits the points' room lower than the original [ui][styling]")
{
    constexpr float PointsRoom = 23.f;
    constexpr size_t RowElements = 24; // 5 text boxes, labels, values and buttons; 4 line blocks
    UI::Tests::RmlLayoutFixture fixture;
    const std::pair<Rml::Vector2i, int> screens[] = {
        {{800, 600}, 100}, {{1024, 768}, 75}, {{1024, 768}, 100}, {{1920, 1080}, 100}};
    for (const auto& [viewport, percent] : screens)
    {
        CAPTURE(viewport.x);
        CAPTURE(percent);
        fixture.Configure(viewport, percent);
        auto* document = fixture.Load("legacy", "character_info");
        REQUIRE(document);
        Required(*document, "#panel").SetClass("has-levelup", true);
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX);
        placement.Apply(document, "panel");
        fixture.Refresh();
        Rml::ElementList rows;
        document->QuerySelectorAll(rows, ".attr-textbox, .attr-label, .attr-value, .attr-lines, .stat-btn");
        REQUIRE(rows.size() == RowElements);
        std::vector<float> tops;
        for (auto* row : rows)
            tops.push_back(row->GetAbsoluteOffset(Rml::BoxArea::Border).y);
        Required(*document, "#panel").SetClass("has-levelup", false);
        fixture.Refresh();
        for (size_t row = 0; row < rows.size(); ++row)
        {
            CAPTURE(rows[row]->GetClassNames());
            CHECK(tops[row] - rows[row]->GetAbsoluteOffset(Rml::BoxArea::Border).y == doctest::Approx(PointsRoom));
        }
        fixture.context->UnloadDocument(document);
        fixture.Refresh();
    }
}

TEST_CASE("a long name of an attribute stays on one line inside its steel plate without touching the value [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const Rml::Vector2i viewport : {Rml::Vector2i{800, 600}, Rml::Vector2i{1024, 768}, Rml::Vector2i{1920, 1080}})
    {
        CAPTURE(viewport.x);
        fixture.Configure(viewport, 100);
        auto* document = fixture.Load("legacy", "character_info");
        REQUIRE(document);
        const float scale = UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX;
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, scale);
        placement.Apply(document, "panel");
        for (const char* row : {"str", "agi", "vit", "ene"})
        {
            CAPTURE(row);
            auto& label = Required(*document, (std::string(".attr-label-") + row).c_str());
            auto& value = Required(*document, (std::string(".attr-value-") + row).c_str());
            auto& plate = Required(*document, (std::string(".attr-textbox-") + row).c_str());
            label.SetInnerRML("<span>Nhanh nh\xE1\xBA\xB9n</span>");
            value.SetInnerRML("65,000");
            fixture.Refresh();
            const DrawnRect labelRect = Drawn(label);
            const DrawnRect valueRect = Drawn(value);
            const DrawnRect plateRect = Drawn(plate);
            CHECK(labelRect.left >= plateRect.left);
            CHECK(valueRect.right <= plateRect.right);
            CHECK(labelRect.right <= valueRect.left + 1.f);
        }
        fixture.context->UnloadDocument(document);
        fixture.Refresh();
    }
}

TEST_CASE("every legacy attribute row sits the points' room lower than the original [ui][styling]")
{
    constexpr float PointsRoom = 23.f;
    constexpr size_t RowElements = 24; // 5 text boxes, labels, values and buttons; 4 line blocks
    UI::Tests::RmlLayoutFixture fixture;
    const std::pair<Rml::Vector2i, int> screens[] = {
        {{800, 600}, 100}, {{1024, 768}, 75}, {{1024, 768}, 100}, {{1920, 1080}, 100}};
    for (const auto& [viewport, percent] : screens)
    {
        CAPTURE(viewport.x);
        CAPTURE(percent);
        fixture.Configure(viewport, percent);
        auto* document = fixture.Load("legacy", "character_info");
        REQUIRE(document);
        Required(*document, "#panel").SetClass("has-levelup", true);
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX);
        placement.Apply(document, "panel");
        fixture.Refresh();
        Rml::ElementList rows;
        document->QuerySelectorAll(rows, ".attr-textbox, .attr-label, .attr-value, .attr-lines, .stat-btn");
        REQUIRE(rows.size() == RowElements);
        std::vector<float> tops;
        for (auto* row : rows)
            tops.push_back(row->GetAbsoluteOffset(Rml::BoxArea::Border).y);
        Required(*document, "#panel").SetClass("has-levelup", false);
        fixture.Refresh();
        for (size_t row = 0; row < rows.size(); ++row)
        {
            CAPTURE(rows[row]->GetClassNames());
            CHECK(tops[row] - rows[row]->GetAbsoluteOffset(Rml::BoxArea::Border).y == doctest::Approx(PointsRoom));
        }
        fixture.context->UnloadDocument(document);
        fixture.Refresh();
    }
}

// The character window's attribute rows leave room for their lines: the strength's three (with the critical damage
// rate), the agility's three, a Dark Lord's vitality line and two energy lines above its Command row, and a Rage
// Fighter's two vitality lines (its energy row moves down a line) and three energy lines above the buttons. Classic
// takes its base styles (the text's counter-scale) from legacy, which this fixture doesn't follow; its rows are 60px
// apart with 12px lines, room for three under each.
TEST_CASE("the legacy and modern character windows have room for each attribute row's lines [ui][styling]")
{
    constexpr float Tolerance = 0.5f;
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const auto fill = [](Rml::ElementDocument& document, const char* selector, int lines)
    {
        Rml::String markup;
        for (int line = 0; line < lines; ++line)
            markup += "<span>Defense (rate):1549 (313 +31)</span>";
        Rml::Element& block = Required(document, selector);
        block.SetInnerRML(markup);
        return block.GetLastChild();
    };
    const auto top = [](Rml::ElementDocument& document, const char* selector)
    { return Drawn(Required(document, selector)).top + Tolerance; };
    for (const std::string theme : {"legacy", "modern"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "character_info");
        REQUIRE(document);
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, UI::Scaling::DockRightTransform(1024, 768).scaleX);
        placement.Apply(document, "panel");
        Rml::Element* strength = fill(*document, ".attr-lines-str", 3);
        Rml::Element* agility = fill(*document, ".attr-lines-agi", 3);
        Rml::Element* vitality = fill(*document, ".attr-lines-vit", 1);
        Rml::Element* energy = fill(*document, ".attr-lines-ene", 2);
        fixture.Refresh();
        CHECK(Drawn(*strength).bottom <= top(*document, ".attr-textbox-agi"));
        CHECK(Drawn(*agility).bottom <= top(*document, ".attr-textbox-vit"));
        CHECK(Drawn(*vitality).bottom <= top(*document, ".attr-textbox-ene"));
        CHECK(Drawn(*energy).bottom <= top(*document, ".attr-textbox-cmd"));

        Required(*document, "#panel").SetClass("vitality-two-lines", true);
        vitality = fill(*document, ".attr-lines-vit", 2);
        energy = fill(*document, ".attr-lines-ene", 3);
        fixture.Refresh();
        CHECK(Drawn(*vitality).bottom <= top(*document, ".attr-textbox-ene"));
        CHECK(Drawn(*energy).bottom <= top(*document, "#btn_quest"));

        fixture.context->UnloadDocument(document);
        fixture.Refresh();
    }
}

TEST_CASE("every legacy attribute row sits the points' room lower than the original [ui][styling]")
{
    constexpr float PointsRoom = 23.f;
    constexpr size_t RowElements = 24; // 5 text boxes, labels, values and buttons; 4 line blocks
    UI::Tests::RmlLayoutFixture fixture;
    const std::pair<Rml::Vector2i, int> screens[] = {
        {{800, 600}, 100}, {{1024, 768}, 75}, {{1024, 768}, 100}, {{1920, 1080}, 100}};
    for (const auto& [viewport, percent] : screens)
    {
        CAPTURE(viewport.x);
        CAPTURE(percent);
        fixture.Configure(viewport, percent);
        auto* document = fixture.Load("legacy", "character_info");
        REQUIRE(document);
        Required(*document, "#panel").SetClass("has-levelup", true);
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX);
        placement.Apply(document, "panel");
        fixture.Refresh();
        Rml::ElementList rows;
        document->QuerySelectorAll(rows, ".attr-textbox, .attr-label, .attr-value, .attr-lines, .stat-btn");
        REQUIRE(rows.size() == RowElements);
        std::vector<float> tops;
        for (auto* row : rows)
            tops.push_back(row->GetAbsoluteOffset(Rml::BoxArea::Border).y);
        Required(*document, "#panel").SetClass("has-levelup", false);
        fixture.Refresh();
        for (size_t row = 0; row < rows.size(); ++row)
        {
            CAPTURE(rows[row]->GetClassNames());
            CHECK(tops[row] - rows[row]->GetAbsoluteOffset(Rml::BoxArea::Border).y == doctest::Approx(PointsRoom));
        }
        fixture.context->UnloadDocument(document);
        fixture.Refresh();
    }
}

TEST_CASE("the legacy options tabs each paint their own tab, so a separator sits between every two [ui][styling]")
{
    // One 3-tab strip stretched under the whole row put its two separators across the labels. Each
    // tab now paints one cell of it; the last also takes the strip's closing column, and the selected
    // tab keeps its own art wherever it is.
    constexpr int TabCount = 5;
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    for (int active : {0, TabCount - 1})
    {
        CAPTURE(active);
        auto* document = fixture.LoadMarkup(OptionTabRowMarkup(TabCount, active));
        REQUIRE(document);
        auto* row = document->GetElementById("row");
        REQUIRE(row);
        Rml::ElementList tabs;
        row->QuerySelectorAll(tabs, ".option-tab-btn");
        REQUIRE(tabs.size() == TabCount);
        CHECK_FALSE(row->GetComputedValues().has_decorator());
        const float rowLeft = row->GetAbsoluteOffset(Rml::BoxArea::Content).x;
        float edge = rowLeft;
        for (int tab = 0; tab < TabCount; ++tab)
        {
            CAPTURE(tab);
            const char* sprite = tab == active         ? "option-tab-active"
                                 : tab == TabCount - 1 ? "option-tab-idle-last"
                                                       : "option-tab-idle";
            CHECK(DecoratorText(*tabs[tab]).find(std::string("(") + sprite + ",") != std::string::npos);
            const float left = tabs[tab]->GetAbsoluteOffset(Rml::BoxArea::Border).x;
            CHECK(left == doctest::Approx(edge));
            edge = left + tabs[tab]->GetBox().GetSize(Rml::BoxArea::Border).x;
        }
        CHECK(edge == doctest::Approx(rowLeft + row->GetBox().GetSize(Rml::BoxArea::Content).x));
        document->Close();
    }
}

namespace
{
// A box in layout coordinates, the same for every element of one document.
struct LayoutRect
{
    float left = 0.f;
    float top = 0.f;
    float right = 0.f;
    float bottom = 0.f;

    float Width() const { return right - left; }
    float Middle() const { return (left + right) * 0.5f; }
    float Center() const { return (top + bottom) * 0.5f; }
};

LayoutRect LaidOut(Rml::Element& element, Rml::BoxArea area)
{
    const Rml::Vector2f offset = element.GetAbsoluteOffset(area);
    const Rml::Vector2f size = element.GetBox().GetSize(area);
    return {offset.x, offset.y, offset.x + size.x, offset.y + size.y};
}

float BorderWidth(Rml::Element& element)
{
    return element.GetBox().GetSize(Rml::BoxArea::Border).x;
}

Rml::Element& Child(Rml::Element& parent, const char* selector)
{
    Rml::Element* element = parent.QuerySelector(selector);
    CAPTURE(selector);
    REQUIRE(element != nullptr);
    return *element;
}

constexpr int ChannelRowCount = 20;
constexpr int LongChannelRow = 2;
constexpr const char* LongChannelName = "Valhalla-20 (Gold Non-PvP Premium Plus)";
constexpr const char* LongLoadText = "Every place on this server is taken";

// What the channel list shows (server_select.rml without its bindings): its rows' names and the load text of
// the row LongChannelRow, and the texts of its sizer row.
struct ChannelListTexts
{
    int count = 1;
    // The name of the row LongChannelRow; the others are short ("Valhalla-1").
    std::string longName;
    // The load text of the row LongChannelRow; empty while it can be joined.
    std::string load;
    std::vector<std::string> sizerNames = {"Valhalla-1"};
    std::vector<std::string> sizerLoads;
};

struct ChannelList
{
    Rml::ElementDocument* document = nullptr;
    std::vector<Rml::Element*> rows;
    Rml::Element* sizer = nullptr;
};

// A load text as the server list styles it: bold, not italic, as the fixture has no italic face and a text
// without its face is laid out with no width.
std::string LoadTextMarkup(const std::string& text, const char* classes)
{
    return std::string(R"(<div class=")") + classes + R"( bold">)" + text + "</div>";
}

ChannelList LoadChannelList(UI::Tests::RmlLayoutFixture& fixture, const char* theme, const ChannelListTexts& texts)
{
    const std::string markup = UI::Tests::AssetMarkup(theme, "server_select");
    ChannelList list;
    list.document = fixture.LoadMarkup(markup);
    REQUIRE(list.document);
    // The root size the game gives a "scene-window-scale" document in a theme with native text sizes
    // (RmlNativeText.h): 1rem is one original pixel. Classic builds on legacy.
    if (std::string(theme) != "modern")
    {
        const Rml::Vector2i window = fixture.context->GetDimensions();
        list.document->SetProperty(Rml::PropertyId::FontSize,
                                   Rml::Property(UI::Scaling::SceneWindowScale(window.x, window.y), Rml::Unit::PX));
    }
    list.sizer = &Required(*list.document, ".server-row-sizer");
    Rml::Element* templateRow = list.document->QuerySelector(".server-row");
    REQUIRE(templateRow);
    REQUIRE(templateRow != list.sizer);
    Rml::Element* rows = templateRow->GetParentNode();
    for (int row = 1; row < texts.count; ++row)
        rows->InsertBefore(templateRow->Clone(), list.sizer);
    for (int row = 0; row < rows->GetNumChildren(); ++row)
    {
        Rml::Element* channel = rows->GetChild(row);
        if (channel == list.sizer)
            continue;
        const bool isLong = row == LongChannelRow;
        Child(*channel, ".server-name")
            .SetInnerRML(isLong && !texts.longName.empty() ? texts.longName : "Valhalla-" + std::to_string(row + 1));
        // Every row has the bar's ten segments; a full one has its load text's line over them too.
        std::string segments;
        for (int segment = 0; segment < Data::ServerList::LoadBarSegmentCount; ++segment)
            segments += R"(<div class="server-gauge-segment"><div class="server-gauge-fill"></div></div>)";
        Child(*channel, ".server-gauge-slot").SetInnerRML(segments);
        Rml::Element& loadLine = Child(*channel, ".server-load-line");
        if (isLong && !texts.load.empty())
        {
            Rml::Element& load = Child(loadLine, ".server-load");
            load.SetInnerRML(texts.load);
            load.SetClass("bold", true);
        }
        else
        {
            channel->RemoveChild(&loadLine);
        }
        list.rows.push_back(channel);
    }
    std::string names;
    for (const std::string& name : texts.sizerNames)
        names += R"(<div class="server-sizer">)" + name + "</div>";
    std::string loads;
    for (const std::string& load : texts.sizerLoads)
        loads += LoadTextMarkup(load, "server-load server-sizer");
    Child(*list.sizer, ".server-name").SetInnerRML(names);
    Child(*list.sizer, ".server-load-sizer").SetInnerRML(loads);
    fixture.Refresh();
    return list;
}

void Unload(UI::Tests::RmlLayoutFixture& fixture, const ChannelList& list)
{
    list.document->Close();
    fixture.Refresh();
}

// The row's bar segments, as laid out.
std::vector<LayoutRect> Segments(Rml::Element& row)
{
    Rml::ElementList segments;
    row.QuerySelectorAll(segments, ".server-gauge-segment");
    std::vector<LayoutRect> rects;
    for (Rml::Element* segment : segments)
        rects.push_back(LaidOut(*segment, Rml::BoxArea::Border));
    return rects;
}

// The segments a full row's load text covers, measured as CServerSelWin::FitLoadTexts does.
Data::ServerList::CoveredSegments CoveredByLoadText(Rml::Element& row)
{
    std::vector<Data::ServerList::SegmentSpan> spans;
    for (const LayoutRect& segment : Segments(row))
        spans.push_back({segment.left, segment.Width()});
    const LayoutRect text = LaidOut(Child(row, ".server-load"), Rml::BoxArea::Border);
    return Data::ServerList::GetCoveredSegments(spans, text.left, text.right);
}

// The width of the rows of a list with these texts.
float RowWidth(UI::Tests::RmlLayoutFixture& fixture, const char* theme, const ChannelListTexts& texts)
{
    const ChannelList list = LoadChannelList(fixture, theme, texts);
    const float width = BorderWidth(*list.rows.front());
    Unload(fixture, list);
    return width;
}
} // namespace

TEST_CASE("every channel row is as wide as the longest text any channel can have, in every theme [ui][styling]")
{
    // The rows had a fixed width, so a long text ran out of its button; sized by the texts shown, they grew
    // whenever a server became full or overloaded. And a scrolling list's scrollbar takes its width from
    // content sized without it, which would squeeze the rows again.
    constexpr float Tolerance = 1.f;
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "classic"})
    {
        for (const Rml::Vector2i viewport : {Rml::Vector2i{1024, 768}, Rml::Vector2i{1920, 1080}})
        {
            CAPTURE(std::string(theme));
            CAPTURE(viewport.x);
            fixture.Configure(viewport, 100);

            const float shortWidth = RowWidth(fixture, theme, {});

            ChannelListTexts texts;
            texts.count = ChannelRowCount;
            texts.longName = LongChannelName;
            texts.load = "Overloaded";
            texts.sizerNames = {"Valhalla-1", LongChannelName, "Midgard-1"};
            texts.sizerLoads = {"Overloaded", "(Full)"};
            const ChannelList list = LoadChannelList(fixture, theme, texts);
            REQUIRE(list.rows.size() == ChannelRowCount);
            Rml::Element& column = Required(*list.document, "#server_col");
            REQUIRE(column.GetScrollHeight() > column.GetClientHeight());
            Rml::Element& longRow = *list.rows[LongChannelRow];
            Rml::Element& openRow = *list.rows.front();
            const float width = BorderWidth(longRow);
            CHECK(width > shortWidth + Tolerance);
            for (Rml::Element* row : list.rows)
                CHECK(BorderWidth(*row) == doctest::Approx(width));

            // The name at the left of the row's text area, and it fits.
            const LayoutRect content = LaidOut(longRow, Rml::BoxArea::Content);
            Rml::Element& nameBox = Child(longRow, ".server-name");
            const LayoutRect name = LaidOut(nameBox, Rml::BoxArea::Border);
            CHECK(name.left == doctest::Approx(content.left));
            CHECK(nameBox.GetScrollWidth() <= name.Width() + Tolerance);

            // The load text centered on the bar, whose segments are where an open row has them; those it covers
            // hide, the same number on each side, at least one stays on each side and none of the others is
            // under it.
            const LayoutRect openRowBox = LaidOut(openRow, Rml::BoxArea::Border);
            const LayoutRect gauge = LaidOut(Child(openRow, ".server-gauge-slot"), Rml::BoxArea::Border);
            const LayoutRect row = LaidOut(longRow, Rml::BoxArea::Border);
            const LayoutRect line = LaidOut(Child(longRow, ".server-load-line"), Rml::BoxArea::Border);
            CHECK(line.Center() - row.top == doctest::Approx(gauge.Center() - openRowBox.top).epsilon(0.05));
            CHECK(line.bottom <= row.bottom);
            const LayoutRect load = LaidOut(Child(longRow, ".server-load"), Rml::BoxArea::Border);
            CHECK(load.Width() > Tolerance);
            CHECK(load.Middle() - row.left == doctest::Approx(gauge.Middle() - openRowBox.left).epsilon(0.01));
            const std::vector<LayoutRect> openSegments = Segments(openRow);
            const std::vector<LayoutRect> fullSegments = Segments(longRow);
            REQUIRE(fullSegments.size() == static_cast<size_t>(Data::ServerList::LoadBarSegmentCount));
            REQUIRE(openSegments.size() == fullSegments.size());
            for (size_t segment = 0; segment < fullSegments.size(); ++segment)
            {
                CAPTURE(segment);
                CHECK(fullSegments[segment].left - row.left ==
                      doctest::Approx(openSegments[segment].left - openRowBox.left));
                CHECK(fullSegments[segment].Width() == doctest::Approx(openSegments[segment].Width()));
            }
            const Data::ServerList::CoveredSegments covered = CoveredByLoadText(longRow);
            CHECK(covered.first >= 1);
            CHECK(covered.end > covered.first);
            CHECK(covered.first == Data::ServerList::LoadBarSegmentCount - covered.end);
            for (int segment = 0; segment < Data::ServerList::LoadBarSegmentCount; ++segment)
            {
                if (segment >= covered.first && segment < covered.end)
                    continue;
                CAPTURE(segment);
                const LayoutRect& shown = fullSegments[static_cast<size_t>(segment)];
                CHECK((shown.right <= load.left + 0.01f || shown.left >= load.right - 0.01f));
            }

            // The scrollbar sits beside the rows and takes no width from them.
            Rml::Element* scrollbar = nullptr;
            for (int child = 0; child < column.GetNumChildren(true); ++child)
            {
                if (column.GetChild(child)->GetTagName() == "scrollbarvertical")
                    scrollbar = column.GetChild(child);
            }
            REQUIRE(scrollbar);
            CHECK(row.right <= LaidOut(*scrollbar, Rml::BoxArea::Border).left + 0.01f);

            // The sizer row takes no room after the last row.
            const LayoutRect first = LaidOut(*list.rows.front(), Rml::BoxArea::Border);
            const LayoutRect last = LaidOut(*list.rows.back(), Rml::BoxArea::Border);
            CHECK(LaidOut(*list.sizer, Rml::BoxArea::Border).bottom <= last.bottom + 0.01f);
            CHECK(column.GetScrollHeight() <= last.bottom - first.top + Tolerance);

            // The bar spans the row below the name.
            const LayoutRect openName = LaidOut(Child(openRow, ".server-name"), Rml::BoxArea::Border);
            CHECK(gauge.left >= openRowBox.left);
            CHECK(gauge.right <= openRowBox.right);
            CHECK(gauge.Width() > (openRowBox.right - openRowBox.left) * 0.75f);
            CHECK(gauge.top >= openName.bottom);
            CHECK(gauge.bottom <= openRowBox.bottom);
            if (std::string(theme) != "classic")
                CHECK(line.top >= LaidOut(Child(longRow, ".server-name"), Rml::BoxArea::Border).bottom - 0.01f);
            if (std::string(theme) == "legacy")
            {
                // At least the bar's own height free above it, to the name, and below it, to the frame's edge.
                const float barHeight = gauge.bottom - gauge.top;
                CHECK(gauge.top - openName.bottom >= barHeight - 0.01f);
                CHECK(openRowBox.bottom - gauge.bottom >= barHeight - 0.01f);
            }
            Unload(fixture, list);

            // Neither the loads shown nor the group's own names change the width: the sizer row has every text.
            ChannelListTexts calm = texts;
            calm.count = LongChannelRow + 1;
            calm.load.clear();
            CHECK(RowWidth(fixture, theme, calm) == doctest::Approx(width));
            ChannelListTexts otherGroup = calm;
            otherGroup.longName.clear();
            CHECK(RowWidth(fixture, theme, otherGroup) == doctest::Approx(width));

            // A load text too long for the names' width widens the rows, so its line keeps segments.
            ChannelListTexts longLoad = otherGroup;
            longLoad.load = LongLoadText;
            longLoad.sizerLoads = {LongLoadText};
            const ChannelList wide = LoadChannelList(fixture, theme, longLoad);
            CHECK(BorderWidth(*wide.rows.front()) > width + Tolerance);
            CHECK(CoveredByLoadText(*wide.rows[LongChannelRow]).first >= 1);
            Unload(fixture, wide);
        }
    }
}

TEST_CASE("a style that reads a custom property follows a later change of that property [ui][styling]")
{
    // Stylesheets size text through custom properties (e.g. font-size: calc(13px * var(--root-scale))) that the
    // scaling code sets, and changes, after the first layout: a live resize or a new UI scale must resize the
    // text, and what is measured in em must follow it.
    UI::Tests::RmlLayoutFixture fixture;
    auto* document = fixture.LoadMarkup(R"(<rml><head><style>
        body { --scale: 1; }
        div { display: block; }
        #mid { --text: calc(10px * var(--scale)); }
        #direct { font-size: var(--px); line-height: 1.5; padding-left: 1em; }
        #scaled { font-size: var(--text); }
        #scaled span { display: block; padding-left: 2em; }
        #line { font-size: 10px; line-height: var(--line); }
        #others { opacity: var(--fade); width: var(--w); color: var(--c); padding-right: var(--pad); }
    </style></head><body>
        <div id="mid">
            <div id="direct" style="--px: 10px;">x</div>
            <div id="scaled">x<span id="nested">y</span></div>
        </div>
        <div id="line" style="--line: 12px;">x</div>
        <div id="others" style="--fade: 1; --w: 20px; --c: #ffffff; --pad: 3px;">x</div>
    </body></rml>)");
    Rml::Element& direct = Required(*document, "#direct");
    Rml::Element& scaled = Required(*document, "#scaled");
    Rml::Element& nested = Required(*document, "#nested");
    Rml::Element& line = Required(*document, "#line");
    Rml::Element& others = Required(*document, "#others");
    REQUIRE(direct.GetComputedValues().font_size() == doctest::Approx(10.f));
    REQUIRE(scaled.GetComputedValues().font_size() == doctest::Approx(10.f));

    SUBCASE("on the element itself")
    {
        direct.SetProperty("--px", "16px");
        fixture.Refresh();
        CHECK(direct.GetComputedValues().font_size() == doctest::Approx(16.f));
        CHECK(direct.GetComputedValues().line_height().value == doctest::Approx(24.f));
        CHECK(direct.GetBox().GetEdge(Rml::BoxArea::Padding, Rml::BoxEdge::Left) == doctest::Approx(16.f));
    }

    SUBCASE("on an ancestor, through another custom property")
    {
        document->SetProperty("--scale", "2");
        fixture.Refresh();
        CHECK(scaled.GetComputedValues().font_size() == doctest::Approx(20.f));
        CHECK(nested.GetComputedValues().font_size() == doctest::Approx(20.f));
        CHECK(nested.GetBox().GetEdge(Rml::BoxArea::Padding, Rml::BoxEdge::Left) == doctest::Approx(40.f));
    }

    SUBCASE("a line height of its own")
    {
        line.SetProperty("--line", "18px");
        fixture.Refresh();
        CHECK(line.GetComputedValues().line_height().value == doctest::Approx(18.f));
    }

    SUBCASE("other property kinds")
    {
        others.SetProperty("--fade", "0.5");
        others.SetProperty("--w", "30px");
        others.SetProperty("--c", "#ff0000");
        others.SetProperty("--pad", "5px");
        fixture.Refresh();
        CHECK(others.GetComputedValues().opacity() == doctest::Approx(0.5f));
        CHECK(others.GetBox().GetSize().x == doctest::Approx(30.f));
        CHECK(others.GetComputedValues().color() == Rml::Colourb(255, 0, 0));
        CHECK(others.GetBox().GetEdge(Rml::BoxArea::Padding, Rml::BoxEdge::Right) == doctest::Approx(5.f));
    }
    document->Close();
    fixture.Refresh();
}

TEST_CASE("modern top-right button panel collapses the cash shop gap when cash shop is hidden [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({640, 480}, 100);
    auto* document = fixture.Load("modern", "main_frame_top");
    REQUIRE(document);
    fixture.Refresh();

    Rml::Element& panel = Required(*document, "#buttons_top");
    Rml::Element& cshop = Required(*document, "#btn_cshop_top");
    Rml::Element& chainfo = Required(*document, "#btn_chainfo_top");
    Rml::Element& windowBtn = Required(*document, "#btn_window_top");

    CHECK(panel.GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(258.f));

    cshop.SetProperty("display", "none");
    fixture.Refresh();

    const float panelLeft = panel.GetAbsoluteOffset(Rml::BoxArea::Border).x;
    const float panelWidth = panel.GetBox().GetSize(Rml::BoxArea::Border).x;
    const float chainfoLeft = chainfo.GetAbsoluteOffset(Rml::BoxArea::Border).x;
    const float windowRight =
        windowBtn.GetAbsoluteOffset(Rml::BoxArea::Border).x + windowBtn.GetBox().GetSize(Rml::BoxArea::Border).x;
    CHECK(panelWidth == doctest::Approx(208.f));
    CHECK(chainfoLeft - panelLeft == doctest::Approx(4.f));
    CHECK(windowRight <= panelLeft + panelWidth + 0.01f);

    fixture.Configure({1024, 768}, 100);
    fixture.Refresh();
    const float scaledLeft = panel.GetAbsoluteOffset(Rml::BoxArea::Border).x;
    const float scaledWidth = panel.GetBox().GetSize(Rml::BoxArea::Border).x;
    const float scaledChainfoLeft = chainfo.GetAbsoluteOffset(Rml::BoxArea::Border).x;
    CHECK(scaledWidth < 360.f);
    CHECK(scaledChainfoLeft - scaledLeft < 10.f);

    cshop.RemoveProperty("display");
    fixture.Configure({640, 480}, 100);
    fixture.Refresh();
    CHECK(panel.GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(258.f));

    document->Close();
    fixture.Refresh();
}

TEST_CASE("window menu compact class shrinks panel and hides fifth separator when Gens is absent [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    for (const std::string theme : {"classic", "legacy", "modern"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "window_menu");
        REQUIRE(document);
        fixture.Refresh();

        Rml::Element& panel = Required(*document, "#panel");
        const float defaultHeight = panel.GetBox().GetSize(Rml::BoxArea::Content).y;
        const float defaultTop = panel.GetOffsetTop();
        CHECK(defaultHeight == doctest::Approx(146.f));
        CHECK(defaultTop == doctest::Approx(284.f));

        panel.SetClass("compact", true);
        fixture.Refresh();

        CHECK(panel.GetBox().GetSize(Rml::BoxArea::Content).y == doctest::Approx(126.f));
        CHECK(panel.GetOffsetTop() == doctest::Approx(304.f));

        if (theme == "classic" || theme == "legacy")
        {
            Rml::Element& back = Required(*document, "#back");
            CHECK(back.GetBox().GetSize(Rml::BoxArea::Border).y <= 126.f + 0.01f);
        }
        if (theme == "legacy" || theme == "modern")
        {
            Rml::ElementList lines;
            document->QuerySelectorAll(lines, ".lines .line");
            REQUIRE(lines.size() == 5);
            CHECK(lines[3]->IsVisible(false));
            CHECK_FALSE(lines[4]->IsVisible(false));
        }
        if (theme == "legacy")
        {
            Rml::ElementList middles;
            document->QuerySelectorAll(middles, ".frame-middles .frame-middle");
            REQUIRE(middles.size() == 4);
            CHECK_FALSE(middles[3]->IsVisible(false));
            Rml::Element& frameDown = Required(*document, "#frame_down");
            CHECK(frameDown.GetOffsetTop() == doctest::Approx(81.f));
        }

        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("login main bar keeps its credit frame and captions inside the window across sizes and scales [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    const std::string root = std::filesystem::path(MU_RMLUI_DIR).generic_string();

    struct ViewportCase
    {
        const char* label;
        int width;
        int height;
        int uiScalePercent;
        float contentScale;
    };

    const ViewportCase cases[] = {
        {"800x600", 800, 600, 100, 1.0f},
        {"1024x768", 1024, 768, 100, 1.0f},
        {"1280x720", 1280, 720, 100, 1.0f},
        {"1600x900", 1600, 900, 100, 1.0f},
        {"1920x1080", 1920, 1080, 100, 1.0f},
        {"2560x1440", 2560, 1440, 100, 1.0f},
        {"3840x2160 (4K)", 3840, 2160, 100, 1.0f},
        {"2560x1440 @150% UI", 2560, 1440, 150, 1.0f},
        {"1920x1080 @150% DPI (4K windowed)", 1920, 1080, 100, 1.5f},
        {"2560x1440 @200% DPI + 200% UI (4K windowed)", 2560, 1440, 200, 2.0f},
    };

    for (const char* theme : {"legacy", "s9", "modern", "classic"})
    {
        const bool isLegacy = std::string(theme) == "legacy";
        const bool isS9 = std::string(theme) == "s9";
        const bool isClassic = std::string(theme) == "classic";
        const bool usesNativeText = isLegacy || isClassic;

        for (const ViewportCase& vc : cases)
        {
            CAPTURE(std::string(theme));
            CAPTURE(std::string(vc.label));
            fixture.Configure({vc.width, vc.height}, vc.uiScalePercent, vc.contentScale);

            const std::string markup = UI::Tests::AssetMarkup(theme, "login_main");
            Rml::ElementDocument* document = fixture.LoadMarkup(markup);
            REQUIRE(document != nullptr);

            const float sceneScale = UI::Scaling::SceneWindowScale(vc.width, vc.height);
            const float dpRatio = UI::Scaling::TypographyScale(vc.width, vc.height);
            if (usesNativeText)
                document->SetProperty(Rml::PropertyId::FontSize, Rml::Property(sceneScale, Rml::Unit::PX));

            const bool hasDeco = CLoginMainWin::HasCornerDecoLayout(document);
            CHECK(hasDeco == (isLegacy || isS9));

            const CLoginMainWin::BarLayout layout =
                CLoginMainWin::CalculateLayout(vc.width, vc.height, hasDeco,
                                               usesNativeText ? sceneScale : dpRatio, dpRatio);

            Rml::Element& panel = Required(*document, "#panel");
            CLoginMainWin::ApplyPanelLayout(panel, layout);
            fixture.Refresh();

            if (isClassic)
            {
                CHECK(panel.GetComputedValues().display() == Rml::Style::Display::None);
                const LayoutRect panelRect = LaidOut(panel, Rml::BoxArea::Border);
                CHECK(panelRect.Width() == doctest::Approx(0.f));
                CHECK(panelRect.right - panelRect.left == doctest::Approx(0.f));
                CHECK(panelRect.bottom - panelRect.top == doctest::Approx(0.f));
                document->Close();
                fixture.Refresh();
                continue;
            }

            const LayoutRect panelRect = LaidOut(panel, Rml::BoxArea::Border);
            const LayoutRect menuBtn = LaidOut(Required(*document, "#btn_menu"), Rml::BoxArea::Border);
            const LayoutRect creditBtn = LaidOut(Required(*document, "#btn_credit"), Rml::BoxArea::Border);

            CHECK(panelRect.left >= 0.f);
            CHECK(panelRect.top >= 0.f);
            CHECK(panelRect.right <= static_cast<float>(vc.width));
            CHECK(panelRect.bottom <= static_cast<float>(vc.height));
            CHECK(menuBtn.left >= 0.f);
            CHECK(menuBtn.top >= 0.f);
            CHECK(creditBtn.right <= static_cast<float>(vc.width));
            CHECK(creditBtn.bottom <= static_cast<float>(vc.height));

            if (hasDeco)
            {
                const float decoScale = usesNativeText ? sceneScale : dpRatio;
                const LayoutRect deco = LaidOut(Required(*document, ".btn-credit-deco"), Rml::BoxArea::Border);
                const float winW = static_cast<float>(vc.width);
                const float winH = static_cast<float>(vc.height);
                MESSAGE(std::string(theme), " ", std::string(vc.label), " decoScale=", decoScale,
                        " panel=[", panelRect.left, ",", panelRect.top, " .. ", panelRect.right, ",", panelRect.bottom, "]",
                        " menu=[", menuBtn.left, ",", menuBtn.top, " .. ", menuBtn.right, ",", menuBtn.bottom, "]",
                        " btn_credit=[", creditBtn.left, ",", creditBtn.top, " .. ", creditBtn.right, ",", creditBtn.bottom, "]",
                        " deco=[", deco.left, ",", deco.top, " .. ", deco.right, ",", deco.bottom, "]",
                        " gaps=(decoR=", (winW - deco.right), ",decoB=", (winH - deco.bottom),
                        ",menuL=", menuBtn.left, ",menuB=", (winH - menuBtn.bottom), ")");
                CHECK(deco.left >= 0.f);
                CHECK(deco.top >= 0.f);
                CHECK(deco.right <= winW);
                CHECK(deco.right == doctest::Approx(winW).epsilon(0.05f));
                CHECK(deco.bottom <= winH);
                CHECK(deco.bottom == doctest::Approx(winH).epsilon(0.05f));
                CHECK(menuBtn.left == doctest::Approx(0.f).epsilon(0.05f));
                CHECK(menuBtn.bottom <= winH);
                CHECK(menuBtn.bottom == doctest::Approx(winH).epsilon(0.05f));
                CHECK((deco.right - creditBtn.right) == doctest::Approx(30.f * decoScale).epsilon(0.5f));
                CHECK((deco.bottom - creditBtn.bottom) == doctest::Approx(14.f * decoScale).epsilon(0.5f));
                CHECK(menuBtn.right < winW * 0.085f);
                CHECK(menuBtn.right < winW * 0.4f);
                CHECK(deco.left > winW * 0.6f);
                CHECK(deco.Width() == doctest::Approx(189.f * decoScale).epsilon(1.5f));
                CHECK((deco.bottom - deco.top) == doctest::Approx(103.f * decoScale).epsilon(1.5f));
            }
            else
            {
                const LayoutRect menuCap =
                    LaidOut(Required(*document, "#btn_menu_item .btn-icon-caption"), Rml::BoxArea::Border);
                const LayoutRect creditCap =
                    LaidOut(Required(*document, "#btn_credit_item .btn-icon-caption"), Rml::BoxArea::Border);
                const float winW = static_cast<float>(vc.width);
                const float winH = static_cast<float>(vc.height);
                MESSAGE("modern ", std::string(vc.label), " dpRatio=", dpRatio,
                        " panel=[", panelRect.left, ",", panelRect.top, " .. ", panelRect.right, ",", panelRect.bottom, "]",
                        " menu=[", menuBtn.left, ",", menuBtn.top, " .. ", menuBtn.right, ",", menuBtn.bottom, "]",
                        " credit_cap=[", creditCap.left, ",", creditCap.top, " .. ", creditCap.right, ",", creditCap.bottom, "]");
                CHECK(menuBtn.left == doctest::Approx(0.f).epsilon(0.05f));
                CHECK(menuBtn.bottom <= winH);
                CHECK(menuBtn.bottom == doctest::Approx(winH).epsilon(0.05f));
                CHECK(creditBtn.right <= winW);
                CHECK(creditBtn.right == doctest::Approx(winW).epsilon(0.05f));
                CHECK(creditBtn.bottom <= winH);
                CHECK(creditBtn.bottom == doctest::Approx(winH).epsilon(0.05f));
                CHECK(menuCap.left >= 0.f);
                CHECK(menuCap.top >= 0.f);
                CHECK(menuCap.bottom <= menuBtn.top + 0.05f);
                CHECK(creditCap.left >= 0.f);
                CHECK(creditCap.right <= winW);
                CHECK(creditCap.top >= 0.f);
                CHECK(creditCap.bottom <= creditBtn.top + 0.05f);
            }

            document->Close();
            fixture.Refresh();
        }
    }

    SUBCASE("CalculateLayout anchors Menu and Credit deco at 0px gaps across all 4 owner sizes (fails on 2d8627b84 30px gap)")
    {
        const int ownerSizes[4][2] = {{800, 600}, {1280, 720}, {1920, 1080}, {2560, 1440}};
        for (const auto& sz : ownerSizes)
        {
            const int w = sz[0];
            const int h = sz[1];
            for (const bool nativeText : {true, false})
            {
                const float scale = nativeText ? UI::Scaling::SceneWindowScale(w, h) : UI::Scaling::TypographyScale(w, h);
                const CLoginMainWin::BarLayout layout =
                    CLoginMainWin::CalculateLayout(w, h, true, scale, UI::Scaling::TypographyScale(w, h));
                const float decoRight = layout.panelLeftPx + layout.panelWidthPx + 30.0f * scale;
                const float decoBottom = layout.panelTopPx + 44.0f * scale;
                const float menuBottom = layout.panelTopPx + layout.panelHeightPx;
                CAPTURE(nativeText);
                CAPTURE(w);
                CAPTURE(h);
                CHECK(layout.panelLeftPx == doctest::Approx(0.f));
                CHECK(static_cast<float>(w) - decoRight >= 0.f);
                CHECK(static_cast<float>(w) - decoRight <= 0.05f);
                CHECK(static_cast<float>(h) - decoBottom >= 0.f);
                CHECK(static_cast<float>(h) - decoBottom <= 0.05f);
                CHECK(static_cast<float>(h) - menuBottom >= 0.f);
                CHECK(static_cast<float>(h) - menuBottom <= 0.05f);
            }
        }
    }

    SUBCASE("extreme scale clamps bar Y inside small viewport height")
    {
        // Even if a high scale pushes requested Y near the bottom, clamping keeps the deco/caption inside [0, H].
        const CLoginMainWin::BarLayout legacyExtreme = CLoginMainWin::CalculateLayout(800, 600, true, 2.5f, 2.5f);
        CHECK(legacyExtreme.leftMargin == 0);
        CHECK(legacyExtreme.top - static_cast<int>(std::lround(59.0f * 2.5f)) >= 0);
        CHECK(legacyExtreme.top + static_cast<int>(std::lround(44.0f * 2.5f)) <= 600);

        const CLoginMainWin::BarLayout modernExtreme = CLoginMainWin::CalculateLayout(800, 600, false, 1.0f, 4.0f);
        CHECK(modernExtreme.leftMargin == 0);
        CHECK(modernExtreme.top - static_cast<int>(std::lround(14.0f * 4.0f)) >= 0);
        CHECK(modernExtreme.top + static_cast<int>(std::lround(32.0f * 4.0f)) <= 600);
    }
}

TEST_CASE("AL-10 original sprites cover legacy, s9, classic, and modern pre-game screens [ui][styling]")
{
    const std::filesystem::path root = MU_RMLUI_DIR;
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1280, 720}, 100, 1.0f);

    for (const char* theme : {"legacy", "s9"})
    {
        const std::string loginMainRcss = UI::Tests::ReadFile(root / "themes" / theme / "login_main.rcss");
        CAPTURE(std::string(theme));
        CHECK(loginMainRcss.find("server_menu_b_all.tga") != std::string::npos);
        CHECK(loginMainRcss.find("server_credit_b_all.tga") != std::string::npos);
        CHECK(loginMainRcss.find("0px 30px 54px 30px") != std::string::npos);
        CHECK(loginMainRcss.find("0px 60px 54px 30px") != std::string::npos);
        CHECK(loginMainRcss.find("deco.tga") != std::string::npos);
    }

    const std::string legacyBaseRcss = UI::Tests::ReadFile(root / "themes" / "legacy" / "base.rcss");
    CHECK(legacyBaseRcss.find("cha_bt.tga") != std::string::npos);

    for (const char* theme : {"legacy", "s9", "classic", "modern"})
    {
        const std::string serverSelRcss = UI::Tests::ReadFile(root / "themes" / theme / "server_select.rcss");
        const std::string& sheetSource = (std::string(theme) == "legacy") ? legacyBaseRcss : serverSelRcss;
        CAPTURE(std::string(theme));
        CHECK(sheetSource.find("cha_bt.tga") != std::string::npos);
        const bool hasIdleRect = sheetSource.find("0px  0px 108px 26px") != std::string::npos ||
                                 sheetSource.find("0px 0px 108px 26px") != std::string::npos;
        CHECK(hasIdleRect);
        CHECK(sheetSource.find("0px 26px 108px 26px") != std::string::npos);
        CHECK(sheetSource.find("0px 52px 108px 26px") != std::string::npos);
        CHECK(sheetSource.find("0px 78px 108px 26px") != std::string::npos);
        CHECK(serverSelRcss.find("flex-wrap: wrap;") != std::string::npos);
        const bool hasIdle = serverSelRcss.find("server-group-idle)") != std::string::npos ||
                             serverSelRcss.find("realm-tab-idle)") != std::string::npos;
        const bool hasHover = serverSelRcss.find("server-group-hover)") != std::string::npos ||
                              serverSelRcss.find("realm-tab-hover)") != std::string::npos;
        const bool hasPressed = serverSelRcss.find("server-group-pressed)") != std::string::npos ||
                                serverSelRcss.find("realm-tab-pressed)") != std::string::npos;
        const bool hasSelected = serverSelRcss.find("server-group-selected)") != std::string::npos ||
                                 serverSelRcss.find("realm-tab-selected)") != std::string::npos;
        CHECK(hasIdle);
        CHECK(hasHover);
        CHECK(hasPressed);
        CHECK(hasSelected);
    }

    const std::string s9ServerSel = UI::Tests::ReadFile(root / "themes" / "s9" / "server_select.rcss");
    CHECK(s9ServerSel.find("server_b2_all.tga") != std::string::npos);
    CHECK(s9ServerSel.find("text-dim") == std::string::npos);

    const std::string s9LoginRcss = UI::Tests::ReadFile(root / "themes" / "s9" / "login.rcss");
    CHECK(s9LoginRcss.find("login_back.tga") != std::string::npos);
    CHECK(s9LoginRcss.find("login_me.tga") != std::string::npos);
    CHECK(s9LoginRcss.find("op2_ch.tga") != std::string::npos);
    CHECK(s9LoginRcss.find("message_ok_b_all.tga") != std::string::npos);
    CHECK(s9LoginRcss.find("loding_cancel_b_all.tga") != std::string::npos);
    CHECK(s9LoginRcss.find("text-narrative") == std::string::npos);

    // Load the s9 login dialog with its inherited modern base stylesheet and verify dp sprite box sizes.
    const std::string loginMarkup = UI::Tests::AssetMarkup("s9", "login");
    Rml::ElementDocument* loginDoc = fixture.LoadMarkup(loginMarkup);
    REQUIRE(loginDoc != nullptr);
    const auto panelBox = LaidOut(Required(*loginDoc, "#panel"), Rml::BoxArea::Border);
    const float dp = UI::Scaling::TypographyScale(1280, 720);
    CHECK(panelBox.Width() == doctest::Approx(329.f * dp).epsilon(0.5f));
    CHECK((panelBox.bottom - panelBox.top) == doctest::Approx(245.f * dp).epsilon(0.5f));
    loginDoc->Close();
    fixture.Refresh();
}

TEST_CASE("gift dialog recipient label fits left of the recipient field in every theme and language [ui][styling]")
{
    const std::filesystem::path root = MU_RMLUI_DIR;
    // ThemeForDocument checks ThemeFilesExist("legacy") relative to current_path() == client/src/bin.
    {
        struct ScopedCurrentPath
        {
            std::filesystem::path previous;
            explicit ScopedCurrentPath(const std::filesystem::path& target)
                : previous(std::filesystem::current_path())
            {
                std::filesystem::current_path(target);
            }
            ~ScopedCurrentPath()
            {
                std::error_code ec;
                std::filesystem::current_path(previous, ec);
            }
        };

        const ScopedCurrentPath cwdGuard(root.parent_path().parent_path().parent_path());
        const UI::RmlBridge::ThemeInheritance s9Chain(root / "themes" / "s9");
        const auto s9GiftSetting = s9Chain.GetSetting("Looks", "igs_send_gift.rml");
        REQUIRE(s9GiftSetting.has_value());
        CHECK(s9GiftSetting->value == "legacy");
        // Season 9 intentionally keeps igs_send_gift.rml on legacy artwork.
        CHECK(UI::RmlBridge::ThemeForDocument(s9Chain, "igs_send_gift.rml", "s9") == "legacy");
    }

    UI::Tests::RmlLayoutFixture fixture;
    for (const std::string theme : {"legacy", "classic", "modern"})
    {
        CAPTURE(theme);
        for (const Rml::Vector2i viewport : {Rml::Vector2i{800, 600}, Rml::Vector2i{1024, 768},
                                            Rml::Vector2i{1280, 720}, Rml::Vector2i{1920, 1080}})
        {
            CAPTURE(viewport.x);
            fixture.Configure(viewport, 100);
            Rml::ElementDocument* doc = fixture.LoadMarkup(UI::Tests::AssetMarkup(theme, "igs_send_gift", false));
            REQUIRE(doc != nullptr);

            const int textPx = UI::Scaling::NativeTextPixelSize(UI::Scaling::FontRole::Normal, viewport.x, viewport.y);
            Rml::Element& label = Required(*doc, "#igs_recipient_label");
            label.SetProperty("font-size", std::to_string(textPx) + "px");
            Rml::Element* fit = label.QuerySelector(".text-fit");
            CHECK(fit != nullptr);
            Rml::Element& measured = fit != nullptr ? *fit : label;

            for (const char* rawText : {
                     "Recipient's Character Name:",
                     "T\xC3\xAAn nh\xC3\xA2n v\xE1\xBA\xADt nh\xE1\xBA\xADn qu\xC3\xA0:",
                     "T\xC3\xAAn nh\xC3\xA2n v\xE1\xBA\xADt nh\xE1\xBA\xADn",
                 })
            {
                const Rml::String text(rawText);
                CAPTURE(text);
                measured.SetInnerRML(text);
                fixture.Refresh();
                UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
                fixture.Refresh();

                const auto& values = measured.GetComputedValues();
                REQUIRE(values.font_face_handle() != 0);
                const Rml::TextShapingContext shaping{values.language(), values.direction(),
                                                      values.font_kerning(), values.letter_spacing()};
                const float textWidth = static_cast<float>(
                    Rml::GetFontEngineInterface()->GetStringWidth(values.font_face_handle(), text, shaping));
                const float glyphRight = Drawn(measured).left + textWidth * UI::RmlBridge::DrawnScale(measured);
                const float targetLeft = theme == "modern" ? Drawn(Required(*doc, "#igs_gift_id")).left
                                                           : Drawn(Required(*doc, ".igs-gift-namebox")).left;
                CHECK(glyphRight <= targetLeft - 1.f);
                CHECK(Drawn(label).bottom <= Drawn(Required(*doc, "#igs_message_label")).top);
                CHECK(values.font_size() >= 6.f);
            }

            doc->Close();
            fixture.Refresh();
        }
    }
}

namespace
{
float RenderedLineWidth(Rml::Element& element)
{
    Rml::String text;
    std::vector<Rml::Element*> stack{&element};
    while (!stack.empty())
    {
        Rml::Element* cur = stack.back();
        stack.pop_back();
        for (int i = cur->GetNumChildren() - 1; i >= 0; --i)
        {
            Rml::Element* child = cur->GetChild(i);
            if (auto* textNode = rmlui_dynamic_cast<Rml::ElementText*>(child))
                text += textNode->GetText();
            else
                stack.push_back(child);
        }
    }
    const auto& values = element.GetComputedValues();
    if (values.font_face_handle() == 0 || text.empty())
        return 0.f;
    const Rml::TextShapingContext shaping{values.language(), values.direction(), values.font_kerning(),
                                          values.letter_spacing()};
    return static_cast<float>(Rml::GetFontEngineInterface()->GetStringWidth(values.font_face_handle(), text, shaping));
}

std::string LoadWithS9Sheets(const std::string& name)
{
    std::string markup = UI::Tests::AssetMarkup("s9", name);
    const size_t head = markup.find("</head>");
    REQUIRE(head != std::string::npos);
    const std::filesystem::path s9Dir = std::filesystem::path(MU_RMLUI_DIR) / "themes" / "s9";
    std::string links;
    for (const char* sheet : {"s9_frames.rcss", "s9_windows.rcss"})
        links += "<link type=\"text/rcss\" href=\"" + (s9Dir / sheet).generic_string() + "\"/>";
    markup.insert(head, links);
    return markup;
}

std::string ResxValue(const std::string& resxXml, const std::string& key)
{
    const std::string marker = "<data name=\"" + key + "\"";
    const size_t at = resxXml.find(marker);
    REQUIRE_MESSAGE(at != std::string::npos, key);
    const size_t valStart = resxXml.find("<value>", at);
    REQUIRE(valStart != std::string::npos);
    const size_t contentStart = valStart + 7;
    const size_t valEnd = resxXml.find("</value>", contentStart);
    REQUIRE(valEnd != std::string::npos);
    return resxXml.substr(contentStart, valEnd - contentStart);
}
} // namespace

TEST_CASE("lucky coin registration lines fit within the panel across themes [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    const std::array<const char*, 7> viLines = {
        "Đăng ký Đồng Xu May Mắn",
        "Đăng ký 255 Xu May Mắn trong thời gian diễn ra sự kiện",
        "Để có cơ hội nhận",
        "Vũ khí Tuyệt Thế",
        "Vui lòng kiểm tra trang web để biết chi tiết sự kiện.",
        "Đã đăng ký",
        "Số Coin đã đăng ký: 999",
    };

    for (const char* theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "lucky_coin_registration");
        auto& container = Required(*document, ".entry-texts");
        Rml::Element& templateRow = Child(container, ".entry-text");
        while (container.GetNumChildren() < static_cast<int>(viLines.size()))
            container.InsertBefore(templateRow.Clone(), nullptr);

        for (size_t i = 0; i < viLines.size(); ++i)
        {
            Rml::Element* row = container.GetChild(static_cast<int>(i));
            REQUIRE(row != nullptr);
            auto& sharp = Child(*row, ".sharp-text");
            sharp.SetProperty("font-size", "14px");
            auto& fit = Child(sharp, ".text-fit.fit-line");
            fit.SetInnerRML(viLines[i]);
        }
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();

        const DrawnRect panel = Drawn(Required(*document, "#panel"));
        for (size_t i = 0; i < viLines.size(); ++i)
        {
            Rml::Element* row = container.GetChild(static_cast<int>(i));
            auto& fit = Child(*row, ".text-fit.fit-line");
            const DrawnRect box = Drawn(fit);
            CHECK(box.left >= panel.left + 4.f);
            CHECK(box.right <= panel.right - 4.f);
            if (!fit.IsClassSet("fit-wrap"))
                CHECK(RenderedLineWidth(fit) <= fit.GetBox().GetSize(Rml::BoxArea::Content).x + 1.5f);
        }
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("igs send gift item info fits inside the panel without right overflow [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "s9"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "igs_send_gift");
        auto& info = Required(*document, "#igs_item_info");
        auto& line = Child(info, ".igs-item-info-line");
        auto& sharp = Child(line, ".sharp-text");
        sharp.SetProperty("font-size", "13px");
        auto& fit = Child(sharp, ".text-fit.fit-line");
        fit.SetInnerRML("Vật phẩm: [Thường] Nhẫn Gấu Trúc Bất Tử Vĩnh Viễn +15");
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();

        const DrawnRect panel = Drawn(Required(*document, "#panel"));
        const DrawnRect fitRect = Drawn(fit);
        CHECK(fitRect.left >= panel.left + 20.f);
        CHECK(fitRect.right <= panel.right - 10.f);
        if (!fit.IsClassSet("fit-wrap"))
            CHECK(RenderedLineWidth(fit) <= fit.GetBox().GetSize(Rml::BoxArea::Content).x + 1.5f);
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("gate switch notice and red warning stay inside the panel across themes [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "gate_switch");
        for (const char* id : {"#gs_line_1", "#gs_line_2"})
        {
            auto& line = Required(*document, id);
            line.SetProperty("font-size", "14px");
            Child(line, ".text-fit.fit-line").SetInnerRML("Trạng thái cổng thành hiện tại đang đóng");
        }
        auto& line3 = Required(*document, "#gs_line_3");
        line3.SetProperty("font-size", "14px");
        Child(line3, ".gs-warning").SetInnerRML("Nếu mở cổng thành, quân địch có thể tấn công vào trong.");
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();

        const DrawnRect panel = Drawn(Required(*document, "#panel"));
        for (const char* id : {"#gs_line_1", "#gs_line_2", "#gs_line_3"})
        {
            auto& fit = Child(Required(*document, id), ".text-fit.fit-line");
            const DrawnRect fitRect = Drawn(fit);
            CHECK(fitRect.left >= panel.left + 8.f);
            CHECK(fitRect.right <= panel.right - 8.f);
        }
        const DrawnRect warningRect = Drawn(Child(line3, ".gs-warning"));
        CHECK(warningRect.left >= panel.left + 8.f);
        CHECK(warningRect.right <= panel.right - 8.f);
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("castle window tab labels stay within each tab without colliding [ui][styling]")
{
    const std::string rml = UI::Tests::ReadFile(std::filesystem::path(MU_RMLUI_DIR) / "castle_window.rml");
    const size_t tabPos = rml.find("cw-tab-label");
    REQUIRE(tabPos != std::string::npos);
    const size_t tabClose = rml.find("</span>", tabPos);
    REQUIRE(tabClose != std::string::npos);
    CHECK(rml.substr(tabPos, tabClose - tabPos).find("line_height_px") == std::string::npos);

    UI::Tests::RmlLayoutFixture fixture;
    const std::array<const char*, 4> labels = {
        "Cổng thành",
        "Tượng hộ vệ",
        "Thuế",
        "Cửa hàng",
    };

    for (const char* theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "castle_window");
        auto& tabs = Required(*document, ".cw-tabs");
        Rml::Element& templateTab = Child(tabs, ".cw-tab");
        while (tabs.GetNumChildren() < 4)
            tabs.InsertBefore(templateTab.Clone(), nullptr);

        std::vector<DrawnRect> tabBoxes;
        std::vector<DrawnRect> fitBoxes;
        for (size_t i = 0; i < 4; ++i)
        {
            Rml::Element* tab = tabs.GetChild(static_cast<int>(i));
            REQUIRE(tab != nullptr);
            auto& label = Child(*tab, ".cw-tab-label");
            label.SetProperty("font-size", "13px");
            auto& fit = Child(label, ".text-fit.fit-line");
            fit.SetInnerRML(labels[i]);
        }
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();

        for (size_t i = 0; i < 4; ++i)
        {
            Rml::Element* tab = tabs.GetChild(static_cast<int>(i));
            auto& fit = Child(*tab, ".text-fit.fit-line");
            const DrawnRect tabRect = Drawn(*tab);
            const DrawnRect fitRect = Drawn(fit);
            CHECK(fitRect.left >= tabRect.left + 1.f);
            CHECK(fitRect.right <= tabRect.right - 1.f);
            tabBoxes.push_back(tabRect);
            fitBoxes.push_back(fitRect);
        }
        for (size_t i = 0; i + 1 < fitBoxes.size(); ++i)
            CHECK(fitBoxes[i].right <= fitBoxes[i + 1].left - 1.f);

        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("move command column headers separate level and cost cleanly across themes [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        const bool isS9 = std::string(theme) == "s9";
        auto* document = isS9 ? fixture.LoadMarkup(LoadWithS9Sheets("move_command")) : fixture.Load(theme, "move_command");
        auto& panel = Required(*document, "#panel");
        if (isS9)
        {
            panel.SetClass("s9w-move_command", true);
            document->SetClass("s9-canvas-text", true);
        }
        else
        {
            panel.SetProperty("width", "230px");
            panel.SetProperty("height", "280px");
            // Runtime SlotPlacement::Apply sets --root-scale dynamically on #panel.
            panel.SetProperty("--root-scale", "1");
        }
        auto& head = Required(*document, "#head");
        head.SetProperty("font-size", "12px");
        if (!isS9)
        {
            // Non-S9 themes position .col spans absolutely inside #head without an explicit height.
            head.SetProperty("height", "17px");
        }
        Child(head, ".col-strife .text-fit.fit-line").SetInnerRML("Xung đột");
        Child(head, ".col-map .text-fit.fit-line").SetInnerRML("Bản đồ");
        auto& levelFit = Child(head, ".col-level .text-fit.fit-line");
        auto& zenFit = Child(head, ".col-zen .text-fit.fit-line");
        levelFit.SetInnerRML("Cấp tối thiểu");
        zenFit.SetInnerRML("Chi phí");
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();

        const DrawnRect headRect = Drawn(head);
        const DrawnRect levelRect = Drawn(levelFit);
        const DrawnRect zenRect = Drawn(zenFit);
        CHECK(levelRect.right - levelRect.left > 20.f);
        CHECK(zenRect.right - zenRect.left > 20.f);
        CHECK(levelRect.right <= zenRect.left + 0.5f);
        CHECK(zenRect.right <= headRect.right + 1.f);

        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("system log wraps and clips long messages inside its panel and line splitter bounds [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        auto* document = fixture.Load(theme, "system_log");
        auto& panel = Required(*document, "#panel");
        // AssetMarkup strips data-attr-class when unbound; restore the bound row classes.
        auto& line = Child(panel, "div");
        line.SetClass("syslog-line", true);
        line.SetClass("syslog-line--system", true);
        line.SetProperty("font-size", "13px");
        auto& textEl = Child(line, ".syslog-text");
        textEl.SetInnerRML("Chào mừng đến với vùng đất Lorencia - thông báo hệ thống rất dài cần xuống dòng trong khung");
        fixture.Refresh();

        const DrawnRect panelRect = Drawn(panel);
        const DrawnRect lineRect = Drawn(line);
        CHECK(line.GetComputedValues().white_space() == Rml::Style::WhiteSpace::Normal);
        CHECK(line.GetComputedValues().overflow_x() == Rml::Style::Overflow::Hidden);
        CHECK(lineRect.right <= panelRect.right + 1.f);

        textEl.SetInnerRML(std::string(80, 'W'));
        fixture.Refresh();
        CHECK(Drawn(line).right <= Drawn(panel).right + 1.f);

        document->Close();
        fixture.Refresh();
    }

    const auto monoMeasure = [](std::wstring_view slice) { return static_cast<int>(slice.size()) * 10; };
    const auto wrapped = mu::ui::window::SplitLogTextToWidth(
        L"Welcome to Lorencia castle siege notice that exceeds 273 pixels", 273, monoMeasure);
    REQUIRE(wrapped.size() >= 2);
    for (const auto& segment : wrapped)
    {
        CHECK_FALSE(segment.empty());
        CHECK(monoMeasure(segment) <= 273);
    }

    const auto broken = mu::ui::window::SplitLogTextToWidth(std::wstring(60, L'A'), 273, monoMeasure);
    REQUIRE(broken.size() == 3);
    CHECK(broken[0].size() == 27);
    CHECK(broken[1].size() == 27);
    CHECK(broken[2].size() == 6);
}

TEST_CASE("match status, credit win and reconnect dialog use localized non-baked buttons [ui][styling]")
{
    const auto root = std::filesystem::path(MU_RMLUI_DIR);
    const auto locDir = root.parent_path().parent_path().parent_path().parent_path() / "Localization";
    const std::string enResx = UI::Tests::ReadFile(locDir / "Game.en.resx");
    const std::string viResx = UI::Tests::ReadFile(locDir / "Game.vi.resx");
    CHECK(ResxValue(enResx, "Win") == "Win");
    CHECK(ResxValue(enResx, "MatchOutcomeWin") == "Win");
    CHECK(ResxValue(viResx, "MatchOutcomeWin") == "Thắng");
    CHECK(ResxValue(viResx, "Lose") == "Thua");
    CHECK(ResxValue(viResx, "Cancel") == "Hủy");
    CHECK(ResxValue(viResx, "Close388") == "Đóng");

    const std::string legacyCreditRcss = UI::Tests::ReadFile(root / "themes" / "legacy" / "credit_win.rcss");
    CHECK(legacyCreditRcss.find("message_close_b_all.tga") == std::string::npos);
    CHECK(legacyCreditRcss.find("newui_btn_empty_small.tga") != std::string::npos);

    for (const char* theme : {"legacy", "classic", "modern"})
    {
        const std::string rcss = UI::Tests::ReadFile(root / "themes" / theme / "reconnect_dialog.rcss");
        CHECK(rcss.find("newui_button_cancel.tga") == std::string::npos);
        CHECK(rcss.find("Cancel.jpg") == std::string::npos);
        CHECK(rcss.find("Cancel2.jpg") == std::string::npos);
        if (std::string(theme) == "classic")
            CHECK(rcss.find("Bar.jpg") != std::string::npos);
        else if (std::string(theme) == "legacy")
            CHECK(rcss.find("newui_btn_empty_small.tga") != std::string::npos);
    }

    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        auto* creditDoc = fixture.Load(theme, "credit_win");
        auto& closeBtn = Required(*creditDoc, "#btn_close");
        auto& closeLabel = Child(closeBtn, ".btn-close-label.text-fit");
        CHECK(closeLabel.GetComputedValues().display() != Rml::Style::Display::None);
        closeLabel.SetInnerRML("Đóng");
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();
        const DrawnRect closeBtnRect = Drawn(closeBtn);
        const DrawnRect closeLblRect = Drawn(closeLabel);
        CHECK(closeLblRect.left >= closeBtnRect.left - 0.5f);
        CHECK(closeLblRect.right <= closeBtnRect.right + 0.5f);
        creditDoc->Close();
        fixture.Refresh();

        auto* rcDoc = fixture.Load(theme, "reconnect_dialog");
        auto& cancelBtn = Required(*rcDoc, "#cancel");
        auto& cancelSpan = Child(cancelBtn, "#cancel_label");
        cancelSpan.SetProperty("font-size", "13px");
        auto& cancelFit = Child(cancelSpan, ".text-fit.fit-line");
        cancelFit.SetInnerRML("Hủy");
        fixture.Refresh();
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context);
        fixture.Refresh();
        const DrawnRect cancelRect = Drawn(cancelBtn);
        const DrawnRect cancelLblRect = Drawn(cancelFit);
        CHECK(cancelLblRect.left >= cancelRect.left - 0.5f);
        CHECK(cancelLblRect.right <= cancelRect.right + 0.5f);
        rcDoc->Close();
        fixture.Refresh();
    }
}

TEST_CASE("EN+VI desktop QC fixes prevent overflow, clipping, tofu glyphs, and overlay misalignment [ui][styling]")
{
    const auto root = std::filesystem::path(MU_RMLUI_DIR);
    const auto clientSrc = root.parent_path().parent_path().parent_path().parent_path() / "source";

    // Classic & Legacy character sheet: widened stat boxes, high-contrast Points plate, and bounded servername fit.
    const std::string classicCharRcss = UI::Tests::ReadFile(root / "themes" / "classic" / "character_info.rcss");
    CHECK(classicCharRcss.find("width: 134px;") != std::string::npos);
    CHECK(classicCharRcss.find("calc(158px * var(--root-scale))") != std::string::npos);
    CHECK(classicCharRcss.find("background-color: #1e6ec8;") == std::string::npos);
    const std::string legacyCharRcss = UI::Tests::ReadFile(root / "themes" / "legacy" / "character_info.rcss");
    CHECK(legacyCharRcss.find("width: calc(158px * var(--root-scale));") != std::string::npos);
    CHECK(legacyCharRcss.find("#servername .text-fit { display: block; width: 100%; white-space: nowrap;") != std::string::npos);

    // Classic & Legacy & Modern NPC Shop: non-overlapping repair Zen strip, bounded text-fit tax line, no U+238B tofu.
    const std::string classicShopRcss = UI::Tests::ReadFile(root / "themes" / "classic" / "npc_shop.rcss");
    CHECK(classicShopRcss.find("left: 72px;") != std::string::npos);
    CHECK(classicShopRcss.find("left: 14px;") != std::string::npos);
    const std::string legacyShopRml = UI::Tests::ReadFile(root / "themes" / "legacy" / "npc_shop.rml");
    CHECK(legacyShopRml.find("<span class=\"text-fit\">{{tax_rate_text}}</span>") != std::string::npos);
    const std::string legacyShopRcss = UI::Tests::ReadFile(root / "themes" / "legacy" / "npc_shop.rcss");
    CHECK(legacyShopRcss.find("width: calc(166px * var(--root-scale));") != std::string::npos);
    CHECK(legacyShopRcss.find("font-size: 0.56em;") != std::string::npos);
    const std::string modernInvRml = UI::Tests::ReadFile(root / "themes" / "modern" / "my_inventory.rml");
    const std::string modernShopRml = UI::Tests::ReadFile(root / "themes" / "modern" / "npc_shop.rml");
    CHECK(modernInvRml.find("&#9099;") == std::string::npos);
    CHECK(modernShopRml.find("&#9099;") == std::string::npos);
    CHECK(modernInvRml.find("&#9874;") != std::string::npos);
    CHECK(modernShopRml.find("&#9874;") != std::string::npos);

    // Classic Cash Shop sits above Classic's taller bottom HUD bar.
    const std::string classicThemeIni = UI::Tests::ReadFile(root / "themes" / "classic" / "theme.ini");
    CHECK(classicThemeIni.find("in_game_shop.rml=10.62") != std::string::npos);

    // AutoPlay 5-Tab: spacious 360px single-row 5-tab bar across Legacy, Classic, and S9; razor-sharp ninepatch + dark recessed MU checkboxes.
    const std::string legacyMhcRcss = UI::Tests::ReadFile(root / "themes" / "legacy" / "mu_helper_config.rcss");
    CHECK(legacyMhcRcss.find("#panel { width: 360px; height: 429px;") != std::string::npos);
    CHECK(legacyMhcRcss.find(".mhc-tab-bar { display: flex; flex-direction: row; flex-wrap: nowrap;") != std::string::npos);
    CHECK(legacyMhcRcss.find(".mhc-tab.active { decorator: image(mhc-sec-on fill); }") != std::string::npos);
    CHECK(legacyMhcRcss.find("decorator: image(mh-check-off);") != std::string::npos);
    CHECK(legacyMhcRcss.find("ninepatch(mhc-bigbtn, mhc-bigbtn-inner)") != std::string::npos);
    CHECK(legacyMhcRcss.find("color: #ffe0a0; font-weight: bold;") != std::string::npos);
    const std::string classicMhcRcss = UI::Tests::ReadFile(root / "themes" / "classic" / "mu_helper_config.rcss");
    CHECK(classicMhcRcss.find("#panel { width: 360px; height: 433px; }") != std::string::npos);
    CHECK(classicMhcRcss.find(".mhc-tab-bar { display: flex; flex-direction: row; flex-wrap: nowrap;") != std::string::npos);
    CHECK(classicMhcRcss.find("decorator: image(mhc-classic-plate fill); image-color: #706658;") != std::string::npos);
    CHECK(classicMhcRcss.find("#panel .mh-btn-igs#btn_save { left: 218px;") != std::string::npos);
    const std::string s9WindowsRcss = UI::Tests::ReadFile(root / "themes" / "s9" / "s9_windows.rcss");
    CHECK(s9WindowsRcss.find(".s9w-mu_helper_config .mhc-tab-bar { display: flex; flex-direction: row; flex-wrap: nowrap;") != std::string::npos);
    const std::string themeSelectionCpp = UI::Tests::ReadFile(clientSrc / "UI" / "Theme" / "ThemeSelection.cpp");
    CHECK(themeSelectionCpp.find("ResolvePlayerThemeName(name)") != std::string::npos);

    // Modern Pet Info & My Shop & NameWindow locale fidelity.
    const std::string modernPetRcss = UI::Tests::ReadFile(root / "themes" / "modern" / "pet_info.rcss");
    CHECK(modernPetRcss.find("width: 83px;") != std::string::npos);
    const std::string modernMyShopRcss = UI::Tests::ReadFile(root / "themes" / "modern" / "my_shop.rcss");
    CHECK(modernMyShopRcss.find("padding: 5px 6px 0 8px;") != std::string::npos);

    // 1.1.0 overlays follow active GameConfig locale instead of hardcoding "en".
    const std::string nameWindowCpp = UI::Tests::ReadFile(clientSrc / "UI" / "Character" / "NameWindow.cpp");
    CHECK(nameWindowCpp.find("GameConfig::GetInstance().IsVietnamese() ? \"vi\" : \"en\"") != std::string::npos);
}
