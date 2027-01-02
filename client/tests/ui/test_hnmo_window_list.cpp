// Every HNMO window opens from the window menu (U), or the list says why it doesn't yet.

#include "App/Platform/Windows/Winmain.h"
#include "App/stdafx.h"

#include <doctest.h>

#include "RmlLayoutFixture.h"
#include "ServerAnswer.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Dialogs/WindowMenuRmlModel.h"
#include "UI/Hnmo/HnmoWindowList.h"
#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/QoL/EventsTimetableWindow.h"
#include "UI/RmlBridge/RmlNativeTextFit.h"
#include "json.hpp"

#include <RmlUi/Core.h>
#include <SDL3/SDL.h>

#include <algorithm>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <set>
#include <string>
#include <vector>

namespace
{
using GameLogic::SeasonNine::RealmKey;
using mu::ui::hnmo::HnmoWindow;
using mu::ui::hnmo::HnmoWindows;
using mu::ui::hnmo::Offers;

bool Settings(const std::string& json)
{
    const auto packet = UI::Tests::AnswerPacket(0x59, json);
    return GameLogic::SeasonNine::ClientState().HandlePacket(packet.data(), static_cast<int32_t>(packet.size()));
}

std::set<std::string> Offered(RealmKey realm)
{
    std::set<std::string> names;
    for (const HnmoWindow& window : HnmoWindows())
        if (Offers(window, realm, false))
            names.insert(window.name);
    return names;
}
} // namespace

TEST_CASE("every HNMO window document has an opener in the window menu [ui][hnmo]")
{
    std::set<std::string> documents;
    for (const auto& file : std::filesystem::directory_iterator(MU_RMLUI_DIR))
    {
        if (file.path().extension() != ".rml")
            continue;
        std::ifstream stream(file.path(), std::ios::binary);
        const std::string text{std::istreambuf_iterator<char>(stream), {}};
        if (text.find("template=\"hnmo_window\"") != std::string::npos)
        {
            const std::string stem = file.path().stem().string();
            // Opened from a context menu, an item, an NPC or the timetable rather than the U window menu.
            if (stem == "equipment_inspect_window" || stem == "npc_buyback_window" || stem == "live_events_watch"
                || stem == "drop_guide_window" || stem == "teleport_npc_window")
                continue;
            documents.insert(stem);
        }
    }
    CHECK(documents.size() >= 24);

    std::set<std::string> listed;
    std::set<std::string> names;
    for (const HnmoWindow& window : HnmoWindows())
    {
        CAPTURE(window.name);
        CHECK(listed.insert(window.document).second);
        CHECK(names.insert(window.name).second);
        CHECK(std::string(window.en) != "");
        CHECK(std::string(window.vi) != "");
        CHECK(window.open != nullptr);
        CHECK(window.close != nullptr);
        CHECK(window.isOpen != nullptr);
    }
    CHECK(listed == documents);
}

TEST_CASE("only these HNMO windows wait, each with its reason [ui][hnmo]")
{
    std::set<std::string> waiting;
    for (const HnmoWindow& window : HnmoWindows())
    {
        if (window.closed == nullptr)
            continue;
        waiting.insert(window.name);
        CHECK(std::string(window.closed).size() > 20);
    }
    CHECK(waiting == std::set<std::string>{"settings"});
}

TEST_CASE("each realm offers its own HNMO windows [ui][hnmo]")
{
    const std::set<std::string> all{"missions", "giftBox", "community", "guildLevels", "partyOptions", "marriage",
                                    "giftCodes", "vip", "timetable", "worldBosses", "luckyNumber", "topRaces",
                                    "seasonPlan", "arena", "news", "guide", "onboarding", "bugReport", "jewelBank", "market",
                                    "leftovers", "mountChain", "escrow", "rankings", "addStats", "topUpMilestones"};
    CHECK(Offered(RealmKey::SeasonSix) == all);
    CHECK(Offered(RealmKey::SeasonNine) == all);
    std::set<std::string> classic = all;
    for (const char* name : {"marriage", "seasonPlan", "jewelBank", "leftovers", "mountChain"})
        classic.erase(name);
    CHECK(Offered(RealmKey::Classic) == classic);
    CHECK(Offered(RealmKey::Arena) == std::set<std::string>{"arena", "guide", "bugReport"});
    for (const HnmoWindow& window : HnmoWindows())
        CHECK_FALSE(Offers(window, RealmKey::SeasonSix, true));
}

