// Every HNMO window opens from the window menu (U), or the list says why it doesn't yet.

#include "App/stdafx.h"

#include <doctest.h>

#include "RmlLayoutFixture.h"
#include "ServerAnswer.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Dialogs/WindowMenuRmlModel.h"
#include "UI/Hnmo/HnmoEventAlertsWindow.h"
#include "UI/Hnmo/HnmoWindowList.h"
#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/QoL/EventsTimetableWindow.h"
#include "UI/RmlBridge/RmlNativeTextFit.h"
#include "json.hpp"

#include <RmlUi/Core.h>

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
            // Opened from context menu / NPC shop rather than the U window menu.
            if (stem == "equipment_inspect_window" || stem == "npc_buyback_window")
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
                                    "giftCodes", "vip", "timetable", "eventAlerts", "worldBosses", "luckyNumber", "topRaces",
                                    "seasonPlan", "arena", "news", "guide", "onboarding", "bugReport", "jewelBank", "market",
                                    "leftovers", "mountChain", "escrow", "rankings", "addStats", "topUpMilestones"};
    CHECK(Offered(RealmKey::SeasonSix) == all);
    CHECK(Offered(RealmKey::SeasonNine) == all);
    std::set<std::string> classic = all;
    for (const char* name : {"marriage", "vip", "seasonPlan", "jewelBank", "market", "leftovers", "mountChain", "escrow"})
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

