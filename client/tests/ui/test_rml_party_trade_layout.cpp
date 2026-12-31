#include "stdafx.h"

#include <doctest.h>
#include "RmlLayoutFixture.h"

#include "Data/GameConfig/GameConfig.h"
#include "UI/RmlBridge/RmlElementBox.h"
#include "UI/RmlBridge/RmlPanelGeometry.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlScaleInputs.h"
#include "UI/RmlBridge/ThemeFileInterface.h"
#include "UI/Scaling/UITransform.h"

#include <RmlUi/Core.h>

#include <filesystem>
#include <cmath>
#include <string>
#include <utility>

namespace
{
using UI::Tests::ReadFile;
using LayoutFixture = UI::Tests::RmlLayoutFixture;

void OpenSlot(Rml::ElementDocument* workspace, const char* name, Rml::Vector2f size)
{
    Rml::ElementList slots;
    workspace->QuerySelectorAll(slots, ".slot");
    for (auto* slot : slots)
    {
        if (slot->GetAttribute<Rml::String>("data-window", "") != name)
            continue;
        slot->SetClass("open", true);
        slot->SetProperty("width", std::to_string(size.x) + "px");
        slot->SetProperty("height", std::to_string(size.y) + "px");
        return;
    }
    FAIL("workspace slot is missing");
}

void Drawn(Rml::Element* element, Rml::Vector2f& offset, Rml::Vector2f& size)
{
    REQUIRE(element != nullptr);
    REQUIRE(UI::RmlBridge::DrawnBox(*element, Rml::BoxArea::Border, offset, size));
}

void CheckParty(LayoutFixture& fixture, Rml::Element* panel, float top, float bottom, float worldRight, float scale)
{
    Rml::Vector2f offset, size;
    Drawn(panel, offset, size);
    CHECK(offset.y >= top);
    CHECK(offset.y + size.y <= bottom);
    // Project() reconstructs the affine transform from floats; allow a screen pixel at large x.
    constexpr float PixelTolerance = 1.f;
    CHECK(std::abs(offset.x + size.x - (worldRight - 2.f * scale)) <= PixelTolerance);
    for (int member = 0; member < MAX_PARTYS; ++member)
    {
        auto* current = panel->GetChild(member);
        Drawn(current, offset, size);
        CHECK(offset.y >= top);
        CHECK(offset.y + size.y <= bottom);
        fixture.context->ProcessMouseMove(static_cast<int>(offset.x + size.x / 2.f),
                                         static_cast<int>(offset.y + size.y / 2.f), 0);
        CHECK(UI::RmlBridge::IsPointerOver(current));
    }
}

void FillTradeHelp(Rml::ElementDocument* trade, const std::string& locale)
{
    const auto path = std::filesystem::path(MU_LOCALIZATION_DIR) / ("Game." + locale + ".resx");
    const std::string resource = ReadFile(path);
    for (const auto& [id, key] : {std::pair{"warning_label", "Warning!"},
                                {"notice_line1", "Notice! Please check out"},
                                {"notice_line2", "the level of the player"},
                                {"notice_line3", "and the items before trading."}})
    {
        const size_t entry = resource.find(std::string("<data name=\"") + key + "\"");
        REQUIRE(entry != std::string::npos);
        const size_t start = resource.find("<value>", entry);
        REQUIRE(start != std::string::npos);
        constexpr size_t ValueTagLength = sizeof("<value>") - 1;
        const size_t end = resource.find("</value>", start);
        REQUIRE(end != std::string::npos);
        trade->GetElementById(id)->SetInnerRML(resource.substr(start + ValueTagLength, end - start - ValueTagLength));
    }
}

void CheckHelpExcludesConfirm(Rml::ElementDocument* trade)
{
    auto* confirm = trade->GetElementById("your_confirm");
    const auto confirmOffset = confirm->GetAbsoluteOffset(Rml::BoxArea::Border);
    const auto confirmSize = confirm->GetBox().GetSize(Rml::BoxArea::Border);
    Rml::ElementList text;
    trade->QuerySelectorAll(text, ".warning-label, .notice-line");
    REQUIRE(text.size() == 4);
    for (auto* span : text)
    for (int index = 0; index < span->GetNumBoxes(); ++index)
    {
        Rml::Vector2f relative;
        const auto size = span->GetBox(index, relative).GetSize(Rml::BoxArea::Border);
        const auto offset = span->GetAbsoluteOffset(Rml::BoxArea::Border) + relative;
        CHECK((offset.x + size.x <= confirmOffset.x || offset.x >= confirmOffset.x + confirmSize.x ||
               offset.y + size.y <= confirmOffset.y || offset.y >= confirmOffset.y + confirmSize.y));
    }
}

void CheckTradeAnchors(Rml::ElementDocument* trade, float scale)
{
    Rml::Vector2f offset, size;
    Drawn(trade->GetElementById("your_confirm"), offset, size);
    CHECK(offset.x == doctest::Approx(146.f * scale));
    CHECK(offset.y == doctest::Approx(186.f * scale));
    CHECK(size.x == doctest::Approx(36.f * scale));
    CHECK(size.y == doctest::Approx(29.f * scale));
    Drawn(trade->GetElementById("partner_grid"), offset, size);
    CHECK(offset.x == doctest::Approx(16.f * scale));
    CHECK(offset.y == doctest::Approx(68.f * scale));
    Drawn(trade->GetElementById("item_grid"), offset, size);
    CHECK(offset.x == doctest::Approx(16.f * scale));
    CHECK(offset.y == doctest::Approx(274.f * scale));
}
} // namespace