TEST_CASE("opening an HNMO window closes the one before it [ui][hnmo]")
{
    using mu::ui::hnmo::KeepOneHnmoWindow;
    mu::ui::hnmo::CloseHnmoWindows();
    KeepOneHnmoWindow();
    const auto windows = HnmoWindows();
    const auto openNow = [&] {
        std::vector<std::string> names;
        for (const HnmoWindow& window : windows)
            if (window.isOpen())
                names.push_back(window.name);
        return names;
    };
    // Each after each other one, so the order of the list doesn't matter; add stats and milestones are among them.
    for (const HnmoWindow& first : windows)
        for (const HnmoWindow& second : windows)
        {
            if (&first == &second)
                continue;
            first.open();
            KeepOneHnmoWindow();
            second.open();
            KeepOneHnmoWindow();
            KeepOneHnmoWindow();
            CAPTURE(first.name);
            CHECK(openNow() == std::vector<std::string>{second.name});
        }
    CHECK(mu::ui::hnmo::CloseHnmoWindows());
    KeepOneHnmoWindow();
    CHECK(openNow().empty());
}

TEST_CASE("the windows the server names as off are left out [ui][hnmo]")
{
    auto& state = GameLogic::SeasonNine::ClientState();
    state.Reset();
    CHECK_FALSE(state.HnmoWindowOff("missions"));

    const auto answer = nlohmann::json::parse(UI::Tests::Answer("client-settings"));
    REQUIRE(answer["windowsOff"].is_array());
    REQUIRE_FALSE(answer["windowsOff"].empty());
    REQUIRE(Settings(answer.dump()));
    std::set<std::string> known;
    for (const HnmoWindow& window : HnmoWindows())
        known.insert(window.name);
    for (const auto& name : answer["windowsOff"])
    {
        CAPTURE(name);
        CHECK(known.contains(name.get<std::string>()));
        CHECK(state.HnmoWindowOff(name.get<std::string>()));
    }
    CHECK_FALSE(state.HnmoWindowOff("guide"));

    // An older server doesn't send the list.
    REQUIRE(Settings(R"({"season":"s6","isClassic":false})"));
    CHECK_FALSE(state.HnmoWindowOff("missions"));
    CHECK_FALSE(state.EventsTableRemindersEnabled());
    CHECK_FALSE(state.InspectEquipmentEnabled());
    CHECK_FALSE(UI::QoL::GlobalEventsTimetableWindow().IsFeatureEnabled());
    CHECK_FALSE(UI::QoL::GlobalEquipmentInspectWindow().IsFeatureEnabled());

    // Enabling Hub switches via client-settings turns on F8 Events Timetable and Equipment Inspect across seasons.
    for (const char* season : {"s6", "s9", "arena", "classic"})
    {
        CAPTURE(season);
        const std::string payload = std::string(R"({"season":")") + season +
            R"(","isClassic":)" + (std::string_view(season) == "classic" ? "true" : "false") +
            R"(,"eventsTableReminders":true,"inspectEquipment":true})";
        REQUIRE(Settings(payload));
        CHECK(state.EventsTableRemindersEnabled());
        CHECK(state.InspectEquipmentEnabled());
        CHECK(UI::QoL::GlobalEventsTimetableWindow().IsFeatureEnabled());
        CHECK(UI::QoL::GlobalEquipmentInspectWindow().IsFeatureEnabled());
        CHECK(UI::QoL::GlobalEventsTimetableWindow().HandleToggleHotkeyF8());
        CHECK(UI::QoL::GlobalEquipmentInspectWindow().ShouldShowContextMenuAction());
    }
    state.Reset();
    CHECK_FALSE(state.EventsTableRemindersEnabled());
    CHECK_FALSE(state.InspectEquipmentEnabled());
    CHECK_FALSE(UI::QoL::GlobalEventsTimetableWindow().IsFeatureEnabled());
    CHECK_FALSE(UI::QoL::GlobalEquipmentInspectWindow().IsFeatureEnabled());
}