TEST_CASE("Desktop Event Alerts schedules reminders without duplicates, persists across restart, honors host-off and seasons [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEventAlertsWindow;
    using UI::QoL::EventsTimetableWindow;

    const auto tempDir = std::filesystem::temp_directory_path() / "hnmo_event_alerts_test";
    std::error_code ec;
    std::filesystem::remove_all(tempDir, ec);
    std::filesystem::create_directories(tempDir, ec);
    const auto prefsPath = tempDir / "event-alerts.json";
    const auto remindersPath = tempDir / "event-reminders.json";

    const auto nowSec = *EventsTimetableWindow::ParseIsoUtcUnixSeconds("2027-01-02T10:00:00Z");
    const std::string sampleTimetable = R"({
        "schemaVersion": 1,
        "realmKey": "s6.3",
        "scheduleRevision": 1,
        "serverNowUtc": "2027-01-02T10:00:00Z",
        "events": [
            { "eventId": "blood_castle", "category": "blood_castle", "mapId": 11, "nextStartUtc": "2027-01-02T10:30:00Z", "title": { "en": "Blood Castle", "vi": "Huyết Lâu" } },
            { "eventId": "chaos_castle", "category": "chaos_castle", "mapId": 18, "nextStartUtc": "2027-01-02T10:30:00Z", "title": { "en": "Chaos Castle", "vi": "Hỗn Nguyên Lâu" } },
            { "eventId": "arena_duel", "category": "arena", "mapId": 6, "nextStartUtc": "2027-01-02T10:30:00Z", "title": { "en": "Arena", "vi": "Đấu trường" } }
        ]
    })";

    EventsTimetableWindow eventsWin;
    eventsWin.SetFeatureEnabled(true);
    REQUIRE(eventsWin.LoadTimetableJson(sampleTimetable, nowSec, "s6.3", "e1"));

    // 1. Category ON -> exactly one alert at lead time (10 min from server config), never two.
    CHnmoEventAlertsWindow win;
    win.SetEventsWindowOverride(&eventsWin);
    win.SetPathsOverride(prefsPath, remindersPath);
    win.SetRealmKeyOverride("s6.3");
    win.SetNowOverride(nowSec);
    REQUIRE(win.ApplyServerConfigJson(R"({"off":false,"leadTimeMinutes":10,"categories":["blood_castle","chaos_castle","arena"]})"));
    CHECK_FALSE(win.IsHostOff());
    CHECK(win.LeadTimeMinutes() == 10);

    win.ToggleCategory("chaos_castle"); // turn OFF chaos_castle
    CHECK_FALSE(win.IsCategoryEnabled("chaos_castle"));
    win.EnableAlerts();
    CHECK(win.IsSubscribed());
    // Syncing again must NOT duplicate reminders.
    const int synced = win.SyncReminders(eventsWin, "s6.3", nowSec);
    CHECK(synced == 2); // blood_castle + arena_duel (chaos_castle is OFF)

    const auto early = eventsWin.PollDueReminders(nowSec + 19 * 60, "en", true, false);
    CHECK(early.empty());
    const auto due = eventsWin.PollDueReminders(nowSec + 20 * 60, "en", true, false);
    CHECK(due.size() == 2);
    // Polling again fires zero duplicates.
    const auto repeat = eventsWin.PollDueReminders(nowSec + 21 * 60, "en", true, false);
    CHECK(repeat.empty());

    // Two starts of one kind: a refreshed timetable advances recurring reminders -> fires a second time.
    const std::string nextTimetable = R"({
        "schemaVersion": 1,
        "realmKey": "s6.3",
        "scheduleRevision": 2,
        "serverNowUtc": "2027-01-02T11:00:00Z",
        "events": [
            { "eventId": "blood_castle", "category": "blood_castle", "mapId": 11, "nextStartUtc": "2027-01-02T11:30:00Z", "title": { "en": "Blood Castle", "vi": "Huyết Lâu" } },
            { "eventId": "chaos_castle", "category": "chaos_castle", "mapId": 18, "nextStartUtc": "2027-01-02T11:30:00Z", "title": { "en": "Chaos Castle", "vi": "Hỗn Nguyên Lâu" } },
            { "eventId": "arena_duel", "category": "arena", "mapId": 6, "nextStartUtc": "2027-01-02T11:30:00Z", "title": { "en": "Arena", "vi": "Đấu trường" } }
        ]
    })";
    REQUIRE(eventsWin.LoadTimetableJson(nextTimetable, nowSec + 3600, "s6.3", "e2"));
    const auto secondDue = eventsWin.PollDueReminders(nowSec + 80 * 60, "en", true, false);
    CHECK(secondDue.size() == 2);

    // 2. Restart keeps category selection & subscription.
    CHnmoEventAlertsWindow restarted;
    restarted.SetEventsWindowOverride(&eventsWin);
    restarted.SetPathsOverride(prefsPath, remindersPath);
    restarted.SetRealmKeyOverride("s6.3");
    restarted.SetNowOverride(nowSec);
    REQUIRE(restarted.LoadPrefsFromFile(prefsPath));
    CHECK(restarted.IsSubscribed());
    CHECK(restarted.LeadTimeMinutes() == 10);
    CHECK(restarted.IsCategoryEnabled("blood_castle"));
    CHECK_FALSE(restarted.IsCategoryEnabled("chaos_castle"));

    // 3. Unsubscribe clears managed reminders -> zero alerts.
    restarted.Unsubscribe();
    CHECK_FALSE(restarted.IsSubscribed());
    CHECK(eventsWin.Reminders().empty());

    // 4. Host OFF hides controls, refuses EnableAlerts, and keeps player's own reminders (even recurring ones).
    REQUIRE(eventsWin.AddOrUpdateReminder("s6.3", "devil_square", nowSec + 3600, 15, false));
    REQUIRE(restarted.ApplyServerConfigJson(R"({"off":true,"leadTimeMinutes":5,"categories":["blood_castle"]})"));
    CHECK(restarted.IsHostOff());
    CHECK(restarted.ModelForTesting().hostOff);
    restarted.EnableAlerts();
    CHECK_FALSE(restarted.IsSubscribed());
    CHECK(eventsWin.Reminders().size() == 1);
    CHECK(eventsWin.Reminders()[0].eventId == "devil_square");

    // 4b. Damaged file with text schemaVersion returns false without throwing.
    const auto badPrefs = tempDir / "bad-prefs.json";
    const auto badReminders = tempDir / "bad-reminders.json";
    REQUIRE(EventsTimetableWindow::SaveTextFileAtomic(badPrefs, R"({"schemaVersion":"oops","subscribed":true})"));
    REQUIRE(EventsTimetableWindow::SaveTextFileAtomic(badReminders, R"({"schemaVersion":"oops","reminders":[]})"));
    CHECK_FALSE(restarted.LoadPrefsFromFile(badPrefs));
    CHECK_FALSE(eventsWin.LoadRemindersFromFile(badReminders, nowSec));

    // 5. Login already inside lead time -> fires 1 reminder, not 0 and not 2.
    {
        EventsTimetableWindow loginInsideLead;
        loginInsideLead.SetFeatureEnabled(true);
        const auto loginNow = nowSec + 25 * 60; // 5 min before 10:30 start (inside 10 min lead time)
        REQUIRE(loginInsideLead.LoadTimetableJson(sampleTimetable, loginNow, "s6.3", "e3"));
        CHnmoEventAlertsWindow alerts;
        alerts.SetEventsWindowOverride(&loginInsideLead);
        alerts.SetPathsOverride(tempDir / "ea-lead.json", tempDir / "er-lead.json");
        alerts.SetRealmKeyOverride("s6.3");
        alerts.SetNowOverride(loginNow);
        REQUIRE(alerts.ApplyServerConfigJson(R"({"off":false,"leadTimeMinutes":10,"categories":["blood_castle"]})"));
        alerts.EnableAlerts();
        const auto firedFirst = loginInsideLead.PollDueReminders(loginNow, "en", true, false);
        CHECK(firedFirst.size() == 1);
        const auto firedSecond = loginInsideLead.PollDueReminders(loginNow + 60, "en", true, false);
        CHECK(firedSecond.empty());
    }

    // 6. Own reminder survives opening alerts first (before any timetable packet) and a server change.
    {
        const auto ownPrefs = tempDir / "ea-own.json";
        const auto ownReminders = tempDir / "er-own.json";
        EventsTimetableWindow firstWin;
        firstWin.SetFeatureEnabled(true);
        REQUIRE(firstWin.AddOrUpdateReminder("s6.3", "devil_square", nowSec + 3600, 15, false, false));
        REQUIRE(firstWin.SaveRemindersToFile(ownReminders, nowSec));

        // Simulate restart / server change where memory is empty (`SetFeatureEnabled(false)` resets loaded flag).
        firstWin.SetFeatureEnabled(false);
        firstWin.SetFeatureEnabled(true);
        REQUIRE(firstWin.Reminders().empty());

        CHnmoEventAlertsWindow alertsFirst;
        alertsFirst.SetEventsWindowOverride(&firstWin);
        alertsFirst.SetPathsOverride(ownPrefs, ownReminders);
        alertsFirst.SetRealmKeyOverride("s6.3");
        alertsFirst.SetNowOverride(nowSec);
        alertsFirst.SetConfigFetcher([] { return R"({"off":false,"leadTimeMinutes":10,"remindAtStart":true,"categories":["blood_castle"]})"; });
        alertsFirst.EnsureWorldSessionInitialized(firstWin, nowSec);
        CHECK(alertsFirst.RemindAtStart());
        // Player's own reminder must have been loaded BEFORE any save and preserved!
        bool foundOwn = false;
        for (const auto& r : firstWin.Reminders())
        {
            if (r.eventId == "devil_square" && !r.fromAlertCategory)
                foundOwn = true;
        }
        CHECK(foundOwn);

        // Fetch failure marks hostOff without deleting saved choices.
        alertsFirst.EnableAlerts();
        REQUIRE(alertsFirst.IsSubscribed());
        CHnmoEventAlertsWindow failWin;
        failWin.SetEventsWindowOverride(&firstWin);
        failWin.SetPathsOverride(ownPrefs, ownReminders);
        failWin.SetRealmKeyOverride("s6.3");
        failWin.SetNowOverride(nowSec);
        failWin.SetConfigFetcher([] { return std::string{}; });
        failWin.EnsureWorldSessionInitialized(firstWin, nowSec);
        CHECK(failWin.IsHostOff());
        CHECK(failWin.IsSubscribed()); // saved choice kept!

        // eventsTableReminders OFF shows turned-off state, not enabled.
        firstWin.SetFeatureEnabled(false);
        failWin.EnableAlerts();
        CHECK(failWin.ModelForTesting().hostOff);
    }

    // 7. Season filtering: S6.3, S9, Arena, Classic.
    CHECK(CHnmoEventAlertsWindow::CategoryAllowedInRealm("chaos_castle", "s6.3"));
    CHECK(CHnmoEventAlertsWindow::CategoryAllowedInRealm("chaos_castle", "s9"));
    CHECK_FALSE(CHnmoEventAlertsWindow::CategoryAllowedInRealm("chaos_castle", "classic"));
    CHECK(CHnmoEventAlertsWindow::CategoryAllowedInRealm("blood_castle", "classic"));
    CHECK_FALSE(CHnmoEventAlertsWindow::CategoryAllowedInRealm("arena", "classic"));
    CHECK(CHnmoEventAlertsWindow::CategoryAllowedInRealm("arena", "arena"));
    CHECK_FALSE(CHnmoEventAlertsWindow::CategoryAllowedInRealm("blood_castle", "arena"));

    std::filesystem::remove_all(tempDir, ec);
}