TEST_CASE("full party stays below the shell and above the HUD in both themes [ui][party]")
{
    LayoutFixture fixture;
    for (const char* theme : {"legacy", "modern"})
    for (int percent : {75, 100, 125, 150})
    for (Rml::Vector2i viewport : {Rml::Vector2i(800, 600), {1280, 720}, {1920, 1080}, {3440, 1440}})
    {
        CAPTURE(std::string(theme));
        CAPTURE(percent);
        CAPTURE(viewport.x);
        CAPTURE(viewport.y);
        fixture.Configure(viewport, percent);
        const float scale = UI::Scaling::DockRightTransform(viewport.x, viewport.y).scaleX;
        auto* workspace = fixture.Load(theme, "workspace");
        const float hudScale = UI::Scaling::BottomHudScale(viewport.x, viewport.y);
        OpenSlot(workspace, "mu_helper_bar", {207.f * hudScale, 25.f * hudScale});
        OpenSlot(workspace, "top_bar", {256.f * hudScale, 24.f * hudScale});
        OpenSlot(workspace, "main_hud", {640.f * hudScale, 51.f * hudScale});
        fixture.Refresh();
        auto* safe = workspace->GetElementById("safe_area");
        const float top = safe->GetAbsoluteOffset(Rml::BoxArea::Border).y;
        const float bottom = top + safe->GetBox().GetSize(Rml::BoxArea::Border).y;
        auto* root = fixture.context->GetRootElement();
        root->SetProperty("--workspace-top", std::to_string(top) + "px");
        root->SetProperty("--workspace-bottom", std::to_string(bottom) + "px");
        auto* party = fixture.Load(theme, "party_list");
        auto* panel = party->GetElementById("panel");
        auto* card = panel->GetFirstChild();
        REQUIRE(card != nullptr);
        for (int member = 1; member < MAX_PARTYS; ++member)
            panel->AppendChild(card->Clone());
        for (int docks : {0, 1})
        {
            const float worldRight = static_cast<float>(viewport.x) - static_cast<float>(docks) * 190.f * scale;
            root->SetProperty("--world-right", std::to_string(worldRight) + "px");
            fixture.Refresh();
            CheckParty(fixture, panel, top, bottom, worldRight, scale);
        }
        fixture.context->UnloadDocument(party);
        fixture.context->UnloadDocument(workspace);
    }
}