TEST_CASE("the HNMO boxes of the window menu stay on the screen in every theme [ui][hnmo]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({640, 480}, 100);
    std::vector<mu::ui::window::WindowMenuRowEntry> left;
    std::vector<mu::ui::window::WindowMenuRowEntry> right;
    for (const HnmoWindow& window : HnmoWindows())
        (left.size() <= right.size() ? left : right).push_back({mu::ui::hnmo::MenuLabel(window), 200});

    std::vector<mu::ui::window::WindowMenuRowEntry> rows{{"System (Esc)", 0}};
    std::vector<mu::ui::window::WindowMenuRowEntry> none;
    float textPx = 11.f;
    bool compact = false;
    int chosen = -1;
    auto c = fixture.context->CreateDataModel("window_menu");
    auto row = c.RegisterStruct<mu::ui::window::WindowMenuRowEntry>();
    row.RegisterMember("label", &mu::ui::window::WindowMenuRowEntry::label);
    row.RegisterMember("index", &mu::ui::window::WindowMenuRowEntry::index);
    c.RegisterArray<std::vector<mu::ui::window::WindowMenuRowEntry>>();
    c.Bind("text_px", &textPx);
    c.Bind("compact", &compact);
    c.Bind("rows", &rows);
    c.Bind("s9_rows", &none);
    c.Bind("hnmo_left", &left);
    c.Bind("hnmo_right", &right);
    c.BindEventCallback("windowmenu_select", [&](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& arguments)
                        { chosen = arguments.at(0).Get<int>(-1); });

    for (const std::string theme : {"classic", "legacy", "modern"})
    {
        CAPTURE(theme);
        auto* document = fixture.LoadMarkup(UI::Tests::AssetMarkup(theme, "window_menu", true));
        REQUIRE(document);
        fixture.Refresh();
        fixture.Refresh();
        Rml::ElementList boxes;
        document->QuerySelectorAll(boxes, ".hnmo-box");
        REQUIRE(boxes.size() == 2);
        auto* panel = document->GetElementById("panel");
        const float panelLeft = panel->GetAbsoluteOffset(Rml::BoxArea::Border).x;
        for (auto* box : boxes)
        {
            const auto at = box->GetAbsoluteOffset(Rml::BoxArea::Border);
            const auto size = box->GetBox().GetSize(Rml::BoxArea::Border);
            CHECK(size.x == doctest::Approx(112.f));
            CHECK(size.y >= 12 * 20.f);
            CHECK(at.y >= 0.f);
            CHECK(at.y + size.y == doctest::Approx(430.f));
            CHECK(at.x + size.x <= panelLeft + 0.5f);
        }
        Rml::ElementList buttons;
        boxes[1]->QuerySelectorAll(buttons, ".menu-row");
        REQUIRE(buttons.size() >= 12);
        UI::RmlBridge::FitNativeTextToBoxes(fixture.context); // same post-layout pass as the runtime
        for (auto* box : boxes)
        {
            Rml::ElementList labels;
            box->QuerySelectorAll(labels, ".menu-fit");
            REQUIRE(labels.size() >= 12);
            for (auto* label : labels)
            {
                CAPTURE(label->GetInnerRML());
                const float width = label->GetBox().GetSize().x;
                CHECK(width > 0.f);
                CHECK(width < 112.f);
                CHECK(Rml::ElementUtilities::GetStringWidth(label, label->GetInnerRML()) <= width + 1.f);
            }
        }
        chosen = -1;
        buttons[0]->Click();
        fixture.Refresh();
        CHECK(chosen == 200);
        document->Close();
        fixture.Refresh();
    }
    fixture.context->RemoveDataModel("window_menu");
}

TEST_CASE("Ask before close prompts only in-world when connected and unconfirmed [ui][n129]")
{
    CHECK(ShouldAskBeforeClose(/*inWorld=*/true, /*connected=*/true, /*closeConfirmed=*/false, /*promptOpen=*/false));
    CHECK_FALSE(ShouldAskBeforeClose(/*inWorld=*/false, /*connected=*/true, /*closeConfirmed=*/false, /*promptOpen=*/false));
    CHECK_FALSE(ShouldAskBeforeClose(/*inWorld=*/true, /*connected=*/false, /*closeConfirmed=*/false, /*promptOpen=*/false));
    CHECK_FALSE(ShouldAskBeforeClose(/*inWorld=*/true, /*connected=*/true, /*closeConfirmed=*/true, /*promptOpen=*/false));
    CHECK_FALSE(ShouldAskBeforeClose(/*inWorld=*/true, /*connected=*/true, /*closeConfirmed=*/false, /*promptOpen=*/true));

    ConfigureWindowCloseHint();
    CHECK_FALSE(SDL_GetHintBoolean(SDL_HINT_QUIT_ON_LAST_WINDOW_CLOSE, true));
}