TEST_CASE("legacy trade notice flows around confirmation without moving item grids [ui][trade]")
{
    LayoutFixture fixture;
    for (const std::string locale : {"en", "de", "es", "pl", "ru"})
    for (int percent : {75, 100, 125, 150})
    {
        CAPTURE(locale);
        CAPTURE(percent);
        const Rml::Vector2i Viewport(1024, 768);
        fixture.Configure(Viewport, percent);
        const float scale = UI::Scaling::DockRightTransform(Viewport.x, Viewport.y).scaleX;
        auto* trade = fixture.Load("legacy", "trade");
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, scale);
        placement.Apply(trade, "panel");
        auto* help = trade->GetElementById("trade_help");
        help->SetProperty("font-size", std::to_string(UI::Scaling::NativeTextPixelSize(
            UI::Scaling::FontRole::Normal, Viewport.x, Viewport.y)) + "px");
        FillTradeHelp(trade, locale);
        fixture.Refresh();
        Rml::Vector2f offset, size;
        Drawn(help, offset, size);
        CHECK(offset.y >= 176.f * scale);
        CHECK(offset.y + size.y <= 241.f * scale);
        CheckTradeAnchors(trade, scale);
        CheckHelpExcludesConfirm(trade);
        fixture.context->UnloadDocument(trade);
    }
}

TEST_CASE("legacy and classic trade handle 2B Zen and Vietnamese labels without overlap [ui][trade]")
{
    LayoutFixture fixture;
    for (const std::string theme : {"legacy", "classic"})
    for (int percent : {75, 100, 125, 150})
    {
        CAPTURE(theme);
        CAPTURE(percent);
        const Rml::Vector2i Viewport(1280, 720);
        fixture.Configure(Viewport, percent);
        const float scale = UI::Scaling::DockRightTransform(Viewport.x, Viewport.y).scaleX;
        auto* trade = fixture.Load(theme, "trade");
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, scale);
        placement.Apply(trade, "panel");

        const float textPx = UI::Scaling::NativeTextPixelSize(UI::Scaling::FontRole::Normal, Viewport.x, Viewport.y);
        auto* help = trade->GetElementById("trade_help");
        help->SetProperty("font-size", std::to_string(textPx) + "px");
        FillTradeHelp(trade, "vi");

        auto* yourId = trade->GetElementById("your_id_text");
        auto* yourLevel = trade->GetElementById("your_level_text");
        auto* yourGold = trade->GetElementById("your_gold_text");
        auto* myGold = trade->GetElementById("my_gold_text");
        REQUIRE(yourId != nullptr);
        REQUIRE(yourLevel != nullptr);
        REQUIRE(yourGold != nullptr);
        REQUIRE(myGold != nullptr);
        if (auto* fit = yourId->GetFirstChild())
            fit->SetInnerRML("test300DkM");
        yourLevel->SetInnerRML("Lv.Kho&#7843;ng 300");
        yourGold->SetInnerRML("2,000,000,000");
        myGold->SetInnerRML("2,000,000,000");

        fixture.Refresh();
        Rml::Vector2f panelPos, panelSize, idPos, idSize, lvlPos, lvlSize, goldPos, goldSize;
        Drawn(trade->GetElementById("panel"), panelPos, panelSize);
        Drawn(yourId, idPos, idSize);
        Drawn(yourLevel, lvlPos, lvlSize);
        CHECK(idPos.x >= panelPos.x);
        CHECK(idPos.x + idSize.x <= panelPos.x + 92.f * scale);
        CHECK(lvlPos.x >= panelPos.x + 88.f * scale);
        CHECK(lvlPos.x + lvlSize.x <= panelPos.x + panelSize.x);
        Drawn(yourGold, goldPos, goldSize);
        CHECK(goldPos.x + goldSize.x <= panelPos.x + panelSize.x + 1.f);
        Drawn(myGold, goldPos, goldSize);
        CHECK(goldPos.x + goldSize.x <= panelPos.x + panelSize.x + 1.f);
        if (theme == "classic")
        {
            Rml::Vector2f cPos, cSize;
            Drawn(trade->GetElementById("your_confirm"), cPos, cSize);
            Rml::Vector2f helpPos, helpSize;
            Drawn(help, helpPos, helpSize);
            CHECK(helpPos.x + helpSize.x <= cPos.x + 1.f);
        }
        else
        {
            CheckHelpExcludesConfirm(trade);
        }
        fixture.context->UnloadDocument(trade);
    }
}

TEST_CASE("shop vault and mix stay within panel bounds for 2B Zen and Vietnamese labels [ui]")
{
    LayoutFixture fixture;
    const Rml::Vector2i Viewport(1280, 720);
    fixture.Configure(Viewport, 100);
    const float scale = UI::Scaling::DockRightTransform(Viewport.x, Viewport.y).scaleX;

    for (const std::string theme : {"legacy", "classic"})
    {
        CAPTURE(theme);
        auto* shop = fixture.Load(theme, "npc_shop");
        UI::RmlBridge::SlotPlacement placement;
        placement.Set(0.f, 0.f, scale);
        placement.Apply(shop, "panel");
        shop->GetElementById("repair_all_label")->GetFirstChild()->SetInnerRML("S&#7917;a t&#7845;t c&#7843;");
        shop->GetElementById("repair_gold_text")->SetInnerRML("2,000,000,000");
        shop->GetElementById("tax_rate")->GetFirstChild()->SetInnerRML(
            "Thu&#7871;: 0% (thay &#273;&#7893;i theo th&#7901;i gian th&#7921;c)");
        fixture.Refresh();
        Rml::Vector2f panelPos, panelSize, pos, sz;
        Drawn(shop->GetElementById("panel"), panelPos, panelSize);
        Drawn(shop->GetElementById("repair_all_label"), pos, sz);
        CHECK(pos.x + sz.x <= panelPos.x + panelSize.x);
        Drawn(shop->GetElementById("repair_gold_text"), pos, sz);
        CHECK(pos.x + sz.x <= panelPos.x + panelSize.x);
        fixture.context->UnloadDocument(shop);

        auto* mix = fixture.Load(theme, "mix_inventory");
        placement.Apply(mix, "panel");
        mix->GetElementById("title")->GetFirstChild()->SetInnerRML(
            "K&#7871;t h&#7907;p thu&#7897;c t&#237;nh v&#7853;t ph&#7849;m");
        fixture.Refresh();
        Drawn(mix->GetElementById("panel"), panelPos, panelSize);
        Drawn(mix->GetElementById("title"), pos, sz);
        CHECK(pos.x >= panelPos.x);
        CHECK(pos.x + sz.x <= panelPos.x + panelSize.x);
        fixture.context->UnloadDocument(mix);

        auto* storage = fixture.Load(theme, "storage");
        placement.Apply(storage, "panel");
        storage->GetElementById("zen_text")->SetInnerRML("2,000,000,000");
        fixture.Refresh();
        Drawn(storage->GetElementById("panel"), panelPos, panelSize);
        Drawn(storage->GetElementById("zen_text"), pos, sz);
        CHECK(pos.x + sz.x <= panelPos.x + panelSize.x);
        fixture.context->UnloadDocument(storage);
    }

    for (const std::string docName : {"npc_shop", "storage", "storage_ext", "trade", "mix_inventory"})
    {
        CAPTURE(docName);
        auto* doc = fixture.Load("s9", docName);
        auto* panel = doc->GetElementById("panel");
        REQUIRE(panel != nullptr);
        panel->SetClass("s9-frame", true);
        fixture.Refresh();
        const auto* posProp = panel->GetProperty(Rml::PropertyId::Position);
        REQUIRE(posProp != nullptr);
        CHECK(posProp->Get<Rml::Style::Position>() == Rml::Style::Position::Absolute);
        fixture.context->UnloadDocument(doc);
    }
}

TEST_CASE("branch 2 fixes: S9 title styling, vault blank scrim, trade notice spacing, S6 mix row height, and classic vault arrows [ui]")
{
    LayoutFixture fixture;
    fixture.Configure({1280, 720}, 100);

    const std::filesystem::path rmlRoot =
        std::filesystem::path(MU_LOCALIZATION_DIR).parent_path() / "bin" / "Data" / "Interface" / "RmlUi";
    const std::string s9Ini = ReadFile(rmlRoot / "themes" / "s9" / "theme.ini");
    const auto cssOwnedPos = s9Ini.find("[S9CssOwned]");
    REQUIRE(cssOwnedPos != std::string::npos);
    const std::string cssOwnedSection = s9Ini.substr(cssOwnedPos, 900);

    for (const std::string docName : {"npc_shop", "storage", "storage_ext", "trade", "mix_inventory"})
    {
        CAPTURE(docName);
        const auto entryPos = cssOwnedSection.find(docName + ".rml=");
        REQUIRE(entryPos != std::string::npos);
        const auto rawEnd = cssOwnedSection.find('\n', entryPos);
        const auto lineEnd = rawEnd == std::string::npos ? cssOwnedSection.size() : rawEnd;
        const std::string line = cssOwnedSection.substr(entryPos, lineEnd - entryPos);
        CHECK(line.find(" title") == std::string::npos);

        auto* doc = fixture.Load("s9", docName);
        auto* panel = doc->GetElementById("panel");
        REQUIRE(panel != nullptr);
        panel->SetClass("s9-frame", true);
        fixture.Refresh();

        auto* titleEl = doc->GetElementById("title");
        REQUIRE(titleEl != nullptr);
        CHECK(titleEl->GetComputedValues().font_size() >= 16.f);
        CHECK(titleEl->GetOffsetTop() == doctest::Approx(35.f).epsilon(0.5f));
        fixture.context->UnloadDocument(doc);
    }

    {
        auto* s9Vault = fixture.Load("s9", "storage");
        s9Vault->GetElementById("panel")->SetClass("s9-frame", true);
        fixture.Refresh();
        auto* scrim = s9Vault->QuerySelector(".s9-stor-blank-scrim");
        REQUIRE(scrim != nullptr);
        CHECK(scrim->GetOffsetTop() == doctest::Approx(515.f).epsilon(0.5f));
        CHECK(scrim->GetClientHeight() >= 30.f);
        auto* stacks = s9Vault->GetElementById("btn_stacks");
        REQUIRE(stacks != nullptr);
        CHECK(stacks->GetOffsetTop() >= scrim->GetOffsetTop() + scrim->GetClientHeight() - 1.f);
        fixture.context->UnloadDocument(s9Vault);
    }

    {
        auto* s9Trade = fixture.Load("s9", "trade");
        s9Trade->GetElementById("panel")->SetClass("s9-frame", true);
        fixture.Refresh();
        auto* line3 = s9Trade->GetElementById("notice_line3");
        REQUIRE(line3 != nullptr);
        CHECK(line3->GetOffsetTop() <= 356.f);
        fixture.context->UnloadDocument(s9Trade);
    }

    for (const std::string theme : {"legacy", "classic"})
    {
        CAPTURE(theme);
        auto* mix = fixture.Load(theme, "mix_inventory");
        fixture.Refresh();
        auto* row = mix->QuerySelector(".mix-row");
        REQUIRE(row != nullptr);
        CHECK(row->GetClientHeight() >= 14.f);
        fixture.context->UnloadDocument(mix);
    }

    const std::string classicVaultRcss = ReadFile(rmlRoot / "themes" / "classic" / "storage.rcss");
    CHECK(classicVaultRcss.find("Classic/Money_01.jpg") != std::string::npos);
    CHECK(classicVaultRcss.find("Classic/Money_02.jpg") != std::string::npos);
    CHECK(classicVaultRcss.find("newui_Bt_money01.tga") == std::string::npos);
    CHECK(classicVaultRcss.find("newui_Bt_money02.tga") == std::string::npos);
}
